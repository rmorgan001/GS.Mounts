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

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>Which of the tray's pictures shows.</summary>
public enum TrayLevel
{
    Normal,
    Warning,
    Error,
    Critical
}

/// <summary>The tray as the present problems make it.</summary>
/// <param name="Level">Its picture.</param>
/// <param name="Tooltip">What it says when pointed at.</param>
/// <param name="Open">How many present problems there are.</param>
public sealed record TrayState(TrayLevel Level, string Tooltip, int Open)
{
    public static TrayState Of(IEnumerable<Alert> alerts)
    {
        var open = alerts.Where(a => a.Problem).ToList();
        var errors = open.Count(a => a.Severity >= AlertSeverity.Error);
        var warnings = open.Count - errors;
        var level = open.Any(a => a.Severity == AlertSeverity.Critical) ? TrayLevel.Critical
            : errors > 0 ? TrayLevel.Error
            : warnings > 0 ? TrayLevel.Warning
            : TrayLevel.Normal;
        return new TrayState(level, TrayText.Tooltip(errors, warnings), open.Count);
    }
}

/// <summary>
/// Which new alerts Windows is to be told of: critical ones always, errors if chosen. A repeat of one already
/// told is not told again.
/// </summary>
/// <param name="alerts">The alerts.</param>
/// <param name="errors">Errors are to be told.</param>
/// <param name="fromStart">Tell of what is already open too: what went wrong as the server started.</param>
public sealed class TrayNotices(IAlertService alerts, Func<bool> errors, bool fromStart = false)
{
    private long _after = fromStart ? alerts.LastSaved : alerts.All().Select(a => a.Id).DefaultIfEmpty(0).Max();
    // An alert that has since grown worse is news again.
    private readonly Dictionary<long, AlertSeverity> _told = [];

    /// <summary>The alerts to tell of now, oldest first.</summary>
    public IReadOnlyList<Alert> New()
    {
        var wanted = errors();
        var all = alerts.All();
        var news = new List<Alert>();
        foreach (var alert in all.OrderBy(a => a.Id))
        {
            var seen = _told.TryGetValue(alert.Id, out var told);
            if (!seen && alert.Id <= _after) continue;
            if (!alert.Open || alert.Quiet || (seen && alert.Severity <= told)) continue;
            if (alert.Severity == AlertSeverity.Critical || (alert.Severity == AlertSeverity.Error && wanted))
                news.Add(alert);
            _told[alert.Id] = alert.Severity;
        }
        _after = Math.Max(_after, all.Select(a => a.Id).DefaultIfEmpty(0).Max());
        return news;
    }
}
