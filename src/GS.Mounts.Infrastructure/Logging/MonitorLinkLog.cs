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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Link;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>Feeds link traffic into the monitor from the link thread without blocking it.</summary>
public sealed class MonitorLinkLog(MountMonitor monitor) : ILinkLog
{
    /// <inheritdoc />
    public void Add(in LinkLogEntry entry)
    {
        var type = entry.Event switch
        {
            LinkEvent.ReopenFailed => MonitorType.Error,
            LinkEvent.LateReply or LinkEvent.Drained or LinkEvent.LaneSlow or LinkEvent.ListenerFailed
                => MonitorType.Warning,
            LinkEvent.LaneRecovered => MonitorType.Information,
            LinkEvent.Completed when entry.Status != ReplyStatus.Ok => MonitorType.Warning,
            _ => MonitorType.Data
        };
        if (type == MonitorType.Data && entry.Kind == RequestKind.Poll && !monitor.Settings.LogPolls) return;
        if (monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, type)) monitor.LogLink(entry, type);
    }
}
