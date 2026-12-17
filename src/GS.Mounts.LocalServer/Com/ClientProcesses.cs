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

/// <summary>Which program is making the COM call being served (docs/specs/client-watchdog.md, Rule 3).</summary>
public static class ClientProcesses
{
    private const int RpcOk = 0;

    [DllImport("rpcrt4.dll")]
    private static extern int I_RpcBindingInqLocalClientPID(IntPtr binding, out uint pid);

    /// <summary>
    /// The process id of the caller of the COM call this thread is serving. False outside a call, when the caller is
    /// not on this computer, or when Windows does not say.
    /// </summary>
    public static bool TryGetCallerPid(out int pid)
    {
        pid = 0;
        try
        {
            // A null binding is the call this thread is serving.
            if (I_RpcBindingInqLocalClientPID(IntPtr.Zero, out var found) != RpcOk || found == 0) return false;
            pid = (int)found;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
