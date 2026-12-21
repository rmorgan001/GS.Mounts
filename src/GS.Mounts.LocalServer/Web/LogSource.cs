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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Logging;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The monitor and its files, for the logs page.</summary>
public sealed class LogSource(MountMonitor monitor, string folder) : ILogSource
{
    public bool MonitorRunning => monitor.IsRunning;

    // Held in the order of their ID numbers, which is the order of the log files.
    public IReadOnlyList<MonitorEntry> Live() => monitor.Recent();

    public IReadOnlyList<string> Files() => LogFiles.List(folder);

    public IReadOnlyList<MonitorEntry> Read(string file) => LogFiles.Read(folder, file);

    public string? FolderOf(int slot) => Path.Combine(folder, LogFiles.FolderOf(slot));
}
