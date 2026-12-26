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
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// Takes what the snapshot service and the versions' folders have to say. The alert stands from the time a copy of the
/// settings could not be written until none is behind; the rest is only logged.
/// </summary>
/// <param name="snapshots">The service whose messages they are.</param>
/// <param name="alerts">Where the alert is raised, which logs it.</param>
/// <param name="log">The log.</param>
internal sealed class SnapshotAlert(
    SnapshotService? snapshots, IAlertService alerts, Action<MonitorType, string> log)
{
    /// <summary>Takes one message.</summary>
    /// <param name="failed">It is of a failure.</param>
    /// <param name="message">What happened.</param>
    public void Tell(bool failed, string message)
    {
        if (failed && snapshots?.IsFailedCopy(message) == true)
        {
            alerts.Raise(AlertCatalog.SupportSnapshot, AlertSeverity.Warning, null, "Support", message);
            return;
        }
        log(failed ? MonitorType.Warning : MonitorType.Information, message);
        if (!failed && message.StartsWith(SnapshotService.MadeGood, StringComparison.Ordinal))
            alerts.Resolve(AlertCatalog.SupportSnapshot);
    }
}
