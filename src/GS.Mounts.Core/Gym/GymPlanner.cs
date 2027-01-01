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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Gym;

/// <summary>A question asked when a move has ended.</summary>
public enum GymAsk
{
    /// <summary>None.</summary>
    None,
    /// <summary>Whether the cables and the telescope are still clear.</summary>
    StillClear,
    /// <summary>Whether the tape marks at home line up.</summary>
    HomeMark
}

/// <summary>One move: a hop, or a leg of a fast sweep.</summary>
/// <param name="To">Where to, in mount angles.</param>
/// <param name="Way">The way of sweeping it is part of.</param>
/// <param name="AskThere">What is asked on arriving.</param>
public sealed record GymMove(AxisPosition To, GymWay Way, GymAsk AskThere = GymAsk.None);

/// <summary>A hop as it was measured.</summary>
/// <param name="Degrees">The longest it may be.</param>
/// <param name="Moving">How long one of that length moves.</param>
/// <param name="Pause">How long passes before the next begins.</param>
public sealed record GymHop(double Degrees, TimeSpan Moving, TimeSpan Pause);

/// <summary>How fast moves are, for the times shown. Another mount may take longer.</summary>
/// <param name="Gentle">The hops of a gentle sweep.</param>
/// <param name="CableCheck">Those of the cable check, and of whatever else clears a path.</param>
/// <param name="Fast">The mount's full speed, in degrees a second.</param>
/// <param name="Acceleration">How fast it gets there, in degrees a second each second.</param>
public sealed record GymSpeeds(GymHop Gentle, GymHop CableCheck, double Fast, double Acceleration)
{
    /// <summary>The hops as measured on an NEQ6 Pro on 2027-01-01, with a mount's own full speed.</summary>
    public static GymSpeeds Measured(double fast, double acceleration) => new(
        new GymHop(2.5, TimeSpan.FromSeconds(2.2), TimeSpan.FromSeconds(0.45)),
        new GymHop(0.45, TimeSpan.FromSeconds(0.85), TimeSpan.FromSeconds(0.35)), fast, acceleration);
}

/// <summary>What a run is planned in.</summary>
/// <param name="Limits">The limits.</param>
/// <param name="Range">The user's range, counted from the origin.</param>
/// <param name="Cleared">What the cable check cleared, counted likewise.</param>
/// <param name="Map">The gears as used so far.</param>
/// <param name="Origin">Where the range is counted from, in mount angles.</param>
/// <param name="Speeds">How fast moves are.</param>
public sealed record GymWorld(
    GymLimits Limits, GymRange Range, GymArea Cleared, GearMap Map, AxisPosition Origin, GymSpeeds Speeds);

/// <summary>Every move of a test.</summary>
/// <param name="Choice">The test.</param>
/// <param name="Moves">Its moves, in order. None if there is nothing to do, or it cannot run.</param>
/// <param name="Expected">About how long they take, without the questions.</param>
/// <param name="CannotRun">Why it cannot run, or null.</param>
public sealed record GymPlan(
    GymChoice Choice, IReadOnlyList<GymMove> Moves, TimeSpan Expected, GymReason? CannotRun);

/// <summary>
/// Works out the moves. Every test goes to the origin first and back to where it began at the end. Every hop is looked
/// at by <see cref="GymPath"/>, and a test with one that is refused does not run at all.
/// </summary>
public static class GymPlanner
{
    // The longest legs of a fast sweep. Shorter ones are for two axes at once, where a leg needs all the room between
    // its ends.
    private static readonly double[] FastLegs = [90, 45, 15, 5];

    // A question is asked at each new one of these, in degrees, past what needs none.
    private const int AskEvery = 15, AskFrom = 30;

    /// <summary>An angle of one axis at which the other is swept, and how far that one gets, in mount angles.</summary>
    internal readonly record struct Line(AxisPosition Middle, double Low, double High);

    /// <summary>Works out a test.</summary>
    /// <param name="choice">The test.</param>
    /// <param name="world">What it is planned in.</param>
    /// <param name="from">Where the mount stands, in mount angles.</param>
    public static GymPlan Plan(GymChoice choice, GymWorld world, AxisPosition from)
    {
        GymPlan Refused(GymReason reason) => new(choice, [], TimeSpan.Zero, reason);

        if (choice.Way == GymWay.Steady || choice.Test > GymTest.FillGaps) return Refused(new("GymNotYet"));
        if (!world.Range.Holds(world.Origin, from)) return Refused(new("GymOutsideRange"));
        if (world.Limits.Margin(from) < GymLimits.ToSpare - GymLimits.Tolerance) return Refused(new("GymTooNearLimit"));
        if (choice.Test != GymTest.CableCheck && !world.Cleared.IsClear(Offset(world, from)))
            return Refused(new("GymNoRoomCables"));

        var route = new Route(world, choice.Test == GymTest.CableCheck, choice.Way, from);
        var reason = choice.Test switch
        {
            GymTest.CableCheck => CableCheck(route),
            GymTest.HomeMark => HomeMark(route),
            GymTest.Axis1Sweep => Sweep(route, Axis.Axis1, choice.Passes),
            GymTest.Axis2Sweep => Sweep(route, Axis.Axis2, choice.Passes),
            GymTest.BothSweep => BothSweep(route, choice.Passes),
            _ => FillGaps(route, choice.TargetPercent)
        };
        if ((reason ?? route.Blocked) is { } why) return Refused(why);

        var (expected, at) = (TimeSpan.Zero, from);
        foreach (var move in route.Moves)
        {
            expected += TimeOf(world.Speeds, move.Way, at, move.To);
            at = move.To;
        }
        return new(choice, route.Moves, expected, null);
    }

    /// <summary>
    /// The way back to the origin for a mount that stands outside the range or near a limit: in the shortest hops, with a
    /// question every 15 degrees. Null if every way there is refused; none if it is there.
    /// </summary>
    public static IReadOnlyList<GymMove>? ToOrigin(GymWorld world, AxisPosition from)
    {
        var route = new Route(world, true, GymWay.Gentle, from);
        return route.Travel(world.Origin, AskEvery) ? route.Moves : null;
    }

    /// <summary>
    /// A gentle way from one place to another that keeps to what is clear, straight or by way of the origin. Null if
    /// there is none.
    /// </summary>
    public static IReadOnlyList<GymMove>? Between(GymWorld world, AxisPosition from, AxisPosition to)
    {
        var route = new Route(world, false, GymWay.Gentle, from);
        return route.Travel(to) || (route.Travel(world.Origin) && route.Travel(to)) ? route.Moves : null;
    }

    /// <summary>What to say of a move that was refused.</summary>
    /// <param name="answer">What the check of its path found.</param>
    /// <param name="from">Where it was to begin.</param>
    public static GymReason Reason(GymPathAnswer answer, AxisPosition from)
    {
        // Of the axis that the place refused is further along.
        var axis2 = answer.Where is { } at
                    && Math.Abs(at.Axis2Degrees - from.Axis2Degrees) > Math.Abs(at.Axis1Degrees - from.Axis1Degrees);
        return Why(answer, axis2 ? from.Axis2Degrees : from.Axis1Degrees);
    }

    /// <summary>About how long a move takes, with the pause after it.</summary>
    public static TimeSpan TimeOf(GymSpeeds speeds, GymWay way, AxisPosition from, AxisPosition to)
    {
        var degrees = Turn(from, to);
        if (degrees <= 0) return TimeSpan.Zero;
        if (way == GymWay.Fast)
        {
            var (fast, acceleration) = (speeds.Fast, speeds.Acceleration);
            // A short one slows down again before it gets to full speed.
            var seconds = degrees < fast * fast / acceleration
                ? 2 * Math.Sqrt(degrees / acceleration)
                : degrees / fast + fast / acceleration;
            return TimeSpan.FromSeconds(seconds) + speeds.Gentle.Pause;
        }
        var (small, large) = (speeds.CableCheck, speeds.Gentle);
        // Hops of these two lengths were measured. One between them is taken to lie between, and a shorter one speeds up
        // and slows down at the same rate.
        if (degrees <= small.Degrees) return small.Moving * Math.Sqrt(degrees / small.Degrees) + small.Pause;
        var share = (degrees - small.Degrees) / (large.Degrees - small.Degrees);
        return small.Moving + small.Pause + share * (large.Moving + large.Pause - small.Moving - small.Pause);
    }

    /// <summary>
    /// Where an axis is swept: with the other at the origin and, for axis 2 of a German mount, with the counterweight bar
    /// level on each side as well. Only those in reach, and with room to turn.
    /// </summary>
    internal static IReadOnlyList<Line> Lines(GymWorld world, Axis axis, GymArea? cleared)
    {
        var middles = new List<AxisPosition> { world.Origin };
        if (axis == Axis.Axis2 && world.Limits.IsGerman)
        {
            foreach (var level in (double[])[0, 180])
            {
                var middle = world.Origin with { Axis1Degrees = level };
                if (Math.Abs(level - world.Origin.Axis1Degrees) >= 1
                    && Walk(world, cleared, world.Origin, middle, world.Speeds.Gentle.Degrees) is not null
                    && Walk(world, cleared, middle, world.Origin, world.Speeds.Gentle.Degrees) is not null)
                    middles.Add(middle);
            }
        }
        return
        [
            .. from middle in middles
            let low = Furthest(world, cleared, middle, RangeEnd(world, middle, axis, false), world.Speeds.Gentle.Degrees)
            let high = Furthest(world, cleared, middle, RangeEnd(world, middle, axis, true), world.Speeds.Gentle.Degrees)
            where Turn(low, high) >= 1
            select new Line(middle, Along(low, axis), Along(high, axis))
        ];
    }

    // ---- The tests ---------------------------------------------------------------------------------------

    private static GymReason? CableCheck(Route route)
    {
        var (world, origin, hop) = (route.World, route.World.Origin, route.World.Speeds.CableCheck.Degrees);
        int Reach(AxisPosition middle, Axis axis, bool plus) => (int)Math.Round(
            Turn(middle, Furthest(world, null, middle, RangeEnd(world, middle, axis, plus), hop)));

        // Axis 1 from the origin outwards, first one way and then the other, as far as it goes.
        var places = new List<int> { 0 };
        foreach (var way in (int[])[1, -1])
        {
            var far = Reach(origin, Axis.Axis1, way > 0);
            for (var away = GymArea.SweepSpacing; away < far; away += GymArea.SweepSpacing) places.Add(way * away);
            if (far > 0) places.Add(way * far);
        }

        // At each, the part of axis 2 that is not clear yet.
        var sweeps = new List<(int Place, int Low, int High)>();
        foreach (var place in places)
        {
            var middle = At(world, place, 0);
            var (down, up) = (Reach(middle, Axis.Axis2, false), Reach(middle, Axis.Axis2, true));
            var open = Enumerable.Range(-down, down + up + 1)
                .Where(axis2 => !world.Cleared.IsClear(new(place, axis2))).ToList();
            if (open.Count > 0) sweeps.Add((place, open[0], open[^1]));
        }
        if (sweeps.Count == 0) return null;

        // How far out needs no question, for each way of each axis.
        int Asked(int axis1, int axis2)
        {
            var degrees = 0;
            while (degrees < GymRange.Widest
                   && world.Cleared.IsClear(new(axis1 * (degrees + 1), axis2 * (degrees + 1)))) degrees++;
            return Math.Max(degrees, AskFrom);
        }
        var asked = new Dictionary<(Axis, bool), int>
        {
            [(Axis.Axis1, false)] = Asked(-1, 0), [(Axis.Axis1, true)] = Asked(1, 0),
            [(Axis.Axis2, false)] = Asked(0, -1), [(Axis.Axis2, true)] = Asked(0, 1)
        };

        // Turns one axis, stopping to ask wherever it is further out than it has been.
        var (at1, at2) = (0, 0);
        void To(Axis axis, int to)
        {
            var (way, far, key) = (Math.Sign(to), Math.Abs(to), (axis, to > 0));
            void Go(int stop, GymAsk ask)
            {
                // Where a limit is in the way, by the angle of axis 2 that all the sweeps have.
                var middle = At(world, at1, 0);
                if (axis == Axis.Axis1) at1 = stop;
                else at2 = stop;
                route.Go(At(world, at1, at2), [middle, At(world, at1, 0)], ask);
            }
            if (far <= asked[key])
            {
                Go(to, GymAsk.None);
                return;
            }
            for (var stop = (asked[key] / AskEvery + 1) * AskEvery; stop < far; stop += AskEvery)
                Go(way * stop, GymAsk.StillClear);
            asked[key] = far;
            Go(to, GymAsk.StillClear);
        }

        // Where it stands may not have been looked at yet.
        var start = route.At;
        route.Travel(origin, world.Cleared.IsClear(Offset(world, start)) ? null : AskEvery);
        foreach (var (place, low, high) in sweeps)
        {
            // Back and forth: each begins at the end that is nearer to where the last one ended.
            if (place != at1)
            {
                if (Walk(world, null, route.At, At(world, place, at2), hop) is null)
                    To(Axis.Axis2, Math.Clamp(at2, low, high));
                To(Axis.Axis1, place);
            }
            var highFirst = Math.Abs(high - at2) <= Math.Abs(at2 - low);
            To(Axis.Axis2, highFirst ? high : low);
            To(Axis.Axis2, highFirst ? low : high);
        }
        // Back over what it has just been along, and not straight across.
        route.Go(At(world, at1, 0));
        route.Go(origin);
        route.Travel(start);
        return null;
    }

    private static GymReason? HomeMark(Route route)
    {
        var (start, home) = (route.At, route.World.Limits.Home);
        if (!route.Travel(home) && !(route.Travel(route.World.Origin) && route.Travel(home)))
            return new GymReason("GymHomeOutOfReach");
        route.Ask(GymAsk.HomeMark);
        if (!route.Travel(start)) route.Travel(route.World.Origin);
        route.Travel(start);
        return null;
    }

    private static GymReason? Sweep(Route route, Axis axis, int passes)
    {
        var world = route.World;
        var lines = Lines(world, axis, world.Cleared);
        if (lines.Count == 0) return NoRoom(world, axis);

        var start = route.At;
        route.Travel(world.Origin);
        foreach (var line in lines)
        {
            route.Go(line.Middle);
            for (var pass = 0; pass < Math.Max(1, passes); pass++)
            {
                route.Go(With(line.Middle, axis, line.High), [line.Middle]);
                route.Go(With(line.Middle, axis, line.Low), [line.Middle]);
            }
            route.Go(line.Middle);
        }
        route.Go(world.Origin);
        route.Travel(start);
        return null;
    }

    private static GymReason? BothSweep(Route route, int passes)
    {
        var (world, origin) = (route.World, route.World.Origin);
        var hop = world.Speeds.Gentle.Degrees;
        AxisPosition End(Axis axis, bool plus) =>
            Furthest(world, world.Cleared, origin, RangeEnd(world, origin, axis, plus), hop);
        var corners = new List<AxisPosition>();
        // Each after the one across from it.
        foreach (var (plus1, plus2) in ((bool, bool)[])[(true, true), (false, false), (true, false), (false, true)])
        {
            var corner = new AxisPosition(End(Axis.Axis1, plus1).Axis1Degrees, End(Axis.Axis2, plus2).Axis2Degrees);
            bool BothTurn(AxisPosition to) => Math.Abs(to.Axis1Degrees - origin.Axis1Degrees) >= 1
                                              && Math.Abs(to.Axis2Degrees - origin.Axis2Degrees) >= 1;
            if (!BothTurn(corner)) continue;
            corner = Furthest(world, world.Cleared, origin, corner, hop);
            if (BothTurn(corner)) corners.Add(corner);
        }
        if (corners.Count == 0)
            return NoRoom(world, Lines(world, Axis.Axis1, world.Cleared).Count == 0 ? Axis.Axis1 : Axis.Axis2);

        var start = route.At;
        route.Travel(origin);
        for (var pass = 0; pass < Math.Max(1, passes); pass++)
        {
            foreach (var corner in corners)
            {
                route.Go(corner);
                route.Go(origin);
            }
        }
        route.Travel(start);
        return null;
    }

    private static GymReason? FillGaps(Route route, int targetPercent)
    {
        var (world, origin, start) = (route.World, route.World.Origin, route.At);
        var map = world.Map.Copy();
        var room = false;
        var begun = false;
        foreach (var axis in (Axis[])[Axis.Axis1, Axis.Axis2])
        {
            var lines = Lines(world, axis, world.Cleared);
            room |= lines.Count > 0;
            var inReach = map.Figures(axis, world).DegreesInReach;
            var target = (int)Math.Ceiling(inReach * Math.Clamp(targetPercent, 0, 100) / 100.0);
            var middle = origin;
            while (map.Figures(axis, world).DegreesUsed is var used && used < target)
            {
                // The longest run that has not been used yet.
                var gaps = from line in lines
                    from gap in Unused(map, axis, line)
                    orderby gap.Last - gap.First descending
                    select (Line: line, gap.First, gap.Last);
                var widest = gaps.Cast<(Line Line, int First, int Last)?>().FirstOrDefault();
                if (widest is not { } next) break;

                if (!begun) route.Travel(origin);
                begun = true;
                var done = route.Moves.Count;
                var before = route.At;
                if (next.Line.Middle != middle)
                {
                    route.Go(middle);
                    route.Go(origin);
                    route.Go(next.Line.Middle);
                    middle = next.Line.Middle;
                }
                // In at the nearer end, and no further than is wanted.
                var (low, high) = (Math.Max(next.First, next.Line.Low), Math.Min(next.Last + 1, next.Line.High));
                var wanted = Math.Min(target - used, next.Last - next.First + 1);
                var at = Along(route.At, axis);
                var (near, far) = Math.Abs(at - low) <= Math.Abs(at - high)
                    ? (low, Math.Min(next.First + wanted, high))
                    : (high, Math.Max(next.Last + 1 - wanted, low));
                route.Go(With(middle, axis, near), [middle]);
                route.Go(With(middle, axis, far), [middle]);

                foreach (var move in route.Moves.Skip(done))
                {
                    map.Turned(Axis.Axis1, before.Axis1Degrees, move.To.Axis1Degrees);
                    map.Turned(Axis.Axis2, before.Axis2Degrees, move.To.Axis2Degrees);
                    before = move.To;
                }
                if (route.Blocked is not null || map.Figures(axis, world).DegreesUsed <= used) break;
            }
            if (!begun) continue;
            route.Go(middle);
            route.Go(origin);
        }
        if (!room) return NoRoom(world, Axis.Axis1);
        if (begun) route.Travel(start);
        return null;
    }

    private static IEnumerable<(int First, int Last)> Unused(GearMap map, Axis axis, Line line)
    {
        int? first = null;
        var last = 0;
        foreach (var part in GearMap.Passed(line.Low, line.High))
        {
            last = part;
            if (map.Times(axis, part) == 0)
            {
                first ??= part;
            }
            else if (first is { } begun)
            {
                yield return (begun, part - 1);
                first = null;
            }
        }
        if (first is { } open) yield return (open, last);
    }

    // ---- Where an axis can go ----------------------------------------------------------------------------

    // Why an axis cannot turn a degree either way from the origin. What the user can change soonest comes first.
    private static GymReason NoRoom(GymWorld world, Axis axis)
    {
        var at = Along(world.Origin, axis);
        var answers = from way in (int[])[-1, 1]
            let answer = GymPath.Check(
                world.Limits, world.Range, world.Cleared, world.Origin, world.Origin, With(world.Origin, axis, at + way))
            where answer.Why != GymRefusal.None
            orderby answer.Why == GymRefusal.NotCleared ? 0 : answer.Why == GymRefusal.OutsideRange ? 1 : 2, answer.Limit
            select answer;
        return Why(answers.FirstOrDefault(), at);
    }

    private static GymReason Why(GymPathAnswer? answer, double at) => answer switch
    {
        { Why: GymRefusal.Limit, Limit: { } limit } => new("GymNoRoom" + limit, Math.Round(at, 1)),
        { Why: GymRefusal.OutsideRange } => new("GymNoRoomRange", Math.Round(at, 1)),
        _ => new("GymNoRoomCables")
    };

    private static AxisPosition RangeEnd(GymWorld world, AxisPosition middle, Axis axis, bool plus)
    {
        var (range, origin) = (world.Range, Along(world.Origin, axis));
        var degrees = Math.Min(GymRange.Widest, (axis, plus) switch
        {
            (Axis.Axis1, false) => range.Axis1Minus,
            (Axis.Axis1, true) => range.Axis1Plus,
            (_, false) => range.Axis2Minus,
            _ => range.Axis2Plus
        });
        return With(middle, axis, plus ? origin + degrees : origin - degrees);
    }

    // The last place on the straight way to another, by whole degrees, that can be gone to and come back from in hops.
    private static AxisPosition Furthest(
        GymWorld world, GymArea? cleared, AxisPosition from, AxisPosition to, double hop)
    {
        if (from.Axis1Degrees == to.Axis1Degrees || from.Axis2Degrees == to.Axis2Degrees)
        {
            // One axis: the check of the whole way finds it, or very nearly.
            var answer = GymPath.Check(world.Limits, world.Range, cleared, world.Origin, from, to);
            if (answer.Why != GymRefusal.None)
            {
                if (answer.Reaches is not { } reaches) return from;
                to = With(from, from.Axis2Degrees == to.Axis2Degrees ? Axis.Axis1 : Axis.Axis2, reaches);
            }
        }
        var steps = (int)Math.Ceiling(Turn(from, to));
        for (var step = steps; step > 0; step--)
        {
            var place = step == steps ? to : Between(from, to, step, steps);
            if (Walk(world, cleared, from, place, hop) is not null && Walk(world, cleared, place, from, hop) is not null)
                return place;
        }
        return from;
    }

    // The places a straight way is cut at, the last its end; null if a part of it is refused.
    private static List<AxisPosition>? Walk(
        GymWorld world, GymArea? cleared, AxisPosition from, AxisPosition to, double longest)
    {
        // A hair over is not another hop.
        var hops = (int)Math.Ceiling(Turn(from, to) / longest - 1e-9);
        var places = new List<AxisPosition>();
        var at = from;
        for (var hop = 1; hop <= hops; hop++)
        {
            var next = hop == hops ? to : Between(from, to, hop, hops);
            if (GymPath.Check(world.Limits, world.Range, cleared, world.Origin, at, next).Why != GymRefusal.None)
                return null;
            places.Add(next);
            at = next;
        }
        return places;
    }

    // ---- Angles ------------------------------------------------------------------------------------------

    private static AxisPosition Between(AxisPosition from, AxisPosition to, int part, int parts) => new(
        from.Axis1Degrees + (to.Axis1Degrees - from.Axis1Degrees) * part / parts,
        from.Axis2Degrees + (to.Axis2Degrees - from.Axis2Degrees) * part / parts);

    private static double Turn(AxisPosition from, AxisPosition to) => Math.Max(
        Math.Abs(to.Axis1Degrees - from.Axis1Degrees), Math.Abs(to.Axis2Degrees - from.Axis2Degrees));

    private static double Along(AxisPosition at, Axis axis) => axis == Axis.Axis1 ? at.Axis1Degrees : at.Axis2Degrees;

    private static AxisPosition With(AxisPosition at, Axis axis, double degrees) =>
        axis == Axis.Axis1 ? at with { Axis1Degrees = degrees } : at with { Axis2Degrees = degrees };

    private static AxisPosition At(GymWorld world, int axis1, int axis2) =>
        new(world.Origin.Axis1Degrees + axis1, world.Origin.Axis2Degrees + axis2);

    private static AxisPosition Offset(GymWorld world, AxisPosition at) => new(
        at.Axis1Degrees - world.Origin.Axis1Degrees, at.Axis2Degrees - world.Origin.Axis2Degrees);

    // ---- The moves so far --------------------------------------------------------------------------------

    private sealed class Route(GymWorld world, bool clearing, GymWay way, AxisPosition from)
    {
        private readonly GymArea? _cleared = clearing ? null : world.Cleared;
        private readonly GymWay _way = clearing ? GymWay.Gentle : way;

        public GymWorld World => world;

        public List<GymMove> Moves { get; } = [];

        public AxisPosition At { get; private set; } = from;

        /// <summary>Why a move that had to be made was refused, or null.</summary>
        public GymReason? Blocked { get; private set; }

        /// <summary>Goes straight to a place or, if that is refused, by way of others.</summary>
        public void Go(AxisPosition to, AxisPosition[]? via = null, GymAsk ask = GymAsk.None)
        {
            if (Blocked is not null) return;
            if (!Through([to]) && !(via is not null && Through([.. via, to])))
            {
                Blocked = Why(GymPath.Check(world.Limits, world.Range, _cleared, world.Origin, At, to), At.Axis1Degrees);
                return;
            }
            if (ask != GymAsk.None) Ask(ask);
        }

        /// <summary>
        /// Goes to a place gently: straight or, if that is refused, with one axis after the other. Does nothing if
        /// every way is refused.
        /// </summary>
        /// <param name="to">The place.</param>
        /// <param name="askEvery">A question is asked each time this many degrees have been turned; null for none.</param>
        public bool Travel(AxisPosition to, int? askEvery = null)
        {
            foreach (var turns in (AxisPosition[][])
                     [[to], [At with { Axis1Degrees = to.Axis1Degrees }, to], [At with { Axis2Degrees = to.Axis2Degrees }, to]])
            {
                var moves = new List<GymMove>();
                var at = At;
                var good = true;
                foreach (var turn in turns)
                {
                    var stops = askEvery is { } every ? (int)Math.Ceiling(Turn(at, turn) / every - 1e-9) : 1;
                    var (begin, length) = (at, Turn(at, turn));
                    for (var stop = 1; good && stop <= stops; stop++)
                    {
                        var share = askEvery is { } degrees ? stop * degrees / length : 1;
                        var next = stop == stops
                            ? turn
                            : new AxisPosition(
                                begin.Axis1Degrees + (turn.Axis1Degrees - begin.Axis1Degrees) * share,
                                begin.Axis2Degrees + (turn.Axis2Degrees - begin.Axis2Degrees) * share);
                        if (Straight(at, next, GymWay.Gentle) is not { } leg)
                        {
                            good = false;
                            break;
                        }
                        moves.AddRange(leg.Places.Select(place => new GymMove(place, GymWay.Gentle)));
                        if (askEvery is not null && next != to && moves.Count > 0)
                            moves[^1] = moves[^1] with { AskThere = GymAsk.StillClear };
                        at = next;
                    }
                }
                if (!good) continue;
                Moves.AddRange(moves);
                At = to;
                return true;
            }
            return false;
        }

        /// <summary>Asks where the mount now is.</summary>
        public void Ask(GymAsk ask)
        {
            // It may not have had to move to be there.
            if (Moves.Count == 0) Moves.Add(new GymMove(At, GymWay.Gentle));
            Moves[^1] = Moves[^1] with { AskThere = ask };
        }

        // All of the way, or none of it.
        private bool Through(AxisPosition[] turns)
        {
            var (moves, at) = (new List<GymMove>(), At);
            foreach (var turn in turns)
            {
                if (Straight(at, turn, _way) is not { } leg) return false;
                moves.AddRange(leg.Places.Select(place => new GymMove(place, leg.Way)));
                at = turn;
            }
            Moves.AddRange(moves);
            At = at;
            return true;
        }

        private (List<AxisPosition> Places, GymWay Way)? Straight(AxisPosition start, AxisPosition to, GymWay by)
        {
            if (by == GymWay.Fast)
            {
                foreach (var leg in FastLegs)
                {
                    if (Walk(world, _cleared, start, to, leg) is { } legs) return (legs, GymWay.Fast);
                }
            }
            var hop = clearing ? world.Speeds.CableCheck.Degrees : world.Speeds.Gentle.Degrees;
            return Walk(world, _cleared, start, to, hop) is { } hops ? (hops, GymWay.Gentle) : null;
        }
    }
}
