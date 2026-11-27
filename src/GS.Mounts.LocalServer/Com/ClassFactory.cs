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
using System.Runtime.InteropServices;

namespace GS.Mounts.LocalServer.Com;

[ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IClassFactory
{
    [PreserveSig] int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
}

internal sealed class ClassFactory(Func<object> create) : IClassFactory
{
    private const int ClassENoAggregation = unchecked((int)0x80040110);

    public int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject)
    {
        ppvObject = IntPtr.Zero;
        if (pUnkOuter != IntPtr.Zero) return ClassENoAggregation;
        try
        {
            var unknown = Marshal.GetIUnknownForObject(create());
            try { return Marshal.QueryInterface(unknown, in riid, out ppvObject); }
            finally { Marshal.Release(unknown); }
        }
        catch (Exception e)
        {
            Log.Write($"CreateInstance failed: {e}");
            return e.HResult;
        }
    }

    public int LockServer(bool fLock)
    {
        ServerLifetime.Lock(fLock);
        return 0;
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(ref Guid rclsid, [MarshalAs(UnmanagedType.IUnknown)] object pUnk,
        uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")] internal static extern int CoResumeClassObjects();
    [DllImport("ole32.dll")] internal static extern int CoSuspendClassObjects();
    [DllImport("ole32.dll")] internal static extern int CoRevokeClassObject(uint cookie);

    internal static uint Register(Type type, Func<object> create)
    {
        const uint localServer = 0x4, multipleUse = 0x1, suspended = 0x4;
        var clsid = type.GUID;
        Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref clsid, new ClassFactory(create), localServer,
            multipleUse | suspended, out var cookie));
        return cookie;
    }
}
