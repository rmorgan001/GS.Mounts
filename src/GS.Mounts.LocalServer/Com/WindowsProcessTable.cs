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
using System.Text;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Com;

/// <summary>The programs on this computer, read through Windows with the least access that answers.</summary>
public sealed class WindowsProcessTable : IProcessTable
{
    private const uint QueryLimited = 0x1000;
    private const uint StillActive = 259;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    /// <inheritdoc/>
    public ProcessIdentity? Identify(int pid)
    {
        var handle = Open(pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            if (!QueryFullProcessImageNameW(handle, 0, path, ref size)) return null;
            if (!GetProcessTimes(handle, out var created, out _, out _, out _)) return null;
            if (!GetExitCodeProcess(handle, out var code) || code != StillActive) return null;
            return new ProcessIdentity(pid, Path.GetFileNameWithoutExtension(path.ToString()), created);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <inheritdoc/>
    public bool IsRunning(ProcessIdentity identity)
    {
        var handle = Open(identity.Pid);
        if (handle == IntPtr.Zero)
        {
            // Not there at all is an end; being refused is a doubt.
            return Marshal.GetLastWin32Error() != NoSuchProcess;
        }
        try
        {
            if (!GetExitCodeProcess(handle, out var code) || !GetProcessTimes(handle, out var created, out _, out _, out _))
                return true;
            return code == StillActive && created == identity.StartTicks;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const int NoSuchProcess = 87;

    private static IntPtr Open(int pid) => OpenProcess(QueryLimited, false, pid);
}
