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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>What a side of the pier was chosen for.</summary>
internal enum SideKind
{
    GoTo,
    Question,
    Flip
}

/// <summary>What the log says of the guard and of the way to the meridian limit, as they stood for a choice.</summary>
/// <param name="Guarded">The choice was made with a guard.</param>
/// <param name="LimitActs">Something is done at the meridian limit, so that a guard could act.</param>
/// <param name="AllowanceDegrees">How far past the western hour angle limit tracking is allowed.</param>
/// <param name="DegreesPerMinute">The speed of tracking at the rate selected.</param>
internal readonly record struct SideLimits(
    bool Guarded, bool LimitActs, double AllowanceDegrees, double DegreesPerMinute);

/// <summary>A question already written, and its answer.</summary>
internal sealed record SideQuestion(long Id, PierSide Said, SideReason Why);

/// <summary>What came of a write of the side of the pier.</summary>
internal enum FlipAnswer
{
    Flip,
    NoChange,
    Refused
}

/// <summary>How a flip ended.</summary>
internal enum FlipEnd
{
    Completed,
    /// <summary>Stopped by a command, or by another that took its place.</summary>
    Aborted,
    /// <summary>Stopped at a limit.</summary>
    Limit,
    Fault
}

/// <summary>
/// A GoTo or a flip, from its start to its end: what only the caller's thread knows, for the thread of the slew.
/// </summary>
/// <param name="Id">The slew's number.</param>
/// <param name="Caller">Who asked for it.</param>
/// <param name="Kind">A GoTo or a flip.</param>
/// <param name="Asked">The question asked of the same target just before, if one was.</param>
/// <param name="Limits">The guard and the limit as the slew began.</param>
/// <param name="KeepsSpiralSide">A point of the spiral, which keeps its side.</param>
/// <param name="From">For a flip, the mount angles as it was asked for; null if they are not known.</param>
internal sealed record SideRequest(
    long Id, string Caller, SideKind Kind, SideQuestion? Asked, SideLimits Limits, bool KeepsSpiralSide,
    AxisPosition? From)
{
    private int _over;

    /// <summary>True the first time it is asked: a flip has one end, whoever tells of it first.</summary>
    public bool EndsNow() => Interlocked.Exchange(ref _over, 1) == 0;
}

/// <summary>
/// The log's lines on the side of the pier: which was chosen, why, and who asked (docs/specs/goto-side.md, Logging).
/// It chooses nothing: it is given what was chosen.
/// </summary>
/// <param name="geometry">Axis geometry.</param>
/// <param name="time">The layer's clock.</param>
/// <param name="note">Writes a line: its name, its fields and how much it matters.</param>
internal sealed class GotoSideLog(
    AxisGeometry geometry, TimeProvider time, Action<string, string, NoteLevel> note)
{
    /// <summary>How many questions are remembered: enough for a few programs, each with several targets.</summary>
    internal const int Remembered = 32;

    // A question is written again after this time, and a GoTo names one no older.
    private static readonly TimeSpan Lasts = TimeSpan.FromMinutes(1);
    /// <summary>
    /// A stage of the way to the meridian limit is passed anew by a mount that has been this far above it, or a
    /// correction of a few seconds of arc would write it again; and by one that a GoTo or a flip has brought there.
    /// </summary>
    internal const double AboveMinutes = 0.5;
    // One minute of arc: two targets nearer than this are the same.
    private const double SameTargetDegrees = 1.0 / 60;

    private sealed class Asking(string caller, EquatorialCoordinates target, SideQuestion question, long at)
    {
        public string Caller { get; } = caller;
        public EquatorialCoordinates Target { get; } = target;
        public SideQuestion Question { get; } = question;
        public long Written { get; } = at;
        public long LastAsked { get; set; } = at;

        public bool IsOf(EquatorialCoordinates other) =>
            SpiralSearch.Separation(Target, other) <= SameTargetDegrees;
    }

    private readonly Lock _gate = new();
    private readonly List<Asking> _asked = [];
    // One count for slews and questions.
    private long _lastId;
    // The minutes of the last stage passed on the way to the meridian limit; none is above every stage.
    private double _stage = double.PositiveInfinity;
    // Who asked for the last GoTo, flip or sync; empty if there has been none.
    private volatile string _lastMover = "";

    /// <summary>A slew that chooses a side begins. Called on the thread of whoever asked for it.</summary>
    /// <param name="kind">A GoTo or a flip.</param>
    /// <param name="limits">The guard and the limit.</param>
    /// <param name="target">A GoTo's topocentric target; null for one that no question can have been asked of.</param>
    /// <param name="rule">How the caller wants the side chosen; null for the mount's setting.</param>
    /// <param name="from">For a flip, the mount angles now, if they are known.</param>
    public SideRequest Begin(
        SideKind kind, SideLimits limits, EquatorialCoordinates? target = null, GotoSide? rule = null,
        AxisPosition? from = null) =>
        new(Interlocked.Increment(ref _lastId), Caller.Now, kind, target is { } sought ? LatestOf(sought) : null,
            limits, Caller.Now == Caller.Spiral && rule == GotoSide.KeepCurrent, from);

    /// <summary>Writes where a slew was sent and why.</summary>
    /// <param name="request">The slew.</param>
    /// <param name="choice">What was chosen, and from where and when.</param>
    /// <param name="target">Its topocentric target, if it is one on the sky.</param>
    /// <param name="siderealHours">Local sidereal time as it was chosen.</param>
    public void Sent(SideRequest request, SlewChoice choice, EquatorialCoordinates? target, double siderealHours)
    {
        _lastMover = request.Caller;
        Decided(request.Id, request.Caller, request.Asked?.Id, request.Kind, choice.Decision, choice.From,
            target ?? geometry.ToEquatorial(geometry.MountToApp(choice.Decision.Target), siderealHours), siderealHours,
            request.Limits, request.KeepsSpiralSide ? "SpiralKeepSide" : "");
    }

    /// <summary>Writes a warning if a slew has ended on another side than the question it names was told.</summary>
    /// <param name="request">The slew.</param>
    /// <param name="why">The reason for the side it was sent to.</param>
    /// <param name="at">The mount angles it ended at.</param>
    /// <param name="precisionDegrees">How near to its target axis 2 has arrived.</param>
    public void Ended(SideRequest request, SideReason why, AxisPosition at, double precisionDegrees)
    {
        if (request.Asked is not { } asked) return;
        var side = Side(at);
        // The side turns at the pole, and a slew to it may land a hair to either side: that is no change of side.
        if (side == asked.Said || FromPole(at) <= precisionDegrees) return;
        Write("GotoSideMismatch", NoteLevel.Warning,
            "Id", Count(request.Id), "Asked", Count(asked.Id), "Said", Name(asked.Said), "SaidWhy", $"{asked.Why}",
            "Ended", Name(side), "EndedWhy", $"{why}");
    }

    /// <summary>
    /// Writes a question about the side a slew would end on, unless the same caller had the same answer for the same
    /// target written less than a minute ago.
    /// </summary>
    /// <param name="target">The topocentric target asked of.</param>
    /// <param name="decision">The choice the answer was given from.</param>
    /// <param name="from">The mount angles it was made from.</param>
    /// <param name="siderealHours">Local sidereal time then.</param>
    /// <param name="limits">The guard and the limit.</param>
    public void Question(
        EquatorialCoordinates target, SideDecision decision, AxisPosition from, double siderealHours, SideLimits limits)
    {
        var caller = Caller.Now;
        var said = Side(decision.Target);
        SideQuestion question;
        lock (_gate)
        {
            var now = time.GetTimestamp();
            var before = _asked.Find(asking => asking.Caller == caller && asking.IsOf(target));
            if (before is not null)
            {
                if (before.Question.Said == said && before.Question.Why == decision.Reason && IsRecent(before.Written))
                {
                    before.LastAsked = now;
                    return;
                }
                _asked.Remove(before);
            }
            if (_asked.Count == Remembered) _asked.Remove(_asked.MinBy(asking => asking.LastAsked)!);
            question = new SideQuestion(Interlocked.Increment(ref _lastId), said, decision.Reason);
            _asked.Add(new Asking(caller, target, question, now));
        }
        Decided(question.Id, caller, null, SideKind.Question, decision, from, target, siderealHours, limits, "");
    }

    /// <summary>Writes a write of the side of the pier and what came of it.</summary>
    /// <param name="request">The flip, whether or not it is made.</param>
    /// <param name="asked">The side asked for.</param>
    /// <param name="answer">What came of it.</param>
    /// <param name="why">Why it was refused.</param>
    public void Requested(SideRequest request, PierSide asked, FlipAnswer answer, string why = "")
    {
        var from = request.From;
        double? hourAngle = from is { } at ? HourAngle(at) : null;
        Write("SideOfPierRequest", NoteLevel.Information,
            "Id", Count(request.Id), "Caller", request.Caller, "Asked", Name(asked), "Side", Name(from),
            "HA", Number(hourAngle),
            "InFlipLimits", from is { } here ? $"{geometry.IsWithinFlipLimits(here)}" : "",
            "InAllowance",
            from is { } there ? $"{geometry.IsPastWestLimitWithin(there, request.Limits.AllowanceDegrees)}" : "",
            "Result", $"{answer}", "Why", Words(why));
    }

    /// <summary>Writes how a flip ended. Only the first end told of is written.</summary>
    /// <param name="request">The flip.</param>
    /// <param name="how">How it ended.</param>
    /// <param name="at">The mount angles it ended at, or null if they are not known.</param>
    /// <param name="took">How long it was under way.</param>
    public void FlipEnded(SideRequest request, FlipEnd how, AxisPosition? at, TimeSpan took)
    {
        if (!request.EndsNow()) return;
        Write("SideOfPierResult", how == FlipEnd.Completed ? NoteLevel.Information : NoteLevel.Warning,
            "Id", Count(request.Id), "From", Name(request.From), "To", Name(at), "Seconds", Number(took.TotalSeconds),
            "Ended", $"{how}".ToLowerInvariant());
    }

    /// <summary>Writes a sync: the side it kept and how far it moved each axis.</summary>
    /// <param name="from">The mount angles as it arrived.</param>
    /// <param name="to">Those the counters were set to.</param>
    public void Synced(AxisPosition from, AxisPosition to)
    {
        _lastMover = Caller.Now;
        Write("SyncSide", NoteLevel.Information,
            "Before", Name(from), "Kept", Name(to),
            "Axis1", Number(Angles.Normalize180(to.Axis1Degrees - from.Axis1Degrees)),
            "Axis2", Number(Angles.Normalize180(to.Axis2Degrees - from.Axis2Degrees)));
    }

    /// <summary>Writes that the mount was seen on another side than before. An altazimuth mount has none.</summary>
    /// <param name="before">The side it was last seen on.</param>
    /// <param name="at">The mount angles now.</param>
    /// <param name="slewing">A slew or a move is under way.</param>
    /// <param name="slew">The number of the GoTo or flip under way, if one is.</param>
    public void Changed(PierSide before, AxisPosition at, bool slewing, long? slew)
    {
        var side = Side(at);
        if (side == PierSide.Unknown) return;
        Write("SideOfPierChanged", NoteLevel.Information,
            "From", Name(before), "To", Name(side), "Axis2", Number(at.Axis2Degrees), "Slewing", $"{slewing}",
            "Slew", Count(slew));
    }

    /// <summary>
    /// A GoTo or a flip has got there: the stage it ends in is told of, whatever was passed before. Called with the
    /// layer's lock held.
    /// </summary>
    public void Arrived() => _stage = double.PositiveInfinity;

    /// <summary>
    /// The minutes a tracking mount has left before the meridian limit, 0 once there; null where none acts or for a
    /// mount that is not German.
    /// </summary>
    /// <param name="at">The mount angles.</param>
    /// <param name="limits">The allowance and the speed of tracking.</param>
    public double? MinutesLeft(AxisPosition at, SideLimits limits) =>
        geometry.Options.Mode == AlignmentMode.GermanPolar && limits.LimitActs && limits.DegreesPerMinute > 0
            ? Math.Max(0, geometry.DegreesAheadToHourAngleLimit(at.Axis1Degrees, limits.AllowanceDegrees)
                          / limits.DegreesPerMinute)
            : null;

    /// <summary>Writes that the meridian limit is near and that nothing has asked for a flip.</summary>
    /// <param name="at">The mount angles.</param>
    /// <param name="minutes">The minutes left.</param>
    public void FlipOverdue(AxisPosition at, double minutes) =>
        // Last, as a caller's name may hold the mark between fields.
        Write("FlipOverdue", NoteLevel.Warning,
            "Minutes", Number(minutes), "HA", Number(HourAngle(at)), "Side", Name(Side(at)), "LastMover", _lastMover);

    /// <summary>
    /// Writes the minutes left before the meridian limit as a mount tracking by itself passes a stage: the margin, five
    /// minutes, and the limit. Past two at once only the nearer to the limit is written. Called at every look at the
    /// limits, with the layer's lock held.
    /// </summary>
    /// <param name="at">The mount angles.</param>
    /// <param name="limits">The allowance and the speed of tracking.</param>
    /// <param name="marginMinutes">The margin; 0 for none.</param>
    /// <param name="action">What is done at the limit.</param>
    /// <param name="stopped">The limit has just stopped the mount here.</param>
    public void Headroom(AxisPosition at, SideLimits limits, double marginMinutes, LimitAction action, bool stopped)
    {
        if (MinutesLeft(at, limits) is not { } minutes) return;
        // The nearest to the limit that the mount is short of, or else none.
        double Stage(double left) => stopped ? 0
            : Math.Min(left < marginMinutes ? marginMinutes : double.PositiveInfinity,
                left < 5 ? 5 : double.PositiveInfinity);
        // Gone back above the last one, as by a sync: it can be passed again, but not those still behind.
        if (minutes >= _stage + AboveMinutes) _stage = Stage(minutes - AboveMinutes);
        var stage = Stage(minutes);
        if (stage >= _stage) return;
        _stage = stage;
        Write("MeridianHeadroom", stopped ? NoteLevel.Warning : NoteLevel.Information,
            "Minutes", Number(minutes), "Stage", stopped ? "Limit" : stage == marginMinutes ? "Margin" : "FiveMinutes",
            "Action", $"{action}");
    }

    /// <summary>Writes the settings that the side is chosen by, and those of the limit it is guarded from.</summary>
    /// <param name="options">The options in use.</param>
    /// <param name="parkName">The name of the park position selected; null for the built-in one.</param>
    public void Settings(PointingOptions options, string? parkName)
    {
        var chosen = options.Geometry;
        Write("GotoSideSettings", NoteLevel.Information,
            "Option", $"{chosen.GotoSideNearMeridian}", "Keep", Number(chosen.KeepSideMaxMoveDegrees),
            "Margin", Number(options.TrackingLimitMarginMinutes),
            "East", Number(chosen.HourAngleLimitEastDegrees), "West", Number(chosen.HourAngleLimitWestDegrees),
            "TrackingLimit", Number(options.TrackingLimitDegrees), "LimitsOn", $"{options.LimitsOn}",
            "Meridian", $"{options.MeridianAction}", "MeridianPark", Words(options.MeridianPark?.Name ?? BuiltInPark),
            "Latitude", Number(chosen.LatitudeDegrees), "Park", Words(parkName ?? BuiltInPark),
            "ParkSide", Name(options.ParkPosition));
    }

    /// <summary>Marks where a meridian test of the Simulator begins, so that its log is easy to find.</summary>
    /// <param name="parkWest">It starts at the park on the west side of the pier, and not the east.</param>
    /// <param name="minutesEast">How many minutes east of the meridian its target is.</param>
    /// <param name="target">The topocentric target, as the line of a GoTo to it has it.</param>
    public void MeridianTest(bool parkWest, int minutesEast, EquatorialCoordinates target) =>
        Write("MeridianTest", NoteLevel.Information,
            "Park", parkWest ? "West" : "East", "MinutesEast", Count(minutesEast),
            "RA", Number(target.RightAscensionHours), "Dec", Number(target.DeclinationDegrees));

    // The park position that has no saved name.
    private const string BuiltInPark = "Default";

    // The last question asked of a target within the minute, whoever asked it: one program may ask and another slew.
    private SideQuestion? LatestOf(EquatorialCoordinates target)
    {
        lock (_gate)
        {
            return _asked.Where(asking => IsRecent(asking.LastAsked) && asking.IsOf(target))
                .MaxBy(asking => asking.LastAsked)?.Question;
        }
    }

    private bool IsRecent(long since) => time.GetElapsedTime(since) < Lasts;

    private void Decided(
        long id, string caller, long? asked, SideKind kind, SideDecision decision, AxisPosition from,
        EquatorialCoordinates target, double siderealHours, SideLimits limits, string flags)
    {
        var german = geometry.Options.Mode == AlignmentMode.GermanPolar;
        var app = geometry.MountToApp(from);
        var (normal, other) = (decision.NormalSide, decision.OtherSide);
        var hourAngle = SiderealTime.HourAngleHours(siderealHours, target.RightAscensionHours);
        // No other mount has a western limit to track to.
        var guard = !german ? "Off"
            : limits.Guarded ? decision.Guarded ? "Used" : "On"
            : limits.LimitActs ? "Off" : "Inactive";
        // By the allowance in force and not the guard's, which is none where there is no guard: so the minutes are
        // always those of the limit gauge.
        double? Ahead(AxisPosition? at) => german && at is { } there && limits.DegreesPerMinute > 0
            ? geometry.DegreesAheadToHourAngleLimit(there.Axis1Degrees, limits.AllowanceDegrees)
              / limits.DegreesPerMinute
            : null;
        double? Move(AxisPosition? to) => to is { } there ? Math.Abs(there.Axis1Degrees - from.Axis1Degrees) : null;

        Write("GotoSideDecision", NoteLevel.Information,
            "Id", Count(id), "Caller", caller, "Asked", Count(asked), "Kind", $"{kind}",
            "RA", Number(target.RightAscensionHours), "Dec", Number(target.DeclinationDegrees), "HA", Number(hourAngle),
            "Mount", Axes(from), "App", Axes(app), "Side", Name(Side(from)),
            "Normal", Place(normal), "Other", Place(other),
            "MoveNormal", Number(Move(normal)), "MoveOther", Number(Move(other)),
            "Sky", Number(decision.SkyMoveDegrees), "Small", $"{decision.SmallMove}", "Pole", $"{decision.PoleRule}",
            "AheadNormal", Number(Ahead(normal)), "AheadOther", Number(Ahead(other)), "Guard", guard,
            "Chosen", Name(Side(decision.Target)), "Reason", $"{decision.Reason}", "Flags", flags);
    }

    // Labels and values in turn, with every number already written the same whatever this computer's region.
    private void Write(string method, NoteLevel level, params string[] fields) =>
        note(method, string.Join('|', fields), level);

    // As DestinationSideOfPier answers: an altazimuth mount has no side of the pier.
    private PierSide Side(AxisPosition mount) => geometry.Options.Mode == AlignmentMode.AltAz
        ? PierSide.Unknown
        : geometry.SideOfPier(geometry.MountToApp(mount));

    // Hours, west positive. With no sidereal time, the right ascension is the hour angle backwards.
    private double HourAngle(AxisPosition mount) =>
        Angles.Normalize12(-geometry.ToEquatorial(geometry.MountToApp(mount), 0).RightAscensionHours);

    // How far axis 2 is from pointing at the pole, whichever way it is counted.
    private double FromPole(AxisPosition mount) =>
        Math.Abs(Angles.Normalize360(geometry.MountToApp(mount).Axis2Degrees) % 180 - 90);

    // As the log's other lines name a side.
    private static string Name(PierSide side) => $"pier{side}";

    private string Name(AxisPosition? at) => at is { } there ? Name(Side(there)) : "";

    // Words not of this class, as a name that a user gave, on one line and with nothing that would end a field.
    private static string Words(string text) => text.ReplaceLineEndings(" ").Replace('|', '/');

    private static string Count(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Number(double? value) => value?.ToString("F4", CultureInfo.InvariantCulture) ?? "";

    private static string Axes(AxisPosition? at) => $"{Number(at?.Axis1Degrees)}|{Number(at?.Axis2Degrees)}";

    private string Place(AxisPosition? at) => $"{Axes(at)}|{Name(at)}";
}
