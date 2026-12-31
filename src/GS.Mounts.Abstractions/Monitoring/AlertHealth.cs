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
namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>Which alerts colour a mount's health now. Severity alone says nothing: the catalogue does.</summary>
public static class AlertHealth
{
    /// <summary>How long an event colours after it last happened.</summary>
    public static readonly TimeSpan EventLasts = TimeSpan.FromMinutes(1);

    /// <summary>The alert colours the slot's health. A server-wide alert never does.</summary>
    public static bool Colours(Alert alert, int slot, DateTime utcNow)
    {
        if (alert.Slot != slot || alert.HealthImpact == HealthImpact.None) return false;
        // Read since it last happened: a repeat counts again, though it stays marked read.
        var read = alert.Acknowledged
                   && (alert.AcknowledgedUtc is null || alert.LastUtc <= alert.AcknowledgedUtc);
        var present = alert.Kind == AlertKind.Condition && !alert.Resolved;
        // One nobody saw the end of, as the server closed first, may not be over: a critical one then waits to be read.
        if (alert.Kind == AlertKind.Condition)
            return present || (alert.EndUnseen && alert.Severity == AlertSeverity.Critical && !read);
        // What has happened has no end to be seen.
        if (alert.Severity == AlertSeverity.Critical) return !read;
        if (read) return false;
        // What has been undone or put right since is nothing to colour for, read or not.
        if (AlertCatalog.Find(alert.Key)?.UntilAcknowledged == true) return !alert.Resolved;
        return utcNow - alert.LastUtc < EventLasts;
    }

    /// <summary>The worst impact on the slot, and the latest alert that has it.</summary>
    public static (HealthImpact Impact, Alert? Worst) Of(IEnumerable<Alert> alerts, int slot, DateTime utcNow)
    {
        var worst = alerts.Where(a => Colours(a, slot, utcNow))
            .OrderByDescending(a => a.HealthImpact).ThenByDescending(a => a.LastUtc).FirstOrDefault();
        return (worst?.HealthImpact ?? HealthImpact.None, worst);
    }
}
