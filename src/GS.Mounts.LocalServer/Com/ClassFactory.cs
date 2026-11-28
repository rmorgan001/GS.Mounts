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
    [PreserveSig] int CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr result);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool on);
}

/// <summary>Creates the objects of one served class (ported from GSServer ClassFactory).</summary>
public sealed class ClassFactory(ComClass served, ComContext context) : IClassFactory
{
    private const int NoAggregation = unchecked((int)0x80040110);
    private const uint LocalServer = 0x4, MultipleUse = 0x1, Suspended = 0x4;

    public int CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (outer != IntPtr.Zero) return NoAggregation;
        try
        {
            var unknown = Marshal.GetIUnknownForObject(served.Create(context));
            try
            {
                return Marshal.QueryInterface(unknown, in interfaceId, out result);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
        catch (Exception e)
        {
            context.Monitor.Log(Abstractions.Monitoring.MonitorDevice.Server,
                Abstractions.Monitoring.MonitorCategory.Interface, Abstractions.Monitoring.MonitorType.Error,
                served.Slot, $"Creating {served.ProgId}: {e}");
            return e.HResult;
        }
    }

    public int LockServer(bool on)
    {
        context.Lifetime.Lock(on);
        return 0;
    }

    /// <summary>
    /// Registers a factory for every served class. Nothing can be created until <see cref="Resume"/>. Dispose the
    /// result to stop serving.
    /// </summary>
    public static IDisposable RegisterAll(ComContext context)
    {
        var cookies = new List<uint>();
        var registration = new Registration(cookies);
        try
        {
            foreach (var served in ComClasses.All)
            {
                var classId = served.Type.GUID;
                Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref classId, new ClassFactory(served, context),
                    LocalServer, MultipleUse | Suspended, out var cookie));
                cookies.Add(cookie);
            }
            return registration;
        }
        catch
        {
            registration.Dispose();
            throw;
        }
    }

    public static void Resume() => Marshal.ThrowExceptionForHR(CoResumeClassObjects());

    /// <summary>No objects can be created until <see cref="Resume"/>.</summary>
    public static void Suspend() => Marshal.ThrowExceptionForHR(CoSuspendClassObjects());

    private sealed class Registration(List<uint> cookies) : IDisposable
    {
        public void Dispose()
        {
            _ = CoSuspendClassObjects();
            foreach (var cookie in cookies) _ = CoRevokeClassObject(cookie);
            cookies.Clear();
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(ref Guid classId,
        [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")] private static extern int CoResumeClassObjects();
    [DllImport("ole32.dll")] private static extern int CoSuspendClassObjects();
    [DllImport("ole32.dll")] private static extern int CoRevokeClassObject(uint cookie);
}
