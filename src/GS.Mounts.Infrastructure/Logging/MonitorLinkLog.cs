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
using System.Globalization;
using System.Text;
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
            LinkEvent.ReopenFailed or LinkEvent.StopUnconfirmed => MonitorType.Error,
            LinkEvent.SafeStop or LinkEvent.ReopenAttempt => MonitorType.Warning,
            LinkEvent.LateReply or LinkEvent.Drained or LinkEvent.LaneSlow or LinkEvent.ListenerFailed
                => MonitorType.Warning,
            LinkEvent.LaneRecovered or LinkEvent.Summary => MonitorType.Information,
            LinkEvent.Completed when entry.Status != ReplyStatus.Ok => MonitorType.Warning,
            _ => MonitorType.Data
        };
        if (monitor.Wants(MonitorDevice.Telescope, MonitorCategory.Mount, type)) monitor.LogLink(entry, type);
    }

    /// <summary>
    /// Link traffic as GSServer writes its commands: SendRequest with the command, ReceiveResponse with the command
    /// and its reply. What GSServer has nothing like keeps its own name. Run on the writer thread.
    /// </summary>
    internal static MonitorEntry Describe(MonitorEntry header, in LinkLogEntry link) => link.Event switch
    {
        LinkEvent.Sent => header with { Method = "SendRequest", Message = Text(link.Bytes) },
        LinkEvent.Completed when link.Status == ReplyStatus.Ok => header with
        {
            Method = "ReceiveResponse", Message = $"{Text(link.Request)}|{Text(link.Bytes)}"
        },
        LinkEvent.Completed => header with
        {
            Method = "ReceiveResponse",
            Message = $"{Text(link.Request)}|Abnormal Response|Received|{Text(link.Bytes)}|{link.Status}"
        },
        LinkEvent.ReopenFailed or LinkEvent.ReopenAttempt or LinkEvent.ListenerFailed or LinkEvent.SafeStop or LinkEvent.StopUnconfirmed
            or LinkEvent.Summary => header with
        {
            Method = link.Event.ToString(), Message = Encoding.UTF8.GetString(link.Bytes)
        },
        _ => header with
        {
            Method = link.Event.ToString(),
            Message = string.Create(CultureInfo.InvariantCulture,
                $"#{link.Seq}|{link.Kind}|{link.Elapsed.TotalMilliseconds:F3} ms|{Text(link.Bytes)}")
        }
    };

    // A command or reply without its line ending; anything else unprintable shows as a dot.
    private static string Text(byte[]? bytes)
    {
        var text = new StringBuilder(bytes?.Length ?? 0);
        foreach (var b in bytes ?? []) text.Append(b is >= 32 and < 127 ? (char)b : b is 13 or 10 ? ' ' : '.');
        return text.ToString().Trim();
    }
}
