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
/// Holds, for each mount and the server, the last 99 red and the last 99 amber alerts (and 99 Info), the oldest of a colour going first
/// but for a condition that is still so, keeps them in a file from one run to the next, and logs each new one raised. Every
/// error logged by anything else becomes an alert too, once <see cref="LogError"/> is given the monitor's errors.
/// </summary>
public sealed partial class AlertService : IAlertService, IDisposable
{
    /// <summary>The alerts kept of each colour: red (Error or worse), amber (Warning) and Info.</summary>
    public const int KeptEach = AlertLimit.Each;

    /// <summary>The method an alert's own log entry carries, so that it does not become an alert again.</summary>
    public const string LogMethod = "Alert";

    /// <summary>The shortest time between two announcements of change.</summary>
    public static readonly TimeSpan Throttle = TimeSpan.FromMilliseconds(250);

    /// <summary>How close together two reports of one failure come.</summary>
    public static readonly TimeSpan Together = TimeSpan.FromSeconds(2);

    // The method of the monitor's warning that it dropped entries.
    private const string DroppedBy = "MountMonitor";

    // The start of the key of a failure a page reported.
    private const string PageKey = AlertCatalog.PagePrefix;

    /// <summary>How long after a change the file is written.</summary>
    public static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(1);

    /// <summary>How long after a write that failed the file is tried again, when no change has asked for it sooner.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    /// <summary>How many times in all the save made at closing is tried, when it fails.</summary>
    public const int CloseTries = 5;

    /// <summary>How long the closing waits between two tries of its save.</summary>
    public static readonly TimeSpan CloseRetryAfter = TimeSpan.FromMilliseconds(500);

    private readonly IMonitor monitor;
    private readonly TimeProvider _time;
    private readonly AlertFile? _file;
    // Held while the file is written, and never while _gate is.
    private readonly Lock _writing = new();
    private ITimer? _saving;
    private bool _unsaved;
    // The timer is set for a save not yet begun. Apart from _unsaved, which also holds after loading or a failure,
    // when no timer runs.
    private bool _scheduled;
    // The timer is set to try again a write that failed, which is later than a change is saved.
    private bool _retrying;
    private bool _complained;
    private readonly Lock _gate = new();
    // Oldest first.
    private readonly List<Alert> _alerts = [];
    // What the pages have told of, by mount (0 for the server) and by its words without their numbers, and the notice
    // that tells of each: the page's own report, or the alert or log line that said the same in its place. Of this
    // run only, as a page's message is.
    private readonly Dictionary<(int Slot, string Words), long> _reported = [];
    private long _id;
    private ITimer? _later;
    private bool _waiting;
    private long? _told;
    private bool _disposed;

    /// <param name="monitor">Where alerts are logged.</param>
    /// <param name="time">The clock.</param>
    /// <param name="file">Where they are kept between runs, or null to keep them for this run only.</param>
    public AlertService(IMonitor monitor, TimeProvider? time = null, string? file = null)
    {
        this.monitor = monitor;
        _time = time ?? TimeProvider.System;
        if (file is null) return;
        _file = new AlertFile(file);
        Load();
    }

    /// <summary>The file for a run's alerts, or null if the run writes nothing.</summary>
    public static string? FileFor(string? dataFolder, bool simulateAll) =>
        dataFolder is null || simulateAll ? null : Path.Combine(dataFolder, AlertFile.Name);

    /// <inheritdoc />
    public long LastSaved { get; private set; }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public Alert Raise(
        string key, AlertSeverity severity, int? slot, string category, string message, string? details = null,
        bool lasting = true)
    {
        Alert alert;
        bool log;
        lock (_gate)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var gone = DropPageReport(slot, message, now);
            (alert, log) = Hold(key, severity, slot, category, message, details, now, lasting, quiet: false);
            Stands(gone, alert.Id);
        }
        if (log)
            monitor.Log(slot is null ? MonitorDevice.Server : MonitorDevice.Telescope, MonitorCategory.Server,
                severity switch
                {
                    AlertSeverity.Info => MonitorType.Information,
                    AlertSeverity.Warning => MonitorType.Warning,
                    _ => MonitorType.Error
                }, slot ?? 0,
                $"{category}: {message}{(details is null ? "" : " " + details)}", LogMethod);
        Announce();
        return alert;
    }

    /// <inheritdoc />
    public Alert Note(
        string key, AlertSeverity severity, int? slot, string category, string message, bool quiet = false)
    {
        Alert alert;
        lock (_gate)
            alert = Hold(key, severity, slot, category, message, null, _time.GetUtcNow().UtcDateTime,
                lasting: false, quiet || severity == AlertSeverity.Info).Alert;
        Announce();
        return alert;
    }

    /// <inheritdoc />
    public void Failed(int? slot, string message)
    {
        try
        {
            lock (_gate)
            {
                var now = _time.GetUtcNow().UtcDateTime;
                var words = Numbers().Replace(message, "#");
                // Already told, by an alert or by the log.
                if (_alerts.FindLast(a => !a.Quiet && SameFailure(a, slot, message, now)) is { } told)
                {
                    _reported[(slot ?? 0, words)] = told.Id;
                    return;
                }
                _reported[(slot ?? 0, words)] = Hold(
                    Key(AlertCatalog.Page(slot, words)), AlertSeverity.Warning, slot, "Page", message, null, now,
                    lasting: false, quiet: true).Alert.Id;
            }
            Announce();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A page's failure could not be noted: {0}", e.Message);
        }
    }

    /// <inheritdoc />
    public void FailureRead(int? slot, string message)
    {
        try
        {
            long[] told;
            lock (_gate) told = Telling(slot, message);
            foreach (var id in told) Acknowledge(id);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A page's closed message could not be marked read: {0}", e.Message);
        }
    }

    /// <inheritdoc />
    public AlertSeverity? LevelOf(int? slot, string message)
    {
        try
        {
            lock (_gate)
            {
                var told = Telling(slot, message);
                return _alerts.Where(a => told.Contains(a.Id)).Select(a => (AlertSeverity?)a.Severity).Max();
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("The level of a page's message could not be told: {0}", e.Message);
            return null;
        }
    }

    // Called with _gate held. The numbers of the notices that tell of a page's message in these words: what was told
    // of it, and any alert in just these words, as a mount's fault is shown. A mount's page may show what is of the
    // server, and a page of no mount what is of any.
    private long[] Telling(int? slot, string message)
    {
        var words = Numbers().Replace(message, "#");
        return
        [
            .. _reported
                .Where(r => r.Key.Words == words && (slot is null || r.Key.Slot == slot || r.Key.Slot == 0))
                .Select(r => r.Value)
                .Concat(_alerts
                    .Where(a => a.Message == message && (slot is null || a.Slot is null || a.Slot == slot))
                    .Select(a => a.Id))
                .Distinct()
        ];
    }

    /// <summary>
    /// Takes an error from the log, unless it is an alert's own entry, and the monitor's own warning that it dropped
    /// entries.
    /// </summary>
    public void LogError(MonitorEntry entry)
    {
        var dropped = entry is { Type: MonitorType.Warning, Method: DroppedBy };
        if ((entry.Type != MonitorType.Error && !dropped) || entry.Method == LogMethod) return;
        var message = RefusalName().Replace(entry.Message, "");
        // Numbers differ from one occurrence to the next, as a request's does.
        var key = Key(AlertCatalog.Log(entry.Slot, entry.Method ?? "", Numbers().Replace(message, "#")));
        int? slot = entry.Slot == 0 ? null : entry.Slot;
        // Logged already, so only held.
        lock (_gate)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var gone = DropPageReport(slot, message, now);
            Stands(gone, Hold(
                key, dropped ? AlertSeverity.Warning : AlertSeverity.Error, slot, "Log", message, entry.Method,
                now, lasting: false, quiet: false).Alert.Id);
        }
        Announce();
    }

    /// <inheritdoc />
    public void Resolve(string key) => Change(
        a => a.Key == key && !a.Resolved,
        a => a with { Resolved = true, ResolvedUtc = _time.GetUtcNow().UtcDateTime });

    /// <inheritdoc />
    public void Acknowledge(long id)
    {
        UiLog.Write(monitor, 0, "AcknowledgeAlert", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Change(a => a.Id == id && Fresh(a), Seen);
    }

    /// <inheritdoc />
    public void AcknowledgeAll(int? slot = null, Func<Alert, bool>? which = null)
    {
        UiLog.Write(monitor, slot ?? 0, "AcknowledgeAllAlerts");
        Change(a => Fresh(a) && (slot is null || (a.Slot ?? 0) == slot) && (which is null || which(a)), Seen);
    }

    /// <inheritdoc />
    public void ClearRead(int? slot = null)
    {
        UiLog.Write(monitor, slot ?? 0, "ClearReadAlerts");
        int removed;
        lock (_gate)
        {
            removed = _alerts.RemoveAll(a => ReadAndOver(a) && (slot is null || (a.Slot ?? 0) == slot));
            if (removed > 0) Forget();
        }
        if (removed > 0) Announce();
    }

    /// <inheritdoc />
    public IReadOnlyList<Alert> All()
    {
        lock (_gate)
            return [.. _alerts.OrderByDescending(a => a.LastUtc).ThenByDescending(a => a.Id)];
    }

    /// <inheritdoc />
    public void Save()
    {
        if (_file is null) return;
        lock (_writing)
        {
            if (Write(again: true) is { } failure) Complain(failure);
        }
    }

    // Writes what is unsaved, with _writing held. Null when it is written or there was nothing to write, and what went
    // wrong when not.
    private Exception? Write(bool again)
    {
        Alert[] held;
        lock (_gate)
        {
            _scheduled = false;
            _retrying = false;
            if (!_unsaved) return null;
            _unsaved = false;
            held = [.. _alerts];
        }
        try
        {
            _file!.Write(held);
            _complained = false;
            return null;
        }
        catch (Exception e)
        {
            // Tried again at the next change, or by itself if none comes: what held the file may only have held it
            // for a moment, and the notices are otherwise lost if the server is not shut down in order.
            lock (_gate)
            {
                _unsaved = true;
                if (again && !_disposed && !_scheduled)
                {
                    SaveIn(RetryAfter);
                    _retrying = true;
                }
            }
            return e;
        }
    }

    // Once for a run of writes that fail, with _writing held.
    private void Complain(Exception failure)
    {
        if (_complained) return;
        _complained = true;
        // A warning only: an error would become an alert, and that a change to save.
        monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 0,
            $"{AlertFile.Name} could not be written: {failure.Message}");
    }

    /// <summary>
    /// Stops the timers and saves. A save that fails is tried again, <see cref="CloseTries"/> times in all with
    /// <see cref="CloseRetryAfter"/> between: after this there is no later save to make it good.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _later?.Dispose();
            _saving?.Dispose();
        }
        if (_file is null) return;
        // Another program that has the file open, to copy or to scan it, has it for a moment. Tried once, the last
        // changes to the notices were lost to that moment.
        for (var tried = 1; ; tried++)
        {
            Exception? failure;
            lock (_writing) failure = Write(again: false);
            if (failure is null) return;
            if (tried == CloseTries)
            {
                lock (_writing) Complain(failure);
                return;
            }
            Wait(CloseRetryAfter);
        }
    }

    // On the service's clock, so that a test can move it.
    private void Wait(TimeSpan time)
    {
        var due = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timer = _time.CreateTimer(_ => due.TrySetResult(), null, time, Timeout.InfiniteTimeSpan);
        due.Task.Wait();
    }

    // Before anyone listens.
    private void Load()
    {
        IReadOnlyList<Alert> saved;
        try
        {
            saved = _file!.Read();
        }
        catch (Exception e)
        {
            var kept = _file!.SetAside();
            Raise(AlertCatalog.ServerNotices, AlertSeverity.Warning, null, "Server",
                $"The saved notices could not be read, and a new list was started: {e.Message}",
                kept, lasting: false);
            return;
        }
        lock (_gate)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            // What was lasting is over for all this run knows; whatever is still so will be raised again. What had
            // happened is only to be read: it colours nothing now.
            // What a change of version has to say is carried from run to run by its note, which raises it again until
            // it is read. An unread one brought back too would be listed once for each start. The next save is without
            // it. Its number still counts below, so that it is not given out again.
            var carried = saved.Where(a => a.Acknowledged || a.Key != AlertCatalog.SettingsVersionChange);
            _alerts.AddRange(carried.OrderBy(a => a.Id).Select(Catalogued).Select(a => a switch
            {
                { Lasting: false } => a with { Quiet = true },
                { Resolved: false } => a with { Resolved = true, ResolvedUtc = now, EndUnseen = true },
                _ => a
            }));
            LastSaved = _id = saved.Select(a => a.Id).DefaultIfEmpty(0).Max();
            Trim();
            _unsaved = saved.Count > 0;
        }
    }

    // Called with _gate held, for every change.
    private void SaveLater()
    {
        if (_file is null || _disposed) return;
        _unsaved = true;
        // A change is saved as soon as any other, though a write that failed is waiting to be tried again.
        if (_scheduled && !_retrying) return;
        _retrying = false;
        SaveIn(SaveAfter);
    }

    // Called with _gate held.
    private void SaveIn(TimeSpan after)
    {
        _scheduled = true;
        _saving ??= _time.CreateTimer(_ => Save(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _saving.Change(after, Timeout.InfiniteTimeSpan);
    }

    private Alert Seen(Alert a) =>
        a with { Acknowledged = true, AcknowledgedUtc = _time.GetUtcNow().UtcDateTime };

    // What each colours is as the catalogue has it now, whatever the file says.
    private static Alert Catalogued(Alert a) =>
        a with { HealthImpact = AlertCatalog.Find(a.Key)?.Impact ?? HealthImpact.None };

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

    private static string Key(string key) => key.Length > 200 ? key[..200] : key;

    // Not read, or happened again since it was.
    private static bool Fresh(Alert a) => !a.Acknowledged || a.LastUtc > a.AcknowledgedUtc;

    private static bool ReadAndOver(Alert a) => a.Acknowledged && a.Over;

    // Called with _gate held. An unread, unresolved alert of the key is brought up to date and counted; otherwise one is made.
    // News is true for a new one, and for one grown worse.
    private (Alert Alert, bool News) Hold(
        string key, AlertSeverity severity, int? slot, string category, string message, string? details, DateTime now,
        bool lasting, bool quiet)
    {
        // The catalogue says what each is; only a key it lacks is taken as the caller has it.
        var known = AlertCatalog.Find(key);
        if (known is null) System.Diagnostics.Trace.TraceWarning("The alert {0} is not in the catalogue", key);
        else lasting = known.Kind == AlertKind.Condition;
        // What an earlier run saved is history: what happens now is new.
        // And one marked read is done with: happening again, it is listed again.
        var at = _alerts.FindLastIndex(a => a.Key == key && !a.Resolved && !a.Acknowledged && a.Id > LastSaved);
        if (at < 0)
        {
            var made = new Alert(
                ++_id, key, severity, slot, category, message, details, now, now, Lasting: lasting, Quiet: quiet,
                HealthImpact: known?.Impact ?? HealthImpact.None);
            _alerts.Add(made);
            Trim();
            return (made, true);
        }
        var old = _alerts[at];
        // A worse recurrence is news, even to someone who had seen it.
        var worse = severity > old.Severity;
        var alert = old with
        {
            Severity = worse ? severity : old.Severity, Message = message, Details = details, LastUtc = now,
            Count = old.Count + 1, Acknowledged = old.Acknowledged && !worse, Quiet = worse ? quiet : old.Quiet
        };
        _alerts[at] = alert;
        return (alert, worse);
    }

    // One failure may be told by a page and by an alert or the log, in either order.
    private static bool SameFailure(Alert a, int? slot, string message, DateTime now) =>
        (a.Slot is null || slot is null || a.Slot == slot)
        && (now - a.LastUtc).Duration() <= Together
        && a.Message.Length > 0 && message.Length > 0
        && (a.Message.Contains(message, StringComparison.Ordinal)
            || message.Contains(a.Message, StringComparison.Ordinal));

    // Called with _gate held. The page's report gives way to the fuller one. Gives the numbers of those that went.
    private List<long> DropPageReport(int? slot, string message, DateTime now)
    {
        var gone = _alerts
            .Where(a => a.Quiet && a.Key.StartsWith(PageKey, StringComparison.Ordinal)
                        && SameFailure(a, slot, message, now))
            .Select(a => a.Id).ToList();
        if (gone.Count > 0) _alerts.RemoveAll(a => gone.Contains(a.Id));
        return gone;
    }

    // Called with _gate held. What a page told of is told from now on by the alert that took its report's place.
    private void Stands(List<long> gone, long id)
    {
        if (gone.Count == 0) return;
        foreach (var said in _reported.Where(r => gone.Contains(r.Value)).Select(r => r.Key).ToList())
            _reported[said] = id;
    }

    // Called with _gate held, after notices have gone: what the pages told of them goes too.
    private void Forget()
    {
        if (_reported.Count == 0) return;
        var held = _alerts.Select(a => a.Id).ToHashSet();
        foreach (var said in _reported.Where(r => !held.Contains(r.Value)).Select(r => r.Key).ToList())
            _reported.Remove(said);
    }

    // Called with _gate held. First in, first out within each colour of each mount (and the server): the oldest
    // raised goes, read or not. A condition that is still so is passed over, for it may be colouring the mount's
    // health and nothing would raise it again; so is the newest, which is why trimming was asked. A colour holding
    // that many conditions still so is therefore longer than its limit until they end.
    private void Trim()
    {
        var before = _alerts.Count;
        foreach (var colour in _alerts.GroupBy(a => (a.Slot ?? 0, a.Severity switch { >= AlertSeverity.Error => 2, AlertSeverity.Warning => 1, _ => 0 }))
                     .Where(g => g.Count() > KeptEach))
        {
            var over = colour.SkipLast(1).Where(a => !a.Lasting || a.Resolved).Take(colour.Count() - KeptEach)
                .ToHashSet();
            _alerts.RemoveAll(over.Contains);
        }
        if (_alerts.Count < before) Forget();
    }

    // At once if nothing was told lately; otherwise once the quarter second is up.
    private void Announce()
    {
        lock (_gate)
        {
            SaveLater();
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

    // A refusal is logged with the exception's name, which tells whoever was refused nothing. Other faults keep theirs.
    [GeneratedRegex("^(SlewException|InvalidOperationException|RangeException|FormatException|ArgumentException"
                    + "|ArgumentOutOfRangeException|NotSupportedException): ")]
    private static partial Regex RefusalName();
}
