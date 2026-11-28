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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Infrastructure.Alerts;

/// <summary>
/// Holds the alerts in memory, the last 500 of them, and logs each new one. Every error logged by anything else
/// becomes an alert too, once <see cref="LogError"/> is given the monitor's errors.
/// </summary>
public sealed partial class AlertService(IMonitor monitor, TimeProvider? time = null) : IAlertService, IDisposable
{
    /// <summary>The alerts kept.</summary>
    public const int Kept = 500;

    /// <summary>The method an alert's own log entry carries, so that it does not become an alert again.</summary>
    public const string LogMethod = "Alert";

    /// <summary>The shortest time between two announcements of change.</summary>
    public static readonly TimeSpan Throttle = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    // Oldest first.
    private readonly List<Alert> _alerts = [];
    private long _id;
    private ITimer? _later;
    private bool _waiting;
    private long? _told;
    private bool _disposed;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public Alert Raise(
        string key, AlertSeverity severity, int? slot, string category, string message, string? details = null)
    {
        Alert alert;
        bool log;
        lock (_gate)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var at = _alerts.FindLastIndex(a => a.Key == key && !a.Resolved);
            if (at >= 0)
            {
                var old = _alerts[at];
                // A worse recurrence is news, even to someone who had seen it.
                var worse = severity > old.Severity;
                alert = old with
                {
                    Severity = worse ? severity : old.Severity, Message = message, Details = details, LastUtc = now,
                    Count = old.Count + 1, Acknowledged = old.Acknowledged && !worse
                };
                _alerts[at] = alert;
                log = worse;
            }
            else
            {
                alert = new Alert(++_id, key, severity, slot, category, message, details, now, now);
                _alerts.Add(alert);
                Trim();
                log = true;
            }
        }
        if (log)
            monitor.Log(slot is null ? MonitorDevice.Server : MonitorDevice.Telescope, MonitorCategory.Server,
                severity == AlertSeverity.Warning ? MonitorType.Warning : MonitorType.Error, slot ?? 0,
                $"{category}: {message}{(details is null ? "" : " " + details)}", LogMethod);
        Announce();
        return alert;
    }

    /// <summary>Takes an error from the log, unless it is an alert's own entry.</summary>
    public void LogError(MonitorEntry entry)
    {
        if (entry.Type != MonitorType.Error || entry.Method == LogMethod) return;
        // Numbers differ from one occurrence to the next, as a request's does.
        var key = $"log.{entry.Slot}.{entry.Method}.{Numbers().Replace(entry.Message, "#")}";
        if (key.Length > 200) key = key[..200];
        int? slot = entry.Slot == 0 ? null : entry.Slot;
        // Logged already, so only held.
        lock (_gate)
        {
            var at = _alerts.FindLastIndex(a => a.Key == key && !a.Resolved);
            if (at >= 0)
                _alerts[at] = _alerts[at] with
                {
                    LastUtc = _time.GetUtcNow().UtcDateTime, Count = _alerts[at].Count + 1, Message = entry.Message
                };
            else
            {
                var now = _time.GetUtcNow().UtcDateTime;
                _alerts.Add(new Alert(++_id, key, AlertSeverity.Error, slot, "Log", entry.Message, entry.Method, now, now));
                Trim();
            }
        }
        Announce();
    }

    /// <inheritdoc />
    public void Resolve(string key) => Change(
        a => a.Key == key && !a.Resolved,
        a => a with { Resolved = true, ResolvedUtc = _time.GetUtcNow().UtcDateTime });

    /// <inheritdoc />
    public void Acknowledge(long id) => Change(a => a.Id == id && !a.Acknowledged, Seen);

    /// <inheritdoc />
    public void AcknowledgeAll(int? slot = null) =>
        Change(a => !a.Acknowledged && (slot is null || a.Slot == slot), Seen);

    /// <inheritdoc />
    public void ClearResolved()
    {
        int removed;
        lock (_gate) removed = _alerts.RemoveAll(a => a.Resolved);
        if (removed > 0) Announce();
    }

    /// <inheritdoc />
    public IReadOnlyList<Alert> All()
    {
        lock (_gate)
            return [.. _alerts.OrderByDescending(a => a.LastUtc).ThenByDescending(a => a.Id)];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _later?.Dispose();
        }
    }

    private static Alert Seen(Alert a) => a with { Acknowledged = true };

    private void Change(Func<Alert, bool> which, Func<Alert, Alert> change)
    {
        var changed = false;
        lock (_gate)
        {
            for (var i = 0; i < _alerts.Count; i++)
            {
                if (!which(_alerts[i])) continue;
                _alerts[i] = change(_alerts[i]);
                changed = true;
            }
        }
        if (changed) Announce();
    }

    // Called with _gate held. Those no longer open go first, and then the longest quiet.
    private void Trim()
    {
        while (_alerts.Count > Kept)
        {
            var go = _alerts.Take(_alerts.Count - 1).OrderBy(a => a.Open).ThenBy(a => a.LastUtc).First();
            _alerts.Remove(go);
        }
    }

    // At once if nothing was told lately; otherwise once the quarter second is up.
    private void Announce()
    {
        lock (_gate)
        {
            if (_disposed || _waiting) return;
            var since = _told is { } at ? _time.GetElapsedTime(at) : Throttle;
            if (since < Throttle)
            {
                _waiting = true;
                _later ??= _time.CreateTimer(_ => Late(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _later.Change(Throttle - since, Timeout.InfiniteTimeSpan);
                return;
            }
            _told = _time.GetTimestamp();
        }
        Tell();
    }

    private void Late()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _waiting = false;
            _told = _time.GetTimestamp();
        }
        Tell();
    }

    // A listener that fails must not fail whoever raised the alert.
    private void Tell()
    {
        foreach (var listener in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler)listener)(this, EventArgs.Empty);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceWarning("An alert listener failed: {0}", e.Message);
            }
        }
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();
}
