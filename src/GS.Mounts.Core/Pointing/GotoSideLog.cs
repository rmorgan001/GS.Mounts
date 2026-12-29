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

/// <summary>
/// A GoTo or a flip, from its start to its end: what only the caller's thread knows, for the thread of the slew.
/// </summary>
/// <param name="Id">The slew's number.</param>
/// <param name="Caller">Who asked for it.</param>
/// <param name="Kind">A GoTo or a flip.</param>
/// <param name="Asked">The question asked of the same target just before, if one was.</param>
/// <param name="Limits">The guard and the limit as the slew began.</param>
/// <param name="KeepsSpiralSide">A point of the spiral, which keeps its side.</param>
internal sealed record SideRequest(
    long Id, string Caller, SideKind Kind, SideQuestion? Asked, SideLimits Limits, bool KeepsSpiralSide);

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

    /// <summary>A slew that chooses a side begins. Called on the thread of whoever asked for it.</summary>
    /// <param name="kind">A GoTo or a flip.</param>
    /// <param name="limits">The guard and the limit.</param>
    /// <param name="target">A GoTo's topocentric target; null for one that no question can have been asked of.</param>
    /// <param name="rule">How the caller wants the side chosen; null for the mount's setting.</param>
    public SideRequest Begin(
        SideKind kind, SideLimits limits, EquatorialCoordinates? target = null, GotoSide? rule = null) =>
        new(Interlocked.Increment(ref _lastId), Caller.Now, kind, target is { } sought ? LatestOf(sought) : null,
            limits, Caller.Now == Caller.Spiral && rule == GotoSide.KeepCurrent);

    /// <summary>Writes where a slew was sent and why.</summary>
    /// <param name="request">The slew.</param>
    /// <param name="choice">What was chosen, and from where and when.</param>
    /// <param name="target">Its topocentric target, if it is one on the sky.</param>
    /// <param name="siderealHours">Local sidereal time as it was chosen.</param>
    public void Sent(SideRequest request, SlewChoice choice, EquatorialCoordinates? target, double siderealHours) =>
        Decided(request.Id, request.Caller, request.Asked?.Id, request.Kind, choice.Decision, choice.From,
            target ?? geometry.ToEquatorial(geometry.MountToApp(choice.Decision.Target), siderealHours), siderealHours,
            request.Limits, request.KeepsSpiralSide ? "SpiralKeepSide" : "");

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

    // How far axis 2 is from pointing at the pole, whichever way it is counted.
    private double FromPole(AxisPosition mount) =>
        Math.Abs(Angles.Normalize360(geometry.MountToApp(mount).Axis2Degrees) % 180 - 90);

    // As the log's other lines name a side.
    private static string Name(PierSide side) => $"pier{side}";

    private static string Count(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Number(double? value) => value?.ToString("F4", CultureInfo.InvariantCulture) ?? "";

    private static string Axes(AxisPosition? at) => $"{Number(at?.Axis1Degrees)}|{Number(at?.Axis2Degrees)}";

    private string Place(AxisPosition? at) => $"{Axes(at)}|{(at is { } there ? Name(Side(there)) : "")}";
}
