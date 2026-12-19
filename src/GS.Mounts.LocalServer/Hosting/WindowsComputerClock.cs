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
using GS.Mounts.Abstractions.Monitoring;
using System.ComponentModel;
using System.Runtime.InteropServices;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The computer's clock, set as GSServer sets it from a GPS: it needs administrator rights.</summary>
public sealed class WindowsComputerClock(IMonitor? monitor = null) : IComputerClock
{
    private const int PrivilegeEnabled = 2;
    private const int PrivilegeNotHeld = 1314;
    private const uint AdjustPrivileges = 0x20;
    private const uint Query = 0x8;

    /// <inheritdoc />
    public DateTime UtcNow => DateTime.UtcNow;

    /// <inheritdoc />
    public void Set(DateTime utc)
    {
        utc = utc.ToUniversalTime();
        UiLog.Write(monitor, 0, "SetComputerClock", utc.ToString("u", System.Globalization.CultureInfo.InvariantCulture));
        if (!OpenProcessToken(GetCurrentProcess(), AdjustPrivileges | Query, out var token))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!LookupPrivilegeValue(null, "SeSystemtimePrivilege", out var luid))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var privileges = new TokenPrivileges { Count = 1, Luid = luid, Attributes = PrivilegeEnabled };
            AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero);
            // The call succeeds even when the privilege is not held; the error says so.
            if (Marshal.GetLastWin32Error() == PrivilegeNotHeld) throw Refused();
            var time = new SystemTime
            {
                Year = (ushort)utc.Year, Month = (ushort)utc.Month, DayOfWeek = (ushort)utc.DayOfWeek, Day = (ushort)utc.Day,
                Hour = (ushort)utc.Hour, Minute = (ushort)utc.Minute, Second = (ushort)utc.Second,
                Milliseconds = (ushort)utc.Millisecond
            };
            if (!SetSystemTime(ref time))
            {
                var error = Marshal.GetLastWin32Error();
                throw error == 5 || error == PrivilegeNotHeld ? Refused() : new Win32Exception(error);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static UnauthorizedAccessException Refused() =>
        new("Setting the computer's clock needs the server to run as an administrator");

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivileges
    {
        public int Count;
        public long Luid;
        public int Attributes;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr token, bool disableAll, ref TokenPrivileges state, int length, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetSystemTime(ref SystemTime time);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
