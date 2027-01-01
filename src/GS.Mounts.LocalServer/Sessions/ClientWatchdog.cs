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
/// <param name="State">What its wait for an absent client is doing, or what it last did.</param>
/// <param name="Hold">What holds it off, when the state is held.</param>
/// <param name="Minutes">The gone-time when armed; how long ago it acted when it has.</param>
/// <param name="DueIn">How long until it acts, while armed with no program calling and no warning yet; otherwise null.</param>
public sealed record WatchdogStatus(IReadOnlyList<WatchdogClient> Clients, TimeSpan? ActingIn, GoneAction Action,
    WatchdogState State = WatchdogState.Off, WatchdogHold Hold = WatchdogHold.None, int Minutes = 0,
    TimeSpan? DueIn = null);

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
    private long _setGoing; // the last command from the web pages that set the mount going
    private long _armedAgain; // when the web pages armed it again after it had acted; counts whatever the setting
    private long _warnedAt;
    private long _unparked;
    private long _restarted;
    private long _actedFor = -1; // read and written with Volatile: the continuations run off the timer thread
    private Done? _done;
    // What the log last said, so that each change is written once.
    private (WatchdogState State, WatchdogHold Hold)? _noted;
    private string? _notedSettings;
    private bool _acting;
    private GoneAction _actingAs; // what it is doing while _acting, whatever the settings have been changed to since
    private bool _warned;
    private volatile bool _ended;

    /// <summary>The client that moved an axis, and when it did.</summary>
    private sealed record Owner(long Client, double Rate, long Since);

    /// <summary>What Rule 2 did, and when.</summary>
    private sealed record Done(WatchdogState What, long At);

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
        lock (_gate)
        {
            if (_owners[(int)axis] is null) return;
            _owners[(int)axis] = null;
        }
        _log($"Watchdog: axis {(int)axis + 1} is no longer watched: stopped by command");
    }

    /// <summary>A client has disconnected or been released: whatever axis it moved is stopped at once.</summary>
    public void ClientGone(long client)
    {
        if (_settings().On) ReleaseOwner(client, "disconnected");
    }

    /// <summary>
    /// A client's object was released without a disconnect. As <see cref="ClientGone"/>; and if its program has
    /// exited that is said now, as the next check will no longer find the client to say it of.
    /// </summary>
    public void ClientLost(long client)
    {
        var settings = _settings();
        if (!settings.On) return;
        var exited = settings.WatchProcesses && _processes is not null ? ExitedProgramOf(client) : null;
        var stopping = ReleaseOwner(client, exited is null ? "disconnected" : "exited");
        if (exited is null) return;
        if (FirstTold(exited))
            Raise(AlertCatalog.WatchdogExited(_slot),
                $"{_slotName()} · {exited.Name} exited" + (stopping ? "; the axis it was moving is being stopped" : ""),
                AlertSeverity.Info);
        else return;
        try
        {
            var its = _clients.Snapshot().Count(c => c.Identity == exited && _clients.Contains(c.Client));
            TellIfLeftGoing(exited.Name, stopping, its, exited);
        }
        catch (Exception e)
        {
            // The session goes on to drop the client whatever becomes of the telling.
            _log($"Watchdog: could not tell whether the mount was left going: {e.Message}");
        }
    }

    // The program of a connected client, if it is known and has exited. Any doubt is null.
    private ProcessIdentity? ExitedProgramOf(long client)
    {
        var identity = _clients.Snapshot().FirstOrDefault(c => c.Client == client).Identity;
        if (identity is null || !_clients.Contains(client)) return null;
        try
        {
            return _processes!.IsRunning(identity) ? null : identity;
        }
        catch (Exception e)
        {
            _log($"Watchdog: asking whether {identity.Name} is running failed: {e.Message}");
            return null;
        }
    }

    // A program's exit is told of once, whether the check or the release of its client finds it first. They run on
    // different threads.
    private bool FirstTold(ProcessIdentity program)
    {
        lock (_gate) return _toldExited.Add(program);
    }

    private readonly HashSet<ProcessIdentity> _toldExited = [];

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
        var settings = _settings();
        if (!settings.On) return;
        var now = _ticks();
        Volatile.Write(ref _ui, now);
        // Where this arms it again after it has acted, it stays armed if the pages are later made not to count.
        if (settings.UiCountsAsPresence) ArmAgain(now);
    }

    /// <summary>Keep going was pressed: someone says they are there, whether or not using the web pages counts.</summary>
    public void KeepGoing()
    {
        if (!_settings().On) return;
        Volatile.Write(ref _kept, _ticks());
        // Too late for what it is doing now: that is not ended here, and what it did is still told afterwards.
        _log(Acting is { } doing
            ? $"Watchdog: Keep going was pressed while it was {Doing(doing)}: it carries on"
              + (doing == GoneAction.Park ? "; only Stop ends its park" : "")
            : "Watchdog: Keep going was pressed");
    }

    // What its own action under way is, or null when none is.
    private GoneAction? Acting
    {
        get
        {
            lock (_gate) return _acting ? _actingAs : null;
        }
    }

    private static string Doing(GoneAction action) => action switch
    {
        GoneAction.Park => "parking the mount",
        GoneAction.StopTracking => "stopping tracking",
        _ => "raising an alert"
    };

    /// <summary>
    /// A command from the web pages has set the mount going: tracking turned on, a slew, a move. Once the watchdog has
    /// acted that is the owner's plain wish, as Keep going is, and it arms the watchdog again from now whether or
    /// not using the web pages counts.
    /// </summary>
    public void SetGoing()
    {
        if (!_settings().On) return;
        var now = _ticks();
        Volatile.Write(ref _setGoing, now);
        ArmAgain(now);
    }

    // Only while it has acted and nothing but the pages has been heard since: before it acts, and once a client
    // calls or Keep going is pressed, the pages count or not as the setting says. An unpark does not end it: after
    // the watchdog's own park the owner unparks from the pages, and what they set going afterwards is as much their
    // wish. An unpark by a program is a call of that program, and ends it as that.
    private void ArmAgain(long now)
    {
        var acted = Volatile.Read(ref _actedFor);
        if (acted >= 0 && (Heard(unpark: false) ?? 0) <= acted) Volatile.Write(ref _armedAgain, now);
    }

    /// <summary>The clock timestamp of the last command from the web pages that set the mount going, or 0.</summary>
    public long LastSetGoing => Volatile.Read(ref _setGoing);

    /// <summary>The clock timestamp of the last use of the web pages, or 0.</summary>
    public long LastUiTouch => Volatile.Read(ref _ui);

    /// <summary>
    /// Rule 2 has something to do: the mount is left going and would be parked, or have tracking stopped, when the
    /// clients have been gone long enough. A mount in that state is not closed because its last client was lost.
    /// </summary>
    public bool WouldAct() => Pending(_settings());

    // Rule 2 is on, the mount is left going, and it has not yet acted for the latest sign of a client. A hold does not
    // count: an auto home or a capture ends, and the mount is then still going with nobody there.
    private bool Pending(WatchdogSettings settings) =>
        settings.On && settings.GoneMinutes is not null && _clients.AnyCall && !_target.Parked
        && (_target.Tracking || _target.Moving || _target.Hold != WatchdogHold.None)
        && Reference(settings) is { } reference && reference > Volatile.Read(ref _actedFor);

    /// <summary>What it is doing now, in words, for the log.</summary>
    public string Describe()
    {
        var settings = _settings();
        var (state, hold, _) = Look(settings);
        return state == WatchdogState.Armed ? $"it will {Verb(ActionFor(settings))}" : Why(state, hold);
    }

    // Park only where the user has chosen somewhere to park: a position is saved, or Default is picked by its name.
    // Otherwise tracking is stopped.
    private GoneAction ActionFor(WatchdogSettings settings) =>
        settings.GoneAction == GoneAction.Park && !_target.HasParkPosition && !DefaultPark.Is(settings.ParkName)
            ? GoneAction.StopTracking
            : settings.GoneAction;

    // Where Rule 2 stands. The minutes are the gone-time when armed, and how long ago it acted when it has.
    private (WatchdogState State, WatchdogHold Hold, int Minutes) Look(WatchdogSettings settings)
    {
        if (!settings.On) return (WatchdogState.Off, WatchdogHold.None, 0);
        // Its own park is under way: the mount is slewing, which is not the watchdog armed and waiting.
        if (Acting is not null) return (WatchdogState.Acting, WatchdogHold.None, 0);
        if (_done is { } done && (Reference(settings) ?? 0) <= Volatile.Read(ref _actedFor))
            return (done.What, WatchdogHold.None, (int)((_ticks() - done.At) / _perSecond / 60));
        if (settings.GoneMinutes is not { } gone) return (WatchdogState.MovesOnly, WatchdogHold.None, 0);
        if (!_clients.AnyCall) return (WatchdogState.NoClient, WatchdogHold.None, 0);
        if (_target.Parked) return (WatchdogState.Parked, WatchdogHold.None, 0);
        var hold = _target.Hold;
        if (hold != WatchdogHold.None) return (WatchdogState.Held, hold, 0);
        return _target.Tracking || _target.Moving
            ? (WatchdogState.Armed, WatchdogHold.None, gone)
            : (WatchdogState.NotTracking, WatchdogHold.None, 0);
    }

    private static string Why(WatchdogState state, WatchdogHold hold) => state switch
    {
        WatchdogState.Off => "the watchdog is off",
        WatchdogState.MovesOnly => "the gone-time is off; only MoveAxis is watched",
        WatchdogState.NoClient => "no client has called",
        WatchdogState.Parked => "the mount is parked",
        WatchdogState.NotTracking => "the mount is not tracking or moving",
        WatchdogState.Held => hold switch
        {
            WatchdogHold.AutoHome => "auto home is running",
            WatchdogHold.Gym => "Gym is running",
            WatchdogHold.PecCapture => "a PEC capture is running",
            _ => "a drift alignment is running"
        },
        WatchdogState.Armed => "it is armed",
        WatchdogState.Acting => "it is acting",
        _ => "it has already acted"
    };

    // The newest sign that someone is there, for the log.
    private string LastSign(WatchdogSettings settings)
    {
        if (Reference(settings) is not { } reference) return "none";
        if (_clients.AnyInCall) return "a call that is still running";
        var what =
            reference == _clients.NewestCall
                ? $"a call by {NameOf(_clients.NewestClient)}"
            : reference == Volatile.Read(ref _kept) ? "Keep going"
            : reference == Volatile.Read(ref _unparked) ? "the mount being unparked"
            : reference == Volatile.Read(ref _restarted) ? "the mount being connected, or the computer waking"
            : reference == Volatile.Read(ref _setGoing) ? "a command from the web pages that set the mount going"
            : "a use of the web pages";
        var seconds = (_ticks() - reference) / _perSecond;
        return $"{what}, {(seconds < 60 ? $"{seconds} s" : $"{seconds / 60} min")} ago";
    }

    // Each change of what it is doing, and of its settings, is written once: what is looked for afterwards.
    private void Note(WatchdogSettings settings)
    {
        if (settings.On)
        {
            var action = ActionFor(settings) switch
            {
                GoneAction.Park => $"park at {settings.ParkName ?? "the chosen position"}",
                GoneAction.StopTracking => settings.GoneAction == GoneAction.Park
                    ? "stop tracking (no park position is saved)"
                    : "stop tracking",
                _ => "raise an alert only"
            };
            var line = $"Watchdog: settings: MoveAxis timeout {settings.MoveAxisTimeoutSeconds} s; "
                       + (settings.GoneMinutes is { } gone
                           ? $"gone {gone} min, then {action}; warning {settings.WarnMinutes} min"
                           : "gone-time off")
                       + $"; web pages {(settings.UiCountsAsPresence ? "count" : "do not count")}"
                       + $"; programs {(settings.WatchProcesses ? "watched" : "not watched")}";
            if (line != _notedSettings) _log(line);
            _notedSettings = line;
        }
        else
            _notedSettings = null;

        var (state, hold, _) = Look(settings);
        if (_noted == (state, hold)) return;
        _noted = (state, hold);
        switch (state)
        {
            case WatchdogState.Off:
                _log("Watchdog: off for this mount");
                break;
            case WatchdogState.Held:
                _log($"Watchdog: held off: {Why(state, hold)}");
                break;
            case WatchdogState.Armed:
                _log($"Watchdog: armed: will {Verb(ActionFor(settings))} after {settings.GoneMinutes} min with no client"
                     + $" (last sign: {LastSign(settings)})");
                break;
            case WatchdogState.MovesOnly or WatchdogState.NoClient or WatchdogState.Parked or WatchdogState.NotTracking:
                _log($"Watchdog: not armed: {Why(state, hold)}");
                break;
                // What it did is written when it does it.
        }
    }

    // A mount kept open for Rule 2 with nothing left for it to do is let go: it would be held open for ever.
    private bool LetGo(WatchdogSettings settings)
    {
        if (!_target.HeldOpen || Volatile.Read(ref _closing) != 0 || Pending(settings)) return false;
        lock (_gate)
            if (_acting) return false;
        if (Interlocked.Exchange(ref _closing, 1) != 0) return false;
        _log($"Watchdog: no client is left and nothing is left to do ({Describe()}): the mount is closed");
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
        var (state, hold, minutes) = Look(settings);
        // While it acts there is no countdown and nothing to wait for: the action is the one under way.
        if (state == WatchdogState.Acting)
            return new WatchdogStatus(ago, null, Acting ?? ActionFor(settings), state);
        return new WatchdogStatus(ago, acting, ActionFor(settings), state, hold, minutes,
            state == WatchdogState.Armed && acting is null ? DueWhileQuiet(settings, now) : null);
    }

    // A program that asks every second or so moves the time on with every call: there is none worth giving until it
    // has been quiet this long.
    private const double CallingSeconds = 10;

    private TimeSpan? DueWhileQuiet(WatchdogSettings settings, long now)
    {
        if (_clients.AnyInCall || (_clients.NewestCall is { } call && (now - call) / _perSecond < CallingSeconds))
            return null;
        if (Reference(settings) is not { } reference) return null;
        // A warning not yet given still has to run in full.
        var gone = reference + (long)(settings.GoneMinutes!.Value * 60.0 * _perSecond);
        var due = Volatile.Read(ref _warned)
            ? DueAt(settings, reference)
            : Math.Max(gone, now + (long)(Math.Max(settings.WarnMinutes, 0) * 60.0 * _perSecond));
        return TimeSpan.FromSeconds(Math.Max(0, (due - now) / (double)_perSecond));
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
                ClearWarning("the watchdog is off");
                Note(settings);
                DropExited();
                return;
            }
            var now = _ticks();
            if (settings.WatchProcesses && _processes is not null)
            {
                CheckPrograms();
                // After the check, which has said what there is to say of them.
                DropExited();
            }
            for (var i = 0; i < 2; i++)
                CheckMove((Axis)i, settings, now);
            Note(settings);
            CheckGone(settings, now);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}: {1}", _slot, e.Message);
        }
    }

    // A program that has ended is a client no longer: Windows takes minutes to give up its objects, and until then the
    // mount would be held for nobody. Each is dropped as one whose object has been given up.
    private void DropExited()
    {
        if (_processes is null) return;
        List<long> exited = [];
        foreach (var (client, program) in _clients.Programs())
        {
            // Not while an axis it moved is still being stopped: the stop is finished, and told of, first.
            lock (_gate)
                if (_owners.Any(owner => owner?.Client == client)) continue;
            try
            {
                if (_processes.IsRunning(program)) continue;
            }
            catch (Exception)
            {
                // Any doubt and it stays. The check says what is wrong with the table, where programs are watched.
                continue;
            }
            exited.Add(client);
        }
        // Dropping the last client closes the mount, which would cut off a park or a GoTo that is on its way.
        if (exited.Count == 0 || exited.Count >= _clients.Count && _target.Finishing) return;
        foreach (var client in exited) _target.Release(client);
    }

    // Rule 3: a client whose program has gone is gone, whatever it did last. Its calls no longer count, and an axis
    // it moved is stopped now.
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
        var gone = 0;
        foreach (var program in known.Where(c => c.Identity is not null && _clients.Contains(c.Client)).GroupBy(c => c.Identity!))
        {
            var identity = program.Key;
            foreach (var client in program)
            {
                if (_names.TryAdd(client.Client, identity.Name))
                    _log($"Watchdog: client {client.Client} is {identity.Name} (process {identity.Pid})");
            }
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
            // Read again now that the program is known to have gone: one that disconnected and then exited since
            // the clients were read was closed, and has not crashed. A disconnect is finished before its program
            // can exit, so this read cannot miss it.
            var crashed = 0;
            foreach (var client in program)
            {
                if (_clients.Contains(client.Client))
                {
                    stopping |= ReleaseOwner(client.Client, "exited");
                    crashed++;
                }
                _clients.Forget(client.Client);
            }
            if (crashed == 0) continue;
            gone += crashed;
            // Not one told of already, when a client of its was released.
            if (FirstTold(identity)) exited.Add(identity.Name);
        }
        if (exited.Count == 0) return;
        // One message for the check, so that programs ending together are all named.
        var names = Names(exited.Distinct().ToList());
        Raise(AlertCatalog.WatchdogExited(_slot),
            $"{_slotName()} · {names} exited" + (stopping ? "; the axis it was moving is being stopped" : ""),
            AlertSeverity.Info);
        TellIfLeftGoing(names, stopping, gone);
    }

    // The program doing the work may be the one that has gone, and another that goes on calling keeps Rule 2 from ever
    // acting. Nothing is done to the mount, since the other may be at work: the owner is told, on the phone too.
    // gone is how many connected clients are those of what has ended, which are about to be dropped. When the program
    // was found by the release of a client, that client and any other of the program's still have their calls here:
    // they are not "another program".
    private void TellIfLeftGoing(string names, bool stopping, int gone, ProcessIdentity? lost = null)
    {
        // A move that is being stopped is not the mount left moving.
        var tracking = _target.Tracking;
        if (_target.Parked || !(tracking || (_target.Moving && !stopping))) return;
        var connected = _clients.Snapshot().Where(c => _clients.Contains(c.Client)).ToList();
        var others = connected.Any(c => lost is null || c.Identity != lost);
        // Nobody else is left, and nothing for Rule 2 to do: the session closes the mount, which stops it.
        if (_clients.Count <= gone && !Pending(_settings())) return;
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
                {
                    // A stop of it that is yet to be confirmed ends it, and says what came of it.
                    if (_stopping[(int)axis]) return;
                    if (_owners[(int)axis] == owner) _owners[(int)axis] = null;
                }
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
        && (_target.Tracking || _target.Moving) && _target.Hold == WatchdogHold.None;

    // The newest sign that someone is there: a client's call, the web pages if they count or have armed it again
    // after it acted, the last unpark or wake.
    private long? Reference(WatchdogSettings settings)
    {
        var newest = Math.Max(Heard() ?? 0, Volatile.Read(ref _armedAgain));
        if (settings.UiCountsAsPresence) newest = Math.Max(newest, Volatile.Read(ref _ui));
        return newest > 0 ? newest : null;
    }

    // The newest sign other than a use of the web pages: a client's call, Keep going, the last unpark or wake.
    private long? Heard(bool unpark = true)
    {
        // A call that is still running is a client there, however long it takes.
        if (_clients.AnyInCall) return _ticks();
        var newest = Math.Max(_clients.NewestCall ?? 0, Volatile.Read(ref _restarted));
        if (unpark) newest = Math.Max(newest, Volatile.Read(ref _unparked));
        newest = Math.Max(newest, Volatile.Read(ref _kept));
        return newest > 0 ? newest : null;
    }

    private void CheckGone(WatchdogSettings settings, long now)
    {
        // Its own park is under way: a sign of someone now does not end it, so the warning is not cleared as if it
        // had been heeded. It is cleared when the action is done.
        if (Acting is not null) return;
        if (!Armed(settings) || Reference(settings) is not { } reference)
        {
            ClearWarning(Describe());
            return;
        }
        // Acted for this already, and nothing newer has happened.
        if (reference <= Volatile.Read(ref _actedFor))
        {
            ClearWarning("it has acted");
            return;
        }
        var gone = settings.GoneMinutes!.Value;
        var elapsed = (now - reference) / (double)_perSecond;
        if (elapsed < (gone - Math.Max(settings.WarnMinutes, 0)) * 60.0)
        {
            ClearWarning(LastSign(settings));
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
        var instead = ActionFor(settings) != settings.GoneAction ? " (no park position is saved)" : "";
        var message = $"{_slotName()} will {Verb(ActionFor(settings))} in {left} min{instead}: no client has called for " +
                      $"{(int)(elapsed / 60)} min. {how} to keep it going";
        _log($"Watchdog: warning: {message}; last sign: {LastSign(settings)}");
        try
        {
            _alerts?.Raise(AlertCatalog.WatchdogWarn(_slot), AlertSeverity.Warning, _slot, "Watchdog", message);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Client watchdog {0}: warning: {1}", _slot, e.Message);
        }
    }

    private void ClearWarning(string why)
    {
        lock (_gate)
        {
            if (!_warned) return;
            _warned = false;
        }
        _log($"Watchdog: warning cleared: {why}");
        _alerts?.Resolve(AlertCatalog.WatchdogWarn(_slot));
    }

    private void Act(WatchdogSettings settings, long reference, double elapsed)
    {
        var action = ActionFor(settings);
        lock (_gate)
        {
            if (_acting) return;
            _acting = true;
            _actingAs = action;
        }
        var minutes = (int)(elapsed / 60);
        _log($"Watchdog: acting: {Verb(action)}"
             + (action == GoneAction.Park ? $" at {settings.ParkName ?? "the chosen position"}" : "")
             + $"; no client has called for {minutes} min; last sign: {LastSign(settings)}");
        _ = ActAsync(action, settings.ParkName, reference, minutes, action != settings.GoneAction);
    }

    private async Task ActAsync(GoneAction action, string? parkName, long reference, int minutes, bool instead)
    {
        var name = _slotName();
        var quiet = $"no client has called for {minutes} min" + (instead ? ", and no park position is saved" : "");
        try
        {
            WatchdogState? did = WatchdogState.DidAlert;
            switch (action)
            {
                case GoneAction.AlertOnly:
                    Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · {quiet}, and the mount is still going");
                    break;
                case GoneAction.StopTracking:
                    did = await StopTrackingAsync(name, quiet).ConfigureAwait(false);
                    break;
                default:
                    did = await ParkOrStopAsync(name, quiet, parkName).ConfigureAwait(false);
                    break;
            }
            // Keep going, or a use of the pages, that came while it acted did not end the action: it is acted for
            // too, so that the bar goes on to say what the watchdog did. A park that was stopped is not this.
            Volatile.Write(ref _actedFor, did is null ? reference : Math.Max(reference, SinceActing()));
            if (did is { } done && !_ended)
            {
                _done = new Done(done, _ticks());
                _log("Watchdog: done: " + done switch
                {
                    WatchdogState.DidPark => "parked",
                    WatchdogState.DidStopTracking => "tracking stopped",
                    WatchdogState.DidAlert => "alert raised",
                    _ => "failed"
                });
            }
            ClearWarning("it has acted");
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

    // The newest Keep going or use of the pages, as far as they count: what may have come while it acted.
    private long SinceActing()
    {
        var newest = Math.Max(Volatile.Read(ref _kept), Volatile.Read(ref _armedAgain));
        return _settings().UiCountsAsPresence ? Math.Max(newest, Volatile.Read(ref _ui)) : newest;
    }

    // What came of it, for the state line: tracking stopped, or failed.
    private async Task<WatchdogState> StopTrackingAsync(string name, string quiet)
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
            return WatchdogState.Failed;
        }
        Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · tracking stopped: {quiet}");
        await CloseIfUnusedAsync().ConfigureAwait(false);
        return WatchdogState.DidStopTracking;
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
    // What came of it: parked, failed, or nothing when it was stopped or the mount went.
    private async Task<WatchdogState?> ParkOrStopAsync(string name, string quiet, string? parkName)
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
            if (_ended) return null;
            Volatile.Write(ref _kept, _ticks());
            Raise(AlertCatalog.WatchdogGone(_slot),
                $"{name} · the park was stopped before it finished: {quiet}. The mount is not parked", AlertSeverity.Warning);
            return null;
        }
        catch (Exception e)
        {
            _log($"Watchdog: the park failed: {e.Message}");
            // The mount closed or slept under it: nothing is left to alarm about.
            if (_ended) return null;
        }
        if (parked)
        {
            Raise(AlertCatalog.WatchdogGone(_slot), $"{name} · parked: {quiet}");
            await CloseIfUnusedAsync().ConfigureAwait(false);
            return WatchdogState.DidPark;
        }
        Fail(name, "could not park", quiet);
        return WatchdogState.Failed;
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
        _log($"Watchdog: stopping axis {(int)axis + 1}: {NameOf(owner.Client)} {why}");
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
