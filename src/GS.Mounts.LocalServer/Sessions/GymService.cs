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
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>The times a run of Gym keeps to.</summary>
public sealed record GymOptions
{
    /// <summary>How often it looks at the mount.</summary>
    public TimeSpan Beat { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>A page that can be seen and is silent for longer is taken to be lost.</summary>
    public TimeSpan PageSilence { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a run waits for a new position once the last one is too old. A computer that was held up has a new one
    /// at the next poll; a mount that does not answer is stopped by the pointing layer meanwhile.
    /// </summary>
    public TimeSpan Unseen { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long a question waits for its answer. The mount stands still meanwhile.</summary>
    public TimeSpan Answer { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a move that has ended may take to be seen at its target, and a setting to come into force.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How fast moves are taken to be.</summary>
    public GymSpeeds Speeds { get; init; } = GymSpeeds.Measured(3.3, 3);
}

/// <summary>
/// Runs the tests of Gym on one mount. One task makes the moves, and looks at the mount every beat, also while it waits.
/// A stop sets a flag for it and stops the mount itself, so that it waits for nothing the run does: no lock is held
/// while the mount is told anything.
/// </summary>
public sealed class GymService : IDisposable
{
    // An axis has arrived when it is this near, in degrees.
    private const double Arrived = 0.1;

    // An axis that is slower does not turn: its position only wavers by a step or so. In degrees a second.
    private const double Turning = 0.01;

    // An encoder that has gone this much further from the motor counts has drifted, in degrees.
    private const double Drifted = 0.1;

    // Two marks that are no further apart are of one spot, in degrees.
    private const double SameSpot = 2;

    // How often one steady move may be braked for a position that came late.
    private const int MostLate = 3;

    // The position is read a few times a second, so that a speed is taken over a longer time than that.
    private static readonly TimeSpan SpeedOver = TimeSpan.FromSeconds(0.5);

    // Too short a time for a speed, in seconds: when the position was read is not known that well.
    private const double Glimpse = 0.3;

    // What the chart is drawn from: five minutes.
    private static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(0.5);
    private const int MostSamples = 600;

    // The run must end.
    private sealed class RunEndedException(GymEnd end, GymReason? why = null) : Exception
    {
        public GymEnd End => end;
        public GymReason? Why => why;
    }

    // The test must be done again: a setting it uses was changed.
    private sealed class TestAgainException : Exception;

    private sealed class Run
    {
        public required GymRequest Request;
        public required object Connection;
        public required GymLimits Limits;
        public required AxisPosition Origin;
        public required GymRange Range;
        public required GymArea Area;
        // What of it is kept: all of a finished check, and of one that is stopped all but its last sweeps.
        public required GymArea Sure;
        public required GearMap Map;
        public required GymPrint Print;
        public required GymMotors Motors;
        public required IDisposable Hold;
        public required Func<GymArea, GymCableRecord> Cable;
        public required DateTime Started;
        public required AxisPosition Stand;
        public AxisPosition Began;
        public long Stops;
        public bool Tracking;
        // It is on its way to the origin, and no test has begun. Only the run's own task uses it.
        public bool OnTheWay;
        // Ends a wait early. Never disposed of: a late stop may still use it.
        public readonly CancellationTokenSource Wake = new();
        public readonly List<GymTestRecord> Results = [];
        // All below are guarded by _gate.
        public GymEnd Wanted;
        // Why the places that were checked may no longer be where they were.
        public GymMapDoubt CableDoubt;
        // The check begins with nothing known to be clear.
        public bool Fresh;
        // How long the tests of this loop that are done were expected to take.
        public TimeSpan Planned;
        public GymReason? WantedWhy;
        public string? Changed;
        public long Heard;
        // The move of the test that is on its way, from 1, and how many it has. Null before the first.
        public (int Move, int Moves)? Reached;
        // When the mount was last looked at and its position was too old, and for how long it has been. Null while it is not.
        public long? StaleAt;
        public TimeSpan Unseen;
        // How the computer kept up: the oldest position, the longest that a beat took, and how often a position was waited for.
        public TimeSpan Oldest, LongestBeat;
        public int Waited;
        public bool Visible = true;
        public TaskCompletionSource<bool>? Answer;
        public AxisPosition At;
        public AxisPosition Speed;
        public readonly Queue<(long When, AxisPosition At)> Track = new();
        // The fastest of the move that is made, and then of the last one: a noise may be marked just after it.
        public AxisPosition Fastest, LastSpeed;
        // Since when each axis has turned the way it does, and did in the last move.
        public readonly (bool Positive, DateTime Since)[] Passes = new (bool, DateTime)[2];
        public (bool Positive, DateTime Since)[] LastPasses = new (bool, DateTime)[2];
        public long SeenAt;
        // Of the test that is made: since when, how far each axis has turned, its fastest, and the use of the gears.
        public long TestBegan;
        public AxisPosition Turned, TestFastest;
        public (GearFigures Axis1, GearFigures Axis2)? Gears;
        // Only the run's own task uses these. The moves at a rate of the test that is made, and the lowest voltage in it.
        public readonly List<GymLegSeen> Legs = [];
        public double? Volts;
        public (AxisPosition Encoders, AxisPosition Counts)? FirstEncoders;
        public AxisPosition EncodersOff;
    }

    private readonly Lock _gate = new();
    private readonly int _slot;
    private readonly Func<SlotSettings> _settings;
    private readonly IGymMount _mount;
    private readonly GymFiles _files;
    private readonly Action<GymRange>? _saveRange;
    private readonly IMonitor? _monitor;
    private readonly TimeProvider _time;
    private readonly GymOptions _options;
    private Run? _run;
    private bool _starting, _disposed;
    // An end that was asked for while a run was being started, and had none to end yet.
    private GymEnd _endedEarly;
    private GymState _state = new();
    private readonly List<GymSample> _trace = [];
    private (PointingOptions Options, GymRange Range, IReadOnlyList<bool> Axis1, IReadOnlyList<bool> Axis2)? _reach;
    private Task _finished = Task.CompletedTask;

    /// <summary>Creates it. Nothing is asked of the mount.</summary>
    /// <param name="slot">The mount's number.</param>
    /// <param name="settings">Its settings as they are saved.</param>
    /// <param name="mount">The mount.</param>
    /// <param name="files">What is kept between sessions.</param>
    /// <param name="saveRange">Saves the user's range.</param>
    /// <param name="monitor">The session log.</param>
    /// <param name="time">The clock.</param>
    /// <param name="options">The times it keeps to.</param>
    internal GymService(int slot, Func<SlotSettings> settings, IGymMount mount, GymFiles files,
        Action<GymRange>? saveRange = null, IMonitor? monitor = null, TimeProvider? time = null,
        GymOptions? options = null)
    {
        (_slot, _settings, _mount, _files, _saveRange, _monitor) = (slot, settings, mount, files, saveRange, monitor);
        (_time, _options) = (time ?? TimeProvider.System, options ?? new GymOptions());
    }

    /// <summary>A run is on.</summary>
    public bool Running
    {
        get
        {
            lock (_gate) return _run is not null || _starting;
        }
    }

    /// <summary>Ends when the run has, with the mount let go of. Done if there is none.</summary>
    public Task Finished
    {
        get
        {
            lock (_gate) return _finished;
        }
    }

    // ---- What a page and the session ask for -------------------------------------------------------------

    /// <summary>Starts a run. Returns every reason why not; none if it has started.</summary>
    public IReadOnlyList<GymReason> Start(GymRequest request)
    {
        lock (_gate)
        {
            if (_disposed || _run is not null || _starting) return [new GymReason("GymRunning")];
            (_starting, _endedEarly) = (true, GymEnd.None);
        }
        try
        {
            return Begin(request);
        }
        catch (Exception e)
        {
            Log(MonitorType.Warning, $"Start failed|{e.Message}");
            return [new GymReason("GymCouldNotStart", e.Message)];
        }
        finally
        {
            lock (_gate) _starting = false;
        }
    }

    /// <summary>Every reason why a run would be refused now, were the risks agreed to. Nothing is started.</summary>
    public IReadOnlyList<GymReason> WhyNot(GymRequest request)
    {
        if (Running) return [new GymReason("GymRunning")];
        var options = _mount.InForce();
        return GymStart.Refusals(FactsOf(request with { Agreed = true }, _mount.Info(), options,
            options is null ? null : GymLimits.From(options).Origin()));
    }

    /// <summary>Stops the mount at once and ends the run. It waits for nothing that the run does.</summary>
    public void Stop() => End(GymEnd.Stopped);

    /// <summary>Ends the run for a reason of the session's own. Nothing if there is none, but a stop still stops.</summary>
    public void End(GymEnd why) => End(why, null);

    private void End(GymEnd why, GymReason? reason)
    {
        Run? run;
        lock (_gate)
        {
            run = _run;
            if (run is { Wanted: GymEnd.None }) (run.Wanted, run.WantedWhy) = (why, reason);
            else if (run is null && _starting && _endedEarly == GymEnd.None) _endedEarly = why;
        }
        // On a thread of its own, so that the mount is not kept waiting for what the run does next.
        run?.Wake.Cancel();
        if (GymWatch.IsMild(why) || (run is null && why != GymEnd.Stopped)) return;
        var asked = _time.GetTimestamp();
        Tell("stop", _mount.StopNow);
        if (run is not null) Log(MonitorType.Information, $"Stop|told after {Since(asked).TotalMilliseconds:0} ms");
    }

    /// <summary>Answers the question that waits. Nothing if none does.</summary>
    public void Answer(bool yes)
    {
        TaskCompletionSource<bool>? answer;
        lock (_gate)
        {
            if (_run is null) return;
            answer = _run.Answer;
            _run.Answer = null;
        }
        answer?.TrySetResult(yes);
    }

    /// <summary>Saves how far each axis may turn. The cable check goes over what is new before any other test does.</summary>
    /// <exception cref="InvalidOperationException">A run is on: it keeps to the range that it began with.</exception>
    public void SaveRange(GymRange range)
    {
        if (Running) throw new InvalidOperationException(MountSession.GymIsRunning);
        _saveRange?.Invoke(range);
    }

    /// <summary>
    /// A browser tab says that it is there. Only the one that the run was started in counts. One that is hidden may be
    /// silent for long: its timers are slowed down. The end of its connection is told to <see cref="Left"/>.
    /// </summary>
    public void Here(Guid page, bool visible)
    {
        lock (_gate)
        {
            if (_run is not { } run || run.Request.Page != page) return;
            (run.Heard, run.Visible) = (_time.GetTimestamp(), visible);
        }
    }

    /// <summary>A browser tab was closed, or lost its connection.</summary>
    public void Left(Guid page)
    {
        lock (_gate)
        {
            if (_run is not { } run || run.Request.Page != page) return;
        }
        End(GymEnd.PageLeft);
    }

    /// <summary>
    /// The settings were saved. What changed is looked at on another thread, since the one that saves may hold what a
    /// stop waits for.
    /// </summary>
    public void SettingsSaved()
    {
        Run? run;
        lock (_gate) run = _run;
        if (run is null) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (SafetyChange(run) is not { } changed) return;
                lock (_gate)
                {
                    if (_run != run) return;
                }
                End(GymEnd.SettingChanged, changed);
            }
            catch (Exception e)
            {
                Log(MonitorType.Error, $"The settings could not be compared: {e.Message}");
                End(GymEnd.SettingChanged);
            }
        });
    }

    /// <summary>
    /// Marks the place where each axis that turns now is. Between two moves it marks those that the last one turned:
    /// whoever hears something presses a moment later. Returns the marks: none without a run or before its first move.
    /// </summary>
    public IReadOnlyList<GymMark> MarkSpot()
    {
        var marks = new List<GymMark>();
        lock (_gate)
        {
            if (_run is not { } run) return marks;
            static bool Turns(double speed) => Math.Abs(speed) >= Turning;
            var (speeds, passes) = Turns(run.Speed.Axis1Degrees) || Turns(run.Speed.Axis2Degrees)
                ? (run.Speed, run.Passes) : (run.LastSpeed, run.LastPasses);
            foreach (var (axis, at, speed) in ((Axis, double, double)[])
                     [(Axis.Axis1, run.At.Axis1Degrees, speeds.Axis1Degrees),
                         (Axis.Axis2, run.At.Axis2Degrees, speeds.Axis2Degrees)])
            {
                if (!Turns(speed)) continue;
                // As wide as it turns in the second it takes to react.
                marks.Add(new GymMark(axis, at, Math.Abs(speed), speed > 0, Math.Abs(speed), _state.Loop,
                    _time.GetUtcNow().UtcDateTime, passes[(int)axis].Since));
            }
            marks.ForEach(run.Map.Mark);
        }
        foreach (var mark in marks)
        {
            Log(MonitorType.Information, string.Create(CultureInfo.InvariantCulture,
                $"Marked|{mark.Axis}|{mark.Degrees:0.00}|{(mark.Positive ? "+" : "-")}{mark.Speed:0.00}|{mark.Loop}"));
        }
        return marks;
    }

    /// <summary>
    /// The degrees of the gear map may no longer be those of the same teeth. It keeps what it has, and says so until a
    /// new one is started.
    /// </summary>
    public void MapMayBeOff(GymMapDoubt why)
    {
        lock (_gate)
        {
            _run?.Map.MayBeOff(why);
            if (why != GymMapDoubt.NotParked && _run is { } run) run.CableDoubt = why;
        }
        _files.MapMayBeOff(why);
        // That it was not parked says nothing of the cables, and would be said at most connections.
        if (why != GymMapDoubt.NotParked) _files.CableMayBeOff(why);
        Log(MonitorType.Information, $"The gear map may no longer line up|{why}");
    }

    /// <summary>The gear map as it is now, a run's while one is on. The mount is asked nothing.</summary>
    public GymMapView ReadMap()
    {
        GearMap map;
        GymRange range;
        lock (_gate)
            (map, range) = _run is { } run ? (run.Map.Copy(), run.Range) : (_files.Map(), _settings().Gym.Range);
        var (axis1, axis2) = Reach(range);
        return new(new(map.AllTimes(Axis.Axis1), axis1), new(map.AllTimes(Axis.Axis2), axis2), map.Marks, map.Doubt);
    }

    // What is in reach. It takes a moment to work out, and a page asks often, so the last answer is kept.
    private (IReadOnlyList<bool>?, IReadOnlyList<bool>?) Reach(GymRange range)
    {
        if (_mount.InForce() is not { } options) return (null, null);
        lock (_gate)
        {
            if (_reach is { } known && known.Options == options && known.Range == range) return (known.Axis1, known.Axis2);
        }
        var limits = GymLimits.From(options);
        if (limits.Origin() is not { } origin) return (null, null);
        var world = new GymWorld(limits, range, new GymArea(), new GearMap(), origin, _options.Speeds);
        var (axis1, axis2) = (GearMap.InReach(Axis.Axis1, world), GearMap.InReach(Axis.Axis2, world));
        lock (_gate) _reach = (options, range, axis1, axis2);
        return (axis1, axis2);
    }

    /// <summary>The last minutes of the run that is on, or of the last one, oldest first.</summary>
    public IReadOnlyList<GymSample> Trace()
    {
        lock (_gate) return [.. _trace];
    }

    /// <summary>The runs kept, newest first.</summary>
    public IReadOnlyList<GymPastRun> Runs() =>
        // Trips home were kept as runs at first.
        [.. _files.Runs().Where(r => r.Tests.Count > 0 || r.End != GymEnd.Finished).Reverse().Select(r => new GymPastRun(r.StartedUtc, r.EndedUtc, r.End, r.Tests))];

    /// <summary>Clears the gear map.</summary>
    /// <exception cref="InvalidOperationException">A run is on: it keeps the map, and would save it again.</exception>
    public void NewMap()
    {
        WithNoRun(() => _files.Save(new GearMap()));
        Log(MonitorType.Information, "A new gear map was started");
    }

    private void WithNoRun(Action change)
    {
        lock (_gate)
        {
            if (_run is not null || _starting) throw new InvalidOperationException(MountSession.GymIsRunning);
            // No run starts until it is saved.
            _starting = true;
        }
        try
        {
            change();
        }
        finally
        {
            lock (_gate) _starting = false;
        }
    }

    /// <summary>Takes away every mark of a place.</summary>
    /// <param name="spot">The place, as <see cref="Spots"/> gave it. One that is gone since is no fault.</param>
    /// <exception cref="InvalidOperationException">A run is on: it keeps the map, and would save it again.</exception>
    public void Remove(GymSpot spot)
    {
        WithNoRun(() =>
        {
            var map = _files.Map();
            if (Places(map).FirstOrDefault(p => p[0].Axis == spot.Axis && p[0].Utc == spot.Utc) is not { } marks) return;
            map.Unmark(marks);
            _files.Save(map);
        });
        Log(MonitorType.Information, string.Create(CultureInfo.InvariantCulture, $"Marks removed|{spot.Axis}|{spot.Degrees:0.0} from home"));
    }

    // The marks of each place, the newest first.
    private static List<List<GymMark>> Places(GearMap map)
    {
        var places = new List<List<GymMark>>();
        foreach (var mark in map.Marks.OrderByDescending(m => m.Utc))
        {
            var same = places.FirstOrDefault(p => p[0].Axis == mark.Axis
                && Math.Abs(p[0].Middle - mark.Middle) <= Math.Max(SameSpot, (p[0].Width + mark.Width) / 2));
            if (same is null) places.Add([mark]);
            else same.Add(mark);
        }
        return places;
    }

    /// <summary>The places that were marked since the gear map was begun, the newest first. Marks of one place are one.</summary>
    public IReadOnlyList<GymSpot> Spots()
    {
        if (_mount.InForce() is not { } options) return [];
        var limits = GymLimits.From(options);
        if (limits.Origin() is not { } origin) return [];
        var world = new GymWorld(limits, _settings().Gym.Range, new GymArea(), new GearMap(), origin, _options.Speeds);
        return [.. Places(_files.Map()).Select(marks =>
        {
            var (axis, middle) = (marks[0].Axis, marks.Average(m => m.Middle));
            var section = GymPlanner.SectionAround(world, axis, middle);
            return new GymSpot(axis, middle - (axis == Axis.Axis1 ? origin.Axis1Degrees : origin.Axis2Degrees), marks.Count, marks[0].Utc,
                section is { } at ? new GymValues { Axis = axis, From = at.From, To = at.To } : null);
        })];
    }

    /// <summary>
    /// The moves of each test in turn, as a run would make them. The mount is told nothing, and asked at most for its worms.
    /// </summary>
    public IReadOnlyList<GymPlan> Preview(GymRequest request)
    {
        if (_mount.InForce() is not { } options) return [];
        var limits = GymLimits.From(options);
        if (limits.Origin() is not { } origin) return [];
        var range = RangeOf(request);
        var info = _mount.Info();
        var (area, map) = (AreaOf(request, options, origin), _files.Map());
        var from = !request.ToOriginFirst && info is { Linked: true, Stale: false } && range.Holds(origin, info.At) ? info.At : origin;
        var plans = new List<GymPlan>();
        var used = TimeSpan.Zero;
        var motors = _mount.Motors();
        foreach (var test in request.Tests)
        {
            var plan = GymPlanner.PlanNext(test, new GymWorld(limits, range, area, map, origin, _options.Speeds) { Motors = motors },
                from, used, request.Tests.Skip(plans.Count).Count(t => GymPlanner.SharesTime(t.Test)));
            plans.Add(plan);
            if (GymPlanner.SharesTime(test.Test)) used += plan.Expected;
            var at = from;
            foreach (var move in plan.Moves)
            {
                map.Turned(Axis.Axis1, at.Axis1Degrees, move.To.Axis1Degrees);
                map.Turned(Axis.Axis2, at.Axis2Degrees, move.To.Axis2Degrees);
                at = move.To;
            }
            if (test.Test == GymTest.CableCheck && plan.CannotRun is null) area.Finished(range);
        }
        return plans;
    }

    /// <summary>How the run stands, or how the last one ended.</summary>
    public GymState Read()
    {
        var info = _mount.Info();
        var options = _mount.InForce();
        var cable = CableOf(options, options is null ? null : GymLimits.From(options).Origin());
        var range = _settings().Gym.Range;
        var warnings = GymStart.Warnings(info, options);
        lock (_gate)
        {
            return _state with
            {
                CablesCheckedUtc = cable?.CheckedUtc,
                CablesMoved = cable?.Doubt ?? GymMapDoubt.None, Range = range,
                Warnings = warnings, Live = _run is null ? null : _state.Live
            };
        }
    }

    /// <summary>Ends a run, and lets it write down what it has.</summary>
    public void Dispose()
    {
        lock (_gate) _disposed = true;
        End(GymEnd.Closing);
        // A command that hangs must not hold up the closing.
        Finished.Wait(TimeSpan.FromSeconds(10));
    }

    // ---- Starting ----------------------------------------------------------------------------------------

    private IReadOnlyList<GymReason> Begin(GymRequest request)
    {
        // Before all that it is compared with: a setting saved from here on is seen as a change.
        var print = _mount.Print();
        var info = _mount.Info();
        var options = _mount.InForce();
        var limits = options is null ? null : GymLimits.From(options);
        var origin = limits?.Origin();
        if (GymStart.Refusals(FactsOf(request, info, options, origin)) is { Count: > 0 } refusals) return refusals;

        var range = RangeOf(request);
        var area = AreaOf(request, options!, origin!.Value);
        var fresh = FromNothing(request);
        var doubt = fresh ? GymMapDoubt.None : _files.Cable()?.Doubt ?? GymMapDoubt.None;
        var world = new GymWorld(limits!, range, area, _files.Map(), origin.Value, _options.Speeds);
        if (request.ToOriginFirst && GymPlanner.ToOrigin(world, info!.At) is null) return [new GymReason("GymNoWayBack")];

        var geometry = options!.Geometry;
        var run = new Run
        {
            Request = request, Connection = info!.Connection, Limits = limits!, Origin = origin.Value, Range = range,
            Area = area, Sure = area.Copy(), Fresh = fresh, CableDoubt = doubt, Map = world.Map, Print = print,
            Motors = _mount.Motors(), Hold = _mount.Hold(), Stand = info.At, Began = info.At,
            Stops = info.Stops, Tracking = info.Tracking, At = info.At, Started = _time.GetUtcNow().UtcDateTime,
            Cable = cleared => new GymCableRecord(_time.GetUtcNow().UtcDateTime, options.HomePosition, geometry.Mode,
                geometry.LatitudeDegrees < 0, origin.Value, cleared.Lines())
        };
        run.Heard = run.SeenAt = _time.GetTimestamp();
        Log(MonitorType.Information, $"The user agreed to the risks|{_time.GetUtcNow():u}");
        Log(MonitorType.Information, $"Started|{(request.ToOriginFirst ? "to the starting place, " : "")}"
            + $"{string.Join(", ", request.Tests.Select(t => $"{t.Test} {t.Way}"))}|{request.Loops}|{range}|{origin}");
        lock (_gate)
        {
            _run = run;
            _trace.Clear();
            _state = new GymState
            {
                Phase = GymPhase.Moving, Loops = Math.Max(1, request.Loops), Tests = request.Tests.Count,
                Page = request.Page
            };
            _finished = Task.Run(() => RunAsync(run));
            // The session may have closed since it was asked.
            if (_disposed) run.Wanted = GymEnd.Closing;
            else if (_endedEarly != GymEnd.None) run.Wanted = _endedEarly;
        }
        return [];
    }

    private GymStartFacts FactsOf(
        GymRequest request, GymMountInfo? info, PointingOptions? options, AxisPosition? origin) =>
        new(info, options, RangeOf(request), options is null ? info?.At : origin, request.Ready, request.Agreed,
            request.Tests, CableOf(options, origin) is not null, request.ToOriginFirst);

    // What is known of the cables of the mount as it is, or null. One that was begun and got nowhere is none.
    private GymCableRecord? CableOf(PointingOptions? options, AxisPosition? origin) =>
        options is not null && origin is { } from && AreaFor(options, from) is not null
        && _files.Cable() is { Cleared.Count: > 0 } cable ? cable : null;

    private GymRange RangeOf(GymRequest request)
    {
        var range = _settings().Gym.Range;
        return request.Within is not { } within
            ? range
            : new(Math.Min(range.Axis1Minus, within.Axis1Minus), Math.Min(range.Axis1Plus, within.Axis1Plus),
                Math.Min(range.Axis2Minus, within.Axis2Minus), Math.Min(range.Axis2Plus, within.Axis2Plus));
    }

    // What is clear as a run begins. Nothing is for a cable check that the user picks to make again: it would find
    // nothing left to do, and say that all is well.
    private GymArea AreaOf(GymRequest request, PointingOptions options, AxisPosition origin) =>
        FromNothing(request) ? new GymArea() : AreaFor(options, origin) ?? new GymArea();

    private static bool FromNothing(GymRequest request) =>
        request.Afresh && request.Tests.Any(t => t.Test == GymTest.CableCheck);

    private GymArea? AreaFor(PointingOptions options, AxisPosition origin) => _files.Cable()?.AreaFor(
        options.HomePosition, options.Geometry.Mode, options.Geometry.LatitudeDegrees < 0, origin);

    // ---- The run -----------------------------------------------------------------------------------------

    private async Task RunAsync(Run run)
    {
        var (end, why) = (GymEnd.Finished, (GymReason?)null);
        try
        {
            Look(run, null, null);
            if (run.Tracking) _mount.SetTracking(false);
            if (run.Request.ToOriginFirst) await ToOrigin(run).ConfigureAwait(false);
            await Tests(run).ConfigureAwait(false);
            // Working out the last result takes a moment, in which anybody may have stopped the mount.
            Look(run, null, null);
            if (run.Tracking)
            {
                _mount.SetTracking(true);
                // And a stop may have come just before that, and been undone by it. The end stops it again.
                Look(run, null, null);
            }
        }
        catch (RunEndedException e)
        {
            (end, why) = (e.End, e.Why);
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"The run failed: {e}");
            (end, why) = (GymEnd.Fault, new GymReason("GymFault", e.Message));
        }

        lock (_gate)
        {
            // The one who asked for it says it best: the run may only have seen that the mount was stopped.
            if (end != GymEnd.Finished && run.Wanted != GymEnd.None) (end, why) = (run.Wanted, run.WantedWhy);
            _state = _state with { Phase = GymPhase.Ending, Question = GymQuestion.None };
        }
        if (end != GymEnd.Finished) StopAtEnd(run, end);
        Tell("let go", run.Hold.Dispose);
        Log(end == GymEnd.Finished ? MonitorType.Information : MonitorType.Warning,
            $"Ended|{end}|{why?.Key}|{string.Join(", ", why?.Figures ?? [])}");
        Log(MonitorType.Information, $"Pace|oldest position {run.Oldest.TotalMilliseconds:0} ms|longest beat "
            + $"{run.LongestBeat.TotalMilliseconds:0} ms|waited {run.Waited}");
        // Not with the lock held: a stop takes it, and a disk can be slow.
        GearMap map;
        lock (_gate) map = run.Map.Copy();
        _files.Save(map);
        GymRunRecord record;
        lock (_gate)
        {
            record = new(run.Started, _time.GetUtcNow().UtcDateTime, end, [.. run.Results], run.Print);
            _state = _state with { Phase = GymPhase.Idle, End = end, Why = why, Page = null };
            _run = null;
        }
        // One that ended on its way to the origin did no test, and would stand before the results of the last that did.
        if (!run.OnTheWay) _files.Add(record);
    }

    private void StopAtEnd(Run run, GymEnd end)
    {
        // Another connection is somebody else's.
        if (Try(_mount.Info) is { } now && !ReferenceEquals(now.Connection, run.Connection)) return;
        if (GymWatch.IsMild(end)) Tell("brake", _mount.StopGently);
        else Tell("stop", _mount.StopNow);
    }

    private async Task ToOrigin(Run run)
    {
        run.OnTheWay = true;
        var moves = GymPlanner.ToOrigin(WorldOf(run), run.Stand)
                    ?? throw new RunEndedException(GymEnd.PastLimit, new GymReason("GymNoWayBack"));
        for (var i = 0; i < moves.Count; i++)
        {
            Step(run, moves, i);
            if (await Go(run, moves[i], clearing: true).ConfigureAwait(false) is { } refused)
                throw new RunEndedException(GymEnd.PastLimit, refused);
        }
        // The tests end where they begin, and that is here.
        (run.OnTheWay, run.Began) = (false, run.Stand);
    }

    private async Task Tests(Run run)
    {
        run.FirstEncoders = ReadEncoders();
        var loops = Math.Max(1, run.Request.Loops);
        for (var loop = 1; loop <= loops; loop++)
        {
            if (loop > 1) await Rest(run).ConfigureAwait(false);
            run.Planned = TimeSpan.Zero;
            for (var i = 0; i < run.Request.Tests.Count; i++)
            {
                var choice = run.Request.Tests[i];
                Change(s => s with { Loop = loop, TestNumber = i + 1, Test = choice, Move = 0, Moves = 0, Live = null });
                while (true)
                {
                    // One that changed while no test ran is in force for this one.
                    Accept(run);
                    run.Reached = null;
                    try
                    {
                        Add(run, await Test(run, choice, loop, run.Request.Tests.Skip(i).Count(t => GymPlanner.SharesTime(t.Test))).ConfigureAwait(false));
                        break;
                    }
                    catch (TestAgainException)
                    {
                        string changed;
                        lock (_gate) changed = run.Changed ?? "";
                        var why = new GymReason("GymSettingUsedChanged", changed);
                        Add(run, Result(choice, loop, GymOutcome.Stopped, why, Partly(run)));
                        Change(s => s with { Why = why });
                        if (!await Ask(run, GymQuestion.GoOn).ConfigureAwait(false))
                            throw new RunEndedException(GymEnd.Stopped);
                    }
                    catch (RunEndedException e)
                    {
                        Add(run, Result(choice, loop, GymOutcome.Stopped, e.Why, Partly(run)));
                        throw;
                    }
                }
            }
        }
        // A test that was skipped half way left the mount where it was.
        if (Far(run.Stand, run.Began) <= Arrived) return;
        foreach (var move in GymPlanner.Between(WorldOf(run), run.Stand, run.Began) ?? [])
        {
            if (await Go(run, move, clearing: false, back: true).ConfigureAwait(false) is not null) return;
        }
    }

    private async Task<GymTestRecord> Test(Run run, GymChoice choice, int loop, int left)
    {
        await Ready(run, false).ConfigureAwait(false);
        var check = choice.Test == GymTest.CableCheck;
        // One that is made again does not build on the sweep that was stopped.
        if (check) run.Area = run.Sure.Copy();
        var plan = GymPlanner.PlanNext(choice, WorldOf(run), run.Stand, run.Planned, left);
        if (plan.CannotRun is { } cannot) return Result(choice, loop, GymOutcome.Skipped, cannot);

        var began = _time.GetTimestamp();
        // Of a cable check too: what it will have cleared at its end.
        var cleared = run.Area;
        if (check)
        {
            cleared = cleared.Copy();
            cleared.Finished(run.Range);
        }
        lock (_gate) (run.TestBegan, run.Turned, run.TestFastest) = (began, default, default);
        run.Legs.Clear();
        run.Volts = null;
        Gears(run, cleared);
        var (asked, markOff, done) = (false, false, false);
        // What the sweeps so far have cleared.
        var swept = run.Sure;
        // Before the first move: what was known before does not hold any more, however this ends.
        if (check && run.Fresh && plan.Moves.Count > 0) Keep(run);
        try
        {
            for (var i = 0; i < plan.Moves.Count; i++)
            {
                var (move, from) = (plan.Moves[i], run.Stand);
                run.Reached = (i + 1, plan.Moves.Count);
                Step(run, plan.Moves, i);
                if (await Go(run, move, check).ConfigureAwait(false) is { } refused)
                    return Result(choice, loop, GymOutcome.Skipped, refused);
                Gears(run, cleared);
                if (check)
                {
                    run.Area.Visited(Less(from, run.Origin), Less(move.To, run.Origin));
                    // A sweep has ended. It counts once the next has too: a stop for a cable may come a moment late.
                    if (i + 1 < plan.Moves.Count && Turns2(from, move.To) && !Turns2(move.To, plan.Moves[i + 1].To))
                    {
                        (run.Sure, swept) = (swept, run.Area.Copy());
                        Keep(run);
                    }
                }
                switch (move.AskThere)
                {
                    case GymAsk.HomeMark:
                        asked = true;
                        if (await Ask(run, GymQuestion.HomeMark).ConfigureAwait(false)) break;
                        // Every limit would then be in the wrong place, so the user decides whether to go on.
                        markOff = true;
                        MapMayBeOff(GymMapDoubt.Clutch);
                        Change(s => s with { Why = new GymReason("GymMarkOff") });
                        if (!await Ask(run, GymQuestion.GoOn).ConfigureAwait(false))
                            throw new RunEndedException(GymEnd.Stopped, new GymReason("GymMarkOff"));
                        break;
                }
            }
            lock (_gate)
            {
                if (run.Changed is not null) throw new TestAgainException();
            }
            done = true;
        }
        finally
        {
            // The stop may have been for a cable that was caught on the last sweep.
            if (check && !done) run.Area = run.Sure.Copy();
        }

        if (GymPlanner.SharesTime(choice.Test)) run.Planned += plan.Expected;
        if (check)
        {
            run.Area.Finished(run.Range);
            run.Sure = run.Area.Copy();
            if (plan.Moves.Count > 0) Keep(run);
        }
        var figures = Figures(run);
        var reached = ((Axis[])[Axis.Axis1, Axis.Axis2]).All(axis =>
            figures[$"{axis}Used"] * 100 >= figures[$"{axis}InReach"] * choice.TargetPercent);
        var drift = Encoders(run, figures);
        var (outcome, why) = markOff ? (GymOutcome.Warn, new GymReason("GymMarkOff"))
            : asked ? (GymOutcome.Confirmed, null)
            : choice.Test == GymTest.FillGaps ? (reached ? GymOutcome.Pass : GymOutcome.Fail, null)
            : GymJudge.Of(plan, run.Legs, figures);
        Count(run, plan, figures);
        // An encoder that has drifted is the worse news, but for a test that failed.
        if (drift is not null && outcome != GymOutcome.Fail) (outcome, why) = (GymOutcome.Warn, markOff ? why : drift);
        return Result(choice, loop, outcome, why ?? drift, figures);
    }

    // What the tests of the motors have done, and what there is to set beside it.
    private void Count(Run run, GymPlan plan, Dictionary<string, double> figures)
    {
        var (test, values) = (plan.Choice.Test, (plan.Choice.Values ?? GymValues.For(plan.Choice.Test)).Sane());
        var axes = values.Axis is { } one ? [one] : (Axis[])[Axis.Axis1, Axis.Axis2];
        switch (test)
        {
            case GymTest.OneSection or GymTest.Reversals or GymTest.StartsAndStops:
                figures[GymFigure.Times] = values.Count * axes.Length;
                break;
            case GymTest.WormTurns:
                foreach (var (axis, turns) in plan.Turns ?? []) figures[axis + GymFigure.Turns] = turns;
                break;
            case GymTest.HeavyLoad:
                figures[GymFigure.Times] = values.Count;
                figures[GymFigure.Out] = Math.Round(plan.Moves.Max(m => Math.Abs(m.To.Axis1Degrees - run.Origin.Axis1Degrees)));
                break;
            case GymTest.StoppingDistance:
                // Of the last run with the same settings, as others may change how it stops.
                var before = _files.Runs().Reverse()
                    .Where(r => GymSettingKinds.Changed(r.Print, run.Print).All(c => c.Kind == GymSettingKind.Neither))
                    .Select(r => r.Tests.LastOrDefault(t => t.Choice.Test == test && t.Outcome != GymOutcome.Stopped && t.Figures.Count > 0))
                    .FirstOrDefault(t => t is not null);
                foreach (var axis in axes)
                {
                    foreach (var rate in run.Legs.Where(l => l.Axis == axis).Select(l => l.Rate).Distinct())
                    {
                        if (before?.Figures.TryGetValue(GymFigure.At(axis, GymFigure.Stop, rate), out var was) == true)
                            figures[GymFigure.At(axis, GymFigure.StopBefore, rate)] = was;
                    }
                }
                break;
        }
        if (test >= GymTest.SpeedLadder && run.Volts is { } volts) figures[GymFigure.Volts] = volts;
    }

    // What the test has done up to now.
    private Dictionary<string, double> Figures(Run run)
    {
        var figures = new Dictionary<string, double> { [GymFigure.Seconds] = Math.Round(Since(run.TestBegan).TotalSeconds, 1) };
        var world = WorldOf(run);
        foreach (var axis in (Axis[])[Axis.Axis1, Axis.Axis2])
        {
            var used = run.Map.Figures(axis, world);
            lock (_gate)
            {
                figures[$"{axis}Turned"] = Math.Round(Of(axis, run.Turned), 1);
                figures[$"{axis}Fastest"] = Math.Round(Of(axis, run.TestFastest), 2);
            }
            figures[$"{axis}Used"] = used.DegreesUsed;
            figures[$"{axis}InReach"] = used.DegreesInReach;
        }
        return figures;
    }

    // How far a test came that was stopped on its way. None for one that had not begun to move.
    private Dictionary<string, double>? Partly(Run run)
    {
        if (run.Reached is not { } at) return null;
        var figures = Figures(run);
        (figures[GymFigure.Move], figures[GymFigure.Moves]) = (at.Move, at.Moves);
        return figures;
    }

    private static double Of(Axis axis, AxisPosition of) => axis == Axis.Axis1 ? of.Axis1Degrees : of.Axis2Degrees;

    // The use of the gears changes with a move and not within one. Only the run's own task changes its map.
    private void Gears(Run run, GymArea cleared)
    {
        var world = WorldOf(run) with { Cleared = cleared };
        var gears = (run.Map.Figures(Axis.Axis1, world), run.Map.Figures(Axis.Axis2, world));
        lock (_gate)
        {
            run.Gears = gears;
            Live(run);
        }
    }

    // With the lock held.
    private void Live(Run run)
    {
        if (run.Gears is not { } gears) return;
        GymAxisLive On(Axis axis, GearFigures gear) =>
            new(Of(axis, run.Turned), Of(axis, run.TestFastest), gear.DegreesUsed, gear.DegreesInReach);
        _state = _state with { Live = new(Since(run.TestBegan), On(Axis.Axis1, gears.Axis1), On(Axis.Axis2, gears.Axis2)) };
    }

    private (AxisPosition Encoders, AxisPosition Counts)? ReadEncoders()
    {
        try
        {
            return _mount.ReadEncoders();
        }
        catch (Exception e)
        {
            // They are a help, and not worth a run. A mount that is gone is seen at the next look.
            Log(MonitorType.Warning, $"The encoders could not be read: {e.Message}");
            return null;
        }
    }

    // How far the encoders have gone from the motor counts since the run began. Returns what to say if that has grown.
    private GymReason? Encoders(Run run, Dictionary<string, double> figures)
    {
        if (run.FirstEncoders is not { } first || ReadEncoders() is not { } now) return null;
        GymReason? grown = null;
        foreach (var axis in (Axis[])[Axis.Axis1, Axis.Axis2])
        {
            double Of(AxisPosition p) => axis == Axis.Axis1 ? p.Axis1Degrees : p.Axis2Degrees;
            // An encoder may start again after a whole turn.
            var off = Math.IEEERemainder(Of(now.Encoders) - Of(first.Encoders) - (Of(now.Counts) - Of(first.Counts)), 360);
            figures[$"{axis}EncoderOff"] = Math.Round(off, 3);
            if (Math.Abs(off) <= Math.Abs(Of(run.EncodersOff)) + Drifted) continue;
            grown ??= new GymReason("GymEncoderOff" + axis, Math.Round(Math.Abs(off), 2));
            run.EncodersOff = axis == Axis.Axis1 ? run.EncodersOff with { Axis1Degrees = off } : run.EncodersOff with { Axis2Degrees = off };
        }
        return grown;
    }

    private static bool Turns2(AxisPosition from, AxisPosition to) =>
        Math.Abs(to.Axis2Degrees - from.Axis2Degrees) > Arrived;

    private void Keep(Run run)
    {
        GymMapDoubt doubt;
        lock (_gate) doubt = run.CableDoubt;
        _files.Save(run.Cable(run.Sure) with { Doubt = doubt });
    }

    // ---- One move ----------------------------------------------------------------------------------------

    /// <summary>Makes a move. Returns why not if its path is refused; it is then not sent.</summary>
    private async Task<GymReason?> Go(Run run, GymMove move, bool clearing, bool back = false)
    {
        var info = await Ready(run, back).ConfigureAwait(false);
        if (move.Rate is { } rate) return await GoSteady(run, move, rate, info).ConfigureAwait(false);
        var path = GymPath.Check(run.Limits, run.Range, clearing ? null : run.Area, run.Origin, info.At, move.To);
        if (path.Why != GymRefusal.None)
        {
            Log(MonitorType.Warning, $"Not sent|{move.To}|{path}");
            return GymPlanner.Reason(path, info.At);
        }

        var watch = new GymWatch(new GymLeg(info.At, move.To,
            GymPlanner.TimeOf(_options.Speeds, move.Way, info.At, move.To), run.Stops, run.Connection));
        Change(s => s with { Phase = GymPhase.Moving, Question = GymQuestion.None, Why = null });
        // For the session log, which has no data in it: what was on its way when something went wrong.
        Log(MonitorType.Information, $"Move|{move.Way}|{info.At}|{move.To}");
        var sent = _time.GetTimestamp();
        Begins(run, move.To);
        Task moving;
        try
        {
            moving = _mount.MoveTo(move.To);
        }
        catch (Exception e)
        {
            ThrowIfEnded(run);
            throw new RunEndedException(GymEnd.Fault, new GymReason("GymFault", e.Message));
        }
        // One that is left behind by a stop may fail with nobody looking.
        _ = moving.ContinueWith(t => t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        // A stop may have come between the look and the command, and been overtaken by it. The end stops it again.
        ThrowIfEnded(run);
        // The axes have been told only now. What a busy computer took to send it is no sign of an axis that stands still.
        var told = _time.GetTimestamp();
        Look(run, watch, told);

        long? ended = null;
        while (true)
        {
            await Beat(run).ConfigureAwait(false);
            var done = moving.IsCompleted;
            // One that has ended is not late, however late this is.
            info = Look(run, watch, done ? null : told);
            if (!done) continue;
            if (!moving.IsCompletedSuccessfully)
            {
                throw new RunEndedException(GymEnd.Fault,
                    new GymReason("GymFault", moving.Exception?.GetBaseException().Message ?? "The move was given up"));
            }
            if (info.Stale) continue;
            if (!info.Moving && Far(info.At, move.To) <= Arrived) break;
            ended ??= _time.GetTimestamp();
            if (Since(ended.Value) >= _options.Settle) throw new RunEndedException(GymEnd.NotMoving);
        }
        lock (_gate)
        {
            run.Map.Turned(Axis.Axis1, run.Stand.Axis1Degrees, move.To.Axis1Degrees);
            run.Map.Turned(Axis.Axis2, run.Stand.Axis2Degrees, move.To.Axis2Degrees);
            Ended(run, info.At, move.To, Since(sent).TotalSeconds);
        }
        run.Stand = move.To;
        return null;
    }

    /// <summary>
    /// Turns one axis at a rate and brakes it at the end. It does not end by itself, so it is braked too as soon as a
    /// position comes late, and then goes on with what is left. Returns why not if it has no room to run on.
    /// </summary>
    private async Task<GymReason?> GoSteady(Run run, GymMove move, double rate, GymMountInfo info)
    {
        var axis = GymSteady.AxisOf(info.At, move.To);
        double Left(AxisPosition at) => Of(axis, move.To) - Of(axis, at);
        var way = Math.Sign(Left(info.At));
        // Of its parts, if it was braked on the way, the one that tells the most.
        GymSpeedOf? speed = null;
        (double, double)? stop = null;
        var began = _time.GetTimestamp();
        var ramp = TimeSpan.FromSeconds(Math.Max(1, rate / _options.Speeds.Acceleration + 0.5));
        for (var late = 0; way * Left(info.At) > Arrived;)
        {
            var path = GymPath.Check(run.Limits, run.Range, run.Area, run.Origin, info.At,
                GymSteady.Furthest(info.At, move.To, rate));
            if (path.Why != GymRefusal.None)
            {
                Log(MonitorType.Warning, $"Not sent|{move.To}|{rate}|{path}");
                return GymPlanner.NoRoomToRunOn(rate);
            }
            var watch = new GymWatch(new GymLeg(info.At, move.To, GymPlanner.TimeOf(_options.Speeds, move, info.At), run.Stops,
                run.Connection, rate));
            Change(s => s with { Phase = GymPhase.Moving, Question = GymQuestion.None, Why = null });
            Log(MonitorType.Information, $"Move|{move.Way} {way * rate}|{info.At}|{move.To}");
            var sent = _time.GetTimestamp();
            Begins(run, move.To);
            TurnAt(run, axis, way * rate);
            var told = _time.GetTimestamp();
            info = Look(run, watch, told);
            var seen = new List<(double Seconds, double Degrees)>();
            while (!info.Stale && way * Left(info.At) > 0)
            {
                await Beat(run).ConfigureAwait(false);
                info = Look(run, watch, told);
                // Each reading once, by when it was made, and none before the axis is up to speed.
                var at = _time.GetElapsedTime(began, info.ReadAt);
                if (!info.Stale && at >= _time.GetElapsedTime(began, told) + ramp
                    && (seen.Count == 0 || seen[^1].Degrees != Of(axis, info.At))) seen.Add((at.TotalSeconds, Of(axis, info.At)));
            }
            var braked = _time.GetTimestamp();
            TurnAt(run, axis, 0);
            var (rested, wasLate) = (_time.GetTimestamp(), info.Stale);
            speed ??= GymSpeedOf.From(seen);
            // Where it was as it was told to stop, and not as it was last seen.
            var left = Of(axis, info.At) + way * rate * _time.GetElapsedTime(info.ReadAt, braked).TotalSeconds;
            // Where it stands is known from a reading made since.
            while (true)
            {
                await Beat(run).ConfigureAwait(false);
                info = Look(run, watch, null);
                if (info.Stale) continue;
                if (!info.Moving && info.ReadAt >= rested) break;
                if (Since(rested) >= _options.Settle) throw new RunEndedException(GymEnd.NotMoving);
            }
            lock (_gate)
            {
                run.Map.Turned(axis, Of(axis, run.Stand), Of(axis, info.At));
                Ended(run, info.At, info.At, Since(sent).TotalSeconds);
            }
            run.Stand = info.At;
            if (!wasLate)
            {
                stop = (Math.Max(0, way * (Of(axis, info.At) - left)), _time.GetElapsedTime(braked, rested).TotalSeconds);
                break;
            }
            Log(MonitorType.Warning, $"Braked for a late position|{info.At}");
            if (++late >= MostLate) throw new RunEndedException(GymEnd.Stale);
            info = await Ready(run, false).ConfigureAwait(false);
        }
        run.Legs.Add(new GymLegSeen(axis, way * rate, speed, stop));
        return null;
    }

    // A stop that came just before the command was undone by it. The end stops the mount again.
    private void TurnAt(Run run, Axis axis, double degreesPerSecond)
    {
        try
        {
            _mount.MoveAt(axis, degreesPerSecond);
        }
        catch (Exception e)
        {
            ThrowIfEnded(run);
            throw new RunEndedException(GymEnd.Fault, new GymReason("GymFault", e.Message));
        }
        ThrowIfEnded(run);
    }

    // The speed of the move that has ended is kept for a mark that comes late. One that led nowhere changes nothing.
    private static void Ended(Run run, AxisPosition at, AxisPosition to, double seconds)
    {
        var (axis1, axis2) = (to.Axis1Degrees - run.Stand.Axis1Degrees, to.Axis2Degrees - run.Stand.Axis2Degrees);
        // At least as fast as the whole way in the whole time: a short move may be over before it was seen.
        double Of(double way, double fastest) => Math.Abs(way) <= Arrived || seconds <= 0 ? 0 : Faster(way / seconds, fastest);
        if (Math.Abs(axis1) > Arrived || Math.Abs(axis2) > Arrived)
        {
            (run.LastSpeed, run.LastPasses) =
                (new(Of(axis1, run.Fastest.Axis1Degrees), Of(axis2, run.Fastest.Axis2Degrees)), [.. run.Passes]);
            run.TestFastest = Fastest(run.TestFastest, run.LastSpeed);
        }
        run.At = at;
        run.Speed = default;
        run.Track.Clear();
    }

    // An axis that turns the other way from now on begins a new pass.
    private void Begins(Run run, AxisPosition to)
    {
        lock (_gate)
        {
            run.Track.Clear();
            (run.Speed, run.Fastest) = (default, default);
            foreach (var (axis, way) in ((Axis, double)[])
                     [(Axis.Axis1, to.Axis1Degrees - run.Stand.Axis1Degrees), (Axis.Axis2, to.Axis2Degrees - run.Stand.Axis2Degrees)])
            {
                ref var pass = ref run.Passes[(int)axis];
                if (Math.Abs(way) > Arrived && (pass.Since == default || pass.Positive != way > 0))
                    pass = (way > 0, _time.GetUtcNow().UtcDateTime);
            }
        }
    }

    // All that has to be so before a move. Waits for what will come right, and ends the run for what will not.
    private async Task<GymMountInfo> Ready(Run run, bool back)
    {
        long? waiting = null;
        while (true)
        {
            var info = Look(run, null, null);
            // Nothing is sent before it is known where the mount stands.
            if (info.Stale)
            {
                await Beat(run).ConfigureAwait(false);
                continue;
            }
            // On the way back nothing is asked, and nobody is waited for.
            if (!back)
            {
                bool again;
                lock (_gate) again = run.Changed is not null;
                if (again && !run.OnTheWay) throw new TestAgainException();
            }
            if (SafetyChange(run) is { } changed) throw new RunEndedException(GymEnd.SettingChanged, changed);
            bool uses;
            lock (_gate) uses = run.Changed is not null;
            if (uses && !back && !run.OnTheWay) continue;
            if (_mount.InForce() is { } options)
            {
                run.Limits = GymLimits.From(options);
                return info;
            }
            // Saved, and not in use yet.
            waiting ??= _time.GetTimestamp();
            if (Since(waiting.Value) >= _options.Settle)
                throw new RunEndedException(GymEnd.SettingChanged, new GymReason("GymSettingsWaiting"));
            await Beat(run).ConfigureAwait(false);
        }
    }

    // The names of the safety settings that differ from those the run began with, or null. Notes the others it uses.
    private GymReason? SafetyChange(Run run)
    {
        GymPrint before;
        lock (_gate) before = run.Print;
        var changed = GymSettingKinds.Changed(before, _mount.Print());
        var safety = changed.Where(c => c.Kind == GymSettingKind.Safety).ToList();
        if (safety.Count > 0) return new GymReason("GymSettingChanged", string.Join(", ", safety.Select(c => c.Name)));
        var used = changed.Where(c => c.Kind == GymSettingKind.Results).Select(c => c.Name).ToList();
        lock (_gate)
        {
            // Not if it has been accepted meanwhile.
            if (run.Print == before) run.Changed = used.Count > 0 ? string.Join(", ", used) : null;
        }
        return null;
    }

    private void Accept(Run run)
    {
        var print = _mount.Print();
        if (SafetyChange(run) is { } changed) throw new RunEndedException(GymEnd.SettingChanged, changed);
        lock (_gate)
        {
            if (run.Changed is null) return;
            // Only those that a test uses. A safety setting saved this moment still differs at the next look.
            var values = new Dictionary<string, string>(run.Print.Values);
            foreach (var name in values.Keys.Union(print.Values.Keys).ToList())
            {
                if (GymSettingKinds.Of(name) != GymSettingKind.Results) continue;
                if (print.Values.TryGetValue(name, out var value)) values[name] = value;
                else values.Remove(name);
            }
            (run.Print, run.Changed) = (new GymPrint(values), null);
        }
    }

    // ---- Waiting and looking -----------------------------------------------------------------------------

    private async Task Rest(Run run)
    {
        Change(s => s with { Phase = GymPhase.Resting });
        var (since, length) = (_time.GetTimestamp(), TimeSpan.FromSeconds(_settings().Gym.RestSeconds));
        while (Since(since) < length)
        {
            await Beat(run).ConfigureAwait(false);
            Look(run, null, null);
        }
        Change(s => s with { Phase = GymPhase.Moving });
    }

    private async Task<bool> Ask(Run run, GymQuestion question)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            run.Answer = answer;
            _state = _state with
            {
                Phase = question == GymQuestion.GoOn ? GymPhase.Paused : GymPhase.Asking, Question = question
            };
        }
        Log(MonitorType.Information, $"Asked|{question}");
        var since = _time.GetTimestamp();
        while (!answer.Task.IsCompleted)
        {
            await Beat(run).ConfigureAwait(false);
            Look(run, null, null);
            if (!answer.Task.IsCompleted && Since(since) >= _options.Answer) throw new RunEndedException(GymEnd.NotWatching);
        }
        var yes = await answer.Task.ConfigureAwait(false);
        Log(MonitorType.Information, $"Answered|{question}|{(yes ? "yes" : "no")}");
        lock (_gate)
        {
            _state = _state with { Phase = GymPhase.Moving, Question = GymQuestion.None, Why = null };
        }
        return yes;
    }

    // Never goes on on the thread that ends the wait: a command to the mount may take long.
    private async Task Beat(Run run)
    {
        var began = _time.GetTimestamp();
        await Task.Delay(_options.Beat, _time, run.Wake.Token)
            .ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);
        if (Since(began) is var took && took > run.LongestBeat) run.LongestBeat = took;
    }

    private void ThrowIfEnded(Run run)
    {
        lock (_gate)
        {
            if (run.Wanted != GymEnd.None) throw new RunEndedException(run.Wanted, run.WantedWhy);
        }
    }

    // Looks at the mount and ends the run for anything that is not as it should be. Without a watch the mount is to
    // stand where it is.
    private GymMountInfo Look(Run run, GymWatch? watch, long? sent)
    {
        ThrowIfEnded(run);
        var now = _time.GetTimestamp();
        var info = _mount.Info();
        if (info?.Volts is { } volts && !(run.Volts <= volts)) run.Volts = volts;
        if (info is not null && info.Age > run.Oldest) run.Oldest = info.Age;
        if (_mount.InForce() is { } options) run.Limits = GymLimits.From(options);
        watch ??= new GymWatch(new GymLeg(run.Stand, run.Stand, TimeSpan.Zero, run.Stops, run.Connection));
        var end = watch.Look(info, run.Limits, sent is { } since ? Since(since) : TimeSpan.Zero);
        if (end == GymEnd.Stale && Waits(run, now)) return info! with { Stale = true };
        if (end != GymEnd.None)
            throw new RunEndedException(end, info?.Fault is { } fault ? new GymReason("GymFault", fault) : null);
        run.StaleAt = null;
        lock (_gate)
        {
            if (run.Visible && Since(run.Heard) > _options.PageSilence) throw new RunEndedException(GymEnd.PageLost);
            if (now != run.SeenAt || run.Track.Count == 0)
            {
                run.Turned = new(run.Turned.Axis1Degrees + Math.Abs(info!.At.Axis1Degrees - run.At.Axis1Degrees),
                    run.Turned.Axis2Degrees + Math.Abs(info.At.Axis2Degrees - run.At.Axis2Degrees));
                (run.At, run.SeenAt) = (info.At, now);
                run.Track.Enqueue((now, info.At));
                while (run.Track.Count > 2 && _time.GetElapsedTime(run.Track.ElementAt(1).When, now) >= SpeedOver) run.Track.Dequeue();
                var (when, from) = run.Track.Peek();
                var seconds = _time.GetElapsedTime(when, now).TotalSeconds;
                run.Speed = seconds < Glimpse ? default : new((info.At.Axis1Degrees - from.Axis1Degrees) / seconds,
                    (info.At.Axis2Degrees - from.Axis2Degrees) / seconds);
                run.Fastest = new(Faster(run.Fastest.Axis1Degrees, run.Speed.Axis1Degrees),
                    Faster(run.Fastest.Axis2Degrees, run.Speed.Axis2Degrees));
                run.TestFastest = Fastest(run.TestFastest, run.Speed);
                // Not of the last test, before the next one has begun.
                if (_state.Live is not null) Live(run);
            }
            var at = (_time.GetUtcNow().UtcDateTime - run.Started).TotalSeconds;
            if (_trace.Count == 0 || at - _trace[^1].Seconds >= SampleEvery.TotalSeconds)
            {
                if (_trace.Count >= MostSamples) _trace.RemoveRange(0, _trace.Count - MostSamples + 1);
                _trace.Add(new(at, run.At.Axis1Degrees, run.At.Axis2Degrees, Math.Abs(run.Speed.Axis1Degrees),
                    Math.Abs(run.Speed.Axis2Degrees)));
            }
        }
        return info!;
    }

    // Whether a position that is too old is still waited for. Only the time in which the run itself went on counts: a
    // computer that is held up again between two looks has not shown that the mount is silent.
    private bool Waits(Run run, long now)
    {
        if (run.StaleAt is { } last)
        {
            var passed = _time.GetElapsedTime(last, now);
            run.Unseen += passed < 2 * _options.Beat ? passed : 2 * _options.Beat;
        }
        else
        {
            run.Unseen = TimeSpan.Zero;
            run.Waited++;
            Log(MonitorType.Warning, "Position too old|waiting");
        }
        run.StaleAt = now;
        return run.Unseen < _options.Unseen;
    }

    private static AxisPosition Fastest(AxisPosition a, AxisPosition b) =>
        new(Math.Max(Math.Abs(a.Axis1Degrees), Math.Abs(b.Axis1Degrees)), Math.Max(Math.Abs(a.Axis2Degrees), Math.Abs(b.Axis2Degrees)));

    private static double Faster(double a, double b) => Math.Abs(b) > Math.Abs(a) ? b : a;

    // ---- Small things ------------------------------------------------------------------------------------

    private GymWorld WorldOf(Run run) => new(run.Limits, run.Range, run.Area, run.Map, run.Origin, _options.Speeds)
    {
        Motors = run.Motors
    };

    private TimeSpan Since(long timestamp) => _time.GetElapsedTime(timestamp);

    private void Change(Func<GymState, GymState> change)
    {
        lock (_gate) _state = change(_state);
    }

    private void Step(Run run, IReadOnlyList<GymMove> moves, int index)
    {
        var (left, at) = (TimeSpan.Zero, run.Stand);
        for (var i = index; i < moves.Count; i++)
        {
            left += GymPlanner.TimeOf(_options.Speeds, moves[i], at);
            at = moves[i].To;
        }
        Change(s => s with { Move = index + 1, Moves = moves.Count, Left = left });
    }

    private static GymTestRecord Result(GymChoice choice, int loop, GymOutcome outcome, GymReason? why,
        IReadOnlyDictionary<string, double>? figures = null) =>
        new(choice, loop, outcome, why, figures ?? new Dictionary<string, double>());

    private void Add(Run run, GymTestRecord result)
    {
        lock (_gate)
        {
            run.Results.Add(result);
            _state = _state with { Results = [.. run.Results] };
        }
        Log(MonitorType.Information, $"Result|{result.Choice.Test}|{result.Loop}|{result.Outcome}|{result.Why?.Key}|"
            + string.Join(", ", result.Figures.Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Key} {f.Value}"))));
    }

    private static double Far(AxisPosition a, AxisPosition b) =>
        Math.Max(Math.Abs(a.Axis1Degrees - b.Axis1Degrees), Math.Abs(a.Axis2Degrees - b.Axis2Degrees));

    private static AxisPosition Less(AxisPosition at, AxisPosition origin) =>
        new(at.Axis1Degrees - origin.Axis1Degrees, at.Axis2Degrees - origin.Axis2Degrees);

    // What must be tried whether or not the mount can still be told anything.
    private void Tell(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Could not {what}: {e.Message}");
        }
    }

    private static T? Try<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Log(MonitorType type, string message) =>
        _monitor?.Log(MonitorDevice.Telescope, MonitorCategory.Mount, type, _slot, "Gym|" + message);
}
