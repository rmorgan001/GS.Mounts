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
    private const uint Synchronize = 0x100000;
    private const uint WaitObject0 = 0;
    private const uint WaitFailed = 0xFFFFFFFF;
    private const uint StillActive = 259;
    private const int LongestPath = 32768;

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

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    /// <inheritdoc/>
    public ProcessIdentity? Identify(int pid)
    {
        var handle = Open(pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            if (Ended(handle) || !GetProcessTimes(handle, out var created, out _, out _, out _)) return null;
            return Path(handle) is { } path
                ? new ProcessIdentity(pid, System.IO.Path.GetFileNameWithoutExtension(path), created)
                : null;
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
            if (!GetProcessTimes(handle, out var created, out _, out _, out _)) return true;
            return !Ended(handle) && created == identity.StartTicks;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const int NoSuchProcess = 87;

    // The handle is signalled when the process ends, whatever code it ended with: 259 is also "still active".
    // A handle opened without the right to wait cannot be waited on, and then the code is all there is to go by.
    private static bool Ended(IntPtr handle)
    {
        var waited = WaitForSingleObject(handle, 0);
        if (waited == WaitObject0) return true;
        return waited == WaitFailed && GetExitCodeProcess(handle, out var code) && code != StillActive;
    }

    // The full path, in a buffer that grows: a long path is not a reason to give up on a program.
    private static string? Path(IntPtr handle)
    {
        for (var capacity = 1024; capacity <= LongestPath; capacity *= 2)
        {
            var path = new StringBuilder(capacity);
            var size = capacity;
            if (QueryFullProcessImageNameW(handle, 0, path, ref size)) return path.ToString();
            if (Marshal.GetLastWin32Error() != InsufficientBuffer) return null;
        }
        return null;
    }

    private const int InsufficientBuffer = 122;

    // To wait on the process as well as read it. An elevated program may refuse that, and is then read only, as before.
    private static IntPtr Open(int pid)
    {
        var handle = OpenProcess(QueryLimited | Synchronize, false, pid);
        return handle != IntPtr.Zero ? handle : OpenProcess(QueryLimited, false, pid);
    }
}
