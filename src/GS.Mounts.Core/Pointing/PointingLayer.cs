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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// ITelescopeV4 motion for one axis-level mount (spec section 9.2): slews, tracking, park, home, sync, guiding,
/// limits and the state rules between them. One instance per slot session.
/// </summary>
/// <remarks>
/// <para>
/// A long motion (slew, park, home) runs on a thread of its own, and there is at most one. Commands are carried
/// out one at a time; a new slew replaces the motion running, except that only <see cref="AbortSlew"/> and
/// <see cref="EmergencyStop"/> end a park.
/// </para>
/// <para>
/// The owner calls <see cref="Update()"/> after each poll. Limits are checked and altazimuth rates refreshed there.
/// </para>
/// </remarks>
public sealed class PointingLayer : IDisposable
{
    private const double InitialisedWithin = 0.1;  // degrees; GSServer's test for a mount just switched on
    private const int MaximumPulseMilliseconds = 30_000;
    // The most that backlash adds to a pulse, as GSServer: a guiding application gives up on a longer one.
    private const int MaximumBacklashMilliseconds = 1000;
    private static readonly TimeSpan StopPoll = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);
    // How long an axis is left to brake before its stop is sent again.
    private static readonly TimeSpan StopAgainAfter = TimeSpan.FromSeconds(1);
    private const string DidNotStop = "The axes did not stop";
    // An altazimuth pulse is aimed over at least this long, so that a very short one does not ask for a high rate.
    private static readonly TimeSpan ShortestAim = TimeSpan.FromMilliseconds(200);
    private static readonly Axis[] BothAxes = [Axis.Axis1, Axis.Axis2];
    // Time an altazimuth mount is given to close on its target after a slew, before it counts as arrived.
    private static readonly TimeSpan AltAzSettle = TimeSpan.FromSeconds(1);

    /// <summary>One long motion.</summary>
    private sealed class Motion(SlewState state, EquatorialCoordinates? target = null)
    {
        public SlewState State { get; } = state;
        /// <summary>What an altazimuth mount tracks once there.</summary>
        public EquatorialCoordinates? Target { get; } = target;
        // Never disposed: a stop may cancel it at any time.
        public CancellationTokenSource Cancel { get; } = new();
        public long Started { get; set; }
        // The mount angles it makes for, from where it is, if that is known as it begins.
        public Func<AxisPosition, AxisPosition?>? Aim { get; init; }
        // How far an auto home has got, 0 to 100; null for any other motion.
        private int _progress = -1;

        public int? Progress
        {
            get => Volatile.Read(ref _progress) is >= 0 and var done ? done : null;
            set => Volatile.Write(ref _progress, value ?? -1);
        }

        public bool IsAutoHome => Progress is not null;
        public bool IsFlip { get; init; }
        // It is a GoTo or a flip that takes the mount to the other side of the pier.
        public bool TurnsOver { get; init; }
        // Who asked for it, for the log.
        public string Asked { get; } = Caller.Now;
        // What the log is to say, given the mount angles it ended at, once it has got there.
        public Action<AxisPosition>? Arrived { get; init; }
        // The number the log gives it, if it is a GoTo or a flip.
        public long? SideId { get; init; }
        // What the log is to say of its end, however that comes, given the mount angles then if they are known.
        public Action<FlipEnd, AxisPosition?>? Over { get; init; }
        // It is ended by a fault from outside, and not by a command.
        public volatile bool Faulted;
        public Task Task { get; set; } = Task.CompletedTask;
        // It did not end when asked, and was let go of: nothing it says from then on reaches the mount.
        public volatile bool LetGo;
    }

    // The motion the running code is carrying out; it goes with the motion's thread and whatever that starts.
    private static readonly AsyncLocal<Motion?> Carrying = new();

    // The mount as a motion sees it. A thread stuck in a driver can come back long after it was let go, under a mount
    // that is tracking or slewing again: its stops and moves must not reach it.
    private sealed class OwnMotionOnly(IAxisActuator mount) : IAxisActuator
    {
        private static bool Gone => Carrying.Value is { LetGo: true };

        public long StepsPerRevolution(Axis axis) => mount.StepsPerRevolution(axis);
        public AxisStatus GetAxisStatus(Axis axis) => mount.GetAxisStatus(axis);
        public void SetAxisRate(Axis axis, double degreesPerSecond) { if (!Gone) mount.SetAxisRate(axis, degreesPerSecond); }
        public void MoveSteps(Axis axis, long steps) { if (!Gone) mount.MoveSteps(axis, steps); }
        public void GoToSteps(Axis axis, long target) { if (!Gone) mount.GoToSteps(axis, target); }
        public void SetAxisPosition(Axis axis, long steps) { if (!Gone) mount.SetAxisPosition(axis, steps); }
        public void Stop(Axis axis, bool instant) { if (!Gone) mount.Stop(axis, instant); }
        // Stopping everything is never refused.
        public void EmergencyStopAll() => mount.EmergencyStopAll();
    }

    private volatile PointingOptions _options;
    // Options waiting for the mount to be at rest.
    private PointingOptions? _next;
    private readonly IAxisActuator _mount;
    private readonly Func<AxisPosition> _position;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, bool> _pause;
    private readonly IPulseControl _pulses;
    private readonly ICelestialTransform _celestial;
    private readonly IHomeSensor? _homeSensor;
    private readonly AxisGeometry _geometry;
    private readonly SlewPlanner _planner;
    private readonly MountParking _parking;
    private readonly MountSync _sync;
    private readonly GotoSideLog _sides;
    // Under _apply, but for its Flush.
    private readonly LimitLog _limitLog;

    // _commands serialises public commands and is held while a motion is ended. _apply guards the writing of
    // tracking rates and the end of a motion; a motion's own thread takes only _apply, so ending one cannot
    // deadlock.
    private readonly Lock _commands = new();
    private readonly Lock _apply = new();

    private volatile Motion? _motion;
    // The motion has got there and what is left of it is tracking, so a change of tracking is sent at once. Under _apply.
    private bool _arrived;
    private volatile bool _tracking;
    private volatile string? _fault;
    private volatile bool _faultStoppedTracking;
    private volatile Exception? _lastError;
    private readonly double[] _moveRates = new double[2];
    private readonly double[] _trackingRates = new double[2];
    private readonly bool[] _unsent = new bool[2];
    private readonly bool[] _halting = new bool[2];
    // When an axis was told to stop, until it reports being at rest (0 otherwise); when that was last repeated;
    // and whether it has failed to stop. The first is written without a lock: a stop must wait for nothing.
    private readonly long[] _stopSent = new long[2];
    private readonly long[] _stopRepeated = new long[2];
    private readonly bool[] _stopFailed = new bool[2];
    private readonly long[] _altAzPulseStart = new long[2];
    private readonly TimeSpan[] _altAzPulseLength = new TimeSpan[2];
    private TrackingRate _rate = TrackingRate.Sidereal;
    private double _raOffset;
    private double _decOffset;
    private double _pecRate;
    private double _guideRateRa;
    private double _guideRateDec;
    // The way the last declination guide pulse turned its axis.
    private bool? _lastDecPulsePositive;
    private double? _targetRa;
    private double? _targetDec;
    private AxisPosition _parkPosition;
    private AltAzTracker? _tracker;
    private long _refreshedAt;
    private long _positionsChangedAt = long.MinValue;
    private int _redefining;
    private volatile bool _closed;
    private long _settledAt = long.MinValue;
    // Stops that are still waiting for the axes to come to rest.
    private int _stopping;
    private TimeSpan _settleTime;
    private TimeSpan _refreshAfter;
    // Where a limit just reached wants the mount parked, until it has been asked to.
    private ParkAtLimit? _limitPark;
    // A park asked for by a limit is dropped if any stop overlaps or follows the look that found the limit: the
    // count moves as each stop begins and as it ends, and the other says that one is under way.
    private long _halts;
    private int _stopsUnderWay;
    private long _limitHalts;
    private long _stopCount;
    // Whoever alone may move the mount, or null. Looked at with _commands held, and let go of without it.
    private Hold? _hold;
    // The parks that limits have asked for, and those since made or let go: for a test to wait on.
    private int _limitParksAsked;
    private int _limitParksSettled;
    // Where the axes were at the last look, to tell what a commanded axis moved from what tracking did.
    private AxisPosition _movedFrom;
    // Who switched tracking on, and who moved each axis: for the log. The first is written while tracking is off.
    private string _trackingBy = Caller.Server;
    private readonly string[] _movedBy = [Caller.Server, Caller.Server];
    // What the log was last told, so that only changes are noted.
    private bool _trackingNoted;
    private volatile AutoHomeOutcome? _autoHomeOutcome;
    private bool _limitAlarm;
    private PierSide _sideNoted = PierSide.Unknown;
    // The name of the park position selected, and that the line of the settings waits for options to be taken up. Under
    // _apply.
    private string? _parkName;
    private bool _sideSettingsOwed;
    // The line that no flip has been asked for is written, and it is still so. Under _apply.
    private bool _flipOverdue;
    // A sync has tracking off for the moment it takes, and puts it back.
    private volatile bool _syncTracks;

    private readonly struct Stopping : IDisposable
    {
        private readonly PointingLayer _layer;

        public Stopping(PointingLayer layer)
        {
            _layer = layer;
            Interlocked.Increment(ref layer._stopCount);
            Interlocked.Increment(ref layer._stopsUnderWay);
            Interlocked.Increment(ref layer._halts);
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _layer._halts);
            Interlocked.Decrement(ref _layer._stopsUnderWay);
        }
    }

    /// <summary>Creates the layer. Call <see cref="Start"/> once the mount answers.</summary>
    /// <param name="options">The mount and its owner's choices.</param>
    /// <param name="mount">Axis motion.</param>
    /// <param name="position">Reads the present mount angles.</param>
    /// <param name="time">Clock.</param>
    /// <param name="pause">Waits for a time; returns false if cancelled first.</param>
    /// <param name="pulses">Guide pulses of an equatorial mount.</param>
    /// <param name="celestial">J2000 conversion.</param>
    /// <param name="homeSensor">Home sensors, if the driver has them.</param>
    public PointingLayer(
        PointingOptions options, IAxisActuator mount, Func<AxisPosition> position, TimeProvider time,
        Func<TimeSpan, CancellationToken, bool> pause, IPulseControl pulses, ICelestialTransform celestial,
        IHomeSensor? homeSensor = null)
    {
        _options = options;
        _mount = mount;
        _position = position;
        _time = time;
        _pause = pause;
        _pulses = pulses;
        _celestial = celestial;
        _homeSensor = homeSensor;
        _geometry = new AxisGeometry(options.Geometry);
        _sides = new GotoSideLog(_geometry, time, NoteWords);
        _limitLog = new LimitLog(time, (method, line) => NoteWords(method, line, NoteLevel.Warning));
        _planner = new SlewPlanner(new OwnMotionOnly(mount), position, time, pause, options.Slew)
        {
            AtRest = PlaceBeforeASlew
        };
        _parking = new MountParking(_geometry, position, (goal, token) => _planner.Run(goal, token),
            () => ApplyTracking(false), options.AtPark);
        _parking.ParkedChanged += (_, parked) =>
        {
            if (parked) _faultStoppedTracking = false;
            ParkedChanged?.Invoke(this, parked);
        };
        _sync = new MountSync(_geometry, mount, position, RequireIdle, () => _tracking, ApplyTracking, pause,
            options.SyncLimitDegrees, redefine: Redefine) { NoSyncPastMeridian = options.NoSyncPastMeridian };
        _sync.Counters.Failed = axis => CounterWriteFailed?.Invoke(this, axis);
        _sync.Captured = capture => SyncCaptured?.Invoke(this, capture with
        {
            Utc = _time.GetUtcNow(),
            TargetRefracted = _options is { EquatorialSystem: EquatorialSystem.J2000, Refraction: true },
            ByHand = _syncByHand,
        });
        _sync.Applied = (from, to) => Attempted(() => _sides.Synced(from, to));
        _parkPosition = options.ParkPosition;
        _guideRateRa = options.GuideRateRightAscensionDegreesPerSecond;
        _guideRateDec = options.GuideRateDeclinationDegreesPerSecond;
    }

    /// <summary>
    /// Something done that the log records. Raised from the thread doing it, which may hold a lock, so a handler
    /// must only queue it. What a handler throws is dropped.
    /// </summary>
    // A handler must not call back into the layer, nor wait for a thread that does: the lines on the way to the
    // meridian limit and on a changed side are raised with _apply held, and a call that waits for another lock there
    // could wait for ever.
    public event EventHandler<LayerNote>? Noted;

    /// <summary>
    /// A position counter was written (sync, ReSync, auto home, the position set at connect), with the counts before and
    /// after; for the pointing model's raw frame. Raised from the writing thread, which may hold a lock. What a handler
    /// throws is dropped.
    /// </summary>
    public event EventHandler<CounterWrite>? CounterWritten
    {
        // One at a time: handlers are added from several threads, as by a session as it connects and by its PEC from
        // a timer, and of two added at the same instant one would be lost.
        add
        {
            lock (_counterListeners)
            {
                _counterWritten += value;
                _sync.Counters.Written = RaiseCounterWritten;
            }
        }
        remove
        {
            lock (_counterListeners)
            {
                _counterWritten -= value;
                // With nobody listening the writer need not read the counts before a write.
                if (_counterWritten is null) _sync.Counters.Written = null;
            }
        }
    }

    // What a listener throws is dropped. Let go on, it would keep the other axis's counter from being written, and the
    // limits would be watched from a place where the mount is not.
    private void RaiseCounterWritten(CounterWrite write)
    {
        try
        {
            Volatile.Read(ref _counterWritten)?.Invoke(this, write);
        }
        catch (Exception e)
        {
            NoteDropped("a position counter written", e);
        }
    }

    private readonly Lock _counterListeners = new();
    private EventHandler<CounterWrite>? _counterWritten;

    /// <summary>Writing a position counter threw, so the controller may have been written. Raised from the writing thread.</summary>
    public event EventHandler<Axis>? CounterWriteFailed;

    /// <summary>A sync to coordinates wrote the counters: what it measured. Raised from the syncing thread, which holds a lock.</summary>
    public event EventHandler<SyncCapture>? SyncCaptured;

    /// <summary>The mount parked or unparked; the owner saves the state.</summary>
    public event EventHandler<bool>? ParkedChanged;

    /// <summary>A slew or move was aborted, the mount was stopped, or it was synced: for announcing.</summary>
    public event EventHandler<MountAnnouncement>? Commanded;

    /// <summary>
    /// A limit is about to park the mount at the named position; the owner saves it as the chosen one. The event names
    /// the limit too. Raised with a lock held and before the park begins, so a handler saves the name first and holds
    /// nothing up. <see cref="LimitParkBegun"/> or <see cref="LimitParkDropped"/> follows. What a handler of any of
    /// the three throws is dropped.
    /// </summary>
    public event EventHandler<LimitParking>? ParkingAtLimit;

    /// <summary>The park told of by <see cref="ParkingAtLimit"/> has begun: the time to announce it.</summary>
    public event EventHandler<LimitParking>? LimitParkBegun;

    /// <summary>
    /// The park told of by <see cref="ParkingAtLimit"/> is not made: a stop or another command came first, or it
    /// could not begin. The owner puts back what it saved.
    /// </summary>
    public event EventHandler<LimitParking>? LimitParkDropped;

    /// <summary>How many parks limits have asked for. Each is made or let go away from the look that found it.
    /// </summary>
    internal int LimitParksAsked => Volatile.Read(ref _limitParksAsked);

    /// <summary>How many of those have been made, let go or failed: all of them, once none is still to come.</summary>
    internal int LimitParksSettled => Volatile.Read(ref _limitParksSettled);

    /// <summary>
    /// A park at a named position other than the chosen one is about to begin, so that it can be made the chosen one.
    /// Raised with a lock held and before the park begins. What a handler throws is dropped.
    /// </summary>
    public event EventHandler<string>? ParkingAtNamed;

    /// <summary>A new park position was set; the owner saves it.</summary>
    public event EventHandler<AxisPosition>? ParkPositionChanged;

    /// <summary>
    /// A slew missed or lost its target, which leaves a working mount and no fault. Raised while the mount still
    /// counts as slewing.
    /// </summary>
    public event EventHandler<string>? SlewFailed;

    /// <summary>
    /// An auto home found both sensors and set the position. Not raised for one stopped or failed. Raised while the
    /// mount still counts as slewing.
    /// </summary>
    public event EventHandler? AutoHomeCompleted;

    /// <summary>
    /// A ReSync set the position counters to Home's or a park position's. Raised from the thread doing it, which holds a
    /// lock, so a handler must only queue it.
    /// </summary>
    public event EventHandler? ReSynced;

    /// <summary>Motion was stopped by a limit or a failure. The argument describes it.</summary>
    public event EventHandler<string>? Faulted;

    /// <summary>The options in use.</summary>
    public PointingOptions Options => _options;

    /// <summary>
    /// Takes up a changed site, limits or guide rates. They apply at once if the mount is at rest or tracking, and
    /// otherwise when its motion has ended. The mount's type is not changed; a new home or park position is where the
    /// mount next goes, and moves nothing.
    /// </summary>
    public void Reconfigure(PointingOptions options)
    {
        Interlocked.Exchange(ref _next, options);
        ApplyNext();
    }

    // Never waits: this can be reached from a thread that a command is waiting for.
    private void ApplyNext()
    {
        if (Volatile.Read(ref _next) is null || !_commands.TryEnter()) return;
        try
        {
            if (_closed || Slewing) return;
            lock (_apply)
            {
                if (Interlocked.Exchange(ref _next, null) is not { } next) return;
                var old = _options;
                _options = next;
                _geometry.Use(next.Geometry);
                WriteSideSettings();
                _sync.LimitDegrees = next.SyncLimitDegrees;
                _sync.NoSyncPastMeridian = next.NoSyncPastMeridian;
                if (next.ParkPosition != old.ParkPosition) _parkPosition = next.ParkPosition;
                // A rate a client has set stays, unless the saved one has changed.
                if (next.GuideRateRightAscensionDegreesPerSecond != old.GuideRateRightAscensionDegreesPerSecond)
                    _guideRateRa = next.GuideRateRightAscensionDegreesPerSecond;
                if (next.GuideRateDeclinationDegreesPerSecond != old.GuideRateDeclinationDegreesPerSecond)
                    _guideRateDec = next.GuideRateDeclinationDegreesPerSecond;
                if (!_tracking) return;
                _tracker = null;
                Refresh();
            }
        }
        finally
        {
            _commands.Exit();
        }
    }

    /// <summary>
    /// Has the log told the settings that the side of the pier is chosen by. Where changed options still wait for the
    /// mount to be at rest, the line waits with them: it is of those in use.
    /// </summary>
    /// <param name="parkName">The name of the park position selected; null for the built-in one.</param>
    public void NoteSideSettings(string? parkName)
    {
        lock (_apply)
        {
            _parkName = parkName;
            _sideSettingsOwed = true;
            if (Volatile.Read(ref _next) is null) WriteSideSettings();
        }
    }

    // Called with _apply held.
    private void WriteSideSettings()
    {
        if (!_sideSettingsOwed) return;
        _sideSettingsOwed = false;
        Attempted(() => _sides.Settings(_options, _parkName));
    }

    private bool AltAz => _options.Geometry.Mode == AlignmentMode.AltAz;

    private MountCapabilities Can => _options.Capabilities;

    // The horizon limit as slews are held to it.
    private double? SlewHorizon => _options.HorizonLimitsSlews ? _options.MinimumAltitudeDegrees : null;

    private bool MovingByCommand => _moveRates[0] != 0 || _moveRates[1] != 0;

    // Tracking with nothing moving it by command, as the watch over the limits has it: only then does the allowance past an
    // hour angle limit apply, and the horizon not count on the rising side.
    private bool TrackingByItself => _tracking && !MovingByCommand;

    // ---- State -------------------------------------------------------------------------------------------

    // The last reading of a tracking mount was past a limit. Written with _apply held.
    private bool _pastLimit;

    /// <summary>
    /// Parked, and the park is over. The mount is marked parked, and that saved, a moment before the park ends, and
    /// until it ends commands are refused: a caller who reads this as true may command the mount at once.
    /// </summary>
    public bool AtPark => _parking.AtPark && !_parking.Slewing;

    /// <summary>
    /// The fewest degrees left to any limit in force, zero or less once reached; null with limits off, none that
    /// applies, or the mount parked.
    /// </summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public double? LimitMargin(AxisPosition measured) =>
        !_options.LimitsOn || _parking.AtPark
            ? null
            : LimitExcess.Margin(
                _geometry, measured, _options.MinimumAltitudeDegrees, TrackingByItself,
                // Tracking is let past an hour angle limit by the allowance chosen; a move by command is not.
                TrackingByItself && _options.MeridianAction != LimitAction.Nothing
                    ? _options.TrackingLimitDegrees : 0);

    /// <summary>
    /// Whether tracking is stopped, or the mount parked, at a limit this position has reached: false only when every
    /// limit reached has nothing done at it. Past two limits, what either does is done; and true where
    /// <see cref="LimitMargin"/> has no limit reached. A move by command is stopped at a limit whatever is chosen:
    /// this is of tracking.
    /// </summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public bool TrackingStopsAtLimitReached(AxisPosition measured)
    {
        if (!_options.LimitsOn || _parking.AtPark) return true;
        // As LimitMargin measures, so that the two never disagree on what is reached.
        var (meridian, horizon) = LimitExcess.Reached(
            _geometry, measured, _options.MinimumAltitudeDegrees, TrackingByItself,
            TrackingByItself && _options.MeridianAction != LimitAction.Nothing ? _options.TrackingLimitDegrees : 0);
        if (!meridian && !horizon) return true;
        return (meridian && _options.MeridianAction != LimitAction.Nothing)
               || (horizon && _options.HorizonAction != LimitAction.Nothing);
    }

    /// <summary>The hour angle limits and how near tracking is to them; null for a mount that has none.</summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public MeridianReading? Meridian(AxisPosition measured)
    {
        var geometry = _options.Geometry;
        if (geometry.Mode != AlignmentMode.GermanPolar) return null;
        // With no sidereal time, the right ascension is the hour angle backwards.
        var hourAngle = Angles.Normalize12(
            -_geometry.ToEquatorial(_geometry.MountToApp(measured), 0).RightAscensionHours);
        var action = _options.LimitsOn ? _options.MeridianAction : LimitAction.Nothing;
        var speed = _tracking ? _options.BaseRates.For(_rate) / 3600 : 0;
        double? seconds = speed > 0
            ? Math.Max(0, _geometry.DegreesAheadToHourAngleLimit(measured.Axis1Degrees,
                action == LimitAction.Nothing ? 0 : _options.TrackingLimitDegrees)) / speed
            : null;
        return new MeridianReading(hourAngle, geometry.HourAngleLimitEastDegrees, geometry.HourAngleLimitWestDegrees,
            seconds, action, _geometry.IsCounterweightUp(measured));
    }

    /// <summary>
    /// The minutes left before the meridian limit, where a German mount tracks by itself with the counterweight up past
    /// the meridian, that limit acts, and fewer are left than the margin the user has set; otherwise null. They are the
    /// minutes of the log's <c>MeridianHeadroom</c>. Waits for nothing.
    /// </summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public double? FlipOverdueMinutes(AxisPosition measured) => FlipOverdue(measured, begun: false);

    /// <summary>
    /// Whether what <see cref="FlipOverdueMinutes"/> has once told of is still so. A sync, a move by command or a GoTo
    /// that keeps the side does not end it by itself, nor does a correction that takes the mount a few seconds back
    /// over the margin; a flip or a GoTo to the other side ends it as it sets out. Waits for nothing.
    /// </summary>
    /// <param name="measured">
    /// A position already measured: the mount is asked nothing. Null if none is known: then it is still so for as long
    /// as the mount tracks and is not turning over.
    /// </param>
    public bool FlipStaysOverdue(AxisPosition? measured) =>
        measured is { } at ? FlipOverdue(at, begun: true) is not null : TracksOnThisSide;

    // Tracking, through a sync too, and not on its way to the other side of the pier.
    private bool TracksOnThisSide => (_tracking || _syncTracks) && _motion is not { TurnsOver: true };

    private double? FlipOverdue(AxisPosition at, bool begun)
    {
        var options = _options;
        var margin = options.TrackingLimitMarginMinutes;
        var tracks = begun ? TracksOnThisSide : TrackingByItself && _motion is null;
        // Up this near to the western limit is up past the meridian: on the other side of it, half a turn is left.
        if (!tracks || _parking.AtPark || margin <= 0 || !_geometry.IsCounterweightUp(at)
            || _sides.MinutesLeft(at, LimitsOf(new GotoSideChoice())) is not { } minutes) return null;
        // It does not begin at the limit, which has a notice of its own.
        return begun
            ? minutes < margin + GotoSideLog.AboveMinutes ? minutes : null
            : minutes > 0 && minutes < margin ? minutes : null;
    }

    // When a pulse last arrived from each direction, and last found tracking off.
    private readonly long[] _pulseArrived = new long[4];
    private long _pulseRefused;

    /// <summary>The guide pulses that arrived within a time just past.</summary>
    public GuideActivity Guiding(TimeSpan within)
    {
        var since = _time.GetUtcNow().UtcTicks - within.Ticks;
        bool Since(ref long at) => Interlocked.Read(ref at) > since;
        return new GuideActivity(
            Since(ref _pulseArrived[(int)GuideDirection.North]), Since(ref _pulseArrived[(int)GuideDirection.South]),
            Since(ref _pulseArrived[(int)GuideDirection.East]), Since(ref _pulseArrived[(int)GuideDirection.West]),
            Since(ref _pulseRefused));
    }

    /// <summary>The nearest limit, whether or not anything is done there; null when parked or none applies.</summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public LimitHeadroom? Headroom(AxisPosition measured)
    {
        if (_parking.AtPark
            || LimitExcess.Nearest(_geometry, measured, _options.MinimumAltitudeDegrees, TrackingByItself,
                TrackingByItself && _options.LimitsOn && _options.MeridianAction != LimitAction.Nothing
                    ? _options.TrackingLimitDegrees
                    : 0) is not var (kind, degrees))
            return null;
        var action = kind == LimitKind.Horizon ? _options.HorizonAction : _options.MeridianAction;
        var into = kind is LimitKind.HourAngleEast or LimitKind.HourAngleWest
            ? _geometry.Axis1IntoHourAngleLimit(kind == LimitKind.HourAngleWest)
            : 0;
        return new LimitHeadroom(kind, degrees, _options.LimitsOn && action != LimitAction.Nothing, into);
    }

    // A step small enough to show which way a move goes, and large enough to tell in the altitude.
    private const double ProbeDegrees = 0.01;

    /// <summary>
    /// The limit already passed that a move of this axis, this way, would go further past; null where the move may
    /// start. A move that has started is stopped once it is further out than where it began, so that without this each
    /// new one would get a little further.
    /// </summary>
    /// <param name="axis">The axis to move.</param>
    /// <param name="degreesPerSecond">The rate asked for; only its sign counts.</param>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public LimitKind? FurtherPast(Axis axis, double degreesPerSecond, AxisPosition measured)
    {
        if (!_options.LimitsOn || degreesPerSecond == 0) return null;
        var degrees = axis == Axis.Axis1 ? measured.Axis1Degrees : measured.Axis2Degrees;
        var onward = With(measured, axis, degrees + Math.Sign(degreesPerSecond) * ProbeDegrees);
        // As a move by command is judged, with no allowance: what tracking is let past, a move is not.
        return Measure(measured, tracking: false).PassedFurther(Measure(onward, tracking: false));
    }

    /// <summary>Where home is, in mount angles.</summary>
    public AxisPosition HomePosition => _options.HomePosition;

    /// <summary>The mount type's usual park position, in mount angles.</summary>
    public AxisPosition UsualParkPosition => DefaultPositions.Park(_geometry);

    /// <summary>
    /// Where a park goes, in mount angles: the chosen position, or the one a limit or the watchdog parks at. It does
    /// not change during a park, so while <see cref="ParkedChanged"/> tells of one it is where the mount parked.
    /// </summary>
    public AxisPosition ParkPosition => _parkPosition;

    /// <summary>At the home position.</summary>
    public bool AtHome => _parking.IsAtHome(_options.HomePosition);

    /// <summary>Whether mount angles are the home position, for a position already read.</summary>
    public bool IsAtHome(AxisPosition at) => DefaultPositions.IsAtHome(_geometry, at, _options.HomePosition);

    /// <summary>The pointing state of a position already read.</summary>
    public PierSide SideOfPierAt(AxisPosition at) => _geometry.SideOfPier(_geometry.MountToApp(at));

    /// <summary>
    /// How many stops there have been: higher once any has begun, whoever asked for it, a limit's and a fault's too. One
    /// stop may count as more than one. A motion that gets where it was sent does not count, nor does one that another
    /// command takes the place of.
    /// </summary>
    public long StopCount => Interlocked.Read(ref _stopCount);

    /// <summary>Changed options are waiting for the mount to be at rest: those in use are not the last given.</summary>
    public bool OptionsPending => Volatile.Read(ref _next) is not null;

    /// <summary>A guide pulse is in progress on an axis.</summary>
    public bool IsPulsing(Axis axis) => _pulses.IsPulsing(axis) || AltAzPulsing(axis);

    /// <summary>A slew, park, home or move-axis motion is in progress.</summary>
    public bool Slewing =>
        _motion is not null || _parking.Slewing || MovingByCommand || Volatile.Read(ref _stopping) > 0
        || NotStopping;

    // An axis told to stop is still moving.
    private bool NotStopping => Volatile.Read(ref _stopFailed[0]) || Volatile.Read(ref _stopFailed[1]);

    /// <summary>What kind of motion is in progress.</summary>
    public SlewState SlewState => Motions.State;

    /// <summary>
    /// <see cref="SlewState"/>, and whether it is a flip asked for through <see cref="SideOfPier"/> or an auto home,
    /// all of the one motion.
    /// </summary>
    public (SlewState State, bool Flip, bool AutoHome) Motions =>
        _motion is { } motion ? (motion.State, motion.IsFlip, motion.IsAutoHome)
        : (MovingByCommand ? SlewState.MoveAxis
            : Volatile.Read(ref _stopping) > 0 || NotStopping ? SlewState.Settling : SlewState.None, false, false);

    /// <summary>A guide pulse is in progress on either axis.</summary>
    public bool IsPulseGuiding => BothAxes.Any(IsPulsing);

    /// <summary>Local apparent sidereal time now.</summary>
    public double SiderealTimeHours => Lst(Now());

    /// <summary>The kind of the last fault.</summary>
    public FaultKind FaultKind { get; private set; }

    /// <summary>Why motion was last stopped by a limit or failure, until the next motion command.</summary>
    public string? Fault => _fault;

    /// <summary>
    /// A fault reported from outside stopped the mount while it was tracking, and it has neither tracked nor been
    /// parked since: what the fault took away has not been put back.
    /// </summary>
    public bool FaultStoppedTracking => _faultStoppedTracking;

    /// <summary>
    /// Why the last motion failed, or null. An asynchronous slew returns before it finishes, so this is how a
    /// failure reaches a client watching <see cref="Slewing"/>.
    /// </summary>
    public Exception? LastError => _lastError;

    /// <summary>When the position counters were last redefined, by a sync, a connection or auto-home.</summary>
    public long PositionsChangedTimestamp => Interlocked.Read(ref _positionsChangedAt);

    /// <summary>
    /// Whether the position counters are being written now. A position read meanwhile may be of either place, or of
    /// one axis in each.
    /// </summary>
    public bool RedefiningPositions => Volatile.Read(ref _redefining) > 0;

    /// <summary>
    /// When a motion last ended. A position measured before then may be of a mount still on its way, so it must
    /// not be reported as where the mount arrived.
    /// </summary>
    public long SettledTimestamp => Interlocked.Read(ref _settledAt);

    private void MarkSettled()
    {
        // A reading from before the motion says nothing of where the mount is after it.
        _pastLimit = false;
        Interlocked.Exchange(ref _settledAt, _time.GetTimestamp());
    }

    // ---- Start, update and stop --------------------------------------------------------------------------

    /// <summary>
    /// Takes over a mount just connected: stops it, and sets its position if it is parked or has just been
    /// switched on (both counters near zero), as GSServer does.
    /// </summary>
    public void Start()
    {
        lock (_commands)
        {
            Halt(BothAxes);
            if (_parking.AtPark)
            {
                SetPosition(_parkPosition);
                return;
            }
            var at = _position();
            if (Math.Abs(at.Axis1Degrees) <= InitialisedWithin && Math.Abs(at.Axis2Degrees) <= InitialisedWithin)
                SetPosition(_options.HomePosition);
        }
    }

    /// <summary>Checks the limits and keeps the tracking rates current, reading the position if it needs it.</summary>
    public void Update()
    {
        ApplyNext();
        string? unstopped, fault;
        lock (_apply)
        {
            unstopped = ConfirmStops();
            fault = UpdateAt(null);
            if (_limitLog.WantsPlace) _limitLog.Place(PositionForTheLog(), sentAt: null);
        }
        WriteLimitLines();
        ReportThenPark(unstopped, fault);
    }

    /// <summary>
    /// The same from a position a poll has just measured, so that the mount is not asked twice. A poll sent
    /// before the position counters were last changed describes somewhere else, and is ignored.
    /// </summary>
    /// <param name="polled">Mount angles.</param>
    /// <param name="sentTimestamp">When the poll was sent.</param>
    public void Update(AxisPosition polled, long sentTimestamp)
    {
        ApplyNext();
        string? unstopped, fault = null;
        lock (_apply)
        {
            unstopped = ConfirmStops();
            if (sentTimestamp > _positionsChangedAt)
            {
                fault = UpdateAt(polled, sentTimestamp);
                _limitLog.Place(polled, sentTimestamp);
            }
        }
        WriteLimitLines();
        ReportThenPark(unstopped, fault);
    }

    /// <summary>What a poll with no position to act on still does: asks again for any stop not yet obeyed.</summary>
    public void UpdateWithoutPosition()
    {
        ApplyNext();
        string? unstopped;
        lock (_apply) unstopped = ConfirmStops();
        WriteLimitLines();
        Report(unstopped);
    }

    // What a listener throws goes on to the poll loop, but not before the other fault has been told of and the park
    // that the limit asked for has been set going.
    private void ReportThenPark(string? unstopped, string? fault)
    {
        try
        {
            Report(unstopped);
        }
        finally
        {
            try
            {
                Report(fault);
            }
            finally
            {
                ParkIfAsked(fault);
            }
        }
    }

    // A park that a limit wants, and the limit.
    private sealed record ParkAtLimit(LimitPark Park, LimitKind Limit);

    // Away from the caller, which may be a poll that a command is waiting for.
    private void ParkIfAsked(string? fault)
    {
        if (Interlocked.Exchange(ref _limitPark, null) is not { } asked) return;
        var park = asked.Park;
        var halts = Interlocked.Read(ref _limitHalts);
        Interlocked.Increment(ref _limitParksAsked);
        // Anything asked of the mount since the limit was reached comes first.
        bool Overtaken() => _closed || _motion is not null || MovingByCommand || _tracking || _parking.AtPark
                            || _fault != fault || Interlocked.Read(ref _halts) != halts
                            || Volatile.Read(ref _stopsUnderWay) > 0 || !Can.CanPark
                            // The limit has stopped the mount; where it goes next is the holder's to say.
                            || HeldByAnother is not null;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (_commands)
                {
                    if (Overtaken()) return;
                    var parking = new LimitParking(park.Name, asked.Limit);
                    // Before the park, which is over at once where the mount already stands there: the owner saves the
                    // name now, and as the park ends it saves that the mount is parked.
                    TellOfLimitPark(ParkingAtLimit, parking);
                    var begun = false;
                    try
                    {
                        // A stop may have been asked for while the listeners were at it.
                        if (Overtaken()) return;
                        // After the raise, as what the owner saves comes back as new options, which may set it.
                        _parkPosition = park.Usual ? UsualParkPosition : park.Position;
                        _ = Park();
                        begun = true;
                    }
                    finally
                    {
                        // Announced only now that there is a park; without one, what was saved for it is put back.
                        TellOfLimitPark(begun ? LimitParkBegun : LimitParkDropped, parking);
                    }
                }
            }
            catch (Exception e)
            {
                // Held as the fault, so that it is not taken to have cleared.
                string failed;
                lock (_apply) failed = StopWithFault($"Parking at the limit failed: {e.Message}", FaultKind.Limit);
                try
                {
                    Report(failed);
                }
                catch (Exception told)
                {
                    // Nobody is on this thread to take it, and it would end the server, with its watch over the limits.
                    NoteDropped("a park that failed", told);
                }
            }
            finally
            {
                Interlocked.Increment(ref _limitParksSettled);
            }
        });
    }

    // Called with _commands held. What a listener throws is dropped: the park is made whatever becomes of the telling.
    private void TellOfLimitPark(EventHandler<LimitParking>? listeners, LimitParking parking)
    {
        try
        {
            listeners?.Invoke(this, parking);
        }
        catch (Exception e)
        {
            NoteDropped("a park at a limit", e);
        }
    }

    // A stop is only a request until the axis says it is at rest: until then it is asked again. Called with
    // _apply held. Returns the message of a fault to report.
    private string? ConfirmStops()
    {
        string? fault = null;
        foreach (var axis in BothAxes)
        {
            var index = (int)axis;
            var sent = Interlocked.Read(ref _stopSent[index]);
            if (sent == 0 || _halting[index]) continue;
            try
            {
                if (_mount.GetAxisStatus(axis).FullStop)
                {
                    Superseded(axis);
                    _limitLog.Rested(axis);
                    continue;
                }
                var waited = _time.GetElapsedTime(sent);
                var last = Math.Max(sent, _stopRepeated[index]);
                if (_time.GetElapsedTime(last) < StopAgainAfter) continue;
                _stopRepeated[index] = _time.GetTimestamp();
                _mount.Stop(axis, instant: false);
                if (_stopFailed[index] || waited < StopTimeout) continue;
                if (!NotStopping) (_fault, FaultKind) = (fault = DidNotStop, FaultKind.TimedOut);
                Volatile.Write(ref _stopFailed[index], true);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Confirming that {0} stopped: {1}", axis, e.Message);
            }
        }
        return fault;
    }

    private void StopSent(Axis axis) =>
        Interlocked.CompareExchange(ref _stopSent[(int)axis], Math.Max(1, _time.GetTimestamp()), 0);

    // The axis is at rest, or has since been told to move.
    private void Superseded(Axis axis)
    {
        lock (_apply)
        {
            Interlocked.Exchange(ref _stopSent[(int)axis], 0);
            _stopRepeated[(int)axis] = 0;
            Volatile.Write(ref _stopFailed[(int)axis], false);
        }
    }

    // Called with _apply held. Returns the message of a fault to report.
    private string? UpdateAt(AxisPosition? polled, long sentTimestamp = 0)
    {
        string? fault = null;
        if (polled is { } seen) NoteSide(seen);
        // The position looked at, for the log, and the clock when it was asked for, where that is known.
        var looked = polled;
        long? lookedAt = polled is null ? null : sentTimestamp;
        if (_parking.AtPark || _motion is not null)
        {
            _pastLimit = false;
            Look(looked, lookedAt);
            NoteFlipOverdue(looked);
            return null;
        }
        var moving = MovingByCommand;
        if (moving || _tracking)
        {
            var halts = Interlocked.Read(ref _halts);
            var halting = Volatile.Read(ref _stopsUnderWay) > 0;
            var at = polled ?? _position();
            looked = at;
            var excess = Measure(at, tracking: !moving);
            // A mount past a limit may be moved back, but not further. What a limit does is chosen for tracking.
            var ((passed, park), byTracking) = !_options.LimitsOn ? default
                : moving ? ReachedWhileMoving(at, excess)
                : (Reached(excess), true);
            // A tracking mount creeps, and one reading past a limit may be wrong: the next one decides. A mount
            // being moved cannot be given that long.
            var doubted = passed is not null && !moving && !_pastLimit;
            _pastLimit = doubted;
            if (!moving && passed is null) NoteHeadroom(at, _options.MeridianPark, stopped: false);
            if (passed is { } limit && !doubted)
            {
                NoteLimit(limit, park);
                // For the log, and only copied: nothing here may hold the stop up. The stop clears the rates, and once
                // it has cleared tracking another client may switch that on and be the one who asked.
                var (rate1, rate2) = (_moveRates[0], _moveRates[1]);
                var (trackingBy, movedBy1, movedBy2) = (_trackingBy, _movedBy[0], _movedBy[1]);
                var sent = _time.GetTimestamp();
                fault = StopWithFault(LimitWords.Passed(limit), FaultKind.Limit);
                if (!halting)
                {
                    Interlocked.Exchange(ref _limitHalts, halts);
                    _limitPark = park is null ? null : new ParkAtLimit(park, limit);
                }
                var cause = !moving ? LimitCause.Tracking
                    : byTracking ? LimitCause.TrackingDuringMove
                    : LimitCause.Move;
                // Nothing parks a mount that was being stopped already.
                _limitLog.Stopped(new LimitStop(limit, at, _limitLog.Last, cause, rate1, rate2,
                    byTracking ? trackingBy : Movers(rate1, movedBy1, rate2, movedBy2),
                    halting ? null : park?.Name, _options, sent));
                if (!moving && limit == LimitKind.HourAngleWest)
                    NoteHeadroom(at, halting ? null : park, stopped: true);
                lookedAt ??= sent;
            }
            else if (passed is null)
                _movedFrom = at;
        }
        else
            _pastLimit = false;
        Look(looked, lookedAt);
        if (fault is null)
        {
            if (_tracking && AltAz && _time.GetElapsedTime(_refreshedAt) >= _refreshAfter)
                Refresh(polled: polled, sentTimestamp: sentTimestamp);
            else
                foreach (var axis in BothAxes.Where(a => _unsent[(int)a])) Send(axis);
        }
        // After any stop.
        NoteFlipOverdue(looked);
        return fault;
    }

    // Keeps where the mount was seen, for the log. Called with _apply held.
    private void Look(AxisPosition? at, long? askedAt)
    {
        if (at is not { } seen) return;
        _limitLog.Look(seen, askedAt is { } then ? Now() - _time.GetElapsedTime(then) : Now());
    }

    // Whoever moved the axes that these rates were of; one who moved both is named once.
    private static string Movers(double rate1, string movedBy1, double rate2, string movedBy2) =>
        rate1 == 0 ? movedBy2
        : rate2 == 0 || movedBy1 == movedBy2 ? movedBy1
        : $"{movedBy1}, {movedBy2}";

    // A slew has found the axes at rest and is about to send them: this is the last chance to say where a limit stopped
    // them. On the slew's own thread.
    private void PlaceBeforeASlew()
    {
        // Let go of, it knows nothing of the stop now watched.
        if (Carrying.Value is { LetGo: true }) return;
        lock (_apply)
        {
            if (!_limitLog.Watching) return;
            foreach (var axis in BothAxes) _limitLog.Rested(axis);
        }
        var at = PositionForTheLog();
        lock (_apply) _limitLog.Place(at, sentAt: null);
    }

    private AxisPosition? PositionForTheLog()
    {
        try
        {
            return _position();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Reading where a limit stopped the mount: {0}", e.Message);
            return null;
        }
    }

    // Whatever is said of a limit is written once the stop has been sent and the locks let go, so that a slow log holds
    // up no stop. A motion can end at once under a command that still holds its lock: the next poll writes it then.
    private void WriteLimitLines()
    {
        if (!_commands.IsHeldByCurrentThread && !_apply.IsHeldByCurrentThread) _limitLog.Flush();
    }

    /// <summary>The rate an axis should be turning at now, which a guide pulse restores when it ends.</summary>
    public double DesiredRate(Axis axis)
    {
        var move = Volatile.Read(ref _moveRates[(int)axis]);
        return move != 0 ? move : Volatile.Read(ref _trackingRates[(int)axis]);
    }

    /// <summary>
    /// Something outside the layer failed, such as a guide pulse that could not be ended or the serial link. Any
    /// motion ends, tracking stops and the message becomes the fault.
    /// </summary>
    public void ReportFault(string message, FaultKind kind = FaultKind.Other)
    {
        string fault;
        // Before the motion ends, so that whoever sees it end sees why.
        Interlocked.Increment(ref _stopCount);
        if (_motion is { } motion)
        {
            // One already told to stop was ended by that.
            if (!motion.Cancel.IsCancellationRequested) motion.Faulted = true;
            motion.Cancel.Cancel();
        }
        lock (_commands)
        {
            if (Tracking) _faultStoppedTracking = true;
            EndMotion();
            lock (_apply) fault = StopWithFault(message, kind);
        }
        Report(fault);
    }

    /// <summary>Stops everything at once, tracking included.</summary>
    public void EmergencyStop()
    {
        var interrupted = _motion?.State;
        using var stopping = new Stopping(this);
        _motion?.Cancel.Cancel();
        _mount.EmergencyStopAll();
        // After the stop, which waits for nothing.
        NoteWords("StopAxes", Named(interrupted));
        lock (_commands)
        {
            EndMotion();
            lock (_apply) ClearMotionState();
            // Again, in case the motion just ended had sent a command after the first stop.
            _mount.EmergencyStopAll();
            foreach (var axis in BothAxes) StopSent(axis);
            MarkSettled();
        }
        Commanded?.Invoke(this, MountAnnouncement.Stop);
    }

    /// <summary>Ends any motion and stops both axes.</summary>
    public void Dispose()
    {
        _motion?.Cancel.Cancel();
        lock (_commands)
        {
            _closed = true;
            EndMotion();
            lock (_apply)
            {
                ClearMotionState();
                _limitLog.Close();
            }
            TryStopBoth();
        }
        // No poll comes after this to write a line left waiting for one.
        WriteLimitLines();
    }

    // ---- Tracking ----------------------------------------------------------------------------------------

    /// <summary>Tracking is on. Reads true during an equatorial slew, as in GSServer.</summary>
    public bool Tracking
    {
        get => _tracking || _motion?.State == SlewState.RaDec;
        set
        {
            Require(Can.CanSetTracking, nameof(Tracking));
            lock (_commands)
            {
                if (value == _tracking) return;
                if (value)
                {
                    RequireIdle(nameof(Tracking));
                    if (_motion?.State == SlewState.Home)
                        throw new InvalidOperationException("Tracking cannot be switched on while finding home");
                    ClearFault();
                    _trackingBy = Caller.Now;
                }
                ApplyTracking(value);
            }
        }
    }

    /// <summary>The base tracking rate.</summary>
    public TrackingRate TrackingRate
    {
        get => _rate;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(TrackingRate), value, "Unknown tracking rate");
            RequireNotHeld();
            ChangeRates(() =>
            {
                _rate = value;
                // The offsets belong to the sidereal rate and read zero at any other.
                if (value != TrackingRate.Sidereal) (_raOffset, _decOffset) = (0, 0);
            });
        }
    }

    /// <summary>ASCOM RightAscensionRate: seconds of right ascension per sidereal second.</summary>
    public double RightAscensionRate
    {
        get => _raOffset;
        set
        {
            Require(Can.CanSetRightAscensionRate, nameof(RightAscensionRate));
            RequireOffset(value, nameof(RightAscensionRate));
            RequireNotHeld();
            ChangeRates(() => _raOffset = value);
        }
    }

    /// <summary>ASCOM DeclinationRate: arcseconds per second.</summary>
    public double DeclinationRate
    {
        get => _decOffset;
        set
        {
            Require(Can.CanSetDeclinationRate, nameof(DeclinationRate));
            RequireOffset(value, nameof(DeclinationRate));
            RequireNotHeld();
            ChangeRates(() => _decOffset = value);
        }
    }

    /// <summary>
    /// The periodic error correction now playing, arcseconds of hour angle a second, west positive. Applied at any
    /// tracking rate of an equatorial mount, and kept apart from <see cref="RightAscensionRate"/>.
    /// </summary>
    public double PecRate
    {
        get => _pecRate;
        set
        {
            if (!double.IsFinite(value) || Math.Abs(value) > MaximumPecRate)
                throw new ArgumentOutOfRangeException(nameof(PecRate), value,
                    $"A periodic error correction is at most {MaximumPecRate} arcseconds a second");
            if (AltAz && value != 0)
                throw new InvalidOperationException("Periodic error correction needs an equatorial mount");
            if (value == _pecRate) return;
            ChangeRates(() => _pecRate = value);
        }
    }

    /// <summary>The largest correction taken: a tenth of the sidereal rate, far more than any worm needs.</summary>
    public const double MaximumPecRate = 1.5;

    private void RequireOffset(double value, string name)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(name, value, $"{name} must be a number");
        if (_rate != TrackingRate.Sidereal)
            throw new InvalidOperationException($"{name} can only be set at the sidereal tracking rate");
    }

    /// <summary>
    /// Sends each axis what it should be doing now once more, as after the mount's periodic error correction was
    /// switched. An axis a motion or a pulse is driving is left to it.
    /// </summary>
    public void ReissueRates()
    {
        lock (_commands) Commanding(() => Refresh());
    }

    private void ChangeRates(Action change)
    {
        lock (_commands)
        {
            Commanding(() =>
            {
                // An altazimuth target carries on from where the old rates had taken it.
                var target = _tracker?.TargetAt(Now());
                change();
                if (!_tracking) return;
                if (AltAz && _motion is null) NewTracker(target);
                Refresh();
            });
        }
    }

    private TrackingState State =>
        new(_tracking, _rate, _raOffset, _decOffset, _options.BaseRates.For(_rate), _pecRate);

    private void ApplyTracking(bool on) => Commanding(() =>
    {
        _tracking = on;
        // A target belongs to the tracking it was made for.
        _tracker = null;
        if (!on) TryCancelPulses();
        if (on && AltAz && _motion is null) NewTracker(null);
        Refresh();
        if (on) _faultStoppedTracking = false;
        NoteTracking();
    });

    // Changes what the axes should be doing, with _apply held. If that cannot be carried out the mount is neither
    // as it was nor as asked, so it is stopped.
    private void Commanding(Action change)
    {
        string? fault = null;
        try
        {
            lock (_apply)
            {
                try
                {
                    change();
                }
                catch (Exception e)
                {
                    fault = StopWithFault($"The mount did not take its new rates, and was stopped: {e.Message}");
                    throw;
                }
            }
        }
        finally
        {
            Report(fault);
        }
    }

    // Altazimuth tracking follows a target: the one given, or wherever the mount points now.
    private void NewTracker(EquatorialCoordinates? target)
    {
        var now = Now();
        var follow = target ?? _geometry.ToEquatorial(_geometry.MountToApp(_position()), Lst(now));
        _tracker = new AltAzTracker(_geometry, follow, now, State, Lst);
    }

    // Works out the tracking rates and sends each axis what it should be doing. Called with _apply held.
    private void Refresh(
        TimeSpan? aim = null, bool arriving = false, AxisPosition? polled = null, long sentTimestamp = 0)
    {
        var idle = arriving || _motion is null || _arrived;
        var rates = default(AxisRates);
        if (_tracking && idle)
        {
            if (AltAz)
            {
                var interval = aim ?? _options.AltAzInterval;
                if (_tracker is null) NewTracker(null);
                // Aimed from where the axes were when they were measured: a polled sample is older than now.
                var measured = polled is null ? Now() : Now() - _time.GetElapsedTime(sentTimestamp);
                rates = _tracker!.Rates(measured, polled ?? _position(), interval);
                _refreshedAt = _time.GetTimestamp();
                _refreshAfter = interval;
            }
            else
            {
                rates = Pointing.Tracking.Offset(
                    Pointing.Tracking.EquatorialRates(_geometry, _position(), State), _options.RaTrackingOffset,
                    (_mount as ITrackingOffset)?.TrackingOffsetDegreesPerSecond(Axis.Axis1) ?? 0);
            }
        }
        Volatile.Write(ref _trackingRates[0], rates.Axis1DegreesPerSecond);
        Volatile.Write(ref _trackingRates[1], rates.Axis2DegreesPerSecond);
        // A motion drives the axes itself.
        if (!idle) return;
        foreach (var axis in BothAxes) Send(axis);
    }

    private void Send(Axis axis)
    {
        // An axis being brought to rest is left alone; whoever stops it sends its rate afterwards.
        if (_halting[(int)axis]) return;
        // A pulse in progress picks the new rate up when it ends. It is also sent again afterwards, in case
        // the pulse had already read the old one.
        // Owed until the mount has taken it.
        _unsent[(int)axis] = true;
        if (_pulses.IsPulsing(axis)) return;
        var rate = DesiredRate(axis);
        if (rate != 0)
        {
            Superseded(axis);
            _limitLog.Moved();
        }
        _mount.SetAxisRate(axis, rate);
        _unsent[(int)axis] = false;
    }

    // ---- Slews -------------------------------------------------------------------------------------------

    /// <summary>The target right ascension, in the client's equatorial system.</summary>
    /// <exception cref="TargetNotSetException">Not yet set.</exception>
    public double TargetRightAscension
    {
        get => _targetRa ?? throw new TargetNotSetException(nameof(TargetRightAscension));
        set => _targetRa = InRange(value, 0, 24, nameof(TargetRightAscension));
    }

    /// <summary>The target declination.</summary>
    /// <exception cref="TargetNotSetException">Not yet set.</exception>
    public double TargetDeclination
    {
        get => _targetDec ?? throw new TargetNotSetException(nameof(TargetDeclination));
        set => _targetDec = InRange(value, -90, 90, nameof(TargetDeclination));
    }

    private EquatorialCoordinates Target => new(TargetRightAscension, TargetDeclination);

    /// <summary>ASCOM SlewSettleTime: how long a slew waits after arriving, 0 to 100 seconds.</summary>
    public TimeSpan SlewSettleTime
    {
        get => _settleTime;
        set => _settleTime = TimeSpan.FromSeconds(InRange(value.TotalSeconds, 0, 100, nameof(SlewSettleTime)));
    }

    /// <summary>Slews to equatorial coordinates and returns when there, or when aborted.</summary>
    public void SlewToCoordinates(EquatorialCoordinates target)
    {
        Require(Can.CanSlew, nameof(SlewToCoordinates));
        Complete(StartEquatorial(target, nameof(SlewToCoordinates)));
    }

    /// <summary>Starts a slew to equatorial coordinates and returns once the mount is moving.</summary>
    public Task SlewToCoordinatesAsync(EquatorialCoordinates target)
    {
        Require(Can.CanSlewAsync, nameof(SlewToCoordinatesAsync));
        return StartEquatorial(target, nameof(SlewToCoordinatesAsync));
    }

    /// <summary>
    /// The same, with the side of the pier chosen by a rule of the caller's, whatever the mount's setting. How much
    /// tracking there is before the limit is not looked at.
    /// </summary>
    public Task SlewToCoordinatesAsync(EquatorialCoordinates target, GotoSide side)
    {
        Require(Can.CanSlewAsync, nameof(SlewToCoordinatesAsync));
        return StartEquatorial(target, nameof(SlewToCoordinatesAsync), side);
    }

    /// <summary>Slews to the target and returns when there, or when aborted.</summary>
    public void SlewToTarget()
    {
        Require(Can.CanSlew, nameof(SlewToTarget));
        RequireIdle(nameof(SlewToTarget));
        Complete(StartEquatorial(Target, nameof(SlewToTarget)));
    }

    /// <summary>Starts a slew to the target.</summary>
    public Task SlewToTargetAsync()
    {
        Require(Can.CanSlewAsync, nameof(SlewToTargetAsync));
        RequireIdle(nameof(SlewToTargetAsync));
        return StartEquatorial(Target, nameof(SlewToTargetAsync));
    }

    /// <summary>Slews to horizontal coordinates and returns when there, or when aborted.</summary>
    public void SlewToAltAz(HorizontalCoordinates target)
    {
        Require(Can.CanSlewAltAz, nameof(SlewToAltAz));
        Complete(StartHorizontal(target, nameof(SlewToAltAz)));
    }

    /// <summary>Starts a slew to horizontal coordinates.</summary>
    public Task SlewToAltAzAsync(HorizontalCoordinates target)
    {
        Require(Can.CanSlewAltAzAsync, nameof(SlewToAltAzAsync));
        return StartHorizontal(target, nameof(SlewToAltAzAsync));
    }

    /// <summary>
    /// Why a slew to these coordinates would be refused now, or null if it would not. It is the check
    /// <see cref="SlewToCoordinatesAsync(EquatorialCoordinates)"/> makes before it moves, made without moving: the
    /// limits, a flip zone and a target below the horizon limit all show here.
    /// </summary>
    public string? SlewProblem(EquatorialCoordinates target) => PreviewSlew(target).Problem;

    /// <summary>
    /// What a slew to these coordinates would do now: the side of the pier it would end on and why, or why it would be
    /// refused. Nothing moves, and the log is told nothing.
    /// </summary>
    /// <param name="target">The coordinates, as a slew is given them.</param>
    /// <param name="side">A rule of the caller's for the side; null for the mount's setting.</param>
    /// <param name="measured">
    /// A position already measured, so that the mount is asked nothing; null to ask it, as a slew does.
    /// </param>
    public SlewPreview PreviewSlew(
        EquatorialCoordinates target, GotoSide? side = null, AxisPosition? measured = null)
    {
        try
        {
            if (!Can.CanSlewAsync) return SlewPreview.Refused("This mount cannot slew to coordinates");
            InRange(target.RightAscensionHours, 0, 24, "RightAscension");
            InRange(target.DeclinationDegrees, -90, 90, "Declination");
            lock (_commands)
            {
                RequireIdle(nameof(SlewToCoordinatesAsync));
                if (!_tracking) return SlewPreview.Refused("Tracking must be on to slew to coordinates");
                var choice = GotoChoice(side);
                var goal = SlewGoal.Equatorial(
                    _geometry, ToTopocentric(target), Lst, SlewHorizon, forceFlip: false, choice);
                RequireReachable(goal, measured);
                return Preview(goal.Choice!, LimitsOf(choice));
            }
        }
        catch (Exception e) when (e is SlewException or InvalidOperationException or ObjectDisposedException
                                      or RangeException)
        {
            return SlewPreview.Refused(e.Message);
        }
    }

    // The minutes are counted as the log and the limit gauge count them.
    private SlewPreview Preview(SlewChoice choice, SideLimits limits)
    {
        var decision = choice.Decision;
        var there = decision.Target;
        var german = _geometry.Options.Mode == AlignmentMode.GermanPolar;
        double? minutes = german && limits.LimitActs && limits.DegreesPerMinute > 0
            ? _geometry.DegreesAheadToHourAngleLimit(there.Axis1Degrees, limits.AllowanceDegrees)
              / limits.DegreesPerMinute
            : null;
        return new SlewPreview(
            null, AltAz ? PierSide.Unknown : _geometry.SideOfPier(_geometry.MountToApp(there)),
            _geometry.IsCounterweightUp(there), decision.Reason, decision.Guarded, minutes,
            _geometry.TurnsOver(choice.From, there));
    }

    // How a GoTo has its side of the pier chosen: by a rule of the caller's, or by the mount's setting and with the
    // guard. The guard counts as the limit gauge does (Meridian), but for a mount that is stopped or parked too: the
    // answer is for the GoTo that follows, which tracks.
    private GotoSideChoice GotoChoice(GotoSide? rule)
    {
        var options = _options;
        if (rule is not null) return new GotoSideChoice(rule);
        var margin = options.TrackingLimitMarginMinutes;
        if (!options.LimitsOn || options.MeridianAction == LimitAction.Nothing || margin <= 0)
            return new GotoSideChoice();
        var wanted = margin * 60 * options.BaseRates.For(_rate) / 3600;
        return new GotoSideChoice(null, new TrackingGuard(wanted, options.TrackingLimitDegrees));
    }

    // What the log says of a choice: the minutes to the limit are counted as the limit gauge counts them (Meridian),
    // but for a mount that is stopped too, as the guard's are.
    private SideLimits LimitsOf(GotoSideChoice choice)
    {
        var options = _options;
        var acts = options.LimitsOn && options.MeridianAction != LimitAction.Nothing;
        return new SideLimits(
            choice.Guard is not null, acts, acts ? options.TrackingLimitDegrees : 0, options.BaseRates.For(_rate) / 60);
    }

    private Task StartEquatorial(EquatorialCoordinates target, string name, GotoSide? side = null)
    {
        InRange(target.RightAscensionHours, 0, 24, "RightAscension");
        InRange(target.DeclinationDegrees, -90, 90, "Declination");
        lock (_commands)
        {
            RequireIdle(name);
            if (!_tracking) throw new InvalidOperationException($"{name} needs tracking to be on");
            (_targetRa, _targetDec) = (target.RightAscensionHours, target.DeclinationDegrees);
            var topocentric = ToTopocentric(target);
            var choice = GotoChoice(side);
            var goal = SlewGoal.Equatorial(_geometry, topocentric, Lst, SlewHorizon, forceFlip: false, choice);
            RequireReachable(goal);
            return Slew(SlewState.RaDec, goal, topocentric,
                _sides.Begin(SideKind.GoTo, LimitsOf(choice), topocentric, side));
        }
    }

    private Task StartHorizontal(HorizontalCoordinates target, string name)
    {
        InRange(target.AzimuthDegrees, 0, 360, "Azimuth");
        InRange(target.AltitudeDegrees, -90, 90, "Altitude");
        lock (_commands)
        {
            RequireIdle(name);
            if (_tracking) throw new InvalidOperationException($"{name} needs tracking to be off");
            if (SlewHorizon is { } minimum && Limits.IsBelowHorizonLimit(target, minimum))
                throw Unreachable(LimitKind.Horizon);
            // By the setting, and with no guard: the mount does not track once there.
            var choice = new GotoSideChoice();
            var goal = SlewGoal.Horizontal(_geometry, target, forceFlip: false, choice);
            RequireReachable(goal);
            // It names no question: what is asked is the side of a slew to coordinates, which may have a guard.
            return Slew(SlewState.AltAz, goal, null, _sides.Begin(SideKind.GoTo, LimitsOf(choice)));
        }
    }

    private static SlewException Unreachable(LimitKind? kind) =>
        new(SlewFailure.Unreachable, LimitWords.Unreachable(kind));

    private void RequireReachable(SlewGoal goal, AxisPosition? measured = null)
    {
        var target = goal.At(Now(), measured ?? _position(), first: true) ?? throw Unreachable(goal.Refused);
        // An altazimuth solution is not limited by the geometry, so its travel is checked here.
        if (AltAz && _geometry.AxisPassed(target) is { } passed) throw Unreachable(passed);
    }

    // Called with _commands held. Returns once the mount is moving. A slew that chooses a side comes with what the log
    // is to say of it.
    private Task Slew(SlewState state, SlewGoal goal, EquatorialCoordinates? target, SideRequest? side = null)
    {
        var started = new TaskCompletionSource();
        var begun = _time.GetTimestamp();
        var accepted = goal.Choice;
        var motion = new Motion(state, target)
        {
            Aim = at => goal.At(Now(), at, first: true), IsFlip = side?.Kind == SideKind.Flip, SideId = side?.Id,
            TurnsOver = accepted is not null && _geometry.TurnsOver(accepted.From, accepted.Decision.Target),
            Over = side is { Kind: SideKind.Flip }
                ? (how, at) => _sides.FlipEnded(side, how, at, _time.GetElapsedTime(begun))
                : null,
            Arrived = at =>
            {
                if (side is not null && goal.Decision is { } decision)
                    _sides.Ended(side, decision.Reason, at, _planner.Precision(Axis.Axis2));
            }
        };
        var task = Begin(motion, token =>
        {
            var noted = false;
            // The side is chosen anew as the slew sets out, from where the mount is by then, and may not be the one
            // that was accepted. The line is of the last choice, which the axes were sent by.
            void NoteSent()
            {
                if (noted || side is null || (goal.Choice ?? accepted) is not { } choice) return;
                noted = true;
                Attempted(() => _sides.Sent(side, choice, target, Lst(choice.Utc)));
            }

            try
            {
                var result = _planner.Run(goal, token, () =>
                {
                    NoteSent();
                    started.TrySetResult();
                });
                if (!result.OnTarget)
                    throw new SlewException(SlewFailure.Missed, "The mount did not reach the target");
            }
            finally
            {
                // One that failed before the axes were sent.
                NoteSent();
            }
            if (AltAz && target is { } follow) CloseOn(follow, token);
            if (_settleTime > TimeSpan.Zero) Settle(target, motion.Asked, token);
        });
        Task.WaitAny(started.Task, task);
        if (task.IsFaulted && !started.Task.IsCompleted) task.GetAwaiter().GetResult();
        return task;
    }

    // A slew ends within its precision. An altazimuth mount takes up what is left by tracking the target, and
    // that movement belongs to the slew.
    private void CloseOn(EquatorialCoordinates target, CancellationToken token)
    {
        lock (_apply)
        {
            if (!_tracking || token.IsCancellationRequested) return;
            NewTracker(target);
            _arrived = true;
            Refresh(AltAzSettle);
        }
        if (!_pause(AltAzSettle, token)) throw new OperationCanceledException(token);
    }

    // The settle time still counts as slewing, but the mount must not stand while the sky moves on.
    private void Settle(EquatorialCoordinates? target, string asked, CancellationToken token)
    {
        lock (_apply)
        {
            if (AltAz && _tracking && target is { } follow) NewTracker(follow);
            _arrived = true;
        }
        for (var left = _settleTime; left > TimeSpan.Zero; left -= _options.AltAzInterval)
        {
            lock (_apply)
            {
                if (token.IsCancellationRequested) break;
                if (_tracking)
                {
                    // The poll leaves limits to the motion in progress, so settling has to watch them.
                    if (_options.LimitsOn)
                    {
                        var at = _position();
                        var before = _limitLog.Last;
                        Look(at, askedAt: null);
                        if (Reached(Measure(at, tracking: true)) is { Passed: { } passed, Park: null })
                            throw new LimitPassedException(LimitWords.Passed(passed), new LimitStop(
                                passed, at, before, LimitCause.Settling, 0, 0, asked, null, _options, SentAt: 0));
                    }
                    Refresh(arriving: true);
                }
            }
            var step = left < _options.AltAzInterval ? left : _options.AltAzInterval;
            if (!_pause(step, token)) throw new OperationCanceledException(token);
        }
    }

    // The stop is for the log, and has not been sent yet.
    private sealed class LimitPassedException(string message, LimitStop stop) : InvalidOperationException(message)
    {
        public LimitStop Stop { get; } = stop;
    }

    private static FaultKind Kind(Exception e) => e switch
    {
        LimitPassedException => FaultKind.Limit,
        SlewException { Reason: SlewFailure.TimedOut } => FaultKind.TimedOut,
        _ => FaultKind.Other
    };

    private static void Complete(Task motion)
    {
        try
        {
            motion.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Aborted: a synchronous slew just returns.
        }
    }

    /// <summary>The pier side a slew to these coordinates would end on.</summary>
    /// <remarks>
    /// The log is told of the question. One repeated is written once a minute, and at once when its answer changes.
    /// </remarks>
    public PierSide DestinationSideOfPier(EquatorialCoordinates target) =>
        DestinationSide(target, GotoChoice(null), noted: true);

    /// <summary>
    /// The pier side <see cref="SlewToCoordinatesAsync(EquatorialCoordinates, GotoSide)"/> would end on. The log is
    /// told nothing: it is the server's own look ahead, as the spiral's before each point.
    /// </summary>
    public PierSide DestinationSideOfPier(EquatorialCoordinates target, GotoSide side) =>
        DestinationSide(target, GotoChoice(side), noted: false);

    private PierSide DestinationSide(EquatorialCoordinates target, GotoSideChoice choice, bool noted)
    {
        InRange(target.RightAscensionHours, 0, 24, "RightAscension");
        InRange(target.DeclinationDegrees, -90, 90, "Declination");
        var topocentric = ToTopocentric(target);
        var sidereal = SiderealTimeHours;
        var from = _position();
        var decision = _geometry.DestinationDecision(
            SiderealTime.HourAngleHours(sidereal, topocentric.RightAscensionHours), topocentric.DeclinationDegrees,
            from, choice);
        if (noted && decision is not null && Noted is not null)
            Attempted(() => _sides.Question(topocentric, decision, from, sidereal, LimitsOf(choice)));
        return AltAz || decision is null
            ? PierSide.Unknown
            : _geometry.SideOfPier(_geometry.MountToApp(decision.Target));
    }

    /// <summary>
    /// The mount stands where it can be flipped: idle, unparked, and with the same position in reach from the other
    /// side.
    /// </summary>
    /// <param name="measured">A position already measured: the mount is asked nothing.</param>
    public bool CanFlipSideOfPier(AxisPosition measured)
    {
        if (!Can.CanSetPierSide || AtPark || Slewing || !MayFlipFrom(measured)) return false;
        var app = _geometry.MountToApp(measured);
        return FlipFrom(app, measured).There is { } there
               && _geometry.SideOfPier(_geometry.MountToApp(there)) != _geometry.SideOfPier(app);
    }

    // Within the flip limits, or tracked past the western one and not yet as far as the meridian action stops it (the
    // allowance is the one Reached goes by). With nothing done at the meridian there is no allowance.
    private bool MayFlipFrom(AxisPosition at)
    {
        var options = _options;
        return _geometry.IsWithinFlipLimits(at)
               || (options.LimitsOn && options.MeridianAction != LimitAction.Nothing
                   && _geometry.IsPastWestLimitWithin(at, options.TrackingLimitDegrees));
    }

    // The slew that would flip the mount from here, and where it would end; null there means it cannot.
    private (SlewGoal Goal, EquatorialCoordinates Pointing, AxisPosition? There) FlipFrom(AxisPosition app, AxisPosition current)
    {
        var pointing = _geometry.ToEquatorial(app, SiderealTimeHours);
        var goal = _tracking
            ? SlewGoal.Equatorial(_geometry, pointing, Lst, null, forceFlip: true)
            : SlewGoal.Horizontal(_geometry, _geometry.ToHorizontal(app), forceFlip: true);
        return (goal, pointing, goal.At(Now(), current, first: true));
    }

    /// <summary>
    /// The pointing state. Setting it flips the mount onto the same position, within the flip limits or where tracking
    /// has gone past the western one and is still allowed.
    /// </summary>
    public PierSide SideOfPier
    {
        get => _geometry.SideOfPier(_geometry.MountToApp(_position()));
        set
        {
            Require(Can.CanSetPierSide, nameof(SideOfPier));
            if (value is not (PierSide.East or PierSide.West))
                throw new ArgumentOutOfRangeException(nameof(SideOfPier), value, "The side must be east or west");
            lock (_commands)
            {
                AxisPosition? from = null;
                (SlewGoal Goal, EquatorialCoordinates Pointing) flip;
                try
                {
                    RequireIdle(nameof(SideOfPier));
                    var current = _position();
                    from = current;
                    var app = _geometry.MountToApp(current);
                    if (_geometry.SideOfPier(app) == value)
                    {
                        NoteRequest(value, current, FlipAnswer.NoChange);
                        return;
                    }
                    if (!MayFlipFrom(current))
                        throw new InvalidOperationException(
                            LimitWords.FlipRefused(value, _geometry.FlipLimit(current)));

                    var (goal, pointing, flipped) = FlipFrom(app, current);
                    if (flipped is not { } there || _geometry.SideOfPier(_geometry.MountToApp(there)) != value)
                        throw new InvalidOperationException($"SideOfPier: {value} cannot be reached from here");
                    flip = (goal, pointing);
                }
                catch (Exception e) when (!_closed)
                {
                    // One refused before it was looked at stands where it was last seen: the mount is not asked.
                    NoteRequest(value, from ?? LastSeen(), FlipAnswer.Refused, e.Message);
                    throw;
                }
                var request = NoteRequest(value, from, FlipAnswer.Flip);
                try
                {
                    Slew(_tracking ? SlewState.RaDec : SlewState.AltAz, flip.Goal, _tracking ? flip.Pointing : null,
                        request);
                }
                catch
                {
                    // One that never set out has nobody else to tell of its end.
                    Attempted(() => _sides.FlipEnded(request, FlipEnd.Fault, LastSeen(), TimeSpan.Zero));
                    throw;
                }
            }
        }
    }

    private SideRequest NoteRequest(PierSide asked, AxisPosition? from, FlipAnswer answer, string why = "")
    {
        var request = _sides.Begin(SideKind.Flip, LimitsOf(new GotoSideChoice()), from: from);
        Attempted(() => _sides.Requested(request, asked, answer, why));
        return request;
    }

    // Where the last look at the mount found it, without asking it.
    private AxisPosition? LastSeen()
    {
        lock (_apply) return _limitLog.Last?.At;
    }

    /// <summary>
    /// Stops a slew, park, home or move-axis motion, resumes tracking if it was on, and returns when the axes are
    /// at rest.
    /// </summary>
    /// <exception cref="MountParkedException">The mount is parked.</exception>
    public void AbortSlew()
    {
        var halt = BeginStop();
        try
        {
            FinishStop(underWay: null);
        }
        finally
        {
            EndStop(halt);
        }
        Commanded?.Invoke(this, MountAnnouncement.Abort);
    }

    /// <summary>
    /// The same, but returns once the axes have been told to stop, as an ASCOM client expects.
    /// <see cref="Slewing"/> reads true until they are at rest, and any command given meanwhile waits for that.
    /// The task ends when the abort has; a failure after the return is also the <see cref="LastError"/>.
    /// </summary>
    /// <exception cref="MountParkedException">The mount is parked.</exception>
    public Task BeginAbortSlew()
    {
        // What can be refused is refused here, on the caller's thread.
        var halt = BeginStop();
        var underWay = new TaskCompletionSource();
        var rest = new TaskCompletionSource();
        // A thread of its own: it blocks while the axes brake, and a stop must not queue behind other work.
        _ = Task.Factory.StartNew(() =>
            {
                try
                {
                    try
                    {
                        FinishStop(underWay.SetResult);
                    }
                    finally
                    {
                        EndStop(halt);
                    }
                    Commanded?.Invoke(this, MountAnnouncement.Abort);
                    rest.SetResult();
                }
                catch (Exception e)
                {
                    // Not thrown on: nothing on this thread is there to take it.
                    _lastError = e;
                    System.Diagnostics.Trace.TraceError("Aborting: {0}", e.Message);
                    underWay.TrySetResult();
                    rest.SetException(e);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        // Until no other command can get in before the abort has finished.
        underWay.Task.Wait();
        return rest.Task;
    }

    // Refuses, or tells the axes to stop. What it returns goes to EndStop.
    private Stopping BeginStop()
    {
        _parking.RequireUnparked(nameof(AbortSlew));
        Note("AbortSlew", $"{Named(_motion?.State)}|{Tracking}");
        var halt = new Stopping(this);
        // Counted before anything stops, so that Slewing never reads false while an axis is still braking.
        Interlocked.Increment(ref _stopping);
        try
        {
            // Stop before waiting for any command in progress.
            _motion?.Cancel.Cancel();
            StopBoth();
        }
        catch
        {
            EndStop(halt);
            throw;
        }
        return halt;
    }

    // "underWay" is called once no other command can get in before the end.
    private void FinishStop(Action? underWay)
    {
        lock (_commands)
        {
            underWay?.Invoke();
            EndMotion();
            lock (_apply)
            {
                TryCancelPulses();
                ClearMoves();
            }
            Halt(BothAxes, () => _tracker = null);
            lock (_apply) Refresh();
            MarkSettled();
        }
    }

    private void EndStop(Stopping halt)
    {
        Interlocked.Decrement(ref _stopping);
        halt.Dispose();
    }

    /// <summary>See <see cref="AxisGeometry.DeclinationMirrored"/>.</summary>
    public bool DeclinationMirrored => _geometry.DeclinationMirrored;

    /// <summary>
    /// Moves an axis at a rate until set to zero, replacing tracking on that axis. A rate other than zero ends a slew
    /// in progress. Zero stops only a motion this started on the axis, which then goes back to tracking as before, with
    /// any rate offsets; on an axis not moved this way it does nothing. Refused, with nothing changed, if it would go
    /// further past a limit already passed.
    /// </summary>
    public void MoveAxis(Axis axis, double degreesPerSecond)
    {
        Require(axis == Axis.Axis1 ? Can.CanMoveAxis1 : Can.CanMoveAxis2, nameof(MoveAxis));
        if (!(Math.Abs(degreesPerSecond) <= _options.MaximumAxisRate))
            throw new ArgumentOutOfRangeException(nameof(degreesPerSecond), degreesPerSecond,
                $"The rate must be within {_options.MaximumAxisRate} degrees per second");
        lock (_commands)
        {
            if (degreesPerSecond != 0)
            {
                RequireIdle(nameof(MoveAxis));
            }
            else
            {
                // A stop is anyone's to ask for, whoever holds the mount.
                RequireOpen();
                _parking.RequireUnparked(nameof(MoveAxis));
                RequireParkOver(nameof(MoveAxis));
            }
            var index = (int)axis;
            if (degreesPerSecond == _moveRates[index]) return;
            // To whoever holds the mount it is a stop, and not their own.
            if (degreesPerSecond == 0 && HeldByAnother is not null) Interlocked.Increment(ref _stopCount);
            // Before anything is cleared or ended: a refused move changes nothing.
            if (degreesPerSecond != 0 && _options.LimitsOn
                && FurtherPast(axis, degreesPerSecond, _position()) is { } passed)
                throw new InvalidOperationException(LimitWords.MoveRefused(passed));
            ClearFault();
            if (EndMotion()) Halt(BothAxes, () => _tracker = null);
            lock (_apply) CancelPulses();
            if (degreesPerSecond == 0)
            {
                Halt([axis], () =>
                {
                    Volatile.Write(ref _moveRates[index], 0);
                    _tracker = null;
                });
                lock (_apply) Refresh();
                MarkSettled();
                return;
            }
            lock (_apply)
            {
                if (!MovingByCommand)
                    _movedFrom = _position();
            }
            Commanding(() =>
            {
                _movedBy[index] = Caller.Now;
                Volatile.Write(ref _moveRates[index], degreesPerSecond);
                Refresh();
            });
        }
    }

    /// <summary>The rate an axis is moving at by <see cref="MoveAxis"/>, in degrees a second; 0 if it is not.</summary>
    public double MoveRate(Axis axis) => Volatile.Read(ref _moveRates[(int)axis]);

    /// <summary>
    /// Stops one axis. Any slew, park or home ends, and tracking goes off; another axis moving by command goes on.
    /// Allowed whatever the state of the mount.
    /// </summary>
    public void StopAxis(Axis axis, bool instant)
    {
        using var halt = new Stopping(this);
        var ended = false;
        Interlocked.Increment(ref _stopping);
        try
        {
            // Stop before waiting for any command in progress.
            _motion?.Cancel.Cancel();
            _mount.Stop(axis, instant);
            StopSent(axis);
            lock (_commands)
            {
                // A slew or park drives both axes.
                ended = EndMotion();
                if (ended) Halt(BothAxes, () => _tracker = null);
                lock (_apply)
                {
                    TryCancelPulses();
                    _tracking = false;
                    NoteTracking();
                }
                Halt([axis], () =>
                {
                    Volatile.Write(ref _moveRates[(int)axis], 0);
                    _tracker = null;
                }, instant);
                lock (_apply) Refresh();
                MarkSettled();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _stopping);
        }
        if (ended) Commanded?.Invoke(this, MountAnnouncement.Abort);
    }

    /// <summary>
    /// Starts a move of one axis to a mount angle and returns once it is moving. Tracking goes off. Refused if
    /// the angle is past a limit; the way there is not checked.
    /// </summary>
    public Task MoveAxisTo(Axis axis, double degrees)
    {
        if (!double.IsFinite(degrees))
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "The angle must be a number");
        lock (_commands)
        {
            RequireIdle(nameof(MoveAxisTo));
            var current = _position();
            var target = With(current, axis, degrees);
            var from = axis == Axis.Axis1 ? current.Axis1Degrees : current.Axis2Degrees;
            // The sky formulae repeat every turn, so they cannot tell a German mount from one wound round and round.
            var wound = _options.Geometry.Mode == AlignmentMode.GermanPolar
                        && (Math.Abs(degrees - from) > 180 || Math.Abs(degrees) > 360);
            // No limit is the reason for that, so none is named.
            if (wound) throw Unreachable(null);
            // The axis that stays where it is does not count: it may stand past its own limit.
            if ((_geometry.AxisPassed(target, axis)
                 ?? Measure(target, tracking: false).WorseThan(Measure(current, tracking: false))) is { } limit)
                throw Unreachable(limit);
            ApplyTracking(false);
            // The other axis, if it was turning, is held where it stops, and not sent back to an angle it has left,
            // unless it coasted further past a limit than was judged here.
            return Slew(SlewState.MoveAxis, SlewGoal.AxesFromRest(target, rested =>
            {
                var held = With(rested, axis, degrees);
                var further = Measure(held, tracking: false).WorseThan(Measure(target, tracking: false)) is not null;
                return further ? target : held;
            }), null);
        }
    }

    /// <summary>
    /// Starts a move of both axes to mount angles and returns once they are moving. Tracking goes off, and the mount is
    /// not parked when it is there. Refused if the angles are past a limit; the way there is not checked.
    /// </summary>
    public Task MoveAxesTo(AxisPosition target)
    {
        foreach (var degrees in (double[])[target.Axis1Degrees, target.Axis2Degrees])
        {
            if (!double.IsFinite(degrees))
                throw new ArgumentOutOfRangeException(nameof(target), degrees, "The angle must be a number");
        }
        lock (_commands)
        {
            RequireIdle(nameof(MoveAxesTo));
            var current = _position();
            // As for a move of one axis.
            static bool Wound(double from, double to) => Math.Abs(to - from) > 180 || Math.Abs(to) > 360;
            if (_options.Geometry.Mode == AlignmentMode.GermanPolar
                && (Wound(current.Axis1Degrees, target.Axis1Degrees) || Wound(current.Axis2Degrees, target.Axis2Degrees)))
                throw Unreachable(null);
            if ((_geometry.AxisPassed(target)
                 ?? Measure(target, tracking: false).WorseThan(Measure(current, tracking: false))) is { } limit)
                throw Unreachable(limit);
            ApplyTracking(false);
            return Slew(SlewState.MoveAxis, SlewGoal.Axes(target), null);
        }
    }

    /// <summary>
    /// Adds a rate to one equatorial or altazimuth axis for a time. Refused if it would end further past a limit.
    /// </summary>
    public void PulseAxis(Axis axis, double degreesPerSecond, int milliseconds)
    {
        InRange(degreesPerSecond, -_options.MaximumAxisRate, _options.MaximumAxisRate, "Rate");
        InRange(milliseconds, 0, MaximumPulseMilliseconds, "Duration");
        lock (_commands)
        {
            RequireStill(nameof(PulseAxis));
            if (milliseconds == 0) return;
            var current = _position();
            var degrees = axis == Axis.Axis1 ? current.Axis1Degrees : current.Axis2Degrees;
            var end = With(current, axis, degrees + degreesPerSecond * milliseconds / 1000);
            if (Measure(end, tracking: false).WorseThan(Measure(current, tracking: false)) is { } limit)
                throw new InvalidOperationException(LimitWords.PulseRefused(limit));
            lock (_apply)
            {
                Superseded(axis);
                _limitLog.Moved();
                _pulses.Pulse(axis, degreesPerSecond, milliseconds);
            }
        }
    }

    private static AxisPosition With(AxisPosition position, Axis axis, double degrees) => axis == Axis.Axis1
        ? position with { Axis1Degrees = degrees }
        : position with { Axis2Degrees = degrees };

    // ---- Park and home -----------------------------------------------------------------------------------

    /// <summary>Starts parking and returns at once. A parked mount returns a finished task.</summary>
    public Task Park()
    {
        Require(Can.CanPark, nameof(Park));
        lock (_commands)
        {
            RequireOpen();
            RequireNotHeld();
            if (_parking.Slewing && _motion is { State: SlewState.Park } running) return running.Task;
            if (_parking.AtPark) return Task.CompletedTask;
            var to = _parkPosition;
            var motion = new Motion(SlewState.Park) { Aim = _ => to };
            Prepare(motion);
            // A parked mount does not move.
            if (!_parking.AtPark) NoteSlew(motion);
            return motion.Task = Finishing(motion, _parking.Park(_parkPosition, motion.Cancel.Token));
        }
    }

    /// <summary>
    /// Parks at a position other than the one chosen, as a park at a limit does. Returns at once. A park already
    /// under way keeps its own position. With a name, <see cref="ParkingAtNamed"/> says where the mount is to stand.
    /// </summary>
    /// <param name="position">Where to park, in mount angles.</param>
    /// <param name="name">The name of the position.</param>
    /// <param name="usual">
    /// It is the mount's own usual position, and is worked out as the park begins: what the owner saves on being told
    /// may give a fork another latitude.
    /// </param>
    public Task ParkAt(AxisPosition position, string? name = null, bool usual = false)
    {
        lock (_commands)
        {
            // Parked, or on its way to a park: the position is not changed under it.
            if (!_parking.AtPark && !(_parking.Slewing && _motion is { State: SlewState.Park }))
            {
                // A park that is refused is told of to nobody, and leaves the position as it was.
                Require(Can.CanPark, nameof(Park));
                RequireOpen();
                RequireNotHeld();
                // Before the park and before the position is set, as for a park at a limit.
                if (name is not null) RaiseParkingAtNamed(name);
                _parkPosition = usual ? UsualParkPosition : position;
            }
            return Park();
        }
    }

    // Called with _commands held, before the park begins. What a listener throws is dropped: a caller given it would
    // take the park to have failed, and may stop the mount for that.
    private void RaiseParkingAtNamed(string name)
    {
        try
        {
            ParkingAtNamed?.Invoke(this, name);
        }
        catch (Exception e)
        {
            NoteDropped("a park at a named position", e);
        }
    }

    /// <summary>Unparks, and starts tracking if the slot asks for it. Refused during a park.</summary>
    public void Unpark()
    {
        Require(Can.CanUnpark, nameof(Unpark));
        lock (_commands)
        {
            RequireNotParking(nameof(Unpark));
            if (!_parking.AtPark) return;
            ClearFault();
            if (!_parking.Unpark(_options.TrackAfterUnpark)) return;
            _trackingBy = Caller.Now;
            ApplyTracking(true);
        }
    }

    /// <summary>Makes the present position the park position.</summary>
    public void SetPark()
    {
        Require(Can.CanSetPark, nameof(SetPark));
        lock (_commands)
        {
            RequireNotParking(nameof(SetPark));
            // The position of a parked mount is the one it is recorded at; another could not be saved.
            _parking.RequireUnparked(nameof(SetPark));
            _parkPosition = _position();
            ParkPositionChanged?.Invoke(this, _parkPosition);
        }
    }

    private int _reSyncs;

    /// <summary>How many times a ReSync has set the position counters; PEC reads it to see the step count has moved.</summary>
    public int ReSyncCount => Volatile.Read(ref _reSyncs);

    /// <summary>
    /// Tells the mount it is at its home position, without moving it: the position counters are set to home. Refused
    /// while the mount is parked or moving. Tracking, if on, is off for the moment and comes back.
    /// </summary>
    public void ReSyncToHome() => ReSync(_options.HomePosition, "Home");

    /// <summary>
    /// Tells the mount it is at a park position, without moving it; null is the mount type's usual one. Refused while
    /// the mount is parked or moving. Tracking, if on, is off for the moment and comes back.
    /// </summary>
    public void ReSyncToPark(AxisPosition? position) =>
        ReSync(position ?? DefaultPositions.Park(_geometry), "Park");

    private void ReSync(AxisPosition at, string what)
    {
        lock (_commands)
        {
            RequireStill(nameof(ReSync));
            var tracking = _tracking;
            if (tracking) ApplyTracking(false);
            try
            {
                Halt(BothAxes);
                var shown = _geometry.MountToApp(at);
                Note("ReSyncAxes", $"{what}|{shown.Axis1Degrees}|{shown.Axis2Degrees}");
                SetPosition(at);
                // Before the count that PEC watches: whoever keeps what the step count counts from has heard by then.
                ReSynced?.Invoke(this, EventArgs.Empty);
                Interlocked.Increment(ref _reSyncs);
            }
            finally
            {
                if (tracking) ApplyTracking(true);
            }
        }
    }

    /// <summary>
    /// Sets a German mount up to try which side of the pier a GoTo near the meridian takes: tells it, without moving it,
    /// that it stands at a test park beside the pier, switches tracking on and marks the log. For a simulated mount
    /// only, which the caller sees to: a real one would no longer know where it points. Refused as a ReSync is, and
    /// where a limit would stop the tracking at that park; then nothing has been done.
    /// </summary>
    /// <param name="parkWest">The park is on the west side of the pier, and not the east.</param>
    /// <param name="minutesEast">How many minutes east of the meridian the target is.</param>
    /// <param name="parkName">The name of the park position selected, for the log; null for the built-in one.</param>
    /// <returns>The target, in the client's equatorial system.</returns>
    public EquatorialCoordinates SetUpMeridianTest(bool parkWest, int minutesEast, string? parkName)
    {
        Require(Can.CanSetTracking, nameof(Tracking));
        lock (_commands)
        {
            // Everything that can refuse comes first, so that nothing is done in part.
            RequireStill(nameof(ReSync));
            var hemisphere = _options.Geometry.LatitudeDegrees < 0 ? -1 : 1;
            // Twenty-three minutes from pointing under the pole.
            const double hourAngle = 12 - 23.0 / 60;
            var park = _geometry.PrimaryFromHourAngle(parkWest ? -hourAngle : hourAngle, hemisphere * 50);
            // Beside the pier only the horizon can be passed.
            if (_options.LimitsOn && Reached(Measure(park, tracking: true)).Passed is not null)
            {
                var (asked, other) = parkWest ? ("west", "east") : ("east", "west");
                throw new InvalidOperationException(
                    $"The {asked} test park is below this mount's lowest altitude, where tracking is stopped: start at "
                    + $"the {other} one, or lower that limit on the Setup page first");
            }
            var now = Now();
            var target = new EquatorialCoordinates(Angles.Normalize24(Lst(now) + minutesEast / 60.0), hemisphere * 20);
            var forClient = _options.EquatorialSystem == EquatorialSystem.J2000
                ? _celestial.TopocentricToJ2000(target, _options.Site, now, _options.Refraction)
                : target;

            ReSyncToPark(park);
            Tracking = true;
            NoteSideSettings(parkName);
            Attempted(() => _sides.MeridianTest(parkWest, minutesEast, target));
            return forClient;
        }
    }

    /// <summary>Starts a slew to the home position and returns at once. Tracking is left off.</summary>
    public Task FindHome()
    {
        Require(Can.CanFindHome, nameof(FindHome));
        lock (_commands)
        {
            RequireIdle(nameof(FindHome));
            // Even when the mount is already there.
            ApplyTracking(false);
            return Begin(new Motion(SlewState.Home) { Aim = _ => _options.HomePosition },
                token => _parking.FindHome(_options.HomePosition, token));
        }
    }

    /// <summary>
    /// How far the right ascension axis is turned from its home position, -180 to 180 degrees, as the polar scope
    /// sees it; null for a mount that is not equatorial.
    /// </summary>
    public double? RaOffsetFromHomeDegrees =>
        _options.Geometry.Mode == AlignmentMode.AltAz
            ? null
            : Angles.Normalize180(_position().Axis1Degrees - _options.HomePosition.Axis1Degrees);

    /// <summary>
    /// Turns the right ascension axis to its home position and leaves the declination axis where it is, so that a
    /// polar scope that turns with the axis is at the angle its dial was made for. Tracking is turned off, as in
    /// <see cref="FindHome"/>, and the slew is a motion like it: it ends at once on an abort. Returns at once.
    /// </summary>
    public Task RotateRaToHome()
    {
        Require(Can.CanFindHome, nameof(RotateRaToHome));
        if (_options.Geometry.Mode == AlignmentMode.AltAz)
            throw new InvalidOperationException("Only an equatorial mount has a right ascension axis to turn home");
        lock (_commands)
        {
            RequireIdle(nameof(RotateRaToHome));
            ApplyTracking(false);
            var target = new AxisPosition(_options.HomePosition.Axis1Degrees, _position().Axis2Degrees);
            return Begin(new Motion(SlewState.Home) { Aim = _ => target },
                token => _parking.GoTo(target, "right ascension home", token));
        }
    }

    /// <summary>How far the auto home under way has got, 0 to 100, or null if none is.</summary>
    public int? AutoHomeProgress => _motion?.Progress;

    /// <summary>
    /// How the last auto home ended, or null if none has or one is under way. Set before
    /// <see cref="AutoHomeProgress"/> turns null.
    /// </summary>
    public AutoHomeOutcome? AutoHomeOutcome => _autoHomeOutcome;

    /// <summary>
    /// Searches for the home sensors, one axis at a time, and sets the position counters there. Returns at once.
    /// </summary>
    /// <param name="maximumDegrees">How far to search on each axis; below 20 means 100.</param>
    /// <param name="declinationOffsetDegrees">
    /// For a German equatorial mount whose home is not at its sensor, such as one with a side saddle: how far
    /// axis 2 turns from the sensor to reach home, -90 to 90.
    /// </param>
    /// <param name="sensor">
    /// For a German equatorial mount: the axis angles at the sensors, as GSServer's dialog shows them. The counters
    /// are set to these; without them, and on other mounts, to the home position.
    /// </param>
    public Task AutoHome(int maximumDegrees = 100, int declinationOffsetDegrees = 0, AxisPosition? sensor = null)
    {
        if (!Can.CanFindHome || _homeSensor is not { HasHomeSensor: true } homeSensor)
            throw new CapabilityException(nameof(AutoHome));
        var limit = maximumDegrees < 20 ? 100 : maximumDegrees;
        var german = _options.Geometry.Mode == AlignmentMode.GermanPolar;
        var offsetLimit = german ? 90 : 0;
        InRange(declinationOffsetDegrees, -offsetLimit, offsetLimit, nameof(declinationOffsetDegrees));
        lock (_commands)
        {
            RequireIdle(nameof(AutoHome));
            ApplyTracking(false);
            _autoHomeOutcome = null;
            var there = german && sensor is { } at ? _geometry.AppToMount(at) : _options.HomePosition;
            var motion = new Motion(SlewState.Home) { Aim = _ => there, Progress = 0 };
            // Before the motion, so that the log has it ahead of everything the search does.
            NoteWords("AutoHomeAsync", "Started");
            lock (_apply) _limitLog.Moved();
            return Begin(motion, token => Search(motion, homeSensor, limit, declinationOffsetDegrees, there, token));
        }
    }

    // On the motion's own thread, with GSServer's entries for the run and its outcome.
    private void Search(Motion motion, IHomeSensor sensor, int limit, int declinationOffsetDegrees,
        AxisPosition there, CancellationToken token)
    {
        var results = new[] { "NotRun", "NotRun" };
        var running = 0;
        // The outcome has been written; a failure after it is the fault's to tell.
        var told = false;
        try
        {
            void Move(AxisPosition to)
            {
                NoteMove(to);
                // The counters are set from where the axes end, so a miss must not pass for arrival.
                if (!_planner.Run(SlewGoal.Axes(to), token).OnTarget)
                    throw new SlewException(SlewFailure.Missed, "Auto home did not reach a position");
            }
            foreach (var axis in BothAxes)
            {
                running = (int)axis;
                // Each axis has half of the bar.
                var end = 50 * ((int)axis + 1);
                motion.Progress = end - 50;
                var search = new AutoHomeSearch(new OwnMotionOnly(_mount), sensor, _position, Move,
                    steps => motion.Progress = Math.Min(end - 1, (motion.Progress ?? 0) + steps),
                    reset => Note("ResetHomeSensor", $"True|{reset}"));
                var home = _geometry.MountToApp(_options.HomePosition);
                Note("StartAutoHome",
                    $"AutoHome initialised home position|Axis:{axis}|X:{home.Axis1Degrees}|Y:{home.Axis2Degrees}");
                search.Run(axis, limit, token);
                NoteSensor(axis, home);
                results[running] = "Success";
            }
            if (declinationOffsetDegrees != 0)
            {
                // From the sensor to home. The counter then takes the sensor's value there, as in GSServer.
                var at = _position();
                var offset = _geometry.DeclinationMirrored ? -declinationOffsetDegrees : declinationOffsetDegrees;
                Move(at with { Axis2Degrees = at.Axis2Degrees + offset });
            }
            token.ThrowIfCancellationRequested();
            Note("AutoHomeAsync", $"Complete: {results[0]}|{results[1]}");
            told = true;
            var shown = _geometry.MountToApp(there);
            Note("ReSyncAxes", $"AutoHome|{shown.Axis1Degrees}|{shown.Axis2Degrees}");
            SetPosition(there);
            motion.Progress = 100;
            _autoHomeOutcome = new AutoHomeOutcome(AutoHomeEnd.Succeeded);
            AutoHomeCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (!told)
        {
            _autoHomeOutcome = new AutoHomeOutcome(AutoHomeEnd.Stopped);
            results[running] = "StopRequested";
            Note("AutoHomeAsync", $"Complete: {results[0]}|{results[1]}", NoteLevel.Warning);
            throw;
        }
        catch (Exception e) when (!told)
        {
            _autoHomeOutcome = Outcome(e, token);
            // GSServer's names for the ways a search fails.
            results[running] = e is AutoHomeException failed
                ? failed.Reason switch
                {
                    AutoHomeFailure.SensorResetFailed => "FailedHomeSensorReset",
                    AutoHomeFailure.TooManyRestarts => "TooManyRestarts",
                    _ => "HomeSensorNotFound"
                }
                : "Failed";
            Note("AutoHomeAsync", $"Complete: {results[0]}|{results[1]}", NoteLevel.Warning);
            throw;
        }
        catch (Exception e)
        {
            // The position could not be set.
            _autoHomeOutcome = Outcome(e, token);
            throw;
        }
    }

    // A stop may show itself as some other failure of the move it cut short.
    private static AutoHomeOutcome Outcome(Exception e, CancellationToken token) =>
        token.IsCancellationRequested ? new AutoHomeOutcome(AutoHomeEnd.Stopped)
        : e is AutoHomeException failed
            ? new AutoHomeOutcome(failed.Reason switch
            {
                AutoHomeFailure.SensorResetFailed => AutoHomeEnd.SensorResetFailed,
                AutoHomeFailure.TooManyRestarts => AutoHomeEnd.TooManyRestarts,
                _ => AutoHomeEnd.SensorNotFound
            })
            : new AutoHomeOutcome(AutoHomeEnd.Failed, e.Message);

    private void NoteMove(AxisPosition to)
    {
        if (Noted is null) return;
        Attempted(() =>
        {
            var at = _position();
            Note("SlewMount",
                $"from|{at.Axis1Degrees}|{at.Axis2Degrees}|to|{to.Axis1Degrees}|{to.Axis2Degrees}|SlewType|SlewMoveAxis");
        });
    }

    // How far the sensor is from where the counters had home to be, which setting them then corrects.
    private void NoteSensor(Axis axis, AxisPosition home)
    {
        if (Noted is null) return;
        Attempted(() =>
        {
            var found = _geometry.MountToApp(_position());
            Note("StartAutoHome",
                $"AutoHome sensor vs initialised home|Axis:{axis}|HomeX:{home.Axis1Degrees}|HomeY:{home.Axis2Degrees}|DetectedX:{found.Axis1Degrees}|DetectedY:{found.Axis2Degrees}|DeltaX:{found.Axis1Degrees - home.Axis1Degrees}|DeltaY:{found.Axis2Degrees - home.Axis2Degrees}");
        });
    }

    // ---- Sync --------------------------------------------------------------------------------------------

    /// <summary>Syncs to equatorial coordinates. Tracking must be on.</summary>
    /// <param name="position">Where the mount is told it points.</param>
    /// <param name="byHand">The person centred the target by eye and synced from the web page or phone.</param>
    public void SyncToCoordinates(EquatorialCoordinates position, bool byHand = false)
    {
        Require(Can.CanSync, nameof(SyncToCoordinates));
        Sync(position, nameof(SyncToCoordinates), byHand);
    }

    /// <summary>Syncs to the target. Tracking must be on.</summary>
    public void SyncToTarget()
    {
        Require(Can.CanSync, nameof(SyncToTarget));
        RequireIdle(nameof(SyncToTarget));
        Sync(Target, nameof(SyncToTarget));
    }

    /// <summary>Syncs to horizontal coordinates. Tracking must be off.</summary>
    public void SyncToAltAz(HorizontalCoordinates position)
    {
        Require(Can.CanSyncAltAz, nameof(SyncToAltAz));
        lock (_commands)
        {
            RequireStill(nameof(SyncToAltAz));
            _sync.ToHorizontal(position);
            PositionsChanged();
            ClearFault();
        }
        Commanded?.Invoke(this, MountAnnouncement.Synced);
    }

    // Set under the command lock for the capture that the sync raises on the same thread.
    private bool _syncByHand;

    private void Sync(EquatorialCoordinates position, string name, bool byHand = false)
    {
        InRange(position.RightAscensionHours, 0, 24, "RightAscension");
        InRange(position.DeclinationDegrees, -90, 90, "Declination");
        lock (_commands)
        {
            RequireStill(name);
            var wasTracking = _tracking;
            _syncByHand = byHand;
            _syncTracks = wasTracking;
            try
            {
                _sync.ToEquatorial(ToTopocentric(position), SiderealTimeHours, position);
            }
            catch (Exception e) when (wasTracking && !_tracking)
            {
                // Tracking stays off, as the counters may not say where the mount points; it must not go unnoticed.
                string fault;
                lock (_apply) fault = StopWithFault($"A sync failed and tracking was left off: {e.Message}");
                Report(fault);
                throw;
            }
            finally
            {
                _syncTracks = false;
            }
            PositionsChanged();
            (_targetRa, _targetDec) = (position.RightAscensionHours, position.DeclinationDegrees);
            ClearFault();
            Note("SyncToTargetRaDec",
                $" {position.RightAscensionHours}|{position.DeclinationDegrees}|{_tracking}");
        }
        Commanded?.Invoke(this, MountAnnouncement.Synced);
    }

    // ---- Guiding -----------------------------------------------------------------------------------------

    /// <summary>RA guide rate in degrees per second.</summary>
    public double GuideRateRightAscension
    {
        get => _guideRateRa;
        set => _guideRateRa = GuideRate(value, nameof(GuideRateRightAscension));
    }

    /// <summary>Declination guide rate in degrees per second.</summary>
    public double GuideRateDeclination
    {
        get => _guideRateDec;
        set => _guideRateDec = GuideRate(value, nameof(GuideRateDeclination));
    }

    private double GuideRate(double value, string name)
    {
        Require(Can.CanSetGuideRates, name);
        RequireNotHeld();
        return value > 0 && value <= _options.MaximumAxisRate
            ? value
            : throw new ArgumentOutOfRangeException(name, value,
                $"{name} must be above zero and no more than {_options.MaximumAxisRate} degrees a second");
    }

    /// <summary>
    /// Guides for a time. Returns once the pulse has started. An equatorial mount pulses an axis; an
    /// altazimuth mount moves the target it tracks by the same amount.
    /// </summary>
    /// <param name="direction">The way to guide.</param>
    /// <param name="milliseconds">How long for.</param>
    /// <param name="degreesPerSecond">A speed for this pulse only; null guides at the guide rate.</param>
    /// <param name="receivedTicks">
    /// When the request reached the server, by the slot's clock, for the pulse timings; 0 takes the time of this call.
    /// </param>
    public void PulseGuide(
        GuideDirection direction, int milliseconds, double? degreesPerSecond = null, long receivedTicks = 0)
    {
        if (receivedTicks == 0) receivedTicks = _time.GetTimestamp();
        Require(Can.CanPulseGuide, nameof(PulseGuide));
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown guide direction");
        InRange(milliseconds, 0, MaximumPulseMilliseconds, "Duration");
        // Noted before anything can refuse it: a pulse that was not run has still arrived.
        var at = _time.GetUtcNow().UtcTicks;
        Interlocked.Exchange(ref _pulseArrived[(int)direction], at);
        var axisOfPulse = direction is GuideDirection.North or GuideDirection.South ? Axis.Axis2 : Axis.Axis1;
        if (!_tracking)
        {
            Interlocked.Exchange(ref _pulseRefused, at);
            PulseUntimed?.Invoke(new UntimedPulse(axisOfPulse, UntimedPulseKind.Refused, receivedTicks, 0));
        }
        lock (_commands)
        {
            RequireStill(nameof(PulseGuide));
            if (degreesPerSecond is { } chosen)
            {
                Require(Can.CanSetGuideRates, nameof(PulseGuide));
                if (!(chosen > 0 && chosen <= _options.MaximumAxisRate))
                    throw new ArgumentOutOfRangeException(nameof(degreesPerSecond), chosen,
                        $"A pulse must be above 0 and at most {_options.MaximumAxisRate} degrees a second");
            }
            if (!_tracking) throw new InvalidOperationException("PulseGuide needs tracking to be on");
            if (milliseconds == 0) return;
            // A pulse that is refused below is counted, though it is not timed.
            var untimed = (UntimedPulseKind kind, long locked) =>
                PulseUntimed?.Invoke(new UntimedPulse(axisOfPulse, kind, receivedTicks, locked));

            var declination = direction is GuideDirection.North or GuideDirection.South;
            var axis = declination ? Axis.Axis2 : Axis.Axis1;
            var rate = degreesPerSecond ?? (declination ? _guideRateDec : _guideRateRa);
            // North and east are the directions in which declination and right ascension increase.
            var positive = direction is GuideDirection.North or GuideDirection.East;
            Note("PulseGuide", $"guide{direction}|{milliseconds}", NoteLevel.Data, ofMount: true);
            if (AltAz)
            {
                if (degreesPerSecond is not null)
                {
                    var step = (positive ? rate : -rate) * milliseconds / 1000.0;
                    var altitude = ToHorizontalAfter(axis, step);
                    if (_options.MinimumAltitudeDegrees is { } lowest && altitude.Now >= lowest
                        && altitude.Then < lowest)
                    {
                        untimed(UntimedPulseKind.Refused, 0);
                        throw new InvalidOperationException(LimitWords.PulseRefused(LimitKind.Horizon));
                    }
                }
                PulseTarget(axis, positive ? rate : -rate, TimeSpan.FromMilliseconds(milliseconds), receivedTicks);
            }
            else
            {
                var signed = AxisSign(axis, positive) * rate;
                // As GSServer: a declination pulse the other way from the last is lengthened by the time the gears'
                // backlash takes at this rate, up to a second. Unlike GSServer, the first pulse after connecting is
                // not: it has nothing to reverse.
                var length = milliseconds;
                if (declination && _lastDecPulsePositive is { } before && before != signed > 0
                    && _options.DecBacklashSteps > 0 && signed != 0)
                {
                    var degrees = _options.DecBacklashSteps * 360.0 / _mount.StepsPerRevolution(axis);
                    var extra = Math.Min(MaximumBacklashMilliseconds, Math.Round(degrees / Math.Abs(signed) * 1000));
                    length = (int)Math.Min(MaximumPulseMilliseconds, milliseconds + extra);
                }
                // As GSServer: one shorter than the mount can use is left out, and does not count as a direction.
                var least = declination ? _options.MinPulseDecMilliseconds : _options.MinPulseRaMilliseconds;
                if (length < least)
                {
                    Note("PulseGuide", $"leftOut|{length}|{least}", NoteLevel.Data, ofMount: true);
                    untimed(UntimedPulseKind.Refused, 0);
                    return;
                }
                // A guiding pulse moves arc seconds; one at a chosen speed can move degrees, so its end is checked.
                if (degreesPerSecond is not null)
                {
                    try
                    {
                        RequireWithinLimits(axis, signed * milliseconds / 1000.0);
                    }
                    catch (InvalidOperationException)
                    {
                        untimed(UntimedPulseKind.Refused, 0);
                        throw;
                    }
                }
                // So that Update cannot send a tracking rate while the pulse is starting.
                lock (_apply)
                {
                    var locked = _time.GetTimestamp();
                    Superseded(axis);
                    _limitLog.Moved();
                    _pulses.Pulse(axis, signed, length, length - milliseconds, receivedTicks, locked);
                    if (declination && signed != 0) _lastDecPulsePositive = signed > 0;
                }
            }
        }
    }

    /// <summary>
    /// Raised, on the calling thread, for a guide pulse that did not go to a pulse worker: one refused or left out,
    /// and each altazimuth pulse. The pulse timings count these.
    /// </summary>
    public event Action<UntimedPulse>? PulseUntimed;

    // Axis 1 asks nothing of the mount: its way does not change with the side.
    private int AxisSign(Axis axis, bool positive) =>
        SignOnTheSky(axis, positive, axis == Axis.Axis1 ? PierSide.Unknown : SideOfPier);

    /// <summary>
    /// Which way an equatorial axis turns, by its sign for <see cref="MoveAxis"/>, to go north or east (as GSServer
    /// PulseGuide).
    /// </summary>
    /// <param name="axis">The axis: axis 1 goes east and west, axis 2 north and south.</param>
    /// <param name="positive">North or east; otherwise south or west.</param>
    /// <param name="side">The side of the pier the telescope is on, which axis 2 goes by.</param>
    public int SignOnTheSky(Axis axis, bool positive, PierSide side)
    {
        var south = _options.Geometry.LatitudeDegrees < 0;
        // Right ascension increases as the hour angle falls.
        if (axis == Axis.Axis1) return positive != south ? -1 : 1;
        var north = (side == PierSide.East) != south != _geometry.DeclinationMirrored ? 1 : -1;
        return positive ? north : -north;
    }

    // As PulseAxis: a move may leave an exceeded limit but not pass further into one.
    private void RequireWithinLimits(Axis axis, double degrees)
    {
        var current = _position();
        var end = axis == Axis.Axis1
            ? current with { Axis1Degrees = current.Axis1Degrees + degrees }
            : current with { Axis2Degrees = current.Axis2Degrees + degrees };
        if (Measure(end, tracking: false).WorseThan(Measure(current, tracking: false)) is { } limit)
            throw new InvalidOperationException(LimitWords.PulseRefused(limit));
    }

    // The altitude now and after the target has moved by a pulse.
    private (double Now, double Then) ToHorizontalAfter(Axis axis, double degrees)
    {
        var sidereal = SiderealTimeHours;
        var now = _position();
        var here = _geometry.ToHorizontal(_geometry.MountToApp(now)).AltitudeDegrees;
        var at = _geometry.ToEquatorial(_geometry.MountToApp(now), sidereal);
        var moved = axis == Axis.Axis1
            ? at with { RightAscensionHours = Angles.Normalize24(at.RightAscensionHours + degrees / 15) }
            : at with { DeclinationDegrees = Math.Clamp(at.DeclinationDegrees + degrees, -90, 90) };
        var then = _geometry.ToHorizontal(_geometry.PrimaryFromHourAngle(
            SiderealTime.HourAngleHours(sidereal, moved.RightAscensionHours), moved.DeclinationDegrees));
        return (here, then.AltitudeDegrees);
    }

    private void PulseTarget(Axis axis, double rate, TimeSpan duration, long receivedTicks)
    {
        lock (_apply)
        {
            PulseUntimed?.Invoke(new UntimedPulse(axis, UntimedPulseKind.Target, receivedTicks, _time.GetTimestamp()));
            if (AltAzPulsing(axis)) throw new InvalidOperationException($"A pulse is already active on {axis}");
            if (_tracker is null) NewTracker(null);
            var amount = rate * duration.TotalSeconds;
            var target = _tracker!.TargetAt(Now());
            NewTracker(axis == Axis.Axis1
                ? target with { RightAscensionHours = Angles.Normalize24(target.RightAscensionHours + amount / 15) }
                : target with { DeclinationDegrees = Math.Clamp(target.DeclinationDegrees + amount, -90, 90) });
            _altAzPulseStart[(int)axis] = _time.GetTimestamp();
            _altAzPulseLength[(int)axis] = duration;
            Refresh(duration > ShortestAim ? duration : ShortestAim);
        }
    }

    private bool AltAzPulsing(Axis axis) =>
        _altAzPulseLength[(int)axis] > TimeSpan.Zero
        && _time.GetElapsedTime(_altAzPulseStart[(int)axis]) < _altAzPulseLength[(int)axis];

    // ---- Motion ------------------------------------------------------------------------------------------

    // Ends whatever is moving and makes this the motion in progress. Called with _commands held.
    private void Prepare(Motion motion)
    {
        EndMotion();
        lock (_apply)
        {
            ClearMoves();
            ClearFault();
            // First, so that a pulse that will not end leaves no motion that never started.
            CancelPulses();
            foreach (var axis in BothAxes) Superseded(axis);
            _motion = motion;
            _arrived = false;
        }
    }

    private Task Begin(Motion motion, Action<CancellationToken> body)
    {
        Prepare(motion);
        motion.Started = _time.GetTimestamp();
        // A motion blocks its thread for as long as it lasts, so it gets one of its own.
        var run = Task.Factory.StartNew(() =>
            {
                Carrying.Value = motion;
                NoteSlew(motion);
                body(motion.Cancel.Token);
            }, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return motion.Task = Finishing(motion, run);
    }

    private async Task Finishing(Motion motion, Task run)
    {
        try
        {
            await run.ConfigureAwait(false);
        }
        // One thrown with nobody having cancelled the motion, as a listener may, is a failure like any other.
        catch (OperationCanceledException) when (motion.Cancel.IsCancellationRequested)
        {
            if (motion.State != SlewState.MoveAxis && !motion.IsAutoHome)
                NoteWords("GoToAsync", "GoTo cancelled by command", NoteLevel.Warning);
            NoteOver(motion, FlipEnd.Aborted, null);
            // Whoever cancelled it sees to the rest.
            throw;
        }
        catch (Exception e)
        {
            AxisPosition? failedAt = null;
            if (motion.State != SlewState.MoveAxis && !motion.IsAutoHome)
            {
                NoteWords("GoToAsync", "GoTo failed, axes stopped", NoteLevel.Warning);
                failedAt = NoteFinished(motion, 1);
            }
            try
            {
                if (e is SlewException { Reason: SlewFailure.Missed or SlewFailure.Unreachable }
                    && !motion.Cancel.IsCancellationRequested)
                    SlewFailed?.Invoke(this, e.Message);
            }
            finally
            {
                // Whatever a listener throws goes on to whoever waits for the slew. A motion left set would keep the
                // limits from being watched.
                Finish(motion, e, failedAt);
                // For one that was ended by something else, which Finish leaves alone.
                NoteOver(motion, EndOf(e), failedAt);
            }
            throw;
        }
        AxisPosition? endedAt = null;
        if (!motion.Cancel.IsCancellationRequested && motion.State != SlewState.MoveAxis && !motion.IsAutoHome)
            endedAt = NoteFinished(motion, 0);
        Finish(motion, null, endedAt);
        NoteOver(motion, FlipEnd.Completed, endedAt);
    }

    private static FlipEnd EndOf(Exception? error) => error switch
    {
        null => FlipEnd.Completed,
        LimitPassedException => FlipEnd.Limit,
        _ => FlipEnd.Fault
    };

    // Restores tracking before Slewing turns false. A cancelled motion is left to whoever cancelled it. "at" is where
    // the motion ended, if that is known, for the log.
    private void Finish(Motion motion, Exception? error, AxisPosition? at)
    {
        string? fault = null;
        lock (_apply)
        {
            if (_motion != motion || motion.Cancel.IsCancellationRequested) return;
            try
            {
                if (error is not null) _lastError = error;
                // A missed or lost target leaves a working mount; anything else is a fault.
                if (error is not null and not SlewException { Reason: SlewFailure.Missed or SlewFailure.Unreachable })
                {
                    var sent = _time.GetTimestamp();
                    fault = StopWithFault(error.Message, Kind(error));
                    if (error is LimitPassedException { Stop: var stop })
                        _limitLog.Stopped(stop with { SentAt = sent });
                }
                else
                {
                    if (_tracking && AltAz) NewTracker(error is null ? motion.Target : null);
                    // Until the rates are sent, the mount still counts as slewing.
                    Refresh(arriving: true);
                }
            }
            catch (Exception e)
            {
                // Tracking could not be resumed, perhaps on one axis only.
                _lastError ??= e;
                fault = StopWithFault(e.Message, Kind(e));
            }
            finally
            {
                // Before the mount stops counting as slewing. The line comes after any stop, which it must not hold up.
                MarkSettled();
                NoteOver(motion, EndOf(error), at);
                if (error is null && motion.SideId is not null) _sides.Arrived();
                _motion = null;
            }
        }
        WriteLimitLines();
        Report(fault);
    }

    // Cancels the motion in progress and waits for it to end, for no longer than the limit: a motion stuck where
    // cancelling cannot reach it is let go of, so that a stop is not held for ever under the command lock. Its own end,
    // if it comes, is ignored (Finish does nothing for a motion that is no longer the one in progress). Called with
    // _commands held and _apply not held.
    private bool EndMotion()
    {
        if (_motion is not { } motion) return false;
        motion.Cancel.Cancel();
        try
        {
            if (!motion.Task.Wait(_options.MotionEndLimit))
            {
                motion.LetGo = true;
                System.Diagnostics.Trace.TraceError("A motion did not end within {0}; let go of", _options.MotionEndLimit);
                NoteWords("EndMotion", $"The motion did not end within {_options.MotionEndLimit.TotalSeconds:0.#} s; let go of",
                    NoteLevel.Warning);
                NoteOver(motion, FlipEnd.Aborted, null);
            }
        }
        catch (AggregateException)
        {
            // Its failure has been recorded, or it was cancelled.
        }
        lock (_apply)
        {
            if (_motion == motion) _motion = null;
        }
        return true;
    }

    // Called with _apply held.
    private void ClearMoves()
    {
        Volatile.Write(ref _moveRates[0], 0);
        Volatile.Write(ref _moveRates[1], 0);
    }

    // Everything is off. Called with _apply held.
    private void ClearMotionState()
    {
        _tracking = false;
        _tracker = null;
        ClearMoves();
        foreach (var axis in BothAxes) Volatile.Write(ref _trackingRates[(int)axis], 0);
        TryCancelPulses();
        Array.Clear(_unsent);
        NoteTracking();
    }

    private void CancelPulses()
    {
        _pulses.Cancel();
        Array.Clear(_altAzPulseLength);
    }

    // For stopping, which goes on whatever a pulse does.
    private void TryCancelPulses()
    {
        try
        {
            CancelPulses();
        }
        catch (Exception e)
        {
            Array.Clear(_altAzPulseLength);
            System.Diagnostics.Trace.TraceError("Ending guide pulses: {0}", e.Message);
        }
    }

    // Stops tracking and moving, and returns the message to report. Called with _apply held.
    private string StopWithFault(string message, FaultKind kind = FaultKind.Other)
    {
        // Not _halts: the park that a limit asks for would take this stop for one that came after it.
        Interlocked.Increment(ref _stopCount);
        FaultKind = kind;
        ClearMotionState();
        TryStopBoth();
        _fault = message;
        MarkSettled();
        return message;
    }

    // Raised outside the locks.
    private void Report(string? fault)
    {
        if (fault is not null) Faulted?.Invoke(this, fault);
    }

    private void ClearFault()
    {
        if (_limitAlarm)
        {
            _limitAlarm = false;
            NoteWords("set_LimitAlarm", "False");
        }
        _fault = null;
        _lastError = null;
    }

    private void StopBoth()
    {
        // Both are told before anything else is done, and each whatever became of the other.
        Exception? failed = null;
        foreach (var axis in BothAxes)
        {
            try
            {
                _mount.Stop(axis, instant: false);
            }
            catch (Exception e)
            {
                failed ??= e;
            }
        }
        foreach (var axis in BothAxes) StopSent(axis);
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    // Each axis is tried whatever happens to the other.
    private void TryStopBoth()
    {
        foreach (var axis in BothAxes)
        {
            StopSent(axis);
            try
            {
                _mount.Stop(axis, instant: false);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Stopping {0}: {1}", axis, e.Message);
            }
        }
    }

    // Stops axes and waits until they are at rest, keeping the poll loop from setting them moving meanwhile.
    // "then" runs before the poll loop may command them again. Called with _commands held and _apply not held.
    private void Halt(Axis[] axes, Action? then = null, bool instant = false)
    {
        lock (_apply)
        {
            foreach (var axis in axes) _halting[(int)axis] = true;
        }
        var stopped = false;
        try
        {
            foreach (var axis in axes)
            {
                StopSent(axis);
                _mount.Stop(axis, instant);
            }
            WaitForStop(axes);
            stopped = true;
        }
        finally
        {
            string? fault = null;
            lock (_apply)
            {
                if (stopped)
                {
                    foreach (var axis in axes)
                    {
                        Superseded(axis);
                        _limitLog.Rested(axis);
                    }
                    then?.Invoke();
                }
                else
                {
                    // Not to be taken for stopped: everything is stopped, and watched until it is at rest.
                    fault = StopWithFault(DidNotStop, FaultKind.TimedOut);
                    foreach (var axis in axes) Volatile.Write(ref _stopFailed[(int)axis], true);
                }
                foreach (var axis in axes) _halting[(int)axis] = false;
            }
            Report(fault);
        }
    }

    private void WaitForStop(Axis[] axes)
    {
        var start = _time.GetTimestamp();
        while (!axes.All(a => _mount.GetAxisStatus(a).FullStop))
        {
            if (_time.GetElapsedTime(start) >= StopTimeout)
                throw new SlewException(SlewFailure.TimedOut, DidNotStop);
            if (!_pause(StopPoll, CancellationToken.None)) throw new OperationCanceledException();
        }
    }

    private void SetPosition(AxisPosition at)
    {
        // The counts before are read only for a listener, and before the writing starts: while it is under way the state
        // service takes every read as held.
        var before = _sync.Counters.Watched ? _position() : (AxisPosition?)null;
        Redefine(() =>
        {
            _sync.Counters.Write(Axis.Axis1, at.Axis1Degrees, before?.Axis1Degrees);
            _sync.Counters.Write(Axis.Axis2, at.Axis2Degrees, before?.Axis2Degrees);
        });
    }

    // Writes the position counters. They are marked as changed even if the writing fails part of the way, and before
    // they stop counting as being written, so that a reader sees one or the other.
    private void Redefine(Action write)
    {
        Interlocked.Increment(ref _redefining);
        try
        {
            write();
        }
        finally
        {
            PositionsChanged();
            Interlocked.Decrement(ref _redefining);
        }
    }

    private void PositionsChanged()
    {
        lock (_apply)
        {
            Interlocked.Exchange(ref _positionsChangedAt, _time.GetTimestamp());
            _limitLog.Moved();
        }
    }

    // ---- Rules and conversions ---------------------------------------------------------------------------

    private static void Require(bool capability, string member)
    {
        if (!capability) throw new CapabilityException(member);
    }

    // Every command that could move the mount or change its state comes through here, holding _commands. Park and ParkAt,
    // which may be given during a park, see to the hold themselves.
    private void RequireNotParking(string name)
    {
        RequireOpen();
        RequireNotHeld();
        RequireParkOver(name);
    }

    private void RequireParkOver(string name)
    {
        if (_parking.Slewing) throw new InvalidOperationException($"{name}: the mount is parking");
    }

    private Hold? HeldByAnother => Volatile.Read(ref _hold) is { } hold && hold.Caller != Caller.Now ? hold : null;

    private void RequireNotHeld()
    {
        if (HeldByAnother is { } hold) throw new InvalidOperationException(hold.Words);
    }

    /// <summary>
    /// Keeps the mount for one caller until disposed: every other caller's moves, parks and syncs are refused with the
    /// words given, and a limit that is reached stops the mount without parking it. Stops are never refused, whoever
    /// asks. The holder's own calls are made under <see cref="Pointing.Caller.Named"/>. Refused while the mount is
    /// moving, parked or held.
    /// </summary>
    /// <param name="caller">Who may move the mount, as <see cref="Pointing.Caller"/> names it.</param>
    /// <param name="words">What the others are told.</param>
    public IDisposable HoldFor(string caller, string words)
    {
        lock (_commands)
        {
            RequireStill(nameof(HoldFor));
            if (_hold is { } other) throw new InvalidOperationException(other.Words);
            var hold = new Hold(this, caller, words);
            Volatile.Write(ref _hold, hold);
            return hold;
        }
    }

    private sealed class Hold(PointingLayer layer, string caller, string words) : IDisposable
    {
        public string Caller => caller;
        public string Words => words;

        // Waits for nothing, and leaves alone a hold that came after it.
        public void Dispose() => Interlocked.CompareExchange(ref layer._hold, null, this);
    }

    private void RequireIdle(string name)
    {
        RequireOpen();
        _parking.RequireUnparked(name);
        RequireNotParking(name);
    }

    private void RequireOpen() => ObjectDisposedException.ThrowIf(_closed, this);

    private void RequireStill(string name)
    {
        RequireIdle(name);
        if (Slewing) throw new InvalidOperationException($"{name} is refused while the mount is slewing");
    }

    private static double InRange(double value, double minimum, double maximum, string name) =>
        value >= minimum && value <= maximum
            ? value
            : throw new RangeException(name, value, minimum, maximum);

    // While an axis moves by command, that axis is stopped as soon as it goes further past a limit. What the other
    // axis does by tracking is judged as tracking is: with its allowance and the actions chosen. Which of the two
    // passed the limit is told as well.
    private ((LimitKind? Passed, LimitPark? Park) Limit, bool ByTracking) ReachedWhileMoving(
        AxisPosition at, LimitExcess now)
    {
        // As things would be had the commanded axes stayed where they were.
        var held = new AxisPosition(
            _moveRates[0] != 0 ? _movedFrom.Axis1Degrees : at.Axis1Degrees,
            _moveRates[1] != 0 ? _movedFrom.Axis2Degrees : at.Axis2Degrees);
        if (now.WorseThan(Measure(held, tracking: false)) is { } commanded) return ((commanded, null), false);
        if (!_tracking || held == _movedFrom) return default;
        return (Reached(Measure(held, tracking: true).GrownSince(Measure(_movedFrom, tracking: true))), true);
    }

    // The limit a tracking mount must act on, if any, and where it is to park. The meridian comes first.
    private (LimitKind? Passed, LimitPark? Park) Reached(LimitExcess excess)
    {
        LimitKind? meridian = excess.HourAngle > _options.TrackingLimitDegrees ? excess.HourAngleKind
            : excess.AxisKind;
        if (_options.MeridianAction == LimitAction.Nothing) meridian = null;
        LimitKind? horizon =
            excess.Horizon > 0 && _options.HorizonAction != LimitAction.Nothing ? LimitKind.Horizon : null;
        var parkMeridian = meridian is not null && _options.MeridianAction == LimitAction.Park;
        var parkHorizon = horizon is not null && _options.HorizonAction == LimitAction.Park;
        if (parkMeridian) return (meridian, _options.MeridianPark);
        if (parkHorizon) return (horizon, _options.HorizonPark);
        return (meridian ?? horizon, null);
    }

    private LimitExcess Measure(AxisPosition at, bool tracking) =>
        LimitExcess.Measure(_geometry, at, _options.MinimumAltitudeDegrees, tracking);

    private EquatorialCoordinates ToTopocentric(EquatorialCoordinates client) =>
        _options.EquatorialSystem == EquatorialSystem.J2000
            ? _celestial.J2000ToTopocentric(client, _options.Site, Now(), _options.Refraction)
            : client;

    // ---- The log -----------------------------------------------------------------------------------------

    // The one place that raises Noted. Whatever a handler throws is dropped: lines are written on the way to a stop,
    // and a mount that must be stopped is stopped whatever becomes of the line. A handler is told only to queue it.
    private void Raise(EventHandler<LayerNote> noted, LayerNote note)
    {
        try
        {
            noted(this, note);
        }
        catch (Exception)
        {
            // Not traced either: that would be one more thing to do, and to fail, before the stop.
        }
    }

    private void Note(string method, FormattableString message, NoteLevel level = NoteLevel.Information,
        bool ofMount = false)
    {
        if (Noted is { } noted)
            Raise(noted, new LayerNote(method, FormattableString.Invariant(message), level, ofMount));
    }

    // Words with no values in them. Anything formatted goes to Note, which writes numbers the same everywhere: a
    // string here would have been formatted for this computer's region. GotoSideLog has seen to that for its own.
    private void NoteWords(string method, string message, NoteLevel level = NoteLevel.Information)
    {
        if (Noted is { } noted) Raise(noted, new LayerNote(method, message, level));
    }

    // What a listener threw, where it goes no further. The trace names no mount; the mount's own log says which it was.
    private void NoteDropped(string what, Exception e)
    {
        System.Diagnostics.Trace.TraceError("Telling of {0}: {1}", what, e.Message);
        var message = NamesAPlace(e.Message) ? "" : $": {e.Message.ReplaceLineEndings(" ")}";
        NoteWords("ListenerFailed",
            $"A listener told of {what} failed; the mount went on without it: {e.GetType().Name}{message}",
            NoteLevel.Warning);
    }

    // Whether words may hold a path, or the name of this computer or of whoever uses it.
    private static bool NamesAPlace(string words) =>
        words.AsSpan().ContainsAny('\\', '/')
        || words.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        || words.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase);

    // GSServer's names for what a mount is doing.
    private static string Named(SlewState? state) => state switch
    {
        null or SlewState.None => "SlewNone",
        SlewState.Settling => "SlewSettle",
        SlewState.MoveAxis => "SlewMoveAxis",
        _ => "Slew" + state
    };

    private void NoteTracking()
    {
        if (_tracking == _trackingNoted) return;
        _trackingNoted = _tracking;
        var mode = !_tracking ? "Off" : AltAz ? "AltAz" : _options.Site.LatitudeDegrees < 0 ? "EqS" : "EqN";
        var rate = _tracking ? _options.BaseRates.For(_rate) : 0;
        Note("set_Tracking", $"{_tracking}");
        // GSServer's columns: mode, arc seconds a second, PEC bin, the offsets of both axes.
        Note("SetTracking", $"{mode}|{rate}|0|{_raOffset}|{_decOffset}");
    }

    // The mount is being stopped; it parks only if what met the limit said where.
    private void NoteLimit(LimitKind passed, LimitPark? park)
    {
        _limitAlarm = true;
        NoteWords("set_LimitAlarm", "True", NoteLevel.Warning);
        Note("CheckAxisLimits",
            $"{(passed == LimitKind.Horizon ? "Horizon" : "Meridian")} Limit Alarm: Park: {park is not null} | Position: {park?.Name} | Stop Tracking: True",
            NoteLevel.Warning);
    }

    // The side of pier, noted when it changes. GSServer's columns: the side and the declination axis.
    private void NoteSide(AxisPosition at)
    {
        if (Noted is null) return;
        var side = _geometry.SideOfPier(_geometry.MountToApp(at));
        if (side == _sideNoted) return;
        var before = _sideNoted;
        _sideNoted = side;
        Note("set_IsSideOfPier", $"pier{side}|{at.Axis2Degrees}");
        // The first look at the mount is no change.
        if (before != PierSide.Unknown) Attempted(() => _sides.Changed(before, at, Slewing, _motion?.SideId));
    }

    // The minutes to the meridian limit of a mount that tracks by itself. "park" is where the limit parks it. Called
    // with _apply held.
    private void NoteHeadroom(AxisPosition at, LimitPark? park, bool stopped)
    {
        // With nowhere to park, a limit that is to park the mount only stops it.
        var action = _options.MeridianAction == LimitAction.Park && park is not null
            ? LimitAction.Park
            : LimitAction.StopTracking;
        Attempted(() => _sides.Headroom(
            at, LimitsOf(new GotoSideChoice()), _options.TrackingLimitMarginMinutes, action, stopped));
    }

    // Has the log told, once for as long as it is so, that the limit is near and no flip has been asked for. With no
    // position nothing is known but whether the mount tracks and is turning over. Called with _apply held.
    private void NoteFlipOverdue(AxisPosition? looked) => Attempted(() =>
    {
        if (looked is not { } at)
        {
            _flipOverdue &= TracksOnThisSide;
            return;
        }
        var before = _flipOverdue;
        var minutes = FlipOverdue(at, begun: before);
        _flipOverdue = minutes is not null;
        if (!before && minutes is { } left) _sides.FlipOverdue(at, left);
    });

    // However it ends, a flip has its line. A motion that was told to stop says nothing of where it is, and is not kept
    // to ask the mount: where it was last seen is what the line says then.
    private void NoteOver(Motion motion, FlipEnd how, AxisPosition? at)
    {
        if (motion.Over is not { } over) return;
        if (motion.Cancel.IsCancellationRequested) how = motion.Faulted ? FlipEnd.Fault : FlipEnd.Aborted;
        Attempted(() => over(how, at ?? LastSeen()));
    }

    // On the motion's own thread, before it commands the mount.
    private void NoteSlew(Motion motion)
    {
        if (Noted is null || motion.State == SlewState.MoveAxis || motion.IsAutoHome) return;
        Attempted(() =>
        {
            var at = _position();
            var to = motion.Aim?.Invoke(at) is { } aim
                ? FormattableString.Invariant($"{aim.Axis1Degrees}|{aim.Axis2Degrees}")
                : "|";
            Note("SlewMount",
                $"from|{at.Axis1Degrees}|{at.Axis2Degrees}|to|{to}|SlewType|{Named(motion.State)}");
        });
    }

    // Returns the mount angles it was found at, or null if they were not read.
    private AxisPosition? NoteFinished(Motion motion, int code)
    {
        AxisPosition? found = null;
        if (Noted is null) return found;
        Attempted(() =>
        {
            var at = _position();
            found = at;
            var pointing = _geometry.ToEquatorial(_geometry.MountToApp(at), SiderealTimeHours);
            var ra = Sexagesimal.Hours(pointing.RightAscensionHours);
            var dec = Sexagesimal.Degrees(pointing.DeclinationDegrees, " ");
            if (code == 0 && motion.Target is { } target)
                Note("SkyGoTo",
                    $"Current|{ra}|{dec}|Seconds|{_time.GetElapsedTime(motion.Started).TotalSeconds}|Target|{target.RightAscensionHours}|{target.DeclinationDegrees}");
            Note("GoToAsync",
                $"{Named(motion.State)} finished|code|{code}|{ra}|{dec}|Actual|{at.Axis1Degrees}|{at.Axis2Degrees}");
            if (code == 0) motion.Arrived?.Invoke(at);
        });
        return found;
    }

    // A log entry that cannot be made must not fail the motion it describes.
    private static void Attempted(Action note)
    {
        try
        {
            note();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Noting a motion: {0}", e.Message);
        }
    }

    /// <summary>
    /// Where mount angles point in the mount's own (topocentric) coordinates, whatever equinox clients use.
    /// </summary>
    public EquatorialCoordinates Topocentric(AxisPosition at, double siderealHours) =>
        _geometry.ToEquatorial(_geometry.MountToApp(at), siderealHours);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private double Lst(DateTime utc) =>
        SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), _options.Site.LongitudeDegrees);
}
