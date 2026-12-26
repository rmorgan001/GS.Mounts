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
/// Raises what a change of version has to say, and holds it until it is acknowledged, also across restarts
/// (docs/specs/settings-backups.md). The note keeps it from one run to the next: it is raised at each start until the
/// user marks it read.
/// </summary>
public static class VersionChangeAlert
{
    /// <summary>
    /// Raises what the note has to say, if anything, and clears the note once that alert is marked read. An alert that
    /// is no longer held is not one that was read.
    /// </summary>
    /// <param name="alerts">Where it is raised.</param>
    /// <param name="note">The one note of the data folder for this run.</param>
    /// <param name="said">
    /// What this start itself has to say, for when the note cannot give it: another program held the file.
    /// </param>
    public static void Watch(IAlertService alerts, VersionChangeNote note, string? said = null)
    {
        var message = note.Pending;
        if (message is null && said is not null)
        {
            // It may be let go of by now, and then the next start says it again too.
            note.Set(said);
            message = said;
        }
        if (message is null) return;
        var raised = alerts.Raise(
            AlertCatalog.SettingsVersionChange, AlertSeverity.Warning, null, "Settings", message).Id;
        var done = 0;
        alerts.Changed += Look;

        // Told on whatever thread made the change, and told again by what is done here.
        void Look(object? sender, EventArgs e)
        {
            if (!alerts.All().Any(a => a.Id == raised && a.Acknowledged)) return;
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            alerts.Changed -= Look;
            // A note that cannot be written leaves the text for the next start, which raises it again.
            note.Clear();
            alerts.Resolve(AlertCatalog.SettingsVersionChange);
        }
    }
}
