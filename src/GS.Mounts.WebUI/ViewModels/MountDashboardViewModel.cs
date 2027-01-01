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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What a spiral search has done with a point.</summary>
public enum SpiralPointState
{
    /// <summary>Not yet gone to.</summary>
    Clear,
    /// <summary>Gone to and left.</summary>
    Visited,
    /// <summary>Where the search is.</summary>
    Current
}

/// <summary>One mount's telemetry and controls.</summary>
public sealed partial class MountDashboardViewModel : ObservableObject, IDisposable
{
    private readonly IMountPanel _panel;
    // Axes this page set moving and has not stopped.
    private readonly HashSet<Axis> _held = [];
    private readonly Lock _gate = new();
    // How often each axis's button has gone down.
    private readonly int[] _starts = new int[2];
    // The last move command sent, so that a stop never overtakes the start it answers.
    private Task _moves = Task.CompletedTask;
    private MountPanelState _state;
    private string? _error;
    private double _chosen = 1;
    private bool _oneClick;
    // The pad button a click set moving.
    private IReadOnlyList<(Axis Axis, int Sign)>? _latched;
    // The stops counted when it was clicked, and whether its move has been seen under way.
    private long _latchedStops;
    private bool _latchedMoving;
    // Which click latched, and the latest whose move has been sent: before that, nothing seen is this move.
    private int _latchNumber;
    private int _latchSent;
    private readonly Lock _spiralGate = new();
    private readonly Lock _spiralCommands = new();
    private SpiralSearch? _spiral;
    private int _spiralAt;
    private readonly HashSet<int> _visited = [];
    private const int UsualPulseMs = 1000;
    private int _pulseChoice;
    // The guide buttons that are down.
    private readonly Dictionary<GuideDirection, CancellationTokenSource> _pulsing = [];

    public MountDashboardViewModel(IMountPanel panel)
    {
        _panel = panel;
        _state = panel.Read();
    }

    /// <summary>The mount's polar error from the pointing model, or null when it is not determined; asked for each time the 3D view draws.</summary>
    public PolarErrorState? PolarError => _panel.ReadPolarError();

    public MountPanelState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    /// <summary>Why the last command was refused, or null.</summary>
    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            SetProperty(ref _error, value);
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string TargetRightAscension { get; set; } = "";

    public string TargetDeclination { get; set; } = "";

    /// <summary>
    /// The key of the words for what is wrong with a target as typed, by its box; null when both can be used.
    /// </summary>
    public static string? TargetFault(string rightAscension, string declination) =>
        !Within(rightAscension, RightAscensionBox, out _) ? "GoToRaRange"
        : !Within(declination, DeclinationBox, out _) ? "GoToDecRange"
        : null;

    /// <summary>The park positions to choose from: Default first, then the mount's saved ones.</summary>
    public IReadOnlyList<ParkChoice> ParkChoices =>
        DefaultPark.Choices(State.Parking?.Positions ?? [], State.UsualPark);

    /// <summary>The name of the position Park goes to: <see cref="DefaultPark.Name"/> for the built-in one.</summary>
    public string ParkName => State.Parking is { } parking ? DefaultPark.NameOf(parking) : DefaultPark.Name;

    /// <summary>Chooses where Park goes, by one of the names in <see cref="ParkChoices"/>.</summary>
    public void ChoosePark(string name) => Try(() => _panel.ChoosePark(name));

    /// <summary>The ReSync dialog, which asks where the mount is, is showing.</summary>
    public bool ReSyncOpen { get; private set; }

    /// <summary>What the ReSync dialog is set to: <see cref="ReSyncHome"/>, or "park:" and a position's name.</summary>
    public string ReSyncChoice { get; set; } = ReSyncHome;

    /// <summary>The ReSync choice of the home position.</summary>
    public const string ReSyncHome = "home";

    /// <summary>The ReSync choice of a park position, Default too, before the name.</summary>
    public const string ReSyncParkPrefix = "park:";

    public void OpenReSync()
    {
        ErrorMessage = null;
        ReSyncChoice = ReSyncHome;
        ReSyncOpen = true;
    }

    public void CloseReSync() => ReSyncOpen = false;

    /// <summary>Tells the mount it is where the dialog says, without moving it.</summary>
    public void ConfirmReSync()
    {
        string choice;
        // Closed first, so that a second click finds nothing to confirm; open again, with the reason, if refused.
        lock (_gate)
        {
            if (!ReSyncOpen) return;
            ReSyncOpen = false;
            choice = ReSyncChoice;
        }
        var ok = Try(() =>
        {
            if (choice == ReSyncHome) _panel.ReSync(true);
            else _panel.ReSync(false, choice[ReSyncParkPrefix.Length..]);
        });
        if (!ok) ReSyncOpen = true;
    }

    /// <summary>The Simulator's meridian test, which asks where to start and for which target, is showing.</summary>
    public bool MeridianTestOpen { get; private set; }

    /// <summary>The test starts at the park on the west side of the pier, and not the east.</summary>
    public bool MeridianTestWest { get; set; } = true;

    /// <summary>How many minutes east of the meridian the test's target is.</summary>
    public int MeridianTestMinutes { get; set; } = 10;

    public void OpenMeridianTest()
    {
        ErrorMessage = null;
        MeridianTestOpen = true;
    }

    public void CloseMeridianTest() => MeridianTestOpen = false;

    /// <summary>Sets the test up and opens the GoTo dialog with its target. The slew is the user's to start.</summary>
    public void ConfirmMeridianTest()
    {
        // Closed first, so that a second click finds nothing to confirm; open again, with the reason, if refused.
        lock (_gate)
        {
            if (!MeridianTestOpen) return;
            MeridianTestOpen = false;
        }
        EquatorialCoordinates? target = null;
        if (!Try(() => target = _panel.MeridianTest(MeridianTestWest, MeridianTestMinutes)))
        {
            MeridianTestOpen = true;
            return;
        }
        if (target is not { } there) return;
        // As the boxes are read. Six decimals of an hour are a few hundredths of a second of arc.
        TargetRightAscension = there.RightAscensionHours.ToString("F6", CultureInfo.CurrentCulture);
        TargetDeclination = there.DeclinationDegrees.ToString("F6", CultureInfo.CurrentCulture);
        OpenGoTo();
    }

    /// <summary>The GoTo dialog, which asks for the target, is showing.</summary>
    public bool GoToOpen { get; private set; }

    public void OpenGoTo()
    {
        ErrorMessage = null;
        GoToOpen = true;
    }

    public void CloseGoTo() => GoToOpen = false;

    /// <summary>
    /// What a slew to a target typed in the dialog would do; null when it cannot be read or that cannot be told.
    /// Another command may hold it up, so it is not for the page's own thread, and is given what was typed as it began.
    /// </summary>
    public SlewPreview? PreviewGoTo(string rightAscension, string declination)
    {
        if (!TryNumber(rightAscension, out var hours) || !TryNumber(declination, out var degrees))
            return null;
        try
        {
            return _panel.PreviewSlew(new EquatorialCoordinates(hours, degrees));
        }
        catch (Exception)
        {
            return null; // The slew itself says what is wrong, once it is asked for.
        }
    }

    /// <summary>Slews to the target typed in the dialog.</summary>
    public void ConfirmSlew() => Confirm(() => _panel.Slew(Target()));

    /// <summary>Syncs the mount to the target typed in the dialog.</summary>
    public void ConfirmSync() => Confirm(() => _panel.Sync(Target()));

    // Closed first, so that a second click finds nothing to confirm; open again, with the reason, if refused.
    private void Confirm(Action command)
    {
        lock (_gate)
        {
            if (!GoToOpen) return;
            GoToOpen = false;
        }
        if (!Try(command)) GoToOpen = true;
    }

    /// <summary>The mount's guide pulses to choose from.</summary>
    public IReadOnlyList<GuidePulse> GuidePulses => State.GuidePulses ?? SlotSettings.DefaultGuidePulses;

    /// <summary>
    /// The pulse the guide buttons send: 1 to 10 for one of <see cref="GuidePulses"/>, or 0 for the mount's own
    /// guide rate.
    /// </summary>
    public int PulseChoice
    {
        get => _pulseChoice;
        set
        {
            if (value == _pulseChoice) return;
            _pulseChoice = value;
            if (Chosen is { } pulse) _panel.Announce(MountAnnouncement.PulseRate, Figure(pulse.DegreesPerSecond));
            else _panel.Announce(MountAnnouncement.PulseRateUsual);
        }
    }

    private static string Figure(double value) => value.ToString(CultureInfo.CurrentCulture);

    /// <summary>How long a pulse lasts and the pause before the next, in milliseconds.</summary>
    public (int DurationMs, int IntervalMs) PulseTiming =>
        Chosen is { } pulse ? (pulse.DurationMs, pulse.IntervalMs) : (UsualPulseMs, UsualPulseMs);

    private GuidePulse? Chosen =>
        PulseChoice >= 1 && PulseChoice <= GuidePulses.Count ? GuidePulses[PulseChoice - 1] : null;

    /// <summary>Sends the chosen pulse once.</summary>
    public void PulseOnce(GuideDirection direction)
    {
        AnnounceGuide(direction);
        Pulse(direction, PulseTiming.DurationMs, Chosen?.DegreesPerSecond);
    }

    // Once for each press, however many pulses it sends.
    private void AnnounceGuide(GuideDirection direction) => _panel.Announce(direction switch
    {
        GuideDirection.North => MountAnnouncement.GuideNorth,
        GuideDirection.South => MountAnnouncement.GuideSouth,
        GuideDirection.East => MountAnnouncement.GuideEast,
        _ => MountAnnouncement.GuideWest
    });

    /// <summary>
    /// A guide button has gone down: sends the chosen pulse, and another after each pulse and its interval until
    /// <see cref="StopPulses"/>. Ends by itself if a pulse is refused.
    /// </summary>
    public Task StartPulses(GuideDirection direction)
    {
        var (duration, interval) = PulseTiming;
        var speed = Chosen?.DegreesPerSecond;
        var released = new CancellationTokenSource();
        var stops = _panel.Stops;
        AnnounceGuide(direction);
        lock (_gate)
        {
            if (_pulsing.Remove(direction, out var before)) before.Cancel();
            _pulsing[direction] = released;
        }
        return Task.Run(() => Repeat(direction, duration, interval, speed, stops, released.Token));
    }

    /// <summary>A guide button has come up. The pulse under way finishes.</summary>
    public void StopPulses(GuideDirection direction)
    {
        lock (_gate)
        {
            if (_pulsing.Remove(direction, out var released)) released.Cancel();
        }
    }

    private void StopAllPulses()
    {
        foreach (var direction in Enum.GetValues<GuideDirection>()) StopPulses(direction);
    }

    private async Task Repeat(
        GuideDirection direction, int duration, int interval, double? speed, long stops,
        CancellationToken released)
    {
        try
        {
            // The first goes even if the button is already up again: that was a click.
            while (_panel.Stops == stops && Pulse(direction, duration, speed))
            {
                if (_panel.Stops != stops)
                {
                    // A stop came as the pulse went out.
                    Try(_panel.Abort, keepMessage: true);
                    break;
                }
                await Task.Delay(duration + interval, released);
                // A pulse may run a little long, and the next one on its axis would be refused.
                for (var waited = 0; waited < 100 && Pulsing(direction); waited++) await Task.Delay(10, released);
                released.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            // Let go.
        }
    }

    private bool Pulsing(GuideDirection direction)
    {
        var snapshot = _panel.Read().Snapshot;
        return direction is GuideDirection.North or GuideDirection.South
            ? snapshot?.IsPulseGuidingDec == true
            : snapshot?.IsPulseGuidingRa == true;
    }

    /// <summary>
    /// Whether choosing a rate is spoken. The phone's hand control turns it off: it is there beside the mount, and
    /// the rate is on its buttons.
    /// </summary>
    public bool SpeakRate { get; init; } = true;

    /// <summary>The mount's rates to choose from.</summary>
    public IReadOnlyList<double> MoveRates => State.MoveRates ?? SlotSettings.DefaultMoveRates;

    /// <summary>
    /// Degrees per second for the direction buttons: of the mount's rates, the nearest to the one last chosen.
    /// </summary>
    public double MoveRate
    {
        get => MoveRates.MinBy(rate => Math.Abs(rate - _chosen));
        set
        {
            var before = MoveRate;
            _chosen = value;
            if (MoveRate == before) return;
            if (SpeakRate) _panel.Announce(MountAnnouncement.MoveRate, Figure(MoveRate));
            _panel.NoteHandSpeed(Speed, MoveRate > before);
        }
    }

    /// <summary>
    /// Takes a rate for the direction buttons without saying it or noting it as chosen: for a page that sets, by
    /// itself, the rate it shows, as it opens and each time it reads the mount. Nobody did that, and the client
    /// watchdog must not take it for someone's use of the page. A rate someone picks is <see cref="MoveRate"/>.
    /// </summary>
    public void RestoreMoveRate(double degreesPerSecond) => _chosen = degreesPerSecond;

    // The rate's place in the list, from 1, which is the hand control's speed in the log.
    private int Speed
    {
        get
        {
            var rate = MoveRate;
            for (var i = 0; i < MoveRates.Count; i++)
                if (MoveRates[i] == rate) return i + 1;
            return 1;
        }
    }

    // The pad button as drawn, before any flip, as the log names it.
    private void NoteMove(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        var across = moves.Where(m => m.Axis == Axis.Axis1).Select(m => m.Sign).FirstOrDefault();
        var upward = moves.Where(m => m.Axis == Axis.Axis2).Select(m => m.Sign).FirstOrDefault();
        _panel.NoteHandMove((Math.Sign(upward), Math.Sign(across)) switch
        {
            (1, 1) => "NW",
            (1, -1) => "NE",
            (-1, 1) => "SW",
            (-1, -1) => "SE",
            (1, _) => "Up",
            (-1, _) => "Down",
            (_, 1) => "Left",
            _ => "Right"
        }, Speed);
    }

    public void Refresh()
    {
        // Read first, so that a state older than the command is never taken to follow it.
        bool sent;
        lock (_gate) sent = _latchSent == _latchNumber;
        var (seen, session) = (_autoHomeSeen, AutoHomeSession);
        var read = _panel.Read();
        State = read;
        Pec = read.Connected && read.Choices?.ShowPecTab == true ? _panel.ReadPecStatus() : default;
        DropEndedLatch(sent);
        FollowAutoHome(read, seen, session);
    }

    // Something else may have stopped the mount: another page, STOP ALL, the tray or a limit.
    private void DropEndedLatch(bool sent)
    {
        var stops = _panel.Stops;
        lock (_gate)
        {
            if (_latched is not { } latched || State.Snapshot is not { } now) return;
            var moving = sent && now.Slew == SlewState.MoveAxis;
            if (_latchedStops == stops && (!sent || moving || !_latchedMoving))
            {
                _latchedMoving |= moving;
                return;
            }
            _latched = null;
            foreach (var (axis, _) in latched) _held.Remove(axis);
        }
    }

    [RelayCommand]
    private void Connect() => Try(_panel.Connect);

    [RelayCommand]
    private void Disconnect() => Try(_panel.Disconnect);

    [RelayCommand]
    private void ToggleTracking() => Try(() => _panel.SetTracking(!(State.Snapshot?.Tracking ?? false)));

    /// <summary>Turns tracking the way that was asked for, whatever it is now: the answer to a question.</summary>
    public void SetTracking(bool on) => Try(() => _panel.SetTracking(on));

    /// <summary>Turns periodic error correction's playback on or off, as asked.</summary>
    public void SetPec(bool on) => Try(() => _panel.SetPecPlayback(on));

    /// <summary>Turns the controller's periodic error correction on or off, as asked.</summary>
    public void SetPPec(bool on) => Try(() => _panel.SetPPec(on));

    public void SetTrackingRate(TrackingRate rate) => Try(() => _panel.SetTrackingRate(rate));

    /// <summary>Someone is here: the client watchdog starts its wait again.</summary>
    public void KeepGoing() => Try(_panel.KeepGoing);

    [RelayCommand]
    private void Slew() => Try(() => _panel.Slew(Target()));

    [RelayCommand]
    private void Sync() => Try(() => _panel.Sync(Target()));

    [RelayCommand]
    private void Abort() => Try(() =>
    {
        ForgetMoves();
        _panel.Abort();
    });

    /// <summary>
    /// The Actions card's Stop: an emergency stop of this mount alone, tracking included, whoever set it moving.
    /// It does not wait behind the page's other commands.
    /// </summary>
    public void Stop() => Try(() =>
    {
        ForgetMoves();
        _panel.EmergencyStop();
    });

    /// <summary>
    /// How many times the mount has been told to stop: read as a command is asked for, for
    /// <see cref="UnlessStoppedSince"/>.
    /// </summary>
    public long Stops => _panel.Stops;

    /// <summary>
    /// Gives a command that was asked for when <see cref="Stops"/> read <paramref name="asked"/> and has waited for a
    /// thread since, as a phone's page gives its commands away from the thread that handles its Stop. One still
    /// waiting when the mount is stopped is not given. One that a stop overtakes on its way to the mount is stopped
    /// again, and tracking that it turned on is turned off again, as for the direction buttons and the spiral search.
    /// </summary>
    public void UnlessStoppedSince(long asked, Action command)
    {
        if (_panel.Stops != asked) return;
        var before = _panel.Read().Snapshot;
        command();
        if (_panel.Stops == asked) return;
        Try(() =>
        {
            // A mount that the command disconnected has nothing left to stop.
            if (_panel.Read().Snapshot is not { } now) return;
            _panel.Abort();
            if (before is { Tracking: false } && now.Tracking) _panel.SetTracking(false);
        }, keepMessage: true);
    }

    // Nothing the page has started may carry on, or start again, after a stop.
    private void ForgetMoves()
    {
        StopAllPulses();
        Unlatch();
        lock (_gate) _held.Clear();
    }

    [RelayCommand]
    private void TogglePPec() => Try(() => _panel.SetPPec(!(State.PPec?.On ?? false)));

    /// <summary>Whether software PEC can be switched on, and whether it is.</summary>
    public PecStatus Pec { get; private set; }

    /// <summary>Switches software PEC playback of the chosen curve.</summary>
    public void TogglePec() => Try(() => _panel.SetPecPlayback(!Pec.Playing));

    /// <summary>Turns the client watchdog on or off: the same setting as on the Setup page.</summary>
    public void ToggleWatchdog() => Try(() => _panel.SetWatchdog(State.Choices?.WatchdogOn != true));

    /// <summary>Starts PEC playback of a curve that is probably out of step, as the owner has agreed to.</summary>
    public void StartPecAnyway() => Try(() => _panel.SetPecPlayback(true, true));

    /// <summary>Starts or stops pPEC training.</summary>
    public void SetPPecTraining(bool on) => Try(() => _panel.SetPPecTraining(on));

    [RelayCommand]
    private void FlipSideOfPier() => Try(_panel.FlipSideOfPier);

    /// <summary>What the mount said of itself when last asked, while its dialog is open.</summary>
    public GS.Mounts.Abstractions.Drivers.MountInformation? MountInfo { get; private set; }

    [RelayCommand]
    private void OpenMountInfo() => Try(() => MountInfo = _panel.ReadMountInformation(), announce: false);

    /// <summary>Closes the mount information dialog.</summary>
    public void CloseMountInfo() => MountInfo = null;

    [RelayCommand]
    private void Park() => Try(_panel.Park);

    [RelayCommand]
    private void Unpark() => Try(_panel.Unpark);

    [RelayCommand]
    private void SetPark() => Try(_panel.SetPark);

    /// <summary>Links the mount again to the saved site it used before a program changed its site.</summary>
    public void GoBackToSavedSite() => Try(() => _panel.GoBackToSavedSite());

    [RelayCommand]
    private void FindHome() => Try(_panel.FindHome);

    // ---- Auto home, GSServer's dialog ---------------------------------------------------------------------

    /// <summary>The side saddle offsets offered, as GSServer's list.</summary>
    public static IReadOnlyList<int> AutoHomeOffsets { get; } = [0, -90, 90];

    /// <summary>The shortest search offered, in degrees.</summary>
    public const int ShortestSearch = 20;

    /// <summary>The longest.</summary>
    public const int LongestSearch = 179;

    // The dialog has seen its search under way, so its end closes the dialog.
    private volatile bool _autoHomeSeen;
    // Start and Cancel take turns, so that a Cancel finds the search a Start was still sending.
    private readonly Lock _autoHomeCommands = new();
    private int _autoHomeSession;

    /// <summary>
    /// Which showing of the dialog this is; it changes as the dialog opens and closes. A click takes it with it.
    /// </summary>
    public int AutoHomeSession => Volatile.Read(ref _autoHomeSession);

    /// <summary>The auto home dialog is showing.</summary>
    public bool AutoHomeOpen { get; private set; }

    /// <summary>A search has been started, or is under way.</summary>
    public bool AutoHomeRunning => _autoHomeSeen || State.AutoHomeProgress is not null;

    /// <summary>How far to search on each axis.</summary>
    public int AutoHomeLimit { get; set; } = 100;

    /// <summary>The side saddle offset, kept while the page is.</summary>
    public int AutoHomeOffset { get; set; }

    /// <summary>Where the mount's home sensors are said to be.</summary>
    public AxisPosition AutoHomeSensor => State.AutoHomeSensor ?? new AxisPosition(90, 90);

    /// <summary>How the search the dialog watched ended, to be shown until dismissed; otherwise null.</summary>
    public AutoHomeOutcome? AutoHomeEnded { get; private set; }

    /// <summary>Dismisses the result.</summary>
    public void CloseAutoHomeEnded() => AutoHomeEnded = null;

    public void OpenAutoHome()
    {
        AutoHomeEnded = null;
        ErrorMessage = null;
        Refresh();
        if (!State.HomeSensor) return;
        // As GSServer, the search distance starts at 100 each time.
        AutoHomeLimit = 100;
        _autoHomeSeen = State.AutoHomeProgress is not null;
        Interlocked.Increment(ref _autoHomeSession);
        AutoHomeOpen = true;
    }

    [RelayCommand]
    private void AutoHome() => StartAutoHome(AutoHomeSession);

    /// <summary>
    /// Starts the search asked for in one showing of the dialog. The dialog stays, showing how far it has got.
    /// </summary>
    public void StartAutoHome(int session)
    {
        lock (_autoHomeCommands)
        {
            // Cancelled before it was sent, or already under way: a second search would end the first.
            if (session != AutoHomeSession || AutoHomeRunning) return;
            var offset = State.Mode == AlignmentMode.GermanPolar ? AutoHomeOffset : 0;
            if (Try(() => _panel.AutoHome(AutoHomeLimit, offset))) _autoHomeSeen = true;
        }
    }

    /// <summary>Saves one sensor position.</summary>
    public void SetAutoHomeSensor(Axis axis, double degrees)
    {
        var now = AutoHomeSensor;
        Try(() => _panel.SaveAutoHomeSensor(axis == Axis.Axis1
            ? now with { Axis1Degrees = degrees }
            : now with { Axis2Degrees = degrees }));
    }

    /// <summary>Puts the sensor positions back to 90, 90.</summary>
    public void ResetAutoHomeSensor() => Try(() => _panel.SaveAutoHomeSensor(null));

    /// <summary>Closes the dialog, stopping its search if one is under way.</summary>
    public void CancelAutoHome()
    {
        lock (_autoHomeCommands)
        {
            Refresh();
            // Only a search is stopped: whatever else the mount does goes on.
            var stopping = State.AutoHomeProgress is not null;
            if (stopping && !Try(() =>
                {
                    ForgetMoves();
                    _panel.Abort();
                })) return;
            CloseAutoHome();
            // Whoever cancelled needs no telling; a search that had already ended keeps its result.
            if (stopping) AutoHomeEnded = null;
        }
    }

    private void CloseAutoHome()
    {
        Interlocked.Increment(ref _autoHomeSession);
        (AutoHomeOpen, _autoHomeSeen) = (false, false);
    }

    // As GSServer, the dialog closes when the search ends, however it ends; the result then takes its place. Only
    // a state read after the search was seen can say that it has ended.
    private void FollowAutoHome(MountPanelState read, bool seen, int session)
    {
        if (!AutoHomeOpen || session != AutoHomeSession) return;
        if (read.Capabilities is null)
        {
            if (seen) AutoHomeEnded = new AutoHomeOutcome(AutoHomeEnd.Disconnected);
            CloseAutoHome();
        }
        else if (read.AutoHomeProgress is not null) _autoHomeSeen = true;
        else if (seen)
        {
            AutoHomeEnded = read.AutoHomeOutcome;
            CloseAutoHome();
        }
    }

    /// <summary>One pulse, at the mount's guide rate unless a speed is given. False if it was refused.</summary>
    public bool Pulse(GuideDirection direction, int milliseconds, double? degreesPerSecond = null) =>
        Try(() => _panel.PulseGuide(direction, milliseconds, degreesPerSecond));

    /// <summary>The left and right buttons move axis 1 the other way.</summary>
    public bool FlipEastWest { get; set; }

    /// <summary>The up and down buttons move axis 2 the other way.</summary>
    public bool FlipNorthSouth { get; set; }

    /// <summary>The buttons are the phone's, marked N, S, E and W: they go where those are on the sky.</summary>
    public bool LettersFollowSky { get; set; }

    /// <summary>
    /// A click starts a direction button's move and the next click, on any of them, stops it, as GSServer's
    /// One Click Start.
    /// </summary>
    public bool OneClick
    {
        get => _oneClick;
        set
        {
            _oneClick = value;
            if (!value && Unlatch() is { } moving) _ = StopMoves(moving);
        }
    }

    /// <summary>A person switches One click, which is said; setting the property is not.</summary>
    public void ChooseOneClick(bool on)
    {
        OneClick = on;
        _panel.Announce(on ? MountAnnouncement.OneClickOn : MountAnnouncement.OneClickOff);
    }

    public void ChooseFlipEastWest(bool on)
    {
        FlipEastWest = on;
        _panel.Announce(on ? MountAnnouncement.FlipEastWestOn : MountAnnouncement.FlipEastWestOff);
    }

    public void ChooseFlipNorthSouth(bool on)
    {
        FlipNorthSouth = on;
        _panel.Announce(on ? MountAnnouncement.FlipNorthSouthOn : MountAnnouncement.FlipNorthSouthOff);
    }

    // The button as it is drawn on the pad, before any flip.
    private static MountAnnouncement Direction(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        var across = moves.Where(m => m.Axis == Axis.Axis1).Select(m => m.Sign).FirstOrDefault();
        var upward = moves.Where(m => m.Axis == Axis.Axis2).Select(m => m.Sign).FirstOrDefault();
        return (Math.Sign(upward), Math.Sign(across)) switch
        {
            (1, 1) => MountAnnouncement.MoveUpLeft,
            (1, -1) => MountAnnouncement.MoveUpRight,
            (-1, 1) => MountAnnouncement.MoveDownLeft,
            (-1, -1) => MountAnnouncement.MoveDownRight,
            (1, _) => MountAnnouncement.MoveUp,
            (-1, _) => MountAnnouncement.MoveDown,
            (_, 1) => MountAnnouncement.MoveLeft,
            _ => MountAnnouncement.MoveRight
        };
    }

    /// <summary>This button's move was started by a click and goes on.</summary>
    public bool IsLatched(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        lock (_gate) return ReferenceEquals(_latched, moves);
    }

    /// <summary>
    /// The direction keys do nothing: setup says so, and the mount is slewing to a place rather than being moved by
    /// hand.
    /// </summary>
    public bool KeysDisabled => State is { Choices.DisableKeysOnGoTo: true, Snapshot.Slew: not (SlewState.None or SlewState.Settling or SlewState.MoveAxis) };

    /// <summary>This button would go further past a limit already passed: it is greyed, and starts nothing.</summary>
    public bool GoesPastLimit(IReadOnlyList<(Axis Axis, int Sign)> moves) =>
        Turned(moves).Any(m => State.PastLimit.Has(m.Axis, m.Sign));

    /// <summary>A greyed button has gone down: nothing starts, but a move that a click left going ends.</summary>
    public Task PressGreyed() => OneClick && Unlatch() is { } moving ? StopMoves(moving) : Task.CompletedTask;

    // The buttons' signs as the two Flip boxes of the setup turn them, and as the sky does where the buttons go by it:
    // from the state the page is showing, so that a press does what the page's greying says it will.
    private (Axis Axis, int Sign)[] Turned(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        var sky = LettersFollowSky ? State.Sky : default;
        return
        [
            .. moves.Select(m => (m.Axis, sky.Turn(m.Axis,
                (m.Axis == Axis.Axis1 ? FlipEastWest : FlipNorthSouth) ? -m.Sign : m.Sign)))
        ];
    }

    /// <summary>A direction button of the pad has gone down.</summary>
    public Task Press(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        if (KeysDisabled) return Task.CompletedTask;
        var turned = Turned(moves);
        if (!OneClick)
        {
            _panel.Announce(Direction(moves));
            NoteMove(moves);
            return StartMoves(turned);
        }
        if (Unlatch() is { } moving) return StopMoves(moving);
        _panel.Announce(Direction(moves));
        NoteMove(moves);
        var stops = _panel.Stops;
        lock (_gate)
        {
            (_latched, _latchedStops, _latchedMoving) = (moves, stops, false);
            _latchNumber++;
        }
        return StartMoves(turned);
    }

    /// <summary>The same button has come up. With one click, that changes nothing.</summary>
    public Task Release(IReadOnlyList<(Axis Axis, int Sign)> moves) =>
        OneClick ? Task.CompletedTask : StopMoves(moves);

    private IReadOnlyList<(Axis Axis, int Sign)>? Unlatch()
    {
        lock (_gate)
        {
            var moving = _latched;
            _latched = null;
            return moving;
        }
    }

    /// <summary>A step of the spiral search in right ascension, in seconds of arc. Applies at the next New.</summary>
    public int SpiralWidthArcseconds { get; set; } = 4800;

    /// <summary>A step of the spiral search in declination, in seconds of arc. Applies at the next New.</summary>
    public int SpiralHeightArcseconds { get; set; } = 4800;

    /// <summary>Refuse points needing a meridian flip, and start afresh once moved out of reach.</summary>
    public bool SpiralLimits { get; set; } = true;

    /// <summary>The point of the search last gone to; 0 is its centre.</summary>
    public int SpiralIndex => _spiralAt;

    /// <summary>The search's reach in degrees, to a tenth, or 0 without a search.</summary>
    public double SpiralDistanceDegrees
    {
        get
        {
            lock (_spiralGate) return _spiral is null ? 0 : Math.Round(_spiral.ReachDegrees, 1);
        }
    }

    /// <summary>Where a point of the search is, or null without a search or beyond a pole.</summary>
    public EquatorialCoordinates? SpiralPoint(int index)
    {
        lock (_spiralGate)
        {
            try
            {
                return _spiral?.At(index);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    public SpiralPointState SpiralStateOf(int index)
    {
        lock (_spiralGate)
        {
            if (_spiral is null) return SpiralPointState.Clear;
            if (index == _spiralAt) return SpiralPointState.Current;
            return _visited.Contains(index) ? SpiralPointState.Visited : SpiralPointState.Clear;
        }
    }

    /// <summary>A new search centred where the mount points, with tracking on. The mount does not move.</summary>
    public void SpiralNew()
    {
        var stops = _panel.Stops;
        Try(() =>
        {
            lock (_spiralCommands)
            {
                // A new search tracks from the start, once it is known that it can be laid.
                var now = Current();
                Lay(now);
                Tracked(now, stops);
                _panel.Announce(MountAnnouncement.SpiralNew);
            }
        });
    }

    /// <summary>Forgets the search.</summary>
    public void SpiralClear()
    {
        _panel.Announce(MountAnnouncement.SpiralClear);
        lock (_spiralGate)
        {
            _spiral = null;
            _spiralAt = 0;
            _visited.Clear();
        }
    }

    /// <summary>Slews to the next point outwards.</summary>
    public void SpiralOut() => Move(1);

    /// <summary>Slews to the point before.</summary>
    public void SpiralIn() => Move(-1);

    // Stops are counted from the click, as for the direction buttons.
    private void Move(int step)
    {
        var stops = _panel.Stops;
        Try(() =>
        {
            SpiralMove(step, stops);
            _panel.Announce(step > 0 ? MountAnnouncement.SpiralOut : MountAnnouncement.SpiralIn);
        });
    }

    /// <summary>Slews to any point of the search.</summary>
    public void SpiralGoTo(int index)
    {
        var stops = _panel.Stops;
        Try(() =>
        {
            lock (_spiralCommands)
            {
                var search = Search().Spiral
                             ?? throw new InvalidOperationException("There is no spiral yet: choose New");
                GoToPoint(search, index, Current(), stops);
            }
        });
    }

    // Turns tracking on for the search if it was off. Returns whether it was on already.
    private bool Tracked(MountSnapshot now, long stops)
    {
        if (!now.Tracking) UnlessStopped(stops, now.Tracking, () => _panel.SetTracking(true));
        return now.Tracking;
    }

    // A command of the search is not sent after a stop, and one that a stop overtook is undone.
    private void UnlessStopped(long stops, bool wasTracking, Action command)
    {
        const string Stopped = "The mount was stopped: the spiral search did not go on";
        if (_panel.Stops != stops) throw new InvalidOperationException(Stopped);
        command();
        if (_panel.Stops == stops) return;
        _panel.Abort();
        if (!wasTracking) _panel.SetTracking(false);
        throw new InvalidOperationException(Stopped);
    }

    private (SpiralSearch? Spiral, int At) Search()
    {
        lock (_spiralGate) return (_spiral, _spiralAt);
    }

    // Where the mount is, for a command that depends on it.
    private MountSnapshot Current()
    {
        var state = _panel.Read();
        var snapshot = state.Snapshot ?? throw new InvalidOperationException("The mount is not connected");
        return state.Stale
            ? throw new InvalidOperationException("The mount's position is out of date")
            : snapshot;
    }

    // Called with _spiralCommands held.
    private SpiralSearch Lay(MountSnapshot now)
    {
        if (SpiralWidthArcseconds is < 1 or > 36000 || SpiralHeightArcseconds is < 1 or > 36000)
            throw new InvalidOperationException("A spiral step is 1 to 36000 arc seconds");
        var search = new SpiralSearch(now.RaDec, SpiralWidthArcseconds / 3600.0, SpiralHeightArcseconds / 3600.0);
        lock (_spiralGate)
        {
            _spiral = search;
            _spiralAt = 0;
            _visited.Clear();
        }
        return search;
    }

    // Called with _spiralCommands held.
    private void GoToPoint(SpiralSearch search, int index, MountSnapshot now, long stops)
    {
        var target = search.At(index);
        if (SpiralLimits && _panel.WouldFlip(target))
            throw new InvalidOperationException("That point of the spiral needs a meridian flip");
        // Tracking goes on only for a point that has passed every check, and off again if the mount refuses it.
        var wasTracking = Tracked(now, stops);
        try
        {
            UnlessStopped(stops, wasTracking, () => _panel.SlewKeepingSide(target));
        }
        catch when (!wasTracking && _panel.Stops == stops)
        {
            _panel.SetTracking(false);
            throw;
        }
        lock (_spiralGate)
        {
            // Cleared while the slew was being sent.
            if (!ReferenceEquals(_spiral, search)) return;
            if (index != _spiralAt) _visited.Add(_spiralAt);
            _spiralAt = index;
        }
    }

    public double CameraWidthMm { get; set; }
    public double CameraHeightMm { get; set; }
    public double EyepieceStopMm { get; set; }
    public double FocalLengthMm { get; set; } = 1260;

    /// <summary>Whether a tab (its address word) is on the mount's pages; the main and setup tabs always are.</summary>
    public bool TabShown(string tab) => tab switch
    {
        "charts" => State.Choices?.ShowChartsTab != false,
        "snap" => State.Choices?.ShowSnapTab != false,
        "model" => State.Choices?.ShowModelTab != false,
        "stats" => State.Choices?.ShowStatsTab != false,
        // Off unless chosen in Setup.
        "pec" => State.Choices?.ShowPecTab == true,
        "gym" => State.Choices?.ShowGymTab == true,
        "polar" => State.Choices?.ShowPolarTab != false,
        // Only while the pointing model runs.
        "points" => State.Choices is { ShowPointsTab: true, PointingOn: true },
        _ => true
    };

    /// <summary>Takes the spiral search's steps and limits kept for the mount.</summary>
    public void UseSavedSpiral()
    {
        if (State.Spiral is not { } spiral) return;
        (SpiralWidthArcseconds, SpiralHeightArcseconds, SpiralLimits) = (spiral.WidthArcseconds, spiral.HeightArcseconds, spiral.Limits);
    }

    /// <summary>Keeps the spiral search's steps and limits for the mount.</summary>
    public bool SaveSpiral() => Try(
        () => _panel.SaveSpiral(new SpiralSettings(SpiralWidthArcseconds, SpiralHeightArcseconds, SpiralLimits)),
        announce: false);

    /// <summary>Takes the focal length, eyepiece and camera sizes saved in setup; a size not saved is left as it is.</summary>
    public void UseSavedOptics()
    {
        if (State.Optics is not { } optics) return;
        if (optics.FocalLengthMm > 0) FocalLengthMm = optics.FocalLengthMm;
        if (optics.EyepieceStopMm > 0) EyepieceStopMm = optics.EyepieceStopMm;
        if (optics.CameraWidthMm > 0) CameraWidthMm = optics.CameraWidthMm;
        if (optics.CameraHeightMm > 0) CameraHeightMm = optics.CameraHeightMm;
    }

    /// <summary>The step the calculator last found, in seconds of arc; 0 before it has.</summary>
    public int CalculatedWidth { get; private set; }

    public int CalculatedHeight { get; private set; }

    public void CalculateCamera() => Calculate(() =>
        (FieldOfView.Camera(CameraWidthMm, FocalLengthMm), FieldOfView.Camera(CameraHeightMm, FocalLengthMm)));

    public void CalculateEyepiece() => Calculate(() =>
    {
        var side = FieldOfView.Eyepiece(EyepieceStopMm, FocalLengthMm);
        return (side, side);
    });

    /// <summary>Takes the calculated step for the search.</summary>
    public void AcceptCalculation()
    {
        if (CalculatedWidth <= 0 || CalculatedHeight <= 0) return;
        (SpiralWidthArcseconds, SpiralHeightArcseconds) = (CalculatedWidth, CalculatedHeight);
    }

    // A sum, not a command to the mount: a figure missing from it is shown, and the mount's voice says nothing.
    private void Calculate(Func<(int Width, int Height)> sum) => Try(() =>
    {
        (CalculatedWidth, CalculatedHeight) = (0, 0);
        if (FocalLengthMm is not > 0) throw new InvalidOperationException("The focal length is needed");
        var (width, height) = sum();
        if (width <= 0 || height <= 0) throw new InvalidOperationException("The sizes in millimetres are needed");
        (CalculatedWidth, CalculatedHeight) = (width, height);
    }, announce: false);

    // As GSServer SpiralMove, with its limits.
    private void SpiralMove(int step, long stops)
    {
        lock (_spiralCommands)
        {
            var now = Current();
            var (search, at) = Search();
            if (search is null
                || (SpiralLimits && SpiralSearch.Separation(now.RaDec, search.Centre) > search.ReachDegrees))
                (search, at) = (Lay(now), 0);
            var next = at + step;
            if (next < 0) throw new InvalidOperationException("This is the centre of the spiral");
            if (next > SpiralSearch.Last) throw new InvalidOperationException("This is the end of the spiral");
            GoToPoint(search, next, now, stops);
        }
    }

    /// <summary>
    /// A direction button has gone down. Returns at once, as a page does one thing at a time and STOP ALL must
    /// not wait for the mount.
    /// </summary>
    public Task StartMove(Axis axis, int sign) => StartMoves([(axis, sign)]);

    /// <summary>
    /// A button that moves along one axis or, on a diagonal, both has gone down. If either axis is refused,
    /// neither is left moving.
    /// </summary>
    public Task StartMoves(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        var rate = MoveRate;
        var stops = _panel.Stops;
        lock (_gate)
        {
            foreach (var (axis, _) in moves)
            {
                _held.Add(axis);
                _starts[(int)axis]++;
            }
            var latch = _latchNumber;
            return Send(() =>
            {
                Move(moves, rate, stops);
                lock (_gate) _latchSent = latch;
            });
        }
    }

    /// <summary>The same button has come up.</summary>
    public Task StopMoves(IReadOnlyList<(Axis Axis, int Sign)> moves) =>
        Task.WhenAll(moves.Select(move => StopMove(move.Axis)));

    private void Move(IReadOnlyList<(Axis Axis, int Sign)> moves, double rate, long stops)
    {
        var started = new List<Axis>();
        try
        {
            foreach (var (axis, sign) in moves)
            {
                // Stopped since the button went down: it must not start now.
                if (_panel.Stops != stops) break;
                _panel.MoveAxis(axis, sign * rate);
                started.Add(axis);
            }
            if (_panel.Stops == stops) return;
            // A stop came as it started: stop again what has just been started.
            Unlatch();
            foreach (var axis in started) _panel.MoveAxis(axis, 0);
        }
        catch
        {
            Unlatch();
            // An axis that will not stop here stays held, so the button's release tries again.
            foreach (var axis in started)
            {
                try
                {
                    _panel.MoveAxis(axis, 0);
                }
                catch (Exception)
                {
                    // The refusal that began this is the one to report.
                }
            }
            throw;
        }
    }

    /// <summary>
    /// A direction button has come up, or the pointer has left it. The axis stays held until a stop gets through,
    /// so that leaving the page tries again.
    /// </summary>
    public Task StopMove(Axis axis)
    {
        lock (_gate)
        {
            if (!_held.Contains(axis)) return Task.CompletedTask;
            var start = _starts[(int)axis];
            return Send(() =>
            {
                _panel.MoveAxis(axis, 0);
                _panel.NoteHandStop(axis);
                lock (_gate)
                {
                    // Not if the button has gone down again meanwhile.
                    if (_starts[(int)axis] == start) _held.Remove(axis);
                }
            }, stopping: true);
        }
    }

    /// <summary>Stops whatever this page set moving and has not stopped, and its repeating pulses.</summary>
    public Task ReleaseMoves()
    {
        StopAllPulses();
        Unlatch();
        Axis[] held;
        lock (_gate) held = [.. _held];
        return Task.WhenAll(held.Select(StopMove));
    }

    /// <summary>The page is closing, perhaps with a button down.</summary>
    public void Dispose() => ReleaseMoves().Wait(TimeSpan.FromSeconds(15));

    // Called with _gate held.
    private Task Send(Action command, bool stopping = false) => _moves = _moves.ContinueWith(
        _ => Try(command, keepMessage: stopping), CancellationToken.None, TaskContinuationOptions.None,
        TaskScheduler.Default);

    private EquatorialCoordinates Target() => new(
        Number(TargetRightAscension, "Right ascension", RightAscensionBox),
        Number(TargetDeclination, "Declination", DeclinationBox));

    // What each box of a target may hold.
    private static readonly (double Least, double Most) RightAscensionBox = (0, 24), DeclinationBox = (-90, 90);

    private static double Number(string text, string name, (double Least, double Most) box) =>
        Within(text, box, out var value)
            ? value
            : throw new FormatException($"{name} must be a number from {box.Least} to {box.Most}");

    private static bool Within(string text, (double Least, double Most) box, out double value) =>
        TryNumber(text, out value) && value >= box.Least && value <= box.Most;

    private static bool TryNumber(string text, out double value) =>
        CoordinateText.TryParseNumber(text, CultureInfo.CurrentCulture, out value);

    // A stop that follows by itself leaves any message where the user can read it.
    private bool Try(Action action, bool keepMessage = false, bool announce = true,
        [System.Runtime.CompilerServices.CallerMemberName] string command = "")
    {
        try
        {
            action();
            if (!keepMessage) ErrorMessage = null;
            Refresh();
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the command, the message is for the person who gave it.
            ErrorMessage = e.Message;
            // Logged too, as an error: what is spoken and shown is otherwise gone.
            try { _panel.NoteFailure(command, e); }
            catch (Exception) { /* the log must not hide the message */ }
            if (announce) _panel.Announce(MountAnnouncement.Refused);
        }
        Refresh();
        return false;
    }
}
