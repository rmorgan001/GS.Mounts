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
namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A program on this computer: its id, its file name, and when it started (to tell a reused id).</summary>
/// <param name="Pid">The process id.</param>
/// <param name="Name">The program's file name without a path or an extension.</param>
/// <param name="StartTicks">The start time, as Windows counts it; the same id with another value is another process.</param>
public sealed record ProcessIdentity(int Pid, string Name, long StartTicks);

/// <summary>Names the programs that call the COM server, and tells whether one is still running.</summary>
public interface IProcessTable
{
    /// <summary>The program with this id, or null when it cannot be opened or no longer exists.</summary>
    ProcessIdentity? Identify(int pid);

    /// <summary>
    /// False only when that very process has ended or its id belongs to another process now. Any doubt is true, so
    /// that nothing is stopped for a lookup that failed.
    /// </summary>
    bool IsRunning(ProcessIdentity identity);
}
