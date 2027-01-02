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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;

using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// One slot (spec section 5): who is connected, and the mount while anyone is. Connections and disconnections
/// are carried out one at a time, in the order asked.
/// </summary>
public sealed class MountSession(int slot, SessionServices services) : IDisposable
{
    private long _stops;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    private readonly ConnectionRegistry _clients = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, int> _pending = [];
    private Task _last = Task.CompletedTask;
    private volatile MountConnection? _connection;
    private volatile bool _opening;
    private bool _disposed;
    private volatile string? _held;
    private volatile bool _lostToFault;
    // The ticks of the time connected, or 0.
    private long _connectedSince;
    // How many times the computer has been about to sleep.
    private int _sleeps;

    public int Slot => slot;

    /// <summary>The transform that gives a star's apparent place.</summary>
    public GS.Mounts.Core.Astronomy.ICelestialTransform Celestial => services.Celestial;

    /// <summary>The slot's clock, for stamping the time a request arrived.</summary>
    public GS.Mounts.Abstractions.Timing.IMountClock Clock => services.Clock;

    private PerformanceFigures? _performance;

    /// <summary>The slot's performance figures, as the <c>gs.*</c> actions give them.</summary>
    public PerformanceFigures Performance
    {
        get
        {
            lock (_gate) return _performance ??= new PerformanceFigures(this, services.Process);
        }
    }

    private Infrastructure.Health.MountHealthService? _health;

    /// <summary>The slot's health, found each second from the first time it is asked for.</summary>
    public Abstractions.Health.IMountHealthService Health
    {
        get
        {
            lock (_gate)
            {
                if (_health is null)
                {
                    _health = new Infrastructure.Health.MountHealthService(
                        slot, () => LocalServer.Health.SlotHealthSource.Read(this, services), services.Time,
                        services.HealthText,
                        change => services.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Server,
                            MonitorType.Information, slot, change, "Health"),
                        services.Episodes);
                    if (!_disposed) _health.Start();
                }
                return _health;
            }
        }
    }

    /// <summary>What the slot's health did since it was last cleared, or null if nothing did.</summary>
    public Abstractions.Health.HealthEpisodes? Episodes => services.Episodes?.Of(slot);

    /// <summary>Clears the record of what the slot's health did, for every viewer.</summary>
    public void ClearEpisodes() => services.Episodes?.Clear(slot);

    /// <summary>The slot's alerts still open, warnings and worse.</summary>
    public int OpenAlerts => services.Alerts?.All()
        .Count(a => a.Slot == slot && a.Open && a.Severity >= AlertSeverity.Warning) ?? 0;

    /// <summary>PHD2's guide steps, for the slot's pulse chart.</summary>
    public PhdFeed Phd { get; } = new(services.Time);

    private PecEngine? _pec;

    /// <summary>The slot's software periodic error correction, started the first time it is asked for.</summary>
    public PecEngine Pec
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _pec ??= new PecEngine(slot, services, this);
            }
        }
    }

    private DriftAlignService? _drift;

    /// <summary>The slot's drift alignment, made the first time it is asked for.</summary>
    public DriftAlignService Drift
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_drift is not null) return _drift;
                _drift = new DriftAlignService(
                    slot, () => services.Settings.GetSlot(slot).Polar.Drift, new SessionDriftMount(
                        this, az => services.Sites.HorizonAltitude(services.Settings.GetSlot(slot).Site, az)),
                    services.ConnectPhd ?? ConnectPhd2, services.Monitor, services.Time, note: new DecModeFile(
                        services.DriftFolder is { } folder ? Path.Combine(folder, $"dec-mode{slot}.txt") : null));
                // What the drift alignment learns goes to the pointing model, while there is one (spec section 6.5).
                _drift.ReferenceMeasured += DriftMeasured;
                _drift.PoleAdjusted += PoleAdjusted;
                // A site saved while the stage ran was kept from the mount until now.
                _drift.Ended += ApplyToMount;
                return _drift;
            }
        }
    }

    /// <summary>What whoever wants the mount is told while Gym has it.</summary>
    internal const string GymIsRunning = "Gym is running";

    private GymService? _gym;

    /// <summary>The slot's Gym, made the first time it is asked for.</summary>
    public GymService Gym
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _gym ??= new GymService(slot, () => services.Settings.GetSlot(slot),
                    new SessionGymMount(this, services), new GymFiles(services.GymFolder, slot, services.Monitor),
                    range => services.Settings.UpdateSlot(slot, s => s with { Gym = s.Gym with { Range = range } }),
                    services.Monitor, services.Time, services.GymTimes);
            }
        }
    }

    /// <summary>A run of Gym is on: nothing else may use the mount.</summary>
    public bool GymRunning => Volatile.Read(ref _gym)?.Running == true;

    /// <summary>For what would use the mount without asking the pointing layer, whose hold does not reach it.</summary>
    /// <exception cref="InvalidOperationException">Gym is running.</exception>
    public void RequireNoGym()
    {
        if (GymRunning) throw new InvalidOperationException(GymIsRunning);
    }

    /// <summary>The options in force, or null while what is saved waits to be taken up, or with no mount.</summary>
    internal PointingOptions? OptionsInForce => _connection?.InForce();

    internal void DriftMeasured(DriftReading reading) => ActiveOrNull?.PointingModel?.SetDriftReference(
        reading.Stage.ToString(),
        new PointingModel.Models.DriftReference(
            reading.HourAngleRadians, reading.SlopeArcsecondsPerMinute, reading.SlopeStandardError,
            reading.RefractionRateArcsecondsPerMinute));

    internal void PoleAdjusted() => ActiveOrNull?.PointingModel?.PoleAdjusted();

    // PHD2's event server for the instance, which listens on 4400 + instance - 1.
    private static async Task<Infrastructure.Phd.IPhdGuide> ConnectPhd2(
        Abstractions.Settings.DriftSettings drift, CancellationToken token) =>
        await Infrastructure.Phd.Phd2Client.ConnectAsync(drift.Phd2Host, 4400 + drift.Phd2Instance - 1, null, token)
            .ConfigureAwait(false);

    /// <summary>
    /// The mount went, or would not come, because something failed: its link was lost, a connection attempt failed,
    /// or it could not be reconnected after sleep. Over once a connection succeeds or the owner disconnects.
    /// </summary>
    public bool LostToFault => _lostToFault;

    /// <summary>
    /// The mount was parked when the present connection was made, so its step count, and with it a PEC curve's worm
    /// phase, carries on from the last session.
    /// </summary>
    public bool ConnectedAtPark { get; private set; }

    /// <summary>When the present connection was made, or null.</summary>
    public DateTime? ConnectedSinceUtc =>
        Interlocked.Read(ref _connectedSince) is var ticks and > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>Commands are refused while the computer sleeps or the server is ending.</summary>
    public bool IsSuspended => _held is not null;

    /// <summary>The mount has been connected: its link opened for the first client.</summary>
    public event Action<int>? MountConnected;

    public int ClientCount => _clients.Count;

    /// <summary>When each client last called, for the watchdog.</summary>
    public ConnectionRegistry Clients => _clients;

    private ClientWatchdog? _watchdog;

    /// <summary>The watchdog of the connected mount, or null while there is none.</summary>
    public ClientWatchdog? Watchdog => Volatile.Read(ref _watchdog);

    /// <summary>A PEC capture is gathering.</summary>
    public bool PecCapturing
    {
        get
        {
            PecEngine? pec;
            lock (_gate) pec = _pec;
            return pec?.IsCapturing ?? false;
        }
    }

    /// <summary>Connected COM clients, whose ids count up from one; the pages' own is not among them.</summary>
    public int ComClientCount => _clients.ComCount;

    /// <summary>The connected mount, or null. For readers that must not fail as a slot closes.</summary>
    public ActiveMount? ActiveOrNull => _connection?.Mount;

    /// <summary>The computer is about to sleep: stop the mount and take no commands until woken.</summary>
    public void Suspend()
    {
        Interlocked.Increment(ref _sleeps);
        _held = $"{SlotLabel.ChooserName(slot)} takes no commands while the computer sleeps";
        // So that a run says it ended by this, and not by the stop below. It too stops the mount first.
        Volatile.Read(ref _gym)?.End(GymEnd.Slept);
        if (_connection is not { } connection) return;
        try
        {
            // The mount first: ending an exposure sequence waits for answers.
            connection.Mount.Layer.EmergencyStop();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Stopping before sleep: {e.Message}");
        }
        try
        {
            // An exposure sequence does not carry on through a sleep.
            connection.Mount.Snap?.StopAll();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Stopping snap before sleep: {e.Message}");
        }
        try
        {
            // Stops are only queued: an answer to a later request shows that they have gone.
            ((IAxisActuator)connection.Mount.Driver).GetAxisStatus(Axis.Axis1);
            connection.Mount.State.Refresh();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Stopping before sleep: {e.Message}");
        }
    }

    /// <summary>
    /// The computer has woken: reconnect, keeping the clients, then take commands again. Tracking stays off until
    /// a client asks for it.
    /// </summary>
    public Task ResumeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return Task.CompletedTask;
            // Counted now: a sleep that begins while this waits its turn is not this wake's to release.
            var woken = Volatile.Read(ref _sleeps);
            return _last = _last.ContinueWith(_ =>
            {
                // Windows may say it twice, and a mount already taken up again is left alone.
                if (_held is null) return;
                try
                {
                    if (_connection is null) return;
                    Close(announce: false);
                    OpenConnection();
                    Log("Reconnected after sleep");
                    // Every timer starts again from the wake, not from before the sleep.
                    _watchdog?.Restart();
                    services.Alerts?.Note(AlertCatalog.Woke(slot), AlertSeverity.Info, slot, "Link",
                        $"{SlotLabel.ChooserName(slot)} reconnected after sleep");
                }
                catch (Exception e)
                {
                    _clients.Clear();
                    _lostToFault = true;
                    var failed = $"{SlotLabel.ChooserName(slot)} could not reconnect after sleep: {e.Message}";
                    if (services.Alerts is { } alerts)
                        alerts.Raise(AlertCatalog.Connect(slot), AlertSeverity.Error, slot, "Link", failed);
                    else Log(MonitorType.Error, failed);
                    Announce(MountAnnouncement.Disconnected);
                }
                finally
                {
                    // A sleep that began meanwhile holds the slot until its own wake.
                    if (Volatile.Read(ref _sleeps) == woken) _held = null;
                }
            }, CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    /// <summary>
    /// The process is ending: the link stops the mount itself, within the deadline, even if an exchange is stuck.
    /// </summary>
    public void EmergencyShutdown(TimeSpan deadline)
    {
        _held = $"{SlotLabel.ChooserName(slot)} takes no commands: the server is ending";
        if (_connection is not { } connection) return;
        var driver = connection.Mount.Driver;
        connection.Mount.Link.EmergencyShutdown(() =>
        {
            driver.EmergencyStopAll();
            // After the stops: a camera's shutter is not left open either.
            (driver as ISnapPorts)?.ReleaseSnapPorts();
        }, deadline);
    }

    private void OpenConnection()
    {
        // Set before the settings are read: a change is then either read here or refused.
        _opening = true;
        try
        {
            var opened = MountConnection.Open(slot, services, Lost, OnPool);
            // Before the connection is seen, so that PEC never reads the last connection's answer for this one.
            ConnectedAtPark = opened.Mount.Layer.AtPark;
            // Also before it is seen: a curve is never held against what the last connection's step count counted from.
            StartStepCount(ConnectedAtPark);
            // A program that reaches the driver's own API is held to what the hand control is.
            if (opened.Mount.Driver is IPPec own) own.ClientSwitchingOn = RequireNoSoftwarePec;
            _connection = opened;
        }
        finally
        {
            _opening = false;
        }
        _lostToFault = false;
        StartWatchdog(_connection.Mount);
        Interlocked.Exchange(ref _connectedSince, services.Time.GetUtcNow().UtcDateTime.Ticks);
        // After the position set at connect, which is not a count moved from under the worm.
        WatchStepCount(_connection.Mount);
        // Whatever was saved while the mount was opening.
        _connection.Apply();
        // Started now, and not when its tab is first drawn, so that a curve can play by itself on connecting.
        if (services.Settings.GetSlot(slot).ShowPecTab) _ = Pec;
    }

    private readonly Lock _stepGate = new();
    private Task _stepCountSaved = Task.CompletedTask;
    private int _stepCountJumps;
    // What the step count stopped counting from during the present connection, its unparked start included. What
    // ended each is saved with the slot's settings (PecSettings.LineagesEnded), where it lasts; this says only which
    // of them ended now and not at some earlier connection, which the words for a curve out of step tell apart.
    private readonly Lock _endedGate = new();
    private readonly List<string> _endedNow = [];

    // What the step count counts from (PecSettings.Lineage), how far syncs have moved it (PecSettings.StepOffset) and
    // what ended each thing it counted from before (PecSettings.LineagesEnded) are kept here, and not by the PEC
    // engine, so that nothing is missed while PEC is not running: with its tab off there may be no engine. These are
    // all that renew the lineage: a connection that is not parked, an auto home, a ReSync, and a jump of the position
    // that no write of the count explains.

    // Not parked, the step count may have started afresh: it counts from something new until an auto home, and the
    // connection is noted as what ended the count there was, for good. A slot that has no lineage yet is given one, so
    // that no curve is made without one to compare. Saved here, on the thread that connects: nothing waits on it, and
    // the connection is not seen until it is made.
    private void StartStepCount(bool atPark)
    {
        if (!atPark) GymMapMayBeOff(GymMapDoubt.NotParked);
        Task saved;
        lock (_stepGate) saved = _stepCountSaved;
        // What the last connection left to be saved comes first.
        saved.Wait(TimeSpan.FromSeconds(5));
        // What ended during the last connection ended at an earlier one, to this.
        lock (_endedGate) _endedNow.Clear();
        try
        {
            if (atPark && services.Settings.GetSlot(slot).Pec.Lineage.Length != 0) return;
            services.Settings.UpdateSlot(slot, s => s with { Pec = Renewed(s, PecLineageEnding.NotParked) });
        }
        catch (Exception e)
        {
            Log(MonitorType.Warning, $"PEC: a change to the step count could not be kept: {e.Message}");
        }
    }

    // PEC works the worm's phase out from the step count, which a sync rewrites without the worm moving.
    private void WatchStepCount(ActiveMount mount)
    {
        var layer = mount.Layer;
        var shifted = new double[2];
        layer.CounterWritten += (_, write) =>
        {
            bool far;
            lock (shifted)
            {
                // Many small syncs the same way come to as much as a large one.
                ref var sum = ref shifted[(int)write.Axis];
                sum += (write.StepsAfter - write.StepsBefore) * 360.0 / ((IAxisActuator)mount.Driver).StepsPerRevolution(write.Axis);
                far = Math.Abs(sum) > 1;
                if (far) sum = 0;
            }
            if (far) GymMapMayBeOff(GymMapDoubt.Synced);
            if (write.Axis == Core.Domain.Axis.Axis1)
                SaveStepCount(s => s.Pec with { StepOffset = s.Pec.StepOffset + write.StepsAfter - write.StepsBefore });
        };
        // An auto home sets the count afresh, from the home sensor: it now counts from the sensor's place.
        layer.AutoHomeCompleted += (_, _) =>
        {
            GymMapMayBeOff(GymMapDoubt.AutoHome);
            var before = "";
            SaveStepCount(s =>
            {
                before = s.Pec.Lineage;
                // An auto home after an auto home leaves the count counting from the sensor, as it did.
                return CountingFrom(s, PecEngine.SensorPlace(s), PecLineageEnding.AutoHome);
            }, saved =>
            {
                if (saved.Lineage != before)
                    Log("PEC: auto home set the step count from the home sensor; curves made after an auto home are in step again");
            });
        };
        // A ReSync sets the count to Home's or a park position's, as if the mount had started there.
        layer.ReSynced += (_, _) => SaveStepCount(
            s => Renewed(s, PecLineageEnding.ReSync),
            _ => Log(MonitorType.Warning,
                "PEC: ReSync set the step count afresh; curves made before it are out of step with the worm"));
        // The position jumped and stayed, with no write of the count through the server to explain it: the controller's
        // count started again under the connection, as after a loss of power that the link got over by itself, or
        // something else wrote it. It no longer runs on from what it was, as after a ReSync. The server's own writes
        // are not told of as jumps. A jump of either axis counts: what set one count afresh may have moved the other by
        // less than a jump is known by. Raised on the thread that read the position, where nothing is waited for.
        mount.State.PositionJumped += (_, _) =>
        {
            // Counted before the position that shows the jump is given out, for the PEC engine to see no later than it.
            Interlocked.Increment(ref _stepCountJumps);
            GymMapMayBeOff(GymMapDoubt.Jumped);
            SaveStepCount(
                s => Renewed(s, PecLineageEnding.Jumped),
                _ => Log(MonitorType.Warning,
                    "PEC: the mount's position jumped with no write of the step count by the server; the count is " +
                    "taken to have started afresh, and curves made before it are out of step with the worm"));
        };
    }

    private Task _gymMapSaved = Task.CompletedTask;

    // Gym's map of the main gears counts from the same place, and doubts itself for the same reasons. Written one after
    // another on a thread of its own: whoever tells of it may hold what the disk would keep waiting.
    private void GymMapMayBeOff(GymMapDoubt why)
    {
        lock (_stepGate)
            _gymMapSaved = _gymMapSaved.ContinueWith(_ =>
            {
                try
                {
                    Gym.MapMayBeOff(why);
                }
                catch (Exception e)
                {
                    Log(MonitorType.Warning, $"Gym: the map could not be told of {why}: {e.Message}");
                }
            }, TaskScheduler.Default);
    }

    // A step count that starts afresh, with what made it do so noted against what it counted from until now.
    private PecSettings Renewed(SlotSettings s, PecLineageEnding why) => CountingFrom(s, PecEngine.NewRun(), why);

    // The reason is saved with the new lineage, in the one save, so that whoever finds a curve of the old one out of
    // step finds the reason with it. That it ended during this connection is noted before the save can be read.
    private PecSettings CountingFrom(SlotSettings s, string lineage, PecLineageEnding why)
    {
        var ended = s.Pec.Lineage;
        if (ended.Length != 0 && ended != lineage)
        {
            lock (_endedGate)
            {
                _endedNow.Remove(ended);
                _endedNow.Add(ended);
                // No more than are saved: of anything older the reason is forgotten too.
                if (_endedNow.Count > PecSettings.MostLineagesEnded) _endedNow.RemoveAt(0);
            }
        }
        return s.Pec.CountingFrom(lineage, why);
    }

    /// <summary>
    /// The step count stopped counting from this during the present connection, or as it was made: what is saved of
    /// why (<see cref="PecSettings.EndedBy"/>) is then of this connection, and not of an earlier one.
    /// </summary>
    internal bool LineageEndedNow(string lineage)
    {
        lock (_endedGate) return _endedNow.Contains(lineage);
    }

    /// <summary>
    /// How often the position has jumped with no write of the step count to explain it, on any connection: the PEC
    /// engine ends what it is making or playing when it sees one more.
    /// </summary>
    internal int StepCountJumps => Volatile.Read(ref _stepCountJumps);

    /// <summary>Every write of the step count heard of so far has had its lineage or offset saved.</summary>
    internal bool StepCountSaved
    {
        get { lock (_stepGate) return _stepCountSaved.IsCompleted; }
    }

    // Saved off the writing thread, which may hold the layer's locks, and in the order the counts were written.
    private void SaveStepCount(Func<SlotSettings, PecSettings> change, Action<PecSettings>? then = null)
    {
        lock (_stepGate)
            _stepCountSaved = _stepCountSaved.ContinueWith(_ =>
            {
                try
                {
                    var saved = services.Settings.UpdateSlot(slot, s => s with { Pec = change(s) });
                    then?.Invoke(saved.Pec);
                }
                catch (Exception e)
                {
                    Log(MonitorType.Warning, $"PEC: a change to the step count could not be kept: {e.Message}");
                }
            }, TaskScheduler.Default);
    }

    // The settings that say whether calls are recorded, and whether the programs behind them are looked up.
    private void WatchClients(WatchdogSettings watchdog)
    {
        _clients.Enabled = watchdog.On;
        // Not while the mount is closed: nothing is watching then.
        _clients.WatchProcesses = watchdog.On && watchdog.WatchProcesses && _connection is not null;
    }

    /// <summary>
    /// The watchdog's hands on a mount. A park position is looked up when it is to park: a saved one as it is saved
    /// then, and Default where it is for the mount.
    /// </summary>
    internal WatchdogTarget WatchdogTargetOf(ActiveMount mount) => new(this, mount,
        name => DefaultPark.Find(services.Settings.GetSlot(slot).Park, name, mount.Layer.UsualParkPosition));

    // Watching the clients of a mount for as long as it is connected (docs/specs/client-watchdog.md).
    private void StartWatchdog(ActiveMount mount)
    {
        // Also after a wake, which opens the mount again without a client asking.
        WatchClients(services.Settings.GetSlot(slot).Watchdog);
        var watchdog = new ClientWatchdog(slot, WatchdogTargetOf(mount), _clients,
            () => services.Settings.GetSlot(slot).Watchdog, services.Clock.GetTimestamp,
            services.Clock.TimestampFrequency, services.Alerts, message => Log(message),
            () => SlotLabel.ChooserName(slot), processes: services.Processes);
        // Unparked by anyone: the time before it acts starts again.
        mount.Layer.ParkedChanged += (_, parked) =>
        {
            if (!parked) watchdog.Unparked();
        };
        // Whoever called before the mount was opened has not been silent since.
        watchdog.Restart();
        Volatile.Write(ref _watchdog, watchdog);
        watchdog.Start();
    }

    /// <summary>The mount is connected.</summary>
    public bool IsOpen => _connection is not null;

    /// <summary>The mount is connected or connecting, so its connection settings must not change.</summary>
    public bool IsRunning => _opening || _connection is not null;

    /// <summary>Takes up saved settings that can change under a connected mount.</summary>
    public void ApplySettings()
    {
        // First, whatever becomes of the rest. It waits for no lock of the pushes, which may be held by this save.
        SitePushes.ForgetIfEnded();
        var settings = services.Settings.GetSlot(slot);
        WatchClients(settings.Watchdog);
        // Before the mount has them: a run that they end is not to make another move by them. Neither is waited for.
        if (Volatile.Read(ref _gym) is { } gym)
        {
            if (settings.ShowGymTab) gym.SettingsSaved();
            else if (gym.Running) Task.Run(() => gym.End(GymEnd.TabOff));
        }
        ApplyToMount();
        // PEC switched off stops a curve playing; nothing else can then switch it off. Not waited for here.
        PecEngine? pec;
        lock (_gate) pec = _pec;
        if (!settings.ShowPecTab) pec?.TabSwitchedOff();
    }

    // The drift alignment works its star out from the site, so the mount's is not changed under a running stage,
    // whoever saved another: a linked site edited on the Sites page is not this mount's alone to refuse. It is taken up
    // when the stage has ended; everything else is taken up now.
    private void ApplyToMount() => _connection?.Apply(keepSite: DriftRunning);

    private SitePushes? _sitePushes;

    /// <summary>The sites that clients write, and the latest of them that still stands.</summary>
    // Made when first asked for, without a lock. What it is given waits for no lock of this session: the layer's fields
    // are read as they are, and the drift alignment's own lock is held only to look at its state.
    public SitePushes SitePushes => LazyInitializer.EnsureInitialized(ref _sitePushes, () => new SitePushes(
        services, slot, () => ActiveOrNull?.Layer.Slewing == true, () => DriftRunning, Parked));

    // A connected mount knows whether it is parked; one that is not stands as it was left.
    private bool Parked(SlotSettings saved) => ActiveOrNull is { } mount
        ? mount.Layer.AtPark
        : saved.Park.AtPark && !DriverStartsAtHome(saved.DriverId);

    /// <summary>The mount's own PPEC is not switched on or trained under a curve of the server's.</summary>
    public void RequireNoSoftwarePec()
    {
        PecEngine? pec;
        lock (_gate) pec = _pec;
        if (pec is not null && (pec.IsPlaying || pec.IsCapturing))
            throw new InvalidOperationException("Stop PEC playback or capture first: the mount's PPEC would correct the same error twice");
    }

    /// <summary>A guide pulse is being carried out.</summary>
    public bool IsPulseGuiding => _connection?.Mount.Layer.IsPulseGuiding ?? false;

    /// <summary>The connected mount.</summary>
    /// <exception cref="MountNotConnectedException">No client is connected.</exception>
    public ActiveMount Mount => _connection?.Mount
                                ?? throw new MountNotConnectedException($"{SlotLabel.ChooserName(slot)} is not connected");

    /// <summary>Says something about this mount, if its voice and that area are on.</summary>
    public void Announce(MountAnnouncement what, string? detail = null) => services.Voice?.Say(slot, what, detail);

    /// <summary>This client is connected, and the mount with it.</summary>
    /// <summary>
    /// The slot's mount is switched on afresh at each connection and stands at home, whatever was saved of its being
    /// parked: a simulated one.
    /// </summary>
    public bool StartsAtHome => DriverStartsAtHome(services.Settings.GetSlot(slot).DriverId);

    private bool DriverStartsAtHome(string? driverId) =>
        services.Drivers.FirstOrDefault(d => d.DriverId == driverId)?.StartsAtHome == true;

    /// <summary>Whether the client's connection is open.</summary>
    /// <param name="client">The client.</param>
    public bool IsConnected(long client) => _connection is not null && _clients.Contains(client);

    /// <summary>A connection or disconnection this client asked for has not finished.</summary>
    public bool IsConnecting(long client)
    {
        lock (_gate) return _pending.ContainsKey(client);
    }

    /// <summary>Connects a client, opening the mount if it is the first, and waits for it.</summary>
    /// <summary>The client that last connected or disconnected: whose doing the mount opening or closing is.</summary>
    public long ActingClient { get; private set; }

    public void Connect(long client, ProcessIdentity? program = null) => Wait(ConnectAsync(client, program), "connect");

    /// <summary>The same without waiting.</summary>
    public Task ConnectAsync(long client, ProcessIdentity? program = null) => Enqueue(client, () =>
    {
        ActingClient = client;
        WatchClients(services.Settings.GetSlot(slot).Watchdog);
        if (_connection is null)
        {
            try
            {
                OpenConnection();
            }
            catch (Exception e)
            {
                _lostToFault = true;
                services.Alerts?.Raise(AlertCatalog.Connect(slot), AlertSeverity.Error, slot, "Link",
                    $"{SlotLabel.ChooserName(slot)} could not connect: {e.Message}");
                throw;
            }
            services.Alerts?.Resolve(AlertCatalog.Connect(slot));
            services.Alerts?.Resolve(AlertCatalog.Link(slot));
            Log($"Connected {Mount.Driver.Metadata.DisplayName}");
            Announce(MountAnnouncement.Connected);
            _clients.Add(client, program);
            MountConnected?.Invoke(slot);
            return;
        }
        _clients.Add(client, program);
    });

    /// <summary>Disconnects a client, closing the mount if it was the last, and waits for it.</summary>
    public void Disconnect(long client) => Wait(DisconnectAsync(client), "disconnect");

    /// <summary>The same without waiting.</summary>
    public Task DisconnectAsync(long client) => DisconnectAsync(client, lost: false);

    // A client that is lost, not one that disconnected, does not close a mount the watchdog is yet to deal with:
    // a crash is not a disconnect, and Rule 2 parks it after the gone-time.
    private Task DisconnectAsync(long client, bool lost) => Enqueue(client, () =>
    {
        // Gone already, when its program ended or it disconnected: Windows gives the object up only later. Letting go
        // of it was a call, which is not to leave it listed.
        if (lost && !_clients.Contains(client))
        {
            _clients.Forget(client);
            return;
        }
        // Before it is forgotten: whatever axis it was moving is stopped now, not at a timeout.
        // A lost client may be one whose program has exited: the watchdog says so now, while it still knows it.
        if (lost) _watchdog?.ClientLost(client);
        else _watchdog?.ClientGone(client);
        ActingClient = client;
        _clients.Remove(client);
        // The owner has done with it: no longer a fault but a choice.
        if (Web.MountPanel.IsUi(client)) _lostToFault = false;
        if (_clients.Count != 0)
        {
            if (lost) Log($"Client {client} was lost: {_clients.Count} still connected");
            return;
        }
        if (lost)
        {
            if (KeepForWatchdog())
            {
                Log($"Client {client} was lost with the mount still going: left open for the watchdog ({WatchdogSays()})");
                return;
            }
            Log($"Client {client} was lost: closing the mount, as the watchdog has nothing to do ({WatchdogSays()})");
        }
        Close();
    });

    // True if Rule 2 has something to do. A watchdog that cannot say is taken to have none, and the mount closes.
    private bool KeepForWatchdog()
    {
        try
        {
            if (_watchdog?.WouldAct() != true) return false;
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Could not tell whether the watchdog has work: {e.Message}");
            return false;
        }
        _keptForWatchdog = true;
        return true;
    }

    private volatile bool _keptForWatchdog;

    private string WatchdogSays()
    {
        try
        {
            return _watchdog?.Describe() ?? "there is no watchdog";
        }
        catch (Exception e)
        {
            return $"it cannot say: {e.Message}";
        }
    }

    /// <summary>What the slot's drift alignment is doing, or null if none has been asked for.</summary>
    public DriftPhase? DriftPhaseNow => Volatile.Read(ref _drift)?.Read().Phase;

    /// <summary>A drift alignment stage is running: it must not have the mount turned or tracking changed under it.</summary>
    public bool DriftRunning => Volatile.Read(ref _drift)?.Read().Running == true;

    /// <summary>The user has saved a park position for the slot. The built-in Default is not one.</summary>
    public bool ParkPositionSaved => services.Settings.GetSlot(slot).Park.Positions.Count > 0;

    /// <summary>The mount is open with no client, for the watchdog to park. It closes it when it has nothing to do.</summary>
    public bool KeptForWatchdog => _keptForWatchdog && _clients.Count == 0;

    /// <summary>Closes the given mount if no client is connected to it: it is the one open, and nobody wants it.</summary>
    public Task CloseIfUnusedAsync(ActiveMount mount) => Enqueue(0, () =>
    {
        if (_clients.Count != 0 || !ReferenceEquals(_connection?.Mount, mount)) return;
        Log("Closed: nobody is connected and the watchdog has dealt with the mount");
        Close();
    });

    /// <summary>
    /// A client has gone without disconnecting: its object was given up, or its program has ended. Does not wait, as
    /// it is called from a finalizer.
    /// </summary>
    public void Release(long client)
    {
        // Held across both, as an exception on the finalizer thread would end the process.
        lock (_gate)
        {
            if (!_disposed) DisconnectAsync(client, lost: true);
        }
    }

    /// <summary>Gives the mount a command, then measures it so that the effect can be read at once.</summary>
    public void Command(Action<PointingLayer> command) => Command(layer =>
    {
        command(layer);
        return true;
    });

    /// <summary>The same for a command with a result.</summary>
    public T Command<T>(Func<PointingLayer, T> command)
    {
        var mount = Mount;
        RequireNotHeld();
        try
        {
            var result = command(mount.Layer);
            // Sleep or shutdown may have begun while the command was on its way, after the mount was stopped.
            if (_held is not null) mount.Layer.EmergencyStop();
            return result;
        }
        finally
        {
            mount.State.Refresh();
        }
    }

    /// <summary>For what reaches the mount without going through <see cref="Command(Action{PointingLayer})"/>.</summary>
    /// <exception cref="MountSuspendedException">The slot is taking no commands.</exception>
    public void RequireNotHeld()
    {
        if (_held is { } reason) throw new MountSuspendedException(reason);
    }

    /// <summary>
    /// A look ahead at a slew that <see cref="Command(Action{PointingLayer})"/> would make: while the slot is taking no
    /// commands it would be refused, for the reason given here.
    /// </summary>
    /// <param name="preview">Asks the pointing layer.</param>
    public SlewPreview PreviewSlew(Func<SlewPreview> preview) =>
        _held is { } reason ? SlewPreview.Refused(reason) : preview();

    /// <summary>Stops the mount at once, if there is one.</summary>
    public void EmergencyStop()
    {
        NoteStop();
        if (_connection is not { } connection) return;
        connection.Mount.Layer.EmergencyStop();
        connection.Mount.State.Refresh();
    }

    /// <summary>The stops commanded so far.</summary>
    public long Stops => Interlocked.Read(ref _stops);

    /// <summary>A stop is about to be commanded: what was asked for before it must not follow it.</summary>
    public void NoteStop() => Interlocked.Increment(ref _stops);

    /// <summary>Disconnects everyone and closes the mount.</summary>
    public void Dispose()
    {
        Task closing;
        PecEngine? pec;
        DriftAlignService? drift;
        GymService? gym;
        Infrastructure.Health.MountHealthService? health;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            (pec, health, drift, gym) = (_pec, _health, _drift, _gym);
        }
        // First, as it may have the mount moving.
        gym?.Dispose();
        // PHD2's declination guide mode is put back before the mount is closed.
        drift?.Dispose();
        // Outside the gate: the PEC engine saves settings under its own lock, and saving ends in a call that wants
        // this one, so disposing it while holding the gate could wait for ever.
        pec?.Dispose();
        // Outside the gate too, for the same reason.
        SitePushes.Dispose();
        Phd.Dispose();
        health?.Dispose();
        lock (_gate)
        {
            closing = _last = _last.ContinueWith(_ =>
            {
                _clients.Clear();
                Close();
            }, CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
        }
        closing.Wait(ConnectTimeout);
        // A step count changed as the mount closed, or just before, is written before the program may end.
        Task counted;
        lock (_stepGate) counted = _stepCountSaved;
        counted.Wait(TimeSpan.FromSeconds(5));
    }

    // What the link's news starts runs on pool threads, away from the link's own.
    private int _linkWork;

    /// <summary>
    /// How much of what the link's news started has not finished. The link's thread starts it, so once the link is
    /// closed nothing more begins: the tests wait for none, where there is nothing else to wait for.
    /// </summary>
    internal int LinkWorkUnderWay => Volatile.Read(ref _linkWork);

    private void OnPool(Action work)
    {
        Interlocked.Increment(ref _linkWork);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                work();
            }
            finally
            {
                Interlocked.Decrement(ref _linkWork);
            }
        });
    }

    // The link could not reopen: the slot is disconnected and clients find it so.
    private void Lost(MountConnection connection)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _last = _last.ContinueWith(_ =>
            {
                if (_connection != connection) return;
                _lostToFault = true;
                _clients.Clear();
                Close();
            }, CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    // Not announced when the mount is to be opened again at once.
    private void Close(bool announce = true)
    {
        if (_connection is not { } connection) return;
        Interlocked.Exchange(ref _watchdog, null)?.Dispose();
        _connection = null;
        // Nothing is watching, so nothing is looked up.
        _clients.WatchProcesses = false;
        // A mount opened again starts with no history. After a sleep the clients are kept, and so is theirs.
        if (announce)
        {
            _clients.Reset();
            _keptForWatchdog = false;
        }
        Interlocked.Exchange(ref _connectedSince, 0);
        connection.Dispose();
        Log("Disconnected");
        if (announce) Announce(MountAnnouncement.Disconnected);
    }

    private Task Enqueue(long client, Action work)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _pending[client] = _pending.GetValueOrDefault(client) + 1;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _last = _last.ContinueWith(_ =>
            {
                // Handed over and not thrown on: a debugger stops the whole server at one that leaves our own code, as
                // if it had crashed.
                Exception? failed = null;
                try
                {
                    work();
                }
                catch (Exception e)
                {
                    failed = e;
                }
                // Before the task completes, so that whoever waited for it no longer sees it pending.
                lock (_gate)
                {
                    if (--_pending[client] == 0) _pending.Remove(client);
                }
                if (failed is null) done.SetResult();
                else done.SetException(failed);
            }, CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
            return done.Task;
        }
    }

    private void Wait(Task task, string what)
    {
        // WaitAny does not throw, so that the failure can be rethrown as itself.
        if (Task.WaitAny([task], ConnectTimeout) < 0)
            throw new TimeoutException($"{SlotLabel.ChooserName(slot)} did not {what} in time");
        task.GetAwaiter().GetResult();
    }

    private void Log(string message) => Log(MonitorType.Information, message);

    private void Log(MonitorType type, string message) =>
        services.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Server, type, slot, message);
}
