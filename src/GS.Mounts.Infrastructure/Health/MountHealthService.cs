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
using GS.Mounts.Abstractions.Health;

namespace GS.Mounts.Infrastructure.Health;

/// <summary>
/// One slot's health, found once a second (docs/specs/mount-health.md). A worse colour shows at once and a better
/// one only after it has held; the changes of the last hour are kept. It reads, and raises nothing.
/// </summary>
/// <param name="slot">The slot.</param>
/// <param name="read">What is known of the slot now, asking the mount nothing.</param>
/// <param name="time">The clock.</param>
/// <param name="text">The words.</param>
/// <param name="log">
/// Told, once for each change of a check's status, <c>slot|check|old->new|value unit|amber|red</c>; null tells nobody.
/// Called after the service's lock is released, so it may take its time.
/// </param>
/// <param name="episodes">
/// Told the colour that is shown (not the one found), at each change and each evaluation; null tells nobody. It only
/// records, and is called with the service's lock held so that the order of colours is kept.
/// </param>
public sealed class MountHealthService(
    int slot, Func<HealthInputs> read, TimeProvider time, IHealthText text, Action<string>? log = null,
    HealthEpisodeLog? episodes = null)
    : IMountHealthService, IDisposable
{
    /// <summary>How long a better colour must hold before it shows.</summary>
    public static readonly TimeSpan Recovery = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Remembered = TimeSpan.FromHours(1);
    private static readonly TimeSpan Settling = TimeSpan.FromMinutes(10);
    // How long the last health stands while readings fail.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<(DateTime Utc, OverallHealth Overall)> _history = [];
    private readonly Dictionary<string, (HealthStatus Status, DateTime Since)> _since = [];
    // The round trips of the first minutes of the present connection.
    private readonly List<TimeSpan> _samples = [];
    // Seconds each check has been amber and red, and when they were last added up; and changes still to be logged.
    private readonly Dictionary<string, (double Amber, double Red)> _seconds = [];
    private DateTime? _countedAt;
    private readonly List<string> _changes = [];
    private DateTime? _connectedSince;
    private TimeSpan? _baseline;
    private MountHealth? _current;
    // The colour last told to the episode log.
    private OverallHealth? _reported;
    // The latest reason found for each colour, without any word of recovering.
    private readonly Dictionary<OverallHealth, string> _reasons = [];
    // Since when what is found has been no worse than green, and than amber; null while it is worse.
    private DateTime? _greenSince, _amberSince;
    private ITimer? _timer;
    private bool _disposed;

    /// <inheritdoc />
    public event EventHandler<MountHealth>? Changed;

    /// <inheritdoc />
    public MountHealth Current
    {
        get
        {
            lock (_gate)
                if (_current is { } current) return current;
            return Evaluate();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<(DateTime Utc, OverallHealth Overall)> History
    {
        get { lock (_gate) return [.. _history]; }
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, StatusSeconds> StatusSeconds
    {
        get
        {
            lock (_gate)
                return _seconds.ToDictionary(c => c.Key, c => new StatusSeconds(c.Value.Amber, c.Value.Red));
        }
    }

    /// <inheritdoc />
    public void ResetStatusSeconds()
    {
        lock (_gate)
        {
            _seconds.Clear();
            _countedAt = time.GetUtcNow().UtcDateTime;
        }
    }

    /// <summary>Begins evaluating each second.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null) return;
            _timer = time.CreateTimer(_ => Tick(), null, Every, Every);
        }
    }

    /// <summary>Finds the health as it is now.</summary>
    public MountHealth Evaluate()
    {
        MountHealth health;
        bool changed;
        string[] lines;
        lock (_gate)
        {
            // Read under the lock, so that an older reading never follows a newer one.
            HealthInputs inputs;
            try
            {
                inputs = read();
            }
            catch (Exception e)
            {
                return Unread(e);
            }
            // Asleep or ending: what is read now says nothing of the mount.
            if (inputs.Held && _current is { } held) return held;
            var now = time.GetUtcNow().UtcDateTime;
            var checks = Sorted(Since(
                HealthChecks.Evaluate(inputs, Baseline(inputs, now), now, text), now));
            var found = !inputs.Configured || (!inputs.Connected && !inputs.LostToFault)
                ? OverallHealth.Grey
                : checks.Any(c => c.Status == HealthStatus.Error) ? OverallHealth.Red
                : checks.Any(c => c.Status == HealthStatus.Warning) ? OverallHealth.Amber
                : OverallHealth.Green;
            var shown = Shown(found, now);
            var latest = _reasons[found] = Reason(inputs, found, checks);
            // Held back, the words are still those of the trouble that colour was last shown or found for.
            var reason = shown == found ? latest : text.Format("HealthRecovering", _reasons[shown]);
            changed = _current is null || _current.Overall != shown || _current.Reason != reason;
            Remember(shown, now);
            Episode(shown);
            _current = health = new MountHealth(slot, shown, reason, checks, now);
            lines = [.. _changes];
            _changes.Clear();
        }
        foreach (var line in lines) Write(line);
        if (changed) Tell(health);
        return health;
    }

    // A reading that failed. The last health stands a little while; after that no colour is claimed. Called with
    // _gate held. Nobody is told by event: the next good reading tells what it finds.
    private MountHealth Unread(Exception e)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (_current is { } last && now - last.EvaluatedUtc < Patience) return last;
        if (_current?.Reason != text.Format("HealthNotRead"))
            System.Diagnostics.Trace.TraceWarning("Health of slot {0} was not found: {1}", slot, e.Message);
        Remember(OverallHealth.Grey, now);
        Episode(OverallHealth.Grey);
        (_greenSince, _amberSince) = (null, null);
        // Dated when last good, so that it goes on being replaced while readings fail.
        return _current = new MountHealth(slot, OverallHealth.Grey, text.Format("HealthNotRead"), [],
            _current?.EvaluatedUtc ?? now - Patience);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
        }
    }

    private void Tick()
    {
        try
        {
            Evaluate();
        }
        catch (Exception e)
        {
            // A mount closing under the reading is read again next second.
            System.Diagnostics.Trace.TraceWarning("Health of slot {0} was not found: {1}", slot, e.Message);
        }
    }

    // The colour to show: the one found if it is no better than that shown, and otherwise the best that has held
    // long enough. Grey is no better or worse than the others. Called with _gate held.
    private OverallHealth Shown(OverallHealth found, DateTime now)
    {
        var grey = found == OverallHealth.Grey;
        _greenSince = !grey && found <= OverallHealth.Green ? _greenSince ?? now : null;
        _amberSince = !grey && found <= OverallHealth.Amber ? _amberSince ?? now : null;
        if (_current?.Overall is not { } shown || shown == OverallHealth.Grey || grey || found >= shown) return found;
        if (now - _greenSince >= Recovery) return OverallHealth.Green;
        if (shown > OverallHealth.Amber && now - _amberSince >= Recovery) return OverallHealth.Amber;
        return shown;
    }

    private string Reason(HealthInputs inputs, OverallHealth overall, IReadOnlyList<HealthCheckResult> checks) =>
        overall switch
        {
            OverallHealth.Grey => text.Format(inputs.Configured ? "HealthNotConnected" : "HealthNotConfigured"),
            OverallHealth.Green => text.Format("HealthOk", inputs.Clients),
            // Sorted worst first.
            _ => text.Format($"HealthReason{overall}", checks[0].Explanation)
        };

    // The usual round trip: what the transport leads one to expect, until the first ten minutes can say. What they say
    // is never taken as slower than that, or a link poor from the start would be its own measure of good.
    private TimeSpan Baseline(HealthInputs inputs, DateTime now)
    {
        if (inputs.ConnectedSinceUtc != _connectedSince)
        {
            _connectedSince = inputs.ConnectedSinceUtc;
            _samples.Clear();
            _baseline = null;
        }
        var expected = inputs.Window?.ExpectedRoundTrip ?? TimeSpan.Zero;
        if (_connectedSince is not { } since) return expected;
        if (_baseline is { } settled) return settled;
        if (now - since < Settling)
        {
            if (inputs.Window?.Percentile95RoundTrip is { } trip) _samples.Add(trip);
            return expected;
        }
        if (_samples.Count == 0) return expected;
        _samples.Sort();
        var middle = _samples.Count / 2;
        _baseline = _samples.Count % 2 == 1 ? _samples[middle] : (_samples[middle - 1] + _samples[middle]) / 2;
        _samples.Clear();
        if (expected > TimeSpan.Zero && expected < _baseline) _baseline = expected;
        return _baseline.Value;
    }

    // Called with _gate held. Adds the time since the last look to what each check was then, and notes each change.
    private List<HealthCheckResult> Since(IReadOnlyList<HealthCheckResult> checks, DateTime now)
    {
        // A gap longer than a reading may be left stands for a time nothing was read, so is not counted.
        var gap = _countedAt is { } counted ? Math.Min((now - counted).TotalSeconds, Patience.TotalSeconds) : 0;
        var results = new List<HealthCheckResult>(checks.Count);
        foreach (var check in checks)
        {
            var known = _since.TryGetValue(check.Name, out var was);
            if (known && gap > 0 && was.Status is HealthStatus.Warning or HealthStatus.Error)
            {
                var (amber, red) = _seconds.GetValueOrDefault(check.Name);
                _seconds[check.Name] = was.Status == HealthStatus.Warning ? (amber + gap, red) : (amber, red + gap);
            }
            if (!known || was.Status != check.Status)
            {
                // A check first seen well, or not yet judged, is not news.
                if (known || check.Status is HealthStatus.Warning or HealthStatus.Error)
                    _changes.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{slot}|{check.Name}|{(known ? Name(was.Status) : "unknown")}->{Name(check.Status)}|{(check.Value is { } v ? v.ToString("0.##", CultureInfo.InvariantCulture) : "-")} {check.Unit}|{Threshold(check.AmberThreshold)}|{Threshold(check.RedThreshold)}"));
                _since[check.Name] = was = (check.Status, now);
            }
            results.Add(check with { SinceUtc = was.Since });
        }
        _countedAt = now;
        return results;
    }

    private static string Name(HealthStatus status) => status.ToString().ToLowerInvariant();

    private static string Threshold(double? value) =>
        value is { } v ? v.ToString("0.##", CultureInfo.InvariantCulture) : "-";

    private void Write(string line)
    {
        try
        {
            log?.Invoke(line);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A health change could not be logged: {0}", e.Message);
        }
    }

    // Failures, warnings, passes, then the unknown; the link first among its equals.
    private static IReadOnlyList<HealthCheckResult> Sorted(IEnumerable<HealthCheckResult> checks)
    {
        var order = HealthCheckNames.All.ToList();
        return
        [
            .. checks.OrderBy(c => c.Status switch
                {
                    HealthStatus.Error => 0, HealthStatus.Warning => 1, HealthStatus.Ok => 2, _ => 3
                })
                .ThenBy(c => order.IndexOf(c.Name) is var at and >= 0 ? at : order.Count)
        ];
    }

    private void Remember(OverallHealth shown, DateTime now)
    {
        if (_history.Count == 0 || _history[^1].Overall != shown) _history.Add((now, shown));
        // The one in force when the hour began stays.
        while (_history.Count > 1 && now - _history[1].Utc >= Remembered) _history.RemoveAt(0);
    }

    // Called with _gate held. Tells the episode log the colour shown, once when it changes and then each look.
    private void Episode(OverallHealth shown)
    {
        if (episodes is null) return;
        if (_reported != shown)
        {
            episodes.Changed(slot, shown);
            _reported = shown;
        }
        episodes.Tick(slot, shown);
    }

    private void Tell(MountHealth health)
    {
        foreach (var listener in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler<MountHealth>)listener)(this, health);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceWarning("A health listener failed: {0}", e.Message);
            }
        }
    }
}
