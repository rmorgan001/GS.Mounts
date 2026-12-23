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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What the state line shows of the watchdog.</summary>
/// <param name="Clients">Each client that has called, with its program's name if known.</param>
/// <param name="ActingIn">How long until the watchdog acts, once its warning is up; otherwise null.</param>
/// <param name="Action">What it will do.</param>
public sealed record WatchdogStatus(IReadOnlyList<WatchdogClient> Clients, TimeSpan? ActingIn, GoneAction Action);

/// <summary>
/// Watches the clients of one slot for an unattended mount (docs/specs/client-watchdog.md). It checks once a second
/// on its own thread, against a monotonic clock, and gives the mount stops and parks like any other command. It
/// never waits on a COM call, so a hung client cannot hang it.
/// </summary>
public sealed class ClientWatchdog : IDisposable
{
    private readonly int _slot;
    private readonly IWatchdogTarget _target;
    private readonly ConnectionRegistry _clients;
    private readonly Func<WatchdogSettings> _settings;
    private readonly Func<long> _ticks;
    private readonly long _perSecond;
    private readonly IAlertService? _alerts;
    private readonly Action<string> _log;
    private readonly Func<string> _slotName;
    private readonly TimeSpan _stopDeadline;
    private readonly IProcessTable? _processes;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> _names = new();
    private readonly Lock _gate = new();
    private readonly Owner?[] _owners = new Owner?[2];
    private readonly bool[] _stopping = new bool[2];
    private CancellationTokenSource? _cancel;
    private Thread? _thread;

    // Rule 2: the clock timestamps of the last use of the web pages, the last unpark and the last wake; and the
    // moment it last acted was for, so that it acts once until something newer happens.
    private long _ui;
    private long _kept; // Keep going, which counts whether or not the web pages do
    private long _warnedAt;
    private long _unparked;
    private long _restarted;
    private long _actedFor = -1; // read and written with Volatile: the continuations run off the timer thread
    private bool _acting;
    private bool _warned;
    private volatile bool _ended;

    /// <summary>The client that moved an axis, and when it did.</summary>
    private sealed record Owner(long Client, double Rate, long Since);

    /// <summary>Makes a watchdog; <see cref="Start"/> begins its checks.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="target">The mount.</param>
    /// <param name="clients">What the clients last did.</param>
    /// <param name="settings">The slot's settings, read at each check.</param>
    /// <param name="ticks">The monotonic clock.</param>
    /// <param name="ticksPerSecond">Its ticks in a second.</param>
    /// <param name="alerts">Where alerts go; null for none.</param>
    /// <param name="log">The mount's monitor.</param>
    /// <param name="slotName">The slot's name for messages.</param>
    /// <param name="stopDeadline">How long a stop may take before it is taken to have failed; 20 seconds if null.</param>
    /// <param name="processes">Tells whether a client's program is still running (Rule 3); null for no such check.</param>
    public ClientWatchdog(int slot, IWatchdogTarget target, ConnectionRegistry clients, Func<WatchdogSettings> settings,
        Func<long> ticks, long ticksPerSecond, IAlertService? alerts, Action<string> log, Func<string> slotName,
        TimeSpan? stopDeadline = null, IProcessTable? processes = null)
    {
        _processes = processes;
        _stopDeadline = stopDeadline ?? TimeSpan.FromSeconds(20);
        _slot = slot;
        _target = target;
        _clients = clients;
        _settings = settings;
        _ticks = ticks;
        _perSecond = ticksPerSecond;
        _alerts = alerts;
        _log = log;
        _slotName = slotName;
    }

    /// <summary>Starts checking once a second, on a thread of its own.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_thread is not null) return;
            _cancel = new CancellationTokenSource();
            var wait = _cancel.Token.WaitHandle;
            _thread = new Thread(() =>
            {
                // An exception on this thread would end the process, whatever slot it is.
                try
                {
                    // WaitOne returns true when cancelled.
                    while (!wait.WaitOne(1000)) Tick();
                }
                catch (Exception e)
                {
                    System.Diagnostics.Trace.TraceError("Client watchdog {0} ended: {1}", _slot, e.Message);
                }
            }) { IsBackground = true, Name = $"Client watchdog {_slot}" };
            _thread.Start();
        }
    }

    /// <summary>A client has moved an axis; a rate of 0 ends the watch of it.</summary>
    public void MoveStarted(long client, Axis axis, double degreesPerSecond)
    {
        if (degreesPerSecond == 0)
        {
            MoveEnded(axis);
            return;
        }
        if (!_settings().On || client <= 0) return;
        lock (_gate) _owners[(int)axis] = new Owner(client, degreesPerSecond, _ticks());
        _log($"Watchdog: client {client} moves axis {(int)axis + 1} at {Degrees(degreesPerSecond)} degrees a second");
    }

    /// <summary>An axis is no longer moving by command: stopped by its client, aborted, parked or limited.</summary>
    public void MoveEnded(Axis axis)
    {
        lock (_gate) _owners[(int)axis] = null;
    }

    /// <summary>A client has disconnected or been released: whatever axis it moved is stopped at once.</summary>
    public void ClientGone(long client)
    {
        if (_settings().On) ReleaseOwner(client, "disconnected");
    }

    // Stops what the client was moving. True if an axis was still moving and a stop was started.
    private bool ReleaseOwner(long client, string why)
    {
        var stopping = false;
        for (var i = 0; i < 2; i++)
        {
            Owner? owner;
            lock (_gate) owner = _owners[i];
            // A park, a limit or a fault may have ended the move since: nothing then is left to stop.
            if (owner?.Client != client || SafeRate((Axis)i) == 0) continue;
            Stop((Axis)i, owner, why);
            stopping = true;
        }
        return stopping;
    }

    /// <summary>Someone used the web pages: a command, or Keep going. Counts as a client being there.</summary>
    public void UiTouched()
    {
        if (_settings().On) Volatile.Write(ref _ui, _ticks());
    }

    /// <summary>Keep going was pressed: someone says they are there, whether or not using the web pages counts.</summary>
    public void KeepGoing()
    {
        if (_settings().On) Volatile.Write(ref _kept, _ticks());
    }

    /// <summary>The clock timestamp of the last use of the web pages, or 0.</summary>
    public long LastUiTouch => Volatile.Read(ref _ui);

    /// <summary>
    /// Rule 2 has something to do: the mount is left going and would be parked, or have tracking stopped, when the
    /// clients have been gone long enough. A mount in that state is not closed because its last client was lost.
    /// </summary>
    public bool WouldAct() => Pending(_settings());

    // Rule 2 is on, armed, and has not yet acted for the latest sign of a client.
    private bool Pending(WatchdogSettings settings) =>
        settings.On && Armed(settings) && Reference(settings) is { } reference && reference > Volatile.Read(ref _actedFor);

    // A mount kept open for Rule 2 with nothing left for it to do is let go: it would be held open for ever.
    private bool LetGo(WatchdogSettings settings)
    {
        if (!_target.HeldOpen || Volatile.Read(ref _closing) != 0 || Pending(settings)) return false;
        lock (_gate)
            if (_acting) return false;
        if (Interlocked.Exchange(ref _closing, 1) != 0) return false;
        _log("Watchdog: no client is left and nothing is left to do: the mount is closed");
        // Tried again at the next check if the mount is still held: a client may have come and gone in the gap.
        _ = CloseIfUnusedAsync().ContinueWith(_ => Volatile.Write(ref _closing, 0), TaskScheduler.Default);
        return true;
    }

    private int _closing;

    /// <summary>The mount was unparked, by anyone: the time to act starts from now.</summary>
    public void Unparked() => Volatile.Write(ref _unparked, _ticks());

    /// <summary>What the state line shows. Empty while the watchdog is off.</summary>
    public WatchdogStatus Status()
    {
        var settings = _settings();
        if (!settings.On) return new WatchdogStatus([], null, settings.GoneAction);
        var now = _ticks();
        WatchdogClient[] ago =
        [
            .. _clients.Snapshot().Select(c => new WatchdogClient(
                c.Identity?.Name, c.InCall ? 0 : (int)Math.Max(0, (now - c.LastCallTicks) / _perSecond)))
        ];
        TimeSpan? acting = null;
        if (Volatile.Read(ref _warned) && Armed(settings) && Reference(settings) is { } reference && reference > Volatile.Read(ref _actedFor)
            && settings.GoneMinutes is not null)
        {
            var left = (DueAt(settings, reference) - now) / (double)_perSecond;
            if (left > 0 && left <= Math.Max(settings.WarnMinutes, 0) * 60.0) acting = TimeSpan.FromSeconds(left);
        }
        return new WatchdogStatus(ago, acting, settings.GoneAction);
    }

    /// <summary>The computer has woken: every timer starts again from now.</summary>
    public void Restart()
    {
        var now = _ticks();
        Volatile.Write(ref _restarted, now);
        lock (_gate)
            for (var i = 0; i < 2; i++)
                if (_owners[i] is { } owner)
                    _owners[i] = owner with { Since = now };
    }

    /// <summary>One check. Never throws, so a mount closing under it cannot end the checks.</summary>
    public void Tick()
    {
        if (_ended) return;
        try
        {
            var settings = _settings();
            if (LetGo(settings)) return;
            if (!settings.On)
            {
                lock (_gate) Array.Clear(_owners);
                ClearWarning();
                return;
            }
            var now = _ticks();
            if (settings.WatchProcesses && _processes is not null) CheckPrograms();
            for (var i = 0; i < 2; i++)
                CheckMove((Axis)i, settings, now);
            CheckGone(settings, now);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}: {1}", _slot, e.Message);
        }
    }

    // Rule 3: a client whose program has gone is gone, whatever it did last. Its calls no longer count, and an axis
    // it moved is stopped now. It is not a disconnect: the mount stays as it is.
    private void CheckPrograms()
    {
        var known = _clients.Snapshot();
        foreach (var client in known.Where(c => c.Unreadable && _clients.ReportUnreadable(c.Client)))
            _log($"Watchdog: could not tell which program client {client.Client} is; its calls are all there is to go by");
        // A client that is no longer connected (its program calls on after disconnecting, to dispose its object) is
        // dropped without a word: it left, it did not exit.
        foreach (var left in known.Where(c => c.Identity is not null && !_clients.Contains(c.Client)))
            _clients.Forget(left.Client);
        List<string> exited = [];
        var stopping = false;
        foreach (var program in known.Where(c => c.Identity is not null && _clients.Contains(c.Client)).GroupBy(c => c.Identity!))
        {
            var identity = program.Key;
            foreach (var client in program) _names[client.Client] = identity.Name;
            var running = true;
            try
            {
                running = _processes!.IsRunning(identity);
                _lookupFailures.Remove(identity.Name);
            }
            catch (Exception e)
            {
                // A table that stays broken is told of once for each program, not every second.
                if (!_lookupFailures.TryGetValue(identity.Name, out var told) || told != e.Message)
                    _log($"Watchdog: asking whether {identity.Name} is running failed: {e.Message}");
                _lookupFailures[identity.Name] = e.Message;
            }
            if (running) continue;
            foreach (var client in program)
            {
                stopping |= ReleaseOwner(client.Client, "exited");
                _clients.Forget(client.Client);
            }
            exited.Add(identity.Name);
        }
        // One message for the check, so that programs ending together are all named.
        if (exited.Count == 0) return;
        Raise(AlertCatalog.WatchdogExited(_slot),
            $"{_slotName()} · {Names(exited.Distinct().ToList())} exited"
            + (stopping ? "; the axis it was moving is being stopped" : ""), AlertSeverity.Info);
        TellIfLeftGoing(Names(exited.Distinct().ToList()), stopping);
    }

    // The program doing the work may be the one that has gone, and another that goes on calling keeps Rule 2 from ever
    // acting. Nothing is done to the mount, since the other may be at work: the owner is told, on the phone too.
    private void TellIfLeftGoing(string names, bool stopping)
    {
        // A move that is being stopped is not the mount left moving.
        var tracking = _target.Tracking;
        if (_target.Parked || !(tracking || (_target.Moving && !stopping))) return;
        var others = _clients.Snapshot().Any(c => _clients.Contains(c.Client));
        Raise(AlertCatalog.WatchdogExitedTracking(_slot),
            $"{_slotName()} · {names} exited and the mount is still {(tracking ? "tracking" : "moving")}"
            + (others ? "; it is not parked while another program keeps calling" : ""), AlertSeverity.Warning);
    }

    // "NINA", "NINA and PHD2", "NINA, PHD2 and SGP".
    private static string Names(IReadOnlyList<string> names) =>
        names.Count < 2 ? string.Join("", names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    // What the table last failed with, so that a failure that goes on is logged once.
    private readonly Dictionary<string, string> _lookupFailures = [];

    // What a client is called in a message: its program, if known.
    private string NameOf(long client)
    {
        if (_names.TryGetValue(client, out var known)) return known;
        var found = _clients.Snapshot().FirstOrDefault(c => c.Client == client).Identity?.Name;
        if (found is null) return $"client {client}";
        _names[client] = found;
        return found;
    }

    private double SafeRate(Axis axis)
    {
        try
        {
            return _target.MoveRate(axis);
        }
        catch (Exception e)
        {
            _log($"Watchdog: reading axis {(int)axis + 1}: {e.Message}");
            return 1;
        }
    }

    private void CheckMove(Axis axis, WatchdogSettings settings, long now)
    {
        try
        {
            Owner? owner;
            lock (_gate) owner = _owners[(int)axis];
            if (owner is null) return;
            if (_target.MoveRate(axis) == 0)
            {
                lock (_gate)
                    if (_owners[(int)axis] == owner) _owners[(int)axis] = null;
                _log($"Watchdog: axis {(int)axis + 1} is no longer moving by command");
                return;
            }
            if (_clients.InCall(owner.Client)) return;
            var last = Math.Max(_clients.LastCall(owner.Client) ?? 0, owner.Since);
            var timeout = settings.MoveAxisTimeoutSeconds;
            if (now - last >= timeout * _perSecond) Stop(axis, owner, $"made no call for {timeout} s");
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}, axis {1}: {2}", _slot, axis, e.Message);
        }
    }

    // Rule 2 is armed when a client has called, and the mount is left going with nothing in the way.
    private bool Armed(WatchdogSettings settings) =>
        settings.GoneMinutes is not null && _clients.AnyCall && !_target.Parked
        && (_target.Tracking || _target.Moving) && !_target.Busy;

    // The newest sign that someone is there: a client's call, the web pages if they count, the last unpark or wake.
    private long? Reference(WatchdogSettings settings)
    {
        // A call that is still running is a client there, however long it takes.
        if (_clients.AnyInCall) return _ticks();
        var newest = Math.Max(_clients.NewestCall ?? 0, Math.Max(Volatile.Read(ref _unparked), Volatile.Read(ref _restarted)));
        newest = Math.Max(newest, Volatile.Read(ref _kept));
        if (settings.UiCountsAsPresence) newest = Math.Max(newest, Volatile.Read(ref _ui));
        return newest > 0 ? newest : null;
    }

    private void CheckGone(WatchdogSettings settings, long now)
    {
        if (!Armed(settings) || Reference(settings) is not { } reference)
        {
            ClearWarning();
            return;
        }
        // Acted for this already, and nothing newer has happened.
        if (reference <= Volatile.Read(ref _actedFor))
        {
            ClearWarning();
            return;
        }
        var gone = settings.GoneMinutes!.Value;
        var elapsed = (now - reference) / (double)_perSecond;
        if (elapsed < (gone - Math.Max(settings.WarnMinutes, 0)) * 60.0)
        {
            ClearWarning();
            return;
        }
        if (settings.WarnMinutes > 0)
        {
            // The whole warning comes before anything is done, however long it has been: a PEC capture or auto home
            // may have just ended, or the time been shortened.
            Warn(settings, reference, elapsed, now);
            if (now < DueAt(settings, reference)) return;
        }
        Act(settings, reference, elapsed);
    }

    // When the mount is acted on: the gone-time after the last sign of anyone, but never before the warning has run.
    private long DueAt(WatchdogSettings settings, long reference) =>
        Math.Max(reference + (long)(settings.GoneMinutes!.Value * 60.0 * _perSecond),
            Volatile.Read(ref _warnedAt) + (long)(Math.Max(settings.WarnMinutes, 0) * 60.0 * _perSecond));

    private static string Verb(GoneAction action) => action switch
    {
        GoneAction.Park => "park",
        GoneAction.StopTracking => "stop tracking",
        _ => "raise an alert"
    };

    // Raised once, and again only after it has been cleared.
    private void Warn(WatchdogSettings settings, long reference, double elapsed, long now)
    {
        lock (_gate)
        {
            if (_warned) return;
            Volatile.Write(ref _warnedAt, now);
            Volatile.Write(ref _warned, true);
        }
        var left = (int)Math.Ceiling((DueAt(settings, reference) - now) / (double)_perSecond / 60.0);
        var how = settings.UiCountsAsPresence ? "Use the web pages, or a client," : "Press Keep going, or use a client,";
        var message = $"{_slotName()} will {Verb(settings.GoneAction)} in {left} min: no client has called for " +
                      $"{(int)(elapsed / 60)} min. {how} to keep it going";
        try
        {
            _alerts?.Raise(AlertCatalog.WatchdogWarn(_slot), AlertSeverity.Warning, _slot, "Watchdog", message);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}: warning: {1}", _slot, e.Message);
        }
    }

    private void ClearWarning()
    {
        lock (_gate)
        {
            if (!_warned) return;
            _warned = false;
        }
        _log("Watchdog: someone is there again, or nothing is left to do");
        _alerts?.Resolve(AlertCatalog.WatchdogWarn(_slot));
    }

    private void Act(WatchdogSettings settings, long reference, double elapsed)
    {
        lock (_gate)
        {
            if (_acting) return;
            _acting = true;
        }
        _ = ActAsync(settings.GoneAction, settings.ParkName, reference, (int)(elapsed / 60));
    }

    private async Task ActAsync(GoneAction action, string? parkName, long reference, int minutes)
    {
        var name = _slotName();
        var quiet = $"no client has called for {minutes} min";
        try
        {
            switch (action)
            {
                case GoneAction.AlertOnly:
                    Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · {quiet}, and the mount is still going");
                    break;
                case GoneAction.StopTracking:
                    await StopTrackingAsync(name, quiet).ConfigureAwait(false);
                    break;
                default:
                    await ParkOrStopAsync(name, quiet, parkName).ConfigureAwait(false);
                    break;
            }
            Volatile.Write(ref _actedFor, reference);
            ClearWarning();
        }
        catch (MountSuspendedException)
        {
            // Asleep or ending: not a failure, and tried again at the next check.
            _log("Watchdog: it waits, as the mount takes no commands");
        }
        catch (Exception e)
        {
            if (!_ended) Volatile.Write(ref _actedFor, reference);
            _log($"Watchdog: {e.Message}");
        }
        finally
        {
            lock (_gate) _acting = false;
        }
    }

    private async Task StopTrackingAsync(string name, string quiet)
    {
        try
        {
            await StopMovesAsync().ConfigureAwait(false);
            _target.StopTracking();
        }
        catch (MountSuspendedException)
        {
            throw;
        }
        catch (Exception e)
        {
            _log($"Watchdog: stopping tracking failed: {e.Message}");
            Fail(name, "could not stop tracking", quiet);
            return;
        }
        Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · tracking stopped: {quiet}");
        await CloseIfUnusedAsync().ConfigureAwait(false);
    }

    // The watchdog has made the mount safe: if no client is left to want it, it is let go, as a disconnect would.
    private async Task CloseIfUnusedAsync()
    {
        try
        {
            await _target.CloseIfUnusedAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _log($"Watchdog: closing the unused mount failed: {e.Message}");
        }
    }

    private bool Attempt(Action action, string what)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            _log($"Watchdog: {what} failed: {e.Message}");
            return false;
        }
    }

    // The safe state when what was asked cannot be done: nothing tracking, neither axis moving.
    private void Fail(string name, string what, string quiet)
    {
        // The emergency stop first and on its own: it must not depend on tracking being switched off.
        var stopped = Attempt(_target.StopAll, "stopping both axes");
        var tracking = Attempt(_target.StopTracking, "stopping tracking");
        var done = stopped && tracking ? "Tracking and both axes were stopped."
            : stopped ? "Both axes were told to stop, but tracking may still be on."
            : "The mount could not be told to stop. Switch it off";
        if (_ended) return;
        Raise(AlertCatalog.WatchdogFailed(_slot), $"{name} · {what}: {quiet}. {done} Check the mount");
    }

    // Any move by command ends first, then the park. If the park fails the mount is left stopped, not going.
    private async Task ParkOrStopAsync(string name, string quiet, string? parkName)
    {
        var parked = false;
        try
        {
            await StopMovesAsync().ConfigureAwait(false);
            parked = await _target.ParkAsync(parkName).ConfigureAwait(false);
        }
        catch (MountSuspendedException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Somebody stopped it: Stop, a client's abort, or the computer going to sleep. Nothing more is done to the
            // mount, and whoever it was is taken to have been there, so the wait starts again.
            if (_ended) return;
            Volatile.Write(ref _kept, _ticks());
            Raise(AlertCatalog.WatchdogGone(_slot),
                $"{name} · the park was stopped before it finished: {quiet}. The mount is not parked", AlertSeverity.Warning);
            return;
        }
        catch (Exception e)
        {
            _log($"Watchdog: the park failed: {e.Message}");
            // The mount closed or slept under it: nothing is left to alarm about.
            if (_ended) return;
        }
        if (parked)
        {
            Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · parked: {quiet}");
            await CloseIfUnusedAsync().ConfigureAwait(false);
            return;
        }
        Fail(name, "could not park", quiet);
    }

    // A stop that does not answer by the deadline is taken not to have worked, so that the fail-safe is reached.
    private async Task<bool> Within(Task<bool> stop)
    {
        if (await Task.WhenAny(stop, Task.Delay(_stopDeadline)).ConfigureAwait(false) == stop)
            return await stop.ConfigureAwait(false);
        _log("Watchdog: a stop did not answer in time");
        return false;
    }

    private async Task StopMovesAsync()
    {
        for (var i = 0; i < 2; i++)
        {
            var axis = (Axis)i;
            if (_target.MoveRate(axis) == 0) continue;
            if (!await Within(_target.StopAxisAsync(axis)).ConfigureAwait(false))
                throw new InvalidOperationException($"axis {i + 1} did not confirm that it stopped");
        }
        lock (_gate) Array.Clear(_owners);
    }

    // Starts the stop and returns: the answer is dealt with when it comes.
    private void Stop(Axis axis, Owner owner, string why)
    {
        lock (_gate)
        {
            if (_stopping[(int)axis]) return;
            _stopping[(int)axis] = true;
        }
        _ = StopAsync(axis, owner, why);
    }

    private async Task StopAsync(Axis axis, Owner owner, string why)
    {
        try
        {
            bool stopped;
            try
            {
                stopped = await Within(_target.StopAxisAsync(axis)).ConfigureAwait(false);
            }
            catch (MountSuspendedException)
            {
                // Asleep or ending: not a failure, and tried again at the next check.
                _log("Watchdog: the stop waits, as the mount takes no commands");
                return;
            }
            catch (Exception e)
            {
                // The mount closed under the stop: nothing is left to stop, and no one to alarm.
                if (_ended) return;
                _log($"Watchdog: stopping axis {(int)axis + 1} failed: {e.Message}");
                stopped = false;
            }
            if (stopped)
            {
                lock (_gate)
                    if (_owners[(int)axis] == owner) _owners[(int)axis] = null;
                Raise(AlertCatalog.WatchdogMoveAxis(_slot),
                    $"{_slotName()} · MoveAxis stopped: {NameOf(owner.Client)} {why} " +
                    $"(axis {(int)axis + 1} at {Degrees(owner.Rate)}°/s)");
                return;
            }
            try
            {
                _target.StopAll();
            }
            catch (Exception e)
            {
                _log($"Watchdog: stopping both axes failed: {e.Message}");
            }
            lock (_gate) Array.Clear(_owners);
            Raise(AlertCatalog.WatchdogFailed(_slot),
                $"{_slotName()} · MoveAxis not confirmed stopped: {NameOf(owner.Client)} {why}. " +
                "Both axes were told to stop. Check the mount, or switch it off");
            Raise(AlertCatalog.StopUnconfirmed(_slot),
                $"{_slotName()} has not confirmed that it stopped and may still be moving. Check it, or switch it off");
        }
        finally
        {
            lock (_gate) _stopping[(int)axis] = false;
        }
    }

    private void Raise(string key, string message, AlertSeverity severity = AlertSeverity.Critical)
    {
        _log($"Watchdog: {message}");
        try
        {
            _alerts?.Raise(key, severity, _slot, "Watchdog", message);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}: raising {1}: {2}", _slot, key, e.Message);
        }
    }

    private static string Degrees(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Ends the checks.</summary>
    public void Dispose()
    {
        _ended = true;
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            _thread = null;
            _cancel?.Cancel();
        }
        // Not disposed while the thread may still be waiting on it: an undisposed source is harmless.
        var exited = thread is null || thread == Thread.CurrentThread || thread.Join(TimeSpan.FromSeconds(2));
        lock (_gate)
        {
            if (exited && thread != Thread.CurrentThread) _cancel?.Dispose();
            _cancel = null;
        }
    }
}
