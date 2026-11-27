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

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>Keeps the computer from sleeping on its own.</summary>
public interface IKeepAwake
{
    /// <summary>Holds it awake until the result is disposed.</summary>
    IDisposable Hold(string reason);
}

/// <summary>
/// A Windows power request (ported from GSServer PowerRequestHelper): the computer does not sleep through
/// inactivity while one is held. A user can still put it to sleep. "powercfg /requests" shows the reason.
/// </summary>
public sealed class WindowsKeepAwake : IKeepAwake
{
    private const int SystemRequired = 1;
    private const uint SimpleReason = 0x1;
    private static readonly nint Invalid = -1;

    public IDisposable Hold(string reason)
    {
        var text = Marshal.StringToHGlobalUni(reason);
        try
        {
            var context = new ReasonContext { Flags = SimpleReason, Reason = text };
            var request = PowerCreateRequest(ref context);
            if (request == Invalid) throw new Win32Exception();
            if (!PowerSetRequest(request, SystemRequired))
            {
                var error = new Win32Exception();
                CloseHandle(request);
                throw error;
            }
            return new Release(request);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    private sealed class Release(nint request) : IDisposable
    {
        private nint _request = request;

        public void Dispose()
        {
            var held = Interlocked.Exchange(ref _request, 0);
            if (held == 0) return;
            PowerClearRequest(held, SystemRequired);
            CloseHandle(held);
        }
    }

    // REASON_CONTEXT, whose union is as large as its detailed form.
    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public nint Reason;
        public uint ReasonId;
        public uint ReasonStringCount;
        public nint ReasonStrings;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint PowerCreateRequest(ref ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(nint request, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerClearRequest(nint request, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
