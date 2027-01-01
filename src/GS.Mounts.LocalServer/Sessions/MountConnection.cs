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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.State;
using GS.Mounts.Infrastructure.Transports;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A connected mount.</summary>
public sealed record ActiveMount(
    IMountDriver Driver, IMountLink Link, MountStateService State, PointingLayer Layer)
{
    /// <summary>How long guide pulses took to reach the mount, for each axis.</summary>
    public required PulseTimingRecorder PulseTimings { get; init; }

    /// <summary>How fast the axes are turning, from the positions read.</summary>
    public AxisSpeedMeter Speeds { get; } = new();

    /// <summary>The supply as last asked, or null for a mount that reports none.</summary>
    public SupplyReading? Supply { get; set; }

    /// <summary>
    /// The last asking got no answer: <see cref="Supply"/> still stands for a warning, but its figure is not the voltage
    /// now.
    /// </summary>
    public bool SupplyUnread { get; set; }

    /// <summary>
    /// The name of the park position the mount stood at when it last parked, or null where no name stood for that place.
    /// </summary>
    // Written by the thread that ends a park, in the connection's ParkedChanged handler, and read by the voice's timer
    // when it sees the mount parked. The layer shows the mount as parked only once that handler has returned, so
    // whoever sees it parked reads the name of that park.
    public string? ParkedAt
    {
        get => _parkedAt;
        set => _parkedAt = value;
    }

    private volatile string? _parkedAt;

    /// <summary>The site, limits and other choices in use.</summary>
    public PointingOptions Options => Layer.Options;

    /// <summary>The snap port sequences, or null for a mount without snap ports.</summary>
    public SnapSequencer? Snap { get; init; }

    /// <summary>The periodic error correction, or null for a mount without it.</summary>
    public PPecControl? PPec { get; init; }

    private PointingModelService? _pointingModel;

    /// <summary>The pointing model of this mount, or null while the server's switch is off. It follows the switch while connected.</summary>
    public PointingModelService? PointingModel
    {
        get => Volatile.Read(ref _pointingModel);
        set => Volatile.Write(ref _pointingModel, value);
    }
}

/// <summary>
/// Everything that exists only while a slot's mount is connected, built in order and taken down in reverse.
/// </summary>
internal sealed class MountConnection : IDisposable
{
    private static readonly TimeSpan InitializeTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SupplyEvery = TimeSpan.FromSeconds(10);

    private readonly int _slot;
    private readonly SessionServices _services;
    // Disposed last first.
    private readonly Stack<Action> _teardown = new();
    private ActiveMount? _mount;
    private readonly Lock _applying = new();
    // The options last handed to the layer, which may still be waiting for the mount to be at rest.
    private PointingOptions? _requested;
    private volatile bool _closing;

    // The pointing model, while the server's switch is on (spec 12.4). Changed under _pointingGate.
    private PointingModelService? _pointing;
    private readonly Lock _pointingGate = new();
    // The model did not start on this connection, since files of it were left as they are. The settings are applied
    // straight after a connect, and at every save: it is not tried again at each, but when the mount next connects or
    // the server's switch is turned off and on.
    private bool _pointingLeft;
    // The model chosen last, a Guid in its box, until it is in the settings.
    private object? _chosenModel;

    private readonly MountRecords _records;
    private volatile bool _serialFault;
    // Runs what the link's news starts, on a pool thread.
    private readonly Action<Action> _onPool;

    private string? SerialPort(SlotSettings settings) =>
        settings.Transport is { Kind: TransportKind.Serial } serial ? _services.SerialPortOf(serial) : null;

    private MountConnection(int slot, SessionServices services, Action<Action> onPool)
    {
        _slot = slot;
        _services = services;
        _onPool = onPool;
        _records = new MountRecords(services.Monitor, slot);
    }

    public ActiveMount Mount => _mount!;

    /// <summary>Connects to the mount a slot's settings describe.</summary>
    /// <param name="slot">Slot number.</param>
    /// <param name="services">Shared services.</param>
    /// <param name="lost">Called on a pool thread if the link gives the mount up.</param>
    /// <param name="onPool">Runs what the link's news starts on a pool thread; the owner counts it.</param>
    public static MountConnection Open(
        int slot, SessionServices services, Action<MountConnection> lost, Action<Action> onPool)
    {
        var connection = new MountConnection(slot, services, onPool);
        try
        {
            connection.Build(lost);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void Build(Action<MountConnection> lost)
    {
        var settings = _services.Settings.GetSlot(_slot);
        if (!settings.IsConfigured)
            throw new SlotNotConfiguredException($"{SlotLabel.ChooserName(_slot)} is not configured \u2014 open Setup");
        // The site gives the hemisphere and the angles, so there is no connecting without one.
        if (settings.Site is null)
            throw new SlotNotConfiguredException($"{SlotLabel.ChooserName(_slot)} has no site \u2014 choose a site in Setup");
        settings = Resolved(settings)
            ?? throw new SlotNotConfiguredException(
                $"{SlotLabel.ChooserName(_slot)}'s site no longer exists \u2014 choose a site in Setup");
        var factory = _services.Drivers.FirstOrDefault(d => d.DriverId == settings.DriverId)
                      ?? throw new SlotNotConfiguredException(
                          $"{SlotLabel.ChooserName(_slot)} uses driver {settings.DriverId}, which is not installed \u2014 open Setup");

        // A mount switched on afresh stands at home, whatever was saved of its being parked.
        if (factory.StartsAtHome && settings.Park.AtPark)
        {
            Save(slot => slot with { Park = slot.Park with { AtPark = false } });
            settings = settings with { Park = settings.Park with { AtPark = false } };
        }

        // Park and home positions made for the other side of the equator are turned before they are used, however the
        // site came to be moved. A connected mount keeps its hemisphere, so this is the place.
        var latitude = _services.Sites.Resolve(settings.Site)!.Value.LatitudeDegrees;
        var mirrored = factory.NorthernDeclinationMirrored;
        var followed = HemisphereTurn.Follow(settings, latitude, mirrored);
        // A parked mount has not moved: it stands at the angles it was parked at, which the turn makes another pose. It
        // is taken to be there, and its positions are turned when it is unparked. The same of a fork parked at its
        // usual home or park as an earlier version worked it out, through the pole: the angles are the mount's until it
        // moves.
        AxisPosition? stands = null;
        if (settings.Park.AtPark && Chosen(followed) != Chosen(settings))
            Warn(AlertCatalog.SiteHemisphere(_slot),
                HemisphereTurn.ThroughThePole(settings, HemisphereTurn.MadeFor(settings, latitude))
                    .Any(p => p.Was.Name == settings.Park.Name)
                    ? $"The mount is parked at {settings.Park.Name}, which is the usual position as an earlier " +
                      "version worked it out near the equator: reached through the pole, outside a fork's travel. It " +
                      "is taken to stand where it was parked; the position is put right when the mount is unparked. " +
                      "Check where the mount stands before moving it"
                    : settings.Park.South == followed.Park.South
                    ? "The site's latitude has changed, and the mount is parked at the home position of the old one. " +
                      "It is taken to stand where it was parked; the park position goes to the home of the new " +
                      "latitude when the mount is unparked"
                    : $"The site is now {Side(latitude)} of the equator, and the mount is parked at a position made " +
                      "for the other side. It is taken to stand where it was parked; the park and home positions are " +
                      "turned to match when the mount is unparked");
        // A fork parked with no position chosen stands at its usual park position, which is level toward the equator
        // at the latitude it was parked at.
        else if (settings.Park.AtPark && Chosen(settings) is null && HemisphereTurn.MadeAt(settings) is { } made
                 && made != latitude)
        {
            stands = DefaultPositions.Park(new AxisGeometry(
                new GeometryOptions(AlignmentMode.Polar, made) { NorthernDeclinationMirrored = mirrored }));
            Warn(AlertCatalog.SiteHemisphere(_slot),
                "The site has moved, and the mount is parked at Default as the old latitude has it. It is taken to " +
                "stand where it was parked; the positions follow the new latitude when the mount is unparked");
        }
        else if (FollowHemisphere(latitude, mirrored))
            settings = followed;
        var device = factory.Create(settings, _services.Clock, _services.Waiter);
        var driver = device.Driver as IAxisMountDriver
                     ?? throw new NotSupportedException("Mounts that take coordinates are not supported yet");
        _teardown.Push(() => driver.DisposeAsync().AsTask().Wait());

        // A driver that brings no transport of its own uses the slot's serial port, USB adapter or network address.
        var transport = device.Transport;
        if (transport is null)
        {
            transport = TransportFactory.Create(settings.Transport
                ?? throw new SlotNotConfiguredException($"{SlotLabel.ChooserName(_slot)} has no connection chosen — open Setup"));
            _teardown.Push(transport.Dispose);
        }
        var pulseTimings = new PulseTimingRecorder(_services.Clock);
        var link = new MountLink(_slot, transport, _services.Clock, _services.LinkLog, _services.Claims,
            new MountLinkOptions
            {
                SummaryExtra = pulseTimings.Summary,
                EmergencyStop = driver.EmergencyStopAll, Safety = driver as IStopSafety,
                ReopenAttempts = settings.ReconnectAttempts,
                ReplyWaitFloor = device.ReplyWaitFloor, SummaryInterval = TimeSpan.FromMinutes(1)
            });
        // Raised on the link thread.
        link.StopConfirmationChanged += (_, unconfirmed) => _onPool(() =>
            Attempt("noting whether the mount stopped", () => NoteStop(unconfirmed)));
        _teardown.Push(link.Dispose);
        link.Start();
        driver.Attach(link, settings, _services.Clock);
        using (var timeout = new CancellationTokenSource(InitializeTimeout)) driver.Initialize(timeout.Token);
        // Stops are only queued: a request answered after them shows that they have gone.
        // Not over a line that has been given up: nothing can be sent on it, and that it was lost has been said.
        _teardown.Push(() =>
        {
            if (link.State != LinkState.Disconnected)
                Attempt("sending the last stops", () => driver.GetAxisStatus(Axis.Axis1));
        });

        var state = new MountStateService(driver, link, _services.Clock, _services.Waiter, _services.Celestial,
            new MountStateOptions
            {
                ActiveInterval = TimeSpan.FromMilliseconds(settings.PollIntervalActiveMs),
                IdleInterval = TimeSpan.FromMilliseconds(settings.PollIntervalIdleMs),
                WireTime = device.WireTime,
                ControllerDelay = device.ControllerDelay,
                PositionJumpAllowanceDegrees = settings.PositionJumpAllowanceDegrees
            });
        var options = PointingOptionsFactory.From(
            settings, driver.Alignment, driver.Capabilities.Mount, driver.Capabilities.Speed,
            driver.Capabilities.NorthernDeclinationMirrored);
        if (stands is { } parkedAt) options = options with { ParkPosition = parkedAt };

        PointingLayer? layer = null;
        PulseWorker Worker(Axis axis)
        {
            var worker = new PulseWorker(axis, driver, link, _services.Clock, _services.Waiter, device.WireTime,
                () => layer!.DesiredRate(axis));
            // Raised on the pulse thread; the monitor only queues.
            worker.Starting += (_, pulse) =>
                _records.Pulse(pulse, layer!.Options.DecBacklashSteps, ended: false);
            worker.Completed += (_, pulse) =>
            {
                _records.Pulse(pulse, layer!.Options.DecBacklashSteps, ended: true);
                pulseTimings.Add(pulse);
                var entry = new PulseEntry(
                    _slot, pulse.Axis,
                    _services.Time.GetUtcNow().UtcDateTime.AddMilliseconds(-(pulse.ElapsedMilliseconds ?? pulse.ActualMilliseconds)),
                    pulse.RequestedMilliseconds, pulse.ActualMilliseconds, pulse.GuideRateDegreesPerSecond,
                    pulse.Rejected);
                _services.Pulses?.Add(entry);
                _services.Monitor.Pulse(entry);
                if (pulse.Refused && _services.Alerts is { } alerts)
                    Attempt("noting a refused pulse", () => NotePulseRefused(alerts, _slot));
            };
            return worker;
        }
        var pulses = new PulseControl(Worker(Axis.Axis1), Worker(Axis.Axis2));
        _teardown.Push(pulses.Dispose);

        layer = new PointingLayer(options, driver, state.ReadFreshPosition, _services.Time,
            (delay, token) => !token.WaitHandle.WaitOne(delay), pulses, _services.Celestial, driver as IHomeSensor);
        layer.PulseUntimed += pulseTimings.Add;
        _teardown.Push(layer.Dispose);
        _teardown.Push(state.Dispose);
        state.Attach(layer);
        _requested = options;
        layer.Noted += (_, note) => _records.Note(note);
        _records.OfMount("MountStart", settings.DriverId!);
        _records.Settings(settings, options, SerialPort(settings), layer);
        var actuator = (IAxisActuator)driver;
        _records.OfMount("MountConnect",
            $"StepsPerRevolution|{actuator.StepsPerRevolution(Axis.Axis1)}|{actuator.StepsPerRevolution(Axis.Axis2)}");

        layer.Faulted += (_, message) =>
        {
            var kind = layer.FaultKind;
            // The safety stops are critical; anything else is something that failed.
            Alert(AlertCatalog.Fault(_slot, kind.ToString()),
                // A serial fault is an error; the link's check shows it. Any other fault stops the mount.
                kind == FaultKind.Link ? AlertSeverity.Error : AlertSeverity.Critical,
                kind == FaultKind.Link ? "Link" : "Mount", message);
        };
        layer.ParkedChanged += (_, parked) =>
        {
            _records.Server("set_AtPark", $"{parked}");
            // Not the place of an earlier park, should anything here fail.
            if (parked && _mount is { } parking) parking.ParkedAt = null;
            var (at, usual) = (layer.ParkPosition, layer.UsualParkPosition);
            // An unpark that could not be saved left the old place marked, which another place could not then replace.
            if (parked && _services.Settings.GetSlot(_slot).Park.AtPark)
                Save(slot => slot with { Park = slot.Park with { AtPark = false } });
            // The next connection goes by what is saved, so a record that is wrong has to be heard of. It takes the
            // mount to be at the angles of the saved name, so one is parked only under a name that has its angles.
            // The latitude is the one the layer parked by: a site changed during the park is taken up after it.
            var nowhere = false;
            if (Save(slot =>
                {
                    if (!parked)
                        return ParkedAs(slot, false, _requested?.Site.LatitudeDegrees ?? latitude, mirrored);
                    var named = NamedFor(slot, at, usual);
                    nowhere = named is null;
                    return ParkedAs(
                        named ?? throw new SettingsException("no saved park position is where the mount parked"),
                        true, layer.Options.Site.LatitudeDegrees, mirrored);
                }))
            {
                _services.Alerts?.Resolve(AlertCatalog.ParkNotSaved(_slot));
                // A turn across the equator, or a fork's move to another latitude, that waited for the mount to be
                // unparked. Saving it applies it. The latitude is the one in use, which a site saved since may have
                // changed.
                if (!parked) FollowHemisphere(_requested?.Site.LatitudeDegrees ?? latitude, mirrored);
            }
            else
                Alert(AlertCatalog.ParkNotSaved(_slot), AlertSeverity.Error, "Settings",
                    parked
                        ? _services.Settings.GetSlot(_slot).Park.AtPark
                            ? "The mount is parked, but that could not be saved: the settings still say it is parked "
                              + "at an earlier park position, and the next connection would take it to be there. "
                              + "Unpark it and park it again once the settings can be saved."
                            : nowhere
                            ? "The mount is parked where no saved park position is, so it is not recorded as parked: "
                              + "after a restart it is not taken to be parked. Unpark it and park it again."
                            : "The mount is parked, but that could not be saved: after a restart it is not taken "
                              + "to be parked"
                        : "The mount is unparked, but that could not be saved: park and unpark it again before closing, "
                          + "or the next connection takes it to be at its park position");
            // Set only once the mount has arrived. Quiet: it is heard of on the phone, by those who ask. Not under the
            // name of a place where the mount is not: the notice above has told of that park.
            var saved = _services.Settings.GetSlot(_slot);
            if (!parked || !HemisphereTurn.Near(Chosen(saved) ?? usual, at)) return;
            var name = DefaultPark.NameOf(saved.Park);
            // For the voice, which goes by the same.
            if (_mount is { } standing) standing.ParkedAt = name;
            _services.Alerts?.Note(AlertCatalog.ParkDone(_slot), AlertSeverity.Info, _slot, "Park",
                $"Parked at {name}", quiet: true);
        };
        layer.ParkPositionChanged += (_, position) =>
        {
            var name = "";
            var saved = Save(slot =>
            {
                var next = WithPark(slot, position);
                name = next.Park.Name;
                return next;
            });
            // Only what was saved is announced.
            if (!saved) return;
            Log(MonitorType.Information, $"Park position {name} set");
            _services.Voice?.Say(_slot, MountAnnouncement.ParkSet, name);
        };
        // The position a limit parks at becomes the chosen one, so that what is saved says where the mount stands.
        // Saved first, and whatever becomes of the telling: the next connection goes by it. Saved as not parked, which
        // the mount is not yet: a slot still marked parked refuses another position.
        string? chosenBefore = null;
        layer.ParkingAtLimit += (_, parking) => Save(slot =>
        {
            chosenBefore = slot.Park.Name;
            return slot with { Park = slot.Park with { Name = DefaultPark.Stored(parking.Name), AtPark = false } };
        });
        layer.LimitParkBegun += (_, parking) =>
        {
            Attempt("telling of a park at a limit", () => Alert(AlertCatalog.Fault(_slot, "Park"),
                AlertSeverity.Critical, "Safety", LimitWords.Parking(parking.Limit, parking.Name)));
            Attempt("announcing a park at a limit",
                () => _services.Voice?.Say(_slot, MountAnnouncement.LimitReached));
        };
        // Stopped before it began: the choice is as it was, unless another has been made since.
        layer.LimitParkDropped += (_, parking) => Save(slot =>
            slot.Park.Name == DefaultPark.Stored(parking.Name)
                ? slot with { Park = slot.Park with { Name = chosenBefore } }
                : slot);
        // The same for a park the watchdog makes at another position: the next connection must not take the mount
        // to be where the old choice is.
        layer.ParkingAtNamed += (_, name) =>
            Save(slot => slot with { Park = slot.Park with { Name = DefaultPark.Stored(name), AtPark = false } });
        layer.Commanded += (_, what) => _services.Voice?.Say(_slot, what);
        // A limit passed is spoken as one, as GSServer's alarm is, and not as a general error.
        layer.Faulted += (_, _) => _services.Voice?.Say(_slot,
            layer.FaultKind == FaultKind.Limit ? MountAnnouncement.LimitReached : MountAnnouncement.Error);
        layer.SlewFailed += (_, message) =>
        {
            Alert(AlertCatalog.Slew(_slot), AlertSeverity.Error, "Mount", message);
            _services.Voice?.Say(_slot, MountAnnouncement.Error);
        };
        layer.AutoHomeCompleted += (_, _) => Attempt("noting the auto home", NoteAutoHome);
        pulses.Faulted += (_, message) =>
            Attempt("reporting a pulse fault", () => layer.ReportFault(message, FaultKind.Pulse));
        link.StateChanged += (_, now) =>
        {
            // On the link thread, which must not be made to wait for itself.
            // Closing disconnects the link, which is not news.
            if (_closing) return;
            _onPool(() => Attempt("following the link", () =>
            {
                Log(now is LinkState.Connected ? MonitorType.Information : MonitorType.Warning, $"Link {now}");
                if (now == LinkState.SerialFault)
                {
                    _serialFault = true;
                    _records.Server("SerialRecovery", "Started|SerialIo|Serial fault", MonitorType.Warning);
                }
                else if (_serialFault && now is LinkState.Connected or LinkState.Disconnected)
                {
                    // A link given up stays a fault to the end of this connection: its pointing model's frame is not
                    // to be saved as left in order (spec 10.3).
                    _serialFault = now == LinkState.Disconnected;
                    // The link tries once: the first attempt is the last.
                    _records.Server("SerialRecovery", $"SerialIoAttempt:1|Restored:{now == LinkState.Connected}",
                        now == LinkState.Connected ? MonitorType.Information : MonitorType.Warning);
                    // The link is connected again only once the stops were accepted over the reopened line.
                    if (now == LinkState.Connected)
                        NoteAfresh(AlertCatalog.LinkRecovered(_slot), AlertSeverity.Warning, "Link",
                            $"The connection to {SlotLabel.ChooserName(_slot)} is open again, and the mount was stopped. " +
                            "Check where it points, then switch tracking on if you want it");
                }
                if (now == LinkState.SerialFault)
                    // Said as the recovery begins: until it is over nobody knows whether the mount has stopped.
                    layer.ReportFault("Serial fault: the connection failed. Stopping the mount and reopening the connection",
                        FaultKind.Link);
                else if (now == LinkState.Degraded)
                    _services.Alerts?.Raise(AlertCatalog.LinkDegraded(_slot), AlertSeverity.Warning, _slot, "Link",
                        $"The link to {SlotLabel.ChooserName(_slot)} is poor");
                else if (now == LinkState.Connected)
                {
                    _services.Alerts?.Resolve(AlertCatalog.Link(_slot));
                    _services.Alerts?.Resolve(AlertCatalog.LinkDegraded(_slot));
                }
                else if (now == LinkState.Disconnected)
                {
                    _services.Alerts?.Raise(AlertCatalog.Link(_slot), AlertSeverity.Error, _slot, "Link",
                        $"The connection to {SlotLabel.ChooserName(_slot)} was lost");
                    lost(this);
                }
            }));
        };

        // Before the layer writes the position at connect: the connect rules are judged on the counters as they were left.
        _teardown.Push(ClosePointingModel);
        FollowPointingSwitch(layer, actuator, state, midSession: false);
        layer.Start();
        if (!state.PollOnce())
            throw new MountException("The mount did not report its position", ReplyStatus.NoReply);
        // Both axes have just been stopped and found at rest. The last connection may have been closed before that.
        _services.Alerts?.Resolve(AlertCatalog.StopUnconfirmed(_slot));
        state.Start();
        SnapSequencer? snap = null;
        if (driver is ISnapPorts ports)
        {
            snap = new SnapSequencer(ports.SetSnapPort, Dither, _services.Time, Log);
            // Taken down first, while the link can still switch the ports off.
            _teardown.Push(snap.Dispose);
        }
        PPecControl? correction = null;
        if (driver is IPPec { CanPPec: true } trainable)
        {
            correction = new PPecControl(trainable, message => Log(MonitorType.Information, message),
                () => _services.Voice?.Say(_slot, MountAnnouncement.PPecTrainingOff, null), layer.ReissueRates);
            // Taken down first: it asks the mount things.
            _teardown.Push(correction.Dispose);
        }
        var mount = new ActiveMount(driver, link, state, layer)
        {
            Snap = snap, PPec = correction, PulseTimings = pulseTimings, PointingModel = PointingModel
        };
        _mount = mount;
        state.Changed += (_, s) => mount.Speeds.Add(
            s, layer.Options.BaseRates.For(s.TrackingRate), layer.Options.Geometry.Mode == AlignmentMode.AltAz);
        // The pointing model unwraps the counters across their rollover from every good read, and takes a jump that no counter write
        // explains as the frame being no longer certain (the rate test, spec section 3.1).
        state.PositionRead += (_, at) => PointingModel?.Observe(at);
        state.PositionJumped += (_, at) => PointingModel?.PositionJumped(at);
        if (driver is ISupplyVoltage supply)
        {
            var asking = _services.Time.CreateTimer(
                _ => Attempt("asking the supply voltage", () => AskSupply(mount, supply, link.State)),
                null, TimeSpan.Zero, SupplyEvery);
            // Taken down first: it asks the mount things.
            _teardown.Push(asking.Dispose);
        }
        // Taken down first: the log says the mount is stopping before it is.
        _teardown.Push(() => _records.Server("MountStop", settings.DriverId!));
        // An idle computer going to sleep would end a night's tracking.
        Attempt("keeping the computer awake", () =>
        {
            if (_services.KeepAwake?.Hold($"GreenSwamp Mounts: {SlotLabel.ChooserName(_slot)} is connected") is { } held)
                _teardown.Push(held.Dispose);
        });
    }

    /// <summary>
    /// Asks the supply of a mount whose link is answering well. A link that is not is left alone, and the figure last
    /// read is then no longer the voltage now, as after an asking that failed.
    /// </summary>
    internal static void AskSupply(ActiveMount mount, ISupplyVoltage supply, LinkState link)
    {
        if (link != LinkState.Connected)
        {
            mount.SupplyUnread = true;
            return;
        }
        try
        {
            mount.Supply = supply.ReadSupply();
            mount.SupplyUnread = false;
        }
        catch
        {
            mount.SupplyUnread = true;
            throw;
        }
    }

    /// <summary>The pointing model of this mount, or null while the server's switch is off.</summary>
    public PointingModelService? PointingModel => Volatile.Read(ref _pointing);

    // Starts or stops this mount's pointing model to follow the server's switch (spec 12.4). Never moves the mount.
    private void FollowPointingSwitch(PointingLayer layer, IAxisActuator actuator, MountStateService state, bool midSession)
    {
        lock (_pointingGate)
        {
            var wanted = _services.Settings.Server.PointingModel && _services.PointingModelFolder is not null;
            // A connection being closed takes its model down itself, as left in order: a settings change still on its
            // way neither starts one nor retires the one there is, as it would for the switch going off.
            if (_closing) return;
            if (!wanted) _pointingLeft = false;
            if (wanted && _pointing is null)
            {
                if (_pointingLeft) return;
                var service = new PointingModelService(PointingModelSettingsMap.Apply(new PointingModelOptions
                {
                    Slot = _slot,
                    Folder = Path.Combine(_services.PointingModelFolder!, "Mount" + _slot.ToString(CultureInfo.InvariantCulture)),
                    Geometry = new AxisGeometry(layer.Options.Geometry),
                    DriverId = _services.Settings.GetSlot(_slot).DriverId,
                    Celestial = _services.Celestial,
                    Site = () => layer.Options.Site,
                    StepsPerRevolution = [actuator.StepsPerRevolution(Axis.Axis1), actuator.StepsPerRevolution(Axis.Axis2)]
                }, _services.Settings.GetSlot(_slot).Polar.PointingModel), _services.Time);
                service.Notice += (_, text) => Log(MonitorType.Information, $"PointingModel|{text}");
                service.Detail += (_, text) => Log(MonitorType.Information, $"PointingModel|{text}");
                var warned = false;
                service.StorageWarning += (_, text) =>
                {
                    warned = true;
                    Warn(AlertCatalog.PointingModelFiles(_slot), text);
                };
                service.StorageMended += (_, still) =>
                {
                    Log(MonitorType.Information, "PointingModel|file|mended");
                    _services.Alerts?.Resolve(AlertCatalog.PointingModelFiles(_slot));
                    // It has been told of once: it is listed, and no more.
                    if (still is not null) Warn(AlertCatalog.PointingModelFiles(_slot), still, quiet: true);
                };
                service.StorageLost += (_, text) => WarnOfLoss(AlertCatalog.PointingModelLost(_slot), text);
                service.WorkGivenUp += (_, text) => Log(MonitorType.Warning, $"PointingModel|{text}");
                service.ResultChanged += (_, result) => Log(MonitorType.Information, PointingModelLine(result));
                service.ModelChanged += (_, id) => ModelChosen(id);
                try
                {
                    service.Connect(state.ReadFreshPosition(), controllerLostPower: null);
                    // What an earlier connection told of its files is over: this one found nothing wrong.
                    if (!warned) _services.Alerts?.Resolve(AlertCatalog.PointingModelFiles(_slot));
                    // Counter writes made while the switch was off went unseen.
                    if (midSession) service.NewFrame("switchOn");
                    service.Attach(layer);
                }
                catch (Exception e)
                {
                    service.Dispose();
                    // Already told by an alert when its files were left; an error in the log would raise another.
                    _pointingLeft = e.GetBaseException() is PointingModelFilesLeftException;
                    Log(_pointingLeft ? MonitorType.Warning : MonitorType.Error,
                        $"The pointing model could not start: {e.GetBaseException().Message}");
                    return;
                }

                Volatile.Write(ref _pointing, service);
                if (_mount is { } mount) mount.PointingModel = service;
            }
            else if (!wanted && _pointing is not null)
            {
                ClosePointingModel(retire: true);
            }
            else if (_pointing is { } running)
            {
                // The card's back was saved: the thresholds and the recording switch take effect at once.
                var saved = _services.Settings.GetSlot(_slot).Polar.PointingModel;
                running.Configure(options => PointingModelSettingsMap.Apply(options, saved));
            }
        }
    }

    // On the model's worker, which must not do the saving: a save ends in Apply, and a thread in Apply that is
    // switching the model off holds Apply's lock while it waits for that worker to end.
    private void ModelChosen(Guid id)
    {
        Volatile.Write(ref _chosenModel, id);
        ThreadPool.QueueUserWorkItem(_ => SaveChosenModel());
    }

    // Saves the model chosen last, if it still waits to be saved. Whoever closes the model does so too, once the
    // worker has ended, so that the choice is in the settings before the closing returns, whatever the thread pool has
    // got to. One that could not be saved is left waiting for that.
    private void SaveChosenModel()
    {
        if (Volatile.Read(ref _chosenModel) is not { } chosen) return;
        var id = (Guid)chosen;
        try
        {
            // Looked at again inside the settings' own lock: a choice made since, or saved since by another thread,
            // is not written over with this one.
            _services.Settings.UpdateSlot(_slot, s => ReferenceEquals(Volatile.Read(ref _chosenModel), chosen)
                ? s with { Polar = s.Polar with { PointingModel = s.Polar.PointingModel with { ActiveModel = id } } }
                : s);
            Interlocked.CompareExchange(ref _chosenModel, null, chosen);
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"PointingModel|The active model could not be saved: {e.Message}");
        }
    }

    // Counter writes made from now on go unseen when the model is switched off, so its frame is not to be trusted again.
    private void ClosePointingModel() => ClosePointingModel(retire: false);

    private void ClosePointingModel(bool retire)
    {
        PointingModelService? service;
        lock (_pointingGate)
        {
            service = Interlocked.Exchange(ref _pointing, null);
            if (_mount is { } mount) mount.PointingModel = null;
        }

        if (service is null) return;
        service.Detach();
        // A lost link or lost power never leaves the frame marked as left in order (spec 10.3).
        if (retire) service.Retire();
        else service.Disconnect(orderly: !_serialFault);
        service.Dispose();
        // The worker has ended, unless the wait for it ran out, and so has told of every model chosen: the last is in
        // the settings before this returns.
        SaveChosenModel();
    }

    private static string PointingModelLine(PointingModelResult result)
    {
        var fit = result.Fit;
        return fit is null
            ? $"PointingModel|frame|{result.FrameId}|integrity={result.Integrity}|n={result.Included}"
            : string.Create(CultureInfo.InvariantCulture,
                $"PointingModel|fit|n={fit.MeasurementCount}|rank={fit.DataRank}|cond={fit.ConditionNumber:F1}|rms={fit.RmsArcsec:F1}|status={fit.Status}|integrity={result.Integrity}|{Terms(fit)}");
    }

    // Each term and its standard error in arcseconds; one the data do not determine is marked with a question mark.
    private static string Terms(GS.Mounts.PointingModel.Models.PointingFitResult fit)
    {
        string[] names = ["IH", "ID", "CH", "NP", "MA", "ME"];
        return string.Join("|", names.Select((name, i) => string.Create(CultureInfo.InvariantCulture,
            $"{name}={fit.Terms[i]:F1}{(fit.Determined[i] ? "" : "?")}±{fit.StandardErrors[i]:F1}")));
    }

    // Each dither has a connection of its own, as GSServer's Snap tab has.
    private async Task Dither(SnapSettings snap, CancellationToken cancellationToken)
    {
        var phd = _services.Settings.GetSlot(_slot).Phd;
        using var client = await Phd2Client.ConnectAsync(phd.Host, phd.Port, cancellationToken: cancellationToken);
        await client.DitherAsync(snap.DitherPixels, snap.SettlePixels, snap.SettleSeconds, snap.TimeoutSeconds,
            cancellationToken);
    }

    /// <summary>
    /// Takes up what can change under a connected mount: site, limits and axis travel, park position, guide rates
    /// and poll intervals. The control mode and the raw-commands switch are read from the settings each time they
    /// matter. The coordinate system and mount type wait for the next connection.
    /// </summary>
    /// <param name="keepSite">
    /// The mount keeps the site it has, whatever is saved: a drift alignment is running, which works its star out from
    /// it. The saved site is taken up by the next call without this.
    /// </param>
    public void Apply(bool keepSite = false) => Attempt("applying the settings", () =>
    {
        lock (_applying)
        {
            FollowPointingSwitch(Mount.Layer, (IAxisActuator)Mount.Driver, Mount.State, midSession: true);
            var settings = _services.Settings.GetSlot(_slot);
            Mount.State.SetIntervals(TimeSpan.FromMilliseconds(settings.PollIntervalActiveMs),
                TimeSpan.FromMilliseconds(settings.PollIntervalIdleMs));
            Mount.State.SetPositionJumpAllowance(settings.PositionJumpAllowanceDegrees);
            var now = _requested!;
            var wanted = Wanted(settings, now, keepSite);
            if (wanted.Site == SiteTaken.None)
                Warn(AlertCatalog.SiteNone(_slot), "There is no site; the mount keeps the one it has, with the other settings");
            else if (wanted.Site == SiteTaken.OtherHemisphere)
                Warn(AlertCatalog.SiteHemisphere(_slot),
                    "The new site is in the other hemisphere and applies when the mount next connects");
            else if (wanted.Site == SiteTaken.Kept)
                Log(MonitorType.Information, "The new site applies when the drift alignment has ended");
            var next = wanted.Options;
            var changed = next != now;
            if (changed)
            {
                _requested = next;
                Mount.Layer.Reconfigure(next);
            }
            // After the layer has them: a line it writes is of the options in use.
            _records.Settings(settings, next, SerialPort(settings), Mount.Layer);
            if (!changed) return;
            // A fork's park position at home goes with the latitude, as its home does. A parked mount's waits until it
            // is unparked.
            if (next.Site.LatitudeDegrees != now.Site.LatitudeDegrees && !Mount.Layer.AtPark && !Mount.Layer.Slewing)
                FollowHemisphere(next.Site.LatitudeDegrees, now.Geometry.NorthernDeclinationMirrored);
        }
    });

    // What becomes of the saved site.
    private enum SiteTaken
    {
        // It is taken up, if it is another.
        Saved,
        // There is none: the mount keeps the one it has.
        None,
        // It waits for the next connection.
        OtherHemisphere,
        // It waits for a drift alignment to end.
        Kept
    }

    // The options that these settings make of those the mount has now. Nothing is changed or said.
    private (PointingOptions Options, SiteTaken Site) Wanted(SlotSettings settings, PointingOptions now, bool keepSite)
    {
        var kept = settings with
        {
            Site = new ObservingSite(now.Site.LatitudeDegrees, now.Site.LongitudeDegrees,
                now.Site.ElevationMetres, now.Site.TemperatureC)
        };
        PointingOptions From(SlotSettings of) => PointingOptionsFactory.From(of, now.Geometry.Mode, now.Capabilities,
            northernDeclinationMirrored: now.Geometry.NorthernDeclinationMirrored);

        var resolved = Resolved(settings);
        var saved = From(resolved ?? kept);
        // The mount's angles run the other way across the equator.
        var taken = resolved is null ? SiteTaken.None
            : saved.Site.LatitudeDegrees < 0 != now.Site.LatitudeDegrees < 0 ? SiteTaken.OtherHemisphere
            : keepSite && saved.Site != now.Site ? SiteTaken.Kept
            : SiteTaken.Saved;
        // The default park position too is worked out for the geometry in use.
        if (taken is SiteTaken.OtherHemisphere or SiteTaken.Kept) saved = From(kept);
        var site = taken == SiteTaken.Saved ? saved.Site : now.Site;
        return (now with
        {
            Site = site,
            Geometry = now.Geometry with
            {
                LatitudeDegrees = site.LatitudeDegrees,
                HourAngleLimitEastDegrees = saved.Geometry.HourAngleLimitEastDegrees,
                HourAngleLimitWestDegrees = saved.Geometry.HourAngleLimitWestDegrees,
                GotoSideNearMeridian = saved.Geometry.GotoSideNearMeridian,
                KeepSideMaxMoveDegrees = saved.Geometry.KeepSideMaxMoveDegrees,
                AxisLimitXDegrees = saved.Geometry.AxisLimitXDegrees,
                LowerLimitYDegrees = saved.Geometry.LowerLimitYDegrees,
                UpperLimitYDegrees = saved.Geometry.UpperLimitYDegrees
            },
            ParkPosition = saved.ParkPosition,
            // Turned with the park positions when a mount parked across the equator is unparked.
            HomePosition = saved.HomePosition,
            TrackAfterUnpark = saved.TrackAfterUnpark,
            MinimumAltitudeDegrees = saved.MinimumAltitudeDegrees,
            SyncLimitDegrees = saved.SyncLimitDegrees,
            NoSyncPastMeridian = saved.NoSyncPastMeridian,
            Refraction = saved.Refraction,
            DecBacklashSteps = saved.DecBacklashSteps,
            LimitsOn = saved.LimitsOn,
            TrackingLimitDegrees = saved.TrackingLimitDegrees,
            TrackingLimitMarginMinutes = saved.TrackingLimitMarginMinutes,
            MeridianAction = saved.MeridianAction,
            MeridianPark = saved.MeridianPark,
            HorizonAction = saved.HorizonAction,
            HorizonPark = saved.HorizonPark,
            HorizonLimitsSlews = saved.HorizonLimitsSlews,
            BaseRates = saved.BaseRates,
            GuideRateRightAscensionDegreesPerSecond = saved.GuideRateRightAscensionDegreesPerSecond,
            GuideRateDeclinationDegreesPerSecond = saved.GuideRateDeclinationDegreesPerSecond
        }, taken);
    }

    /// <summary>
    /// The options the mount is being moved by, if they are what the saved settings make: null while a change waits to
    /// be taken up, for the mount to be at rest or for the next connection. Waits for nothing.
    /// </summary>
    public PointingOptions? InForce()
    {
        if (_mount is not { } mount || mount.Layer.OptionsPending) return null;
        var inUse = mount.Layer.Options;
        var wanted = Wanted(_services.Settings.GetSlot(_slot), inUse, keepSite: false);
        return wanted.Site != SiteTaken.OtherHemisphere && wanted.Options == inUse ? inUse : null;
    }

    // The settings with the site's present values in place of a link, or null if there is no site to be had.
    private SlotSettings? Resolved(SlotSettings settings) =>
        _services.Sites.Resolve(settings.Site) is { } site ? settings with { Site = site } : null;

    /// <summary>Stops the mount and closes everything.</summary>
    public void Dispose()
    {
        _closing = true;
        // A poor link is no longer a condition once there is none.
        _services.Alerts?.Resolve(AlertCatalog.LinkDegraded(_slot));
        while (_teardown.TryPop(out var step)) Attempt("disconnecting", step);
    }

    private static string Side(double latitude) => latitude < 0 ? "south" : "north";

    // The slot as parked or not. A fork parked with no position chosen stands at the usual park position of the
    // latitude in use, so that is the latitude noted: the next connection takes the mount to stand there. A park
    // position at home that is not the one parked at goes home with it.
    private static SlotSettings ParkedAs(SlotSettings slot, bool parked, double latitude, bool mirrored)
    {
        var next = slot with { Park = slot.Park with { AtPark = parked, Turned = !parked && slot.Park.Turned } };
        return parked && Chosen(slot) is null && HemisphereTurn.ModeOf(slot) == AlignmentMode.Polar
               && slot.Park.South == latitude < 0
            ? HemisphereTurn.Follow(next, latitude, mirrored)
            : next;
    }

    // The slot with the park position chosen that has the angles the mount parked at, whatever was chosen since the
    // park was asked for: the one chosen if it has them, else none for the mount type's own, else a saved one. If
    // no position has them it is null, and the mount cannot be saved as parked: the next connection would take it to be
    // elsewhere.
    private static SlotSettings? NamedFor(SlotSettings slot, AxisPosition at, AxisPosition usual)
    {
        if (HemisphereTurn.Near(Chosen(slot) ?? usual, at)) return slot;
        if (HemisphereTurn.Near(usual, at)) return slot with { Park = slot.Park with { Name = null } };
        return slot.Park.Positions.FirstOrDefault(p => HemisphereTurn.Near(p.Position, at)) is { } there
            ? slot with { Park = slot.Park with { Name = there.Name } }
            : null;
    }

    // The angles of the park position in force, or null for the mount type's own.
    private static AxisPosition? Chosen(SlotSettings slot) =>
        slot.Park.Positions.FirstOrDefault(p => p.Name == slot.Park.Name)?.Position;

    // Saves the slot's positions as right for the hemisphere of a latitude, turned if they were made for the other.
    // True if they are saved so; nothing is said to be turned that was not saved.
    private bool FollowHemisphere(double latitude, bool mirrored)
    {
        var before = _services.Settings.GetSlot(_slot);
        if (!HemisphereTurn.Owed(before, latitude)) return true;
        // With no hemisphere noted, or nothing saved, there was nothing to turn. A fork that has only moved on its own
        // side of the equator has nothing turned: its park position at home, if it has one, goes home with it.
        var turned = before.Park.South is { } south && south != latitude < 0
                     && (before.Park.Positions.Count > 0 || before.HomePosition is not null);
        // A fork's usual home or park as an earlier version worked it out, which the save puts right. Told once: saved
        // so, it is no longer owed.
        var old = HemisphereTurn.ThroughThePole(before, HemisphereTurn.MadeFor(before, latitude));
        // Turned back before a park, they are as they were made.
        if (Save(slot => HemisphereTurn.Follow(slot, latitude, mirrored) is var next && turned
                ? next with { Park = next.Park with { Turned = !next.Park.Turned } }
                : next))
        {
            static string At(AxisPosition p) =>
                string.Create(CultureInfo.InvariantCulture, $"{p.Axis1Degrees:0.##}, {p.Axis2Degrees:0.##}");
            // As it was saved: the usual one of the latitude in use, if that has moved as well.
            var saved = _services.Settings.GetSlot(_slot).Park.Positions;
            foreach (var (was, usual) in old)
                Log(MonitorType.Warning,
                    $"The park position {was.Name} was the usual one as an earlier version worked it out near the " +
                    $"equator, reached through the pole and outside a fork's travel ({At(was.Position)}). It is now " +
                    $"the usual one ({At(saved.FirstOrDefault(p => p.Name == was.Name)?.Position ?? usual)}). Check " +
                    "where the mount stands before parking");
            if (turned)
                Warn(AlertCatalog.SiteHemisphere(_slot),
                    $"The site is now {Side(latitude)} of the equator: the park and home positions " +
                    "were turned to match. Check them before parking");
            return true;
        }
        if (turned)
            Warn(AlertCatalog.SiteHemisphere(_slot),
                $"The site is now {Side(latitude)} of the equator, but the turned park and home positions could not " +
                "be saved: they are still as made for the other side. Do not park or go home until they are saved, " +
                "which is tried again when the mount next connects");
        return false;
    }

    // The slot with a position as its park position, under the name of the chosen one. Default is never written over:
    // with it chosen, or a position that is no longer there, a new numbered one is made and chosen.
    private static SlotSettings WithPark(SlotSettings slot, AxisPosition position)
    {
        var name = DefaultPark.NameOf(slot.Park);
        if (DefaultPark.Is(name)) name = DefaultPark.NextName(slot.Park.Positions.Select(p => p.Name));
        var park = new ParkPosition(name, position);
        var others = slot.Park.Positions.Where(p => p.Name != name);
        return slot with { Park = slot.Park with { Name = name, Positions = [.. others, park] } };
    }

    // A failure to save must not fail the motion that raised it.
    private bool Save(Func<SlotSettings, SlotSettings> change)
    {
        var saved = false;
        Attempt("saving the slot", () =>
        {
            _services.Settings.UpdateSlot(_slot, change);
            saved = true;
        });
        return saved;
    }

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Error {what}: {e.Message}");
        }
    }

    // An alert logs itself; with no alerts, only the log hears.
    private void Alert(string key, AlertSeverity severity, string category, string message)
    {
        if (_services.Alerts is { } alerts) alerts.Raise(key, severity, _slot, category, message);
        else Log(severity == AlertSeverity.Warning ? MonitorType.Warning : MonitorType.Error, message);
    }

    /// <summary>A guide pulse the mount would not start. Counted, and quiet: guiding sends many.</summary>
    public static void NotePulseRefused(IAlertService alerts, int slot) => alerts.Note(
        AlertCatalog.PulseRejected(slot), AlertSeverity.Warning, slot, "Mount",
        $"{SlotLabel.ChooserName(slot)} refused a guide pulse", quiet: true);

    private void NoteAutoHome() => NoteAfresh(AlertCatalog.AutoHome(_slot), AlertSeverity.Info, "Mount",
        $"{SlotLabel.ChooserName(_slot)} auto home finished");

    // A repeat counts up and stays read, so one already read is closed first: each time is then seen.
    private void NoteAfresh(string key, AlertSeverity severity, string category, string message)
    {
        if (_services.Alerts is not { } alerts) return;
        if (alerts.All().Any(a => a.Key == key && a.Acknowledged)) alerts.Resolve(key);
        alerts.Note(key, severity, _slot, category, message);
    }

    private void NoteStop(bool unconfirmed)
    {
        var key = AlertCatalog.StopUnconfirmed(_slot);
        if (!unconfirmed)
        {
            _services.Alerts?.Resolve(key);
            Log(MonitorType.Information, "The mount confirmed that it has stopped");
            return;
        }
        Alert(key, AlertSeverity.Critical, "Safety",
            $"{SlotLabel.ChooserName(_slot)} has not confirmed that it stopped and may still be moving. " +
            "Check it, or switch it off");
        _services.Voice?.Say(_slot, MountAnnouncement.Error);
    }

    // Logged, and noted for the owner to read.
    private void Warn(string key, string message, bool quiet = false)
    {
        Log(MonitorType.Warning, message);
        _services.Alerts?.Note(key, AlertSeverity.Warning, _slot, "Settings", message, quiet);
    }

    // The worker of a connection that has ended may tell of a loss as the next one does.
    private static readonly Lock Losing = new();

    // As Warn, but what an alert not yet read says is lost stays in it: nothing makes that good, and an alert brought
    // up to date has the new message in place of the old one.
    private void WarnOfLoss(string key, string message)
    {
        Log(MonitorType.Warning, message);
        if (_services.Alerts is not { } alerts) return;
        lock (Losing)
        {
            var unread = alerts.All().FirstOrDefault(
                a => a.Key == key && a is { Resolved: false, Acknowledged: false } && a.Id > alerts.LastSaved);
            alerts.Note(key, AlertSeverity.Warning, _slot, "Settings",
                unread is null ? message : $"{unread.Message}. {message}");
        }
    }

    private void Log(MonitorType type, string message) =>
        _services.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, type, _slot, message);
}
