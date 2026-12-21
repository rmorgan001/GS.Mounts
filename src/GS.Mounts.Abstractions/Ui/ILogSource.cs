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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>The logs, as the logs page reads them.</summary>
public interface ILogSource
{
    /// <summary>The live monitor is collecting entries.</summary>
    bool MonitorRunning { get; }

    /// <summary>What the live monitor holds, in the order of the ID numbers.</summary>
    IReadOnlyList<MonitorEntry> Live();

    /// <summary>The log files' names, newest first.</summary>
    IReadOnlyList<string> Files();

    /// <summary>The entries of one of those files, in the order they were written.</summary>
    /// <exception cref="IOException">There is no such log, or it cannot be read.</exception>
    IReadOnlyList<MonitorEntry> Read(string file);

    /// <summary>The folder a mount's logs are written to (slot 0 is the server's), or null when it is not known.</summary>
    string? FolderOf(int slot) => null;
}
