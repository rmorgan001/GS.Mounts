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
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GS.Mounts.Infrastructure.Timing;

/// <summary>Stops Windows from slowing a windowless process or coarsening its timers (spec section 6).</summary>
public static partial class PowerThrottling
{
    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;
    private const uint Both = ExecutionSpeed | IgnoreTimerResolution;

    /// <summary>Opts this process out of both kinds of throttling.</summary>
    public static void OptOut()
    {
        var state = new State { Version = 1, ControlMask = Both, StateMask = 0 };
        if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, in state, Marshal.SizeOf<State>()))
            throw new Win32Exception();
    }

    /// <summary>True when this process has opted out of both kinds of throttling.</summary>
    public static bool IsOptedOut()
    {
        var state = new State { Version = 1 };
        if (!GetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<State>()))
            throw new Win32Exception();
        return (state.ControlMask & Both) == Both && (state.StateMask & Both) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessInformation(nint process, int informationClass, in State information, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessInformation(nint process, int informationClass, ref State information, int size);
}
