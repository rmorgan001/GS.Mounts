/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace GS.Mounts.Abstractions.Com;

/// <summary>
/// IDispatch's four methods, in its order, so that after IUnknown's three this lays out as IDispatch does. Public
/// only because COM takes no other kind.
/// </summary>
[ComVisible(true), Guid("8A0D4C7E-7E0B-4B0C-9C5B-6A1F1E9B7D35"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDescribedDispatch
{
    /// <summary>One description is offered.</summary>
    [PreserveSig] int GetTypeInfoCount(out uint count);

    /// <summary>Hands out the description.</summary>
    [PreserveSig] int GetTypeInfo(uint index, uint lcid, out IntPtr info);

    /// <summary>Passed on to .NET.</summary>
    [PreserveSig] int GetIDsOfNames(IntPtr iid, IntPtr names, uint count, uint lcid, IntPtr ids);

    /// <summary>Passed on to .NET.</summary>
    [PreserveSig]
    int Invoke(int id, IntPtr iid, uint lcid, ushort flags, IntPtr arguments, IntPtr result, IntPtr error,
        IntPtr wrongArgument);
}

/// <summary>
/// An object served by COM that can say what its members are called. Some clients ask before their first call, as
/// Windows PowerShell does, and .NET answers only from a registered type library: without one it answers with an
/// error and the call is never made. So an object whose default interface is in GS.Mounts.Api.tlb, the file beside
/// the program, answers IDispatch itself: the description comes from that file, which is not registered, and
/// everything else is passed on to .NET's own IDispatch. To its clients it stays one object.
/// </summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public abstract class DescribedObject : ICustomQueryInterface, IDescribedDispatch
{
    // Where the two forwarded methods are in an IDispatch's table of methods.
    private const int NamesSlot = 5, InvokeSlot = 6;
    private const int BadIndex = unchecked((int)0x8002000B);

    private static readonly Guid Dispatch = new("00020400-0000-0000-C000-000000000046");

    // The described interface of each class served, or none, as for a telescope, whose description is ASCOM's.
    private static readonly ConcurrentDictionary<Type, Type?> Faces = new();

    /// <summary>The type library's file, beside the program.</summary>
    public static string Library { get; } = Path.Combine(AppContext.BaseDirectory, "GS.Mounts.Api.tlb");

    private Type? Face => Faces.GetOrAdd(GetType(), static type =>
        type.GetCustomAttribute<ComDefaultInterfaceAttribute>(inherit: false)?.Value is { } face
        && Describe(face, out _) == 0
            ? face
            : null);

    /// <summary>Answers a request for IDispatch, and leaves every other request to .NET.</summary>
    public CustomQueryInterfaceResult GetInterface(ref Guid iid, out IntPtr ppv)
    {
        ppv = IntPtr.Zero;
        if (iid != Dispatch || Face is null) return CustomQueryInterfaceResult.NotHandled;
        ppv = Marshal.GetComInterfaceForObject(this, typeof(IDescribedDispatch), CustomQueryInterfaceMode.Ignore);
        return CustomQueryInterfaceResult.Handled;
    }

    int IDescribedDispatch.GetTypeInfoCount(out uint count)
    {
        count = 1;
        return 0;
    }

    int IDescribedDispatch.GetTypeInfo(uint index, uint lcid, out IntPtr info)
    {
        info = IntPtr.Zero;
        if (index != 0) return BadIndex;
        var result = Describe(Face!, out var description);
        if (result == 0) info = Marshal.GetComInterfaceForObject<object, ITypeInfo>(description!);
        return result;
    }

    int IDescribedDispatch.GetIDsOfNames(IntPtr iid, IntPtr names, uint count, uint lcid, IntPtr ids) =>
        Forward<NamesCall>(NamesSlot, (self, call) => call(self, iid, names, count, lcid, ids));

    int IDescribedDispatch.Invoke(int id, IntPtr iid, uint lcid, ushort flags, IntPtr arguments, IntPtr result,
        IntPtr error, IntPtr wrongArgument) => Forward<InvokeCall>(InvokeSlot,
        (self, call) => call(self, id, iid, lcid, flags, arguments, result, error, wrongArgument));

    // Loaded from the file, without registering it. Windows keeps a library it has loaded, so this is cheap.
    private static int Describe(Type face, out ITypeInfo? description)
    {
        description = null;
        const int DoNotRegister = 2;
        var result = LoadTypeLibEx(Library, DoNotRegister, out var library);
        if (result != 0) return result;
        try
        {
            var id = face.GUID;
            library.GetTypeInfoOfGuid(ref id, out description);
            return 0;
        }
        catch (COMException e)
        {
            return e.HResult;
        }
    }

    // To .NET's own IDispatch, which the described interface's table of methods begins with.
    private int Forward<T>(int slot, Func<IntPtr, T, int> run) where T : Delegate
    {
        var self = Marshal.GetComInterfaceForObject(this, Face!);
        try
        {
            var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size);
            return run(self, Marshal.GetDelegateForFunctionPointer<T>(method));
        }
        finally
        {
            Marshal.Release(self);
        }
    }

    private delegate int NamesCall(IntPtr self, IntPtr iid, IntPtr names, uint count, uint lcid, IntPtr ids);

    private delegate int InvokeCall(IntPtr self, int id, IntPtr iid, uint lcid, ushort flags, IntPtr arguments,
        IntPtr result, IntPtr error, IntPtr wrongArgument);

    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadTypeLibEx(string path, int kind, out ITypeLib library);
}
