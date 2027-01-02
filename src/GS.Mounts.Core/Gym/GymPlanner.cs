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
    /// <summary>Whether the tape marks at home line up.</summary>
    HomeMark
}

/// <summary>One move: a hop, or a leg of a fast sweep.</summary>
/// <param name="To">Where to, in mount angles.</param>
/// <param name="Way">The way of sweeping it is part of.</param>
/// <param name="AskThere">What is asked on arriving.</param>
/// <param name="Rate">
/// How fast, in degrees a second, for one that goes on until it is braked at its end; null for one that ends by itself.
/// </param>
public sealed record GymMove(AxisPosition To, GymWay Way, GymAsk AskThere = GymAsk.None, double? Rate = null);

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
    GymLimits Limits, GymRange Range, GymArea Cleared, GearMap Map, AxisPosition Origin, GymSpeeds Speeds)
{
    /// <summary>What the tests of the motors need to know.</summary>
    public GymMotors Motors { get; init; } = GymMotors.Usual;
}

/// <summary>Every move of a test.</summary>
/// <param name="Choice">The test.</param>
/// <param name="Moves">Its moves, in order. None if there is nothing to do, or it cannot run.</param>
/// <param name="Expected">About how long they take, without the questions.</param>
/// <param name="CannotRun">Why it cannot run, or null.</param>
/// <param name="LeftOut">The speeds of each axis that there is no room for; null for none.</param>
/// <param name="Turns">The whole turns that it makes of the worm of each axis; null if that is not what it does.</param>
public sealed record GymPlan(GymChoice Choice, IReadOnlyList<GymMove> Moves, TimeSpan Expected, GymReason? CannotRun,
    IReadOnlyList<(Axis Axis, double Rate)>? LeftOut = null, IReadOnlyList<(Axis Axis, int Turns)>? Turns = null);

/// <summary>
/// Works out the moves. Every test goes to the origin first and back to where it began at the end. Every hop is looked
/// at by <see cref="GymPath"/>, and a test with one that is refused does not run at all.
/// </summary>
public static partial class GymPlanner
{
    /// <summary>How long the cable check may be planned to take. The rest of 5 minutes is for a mount that is slower.</summary>
    public static readonly TimeSpan LongestCheck = TimeSpan.FromMinutes(4.5);

    /// <summary>
    /// What one loop of all the tests is meant to take, the cable check included: under 10 minutes. The tests go faster
    /// to keep to it, and take longer where that is not enough. None is left out for it.
    /// </summary>
    public static readonly TimeSpan MeantLoop = TimeSpan.FromMinutes(9.25);

    // How long a move may be at most, the longest first. One that is refused is tried as shorter ones: with two axes at
    // once a move needs all the room between its ends.
    private static readonly double[] Legs = [90, 45, 15, 10, 5];

    // How far apart the sweeps of the cable check may be, the best first.
    private static readonly int[] Spacings = [GymArea.SweepSpacing, 30, 45, 60, 90];

    /// <summary>An angle of one axis at which the other is swept, and how far that one gets, in mount angles.</summary>
    internal readonly record struct Line(AxisPosition Middle, double Low, double High);

    /// <summary>Works out a test.</summary>
    /// <param name="choice">The test.</param>
    /// <param name="world">What it is planned in.</param>
    /// <param name="from">Where the mount stands, in mount angles.</param>
    /// <param name="within">
    /// How long it is meant to take; null for any time. It then has as short hops as there is time for, and if that is
    /// not enough it goes to fewer places. One that takes longer even so is the quickest there is.
    /// </param>
    public static GymPlan Plan(GymChoice choice, GymWorld world, AxisPosition from, TimeSpan? within = null)
    {
        GymPlan Refused(GymReason reason) => new(choice, [], TimeSpan.Zero, reason);

        if (choice.Way == GymWay.Steady || choice.Test > GymTest.HeavyLoad) return Refused(new("GymNotYet"));
        if (!world.Range.Holds(world.Origin, from)) return Refused(new("GymOutsideRange"));
        if (world.Limits.Margin(from) < GymLimits.ToSpare - GymLimits.Tolerance) return Refused(new("GymTooNearLimit"));
        if (choice.Test != GymTest.CableCheck && !world.Cleared.IsClear(Offset(world, from)))
            return Refused(new("GymNoRoomCables"));

        (GymPlan Plan, Route Route) Make(int style, double? longest)
        {
            var route = new Route(world, choice.Test == GymTest.CableCheck, choice.Way, from, longest);
            var reason = choice.Test switch
            {
                GymTest.CableCheck => CableCheck(route, style),
                GymTest.HomeMark => HomeMark(route),
                GymTest.Axis1Sweep => Sweep(route, Axis.Axis1, choice.Passes, style > 0),
                GymTest.Axis2Sweep => Sweep(route, Axis.Axis2, choice.Passes, style > 0),
                GymTest.BothSweep => BothSweep(route, choice.Passes, style > 0),
                GymTest.FillGaps => FillGaps(route, choice.TargetPercent),
                _ => Motors(route, choice)
            };
            return ((reason ?? route.Blocked) is { } why
                ? Refused(why)
                : new(choice, route.Moves, Time(world.Speeds, from, route.Moves), null,
                    route.LeftOut.Count > 0 ? route.LeftOut : null, route.Turns.Count > 0 ? route.Turns : null), route);
        }

        // Those of the motors are as long as they have to be.
        if (!SharesTime(choice.Test)) return Make(0, choice.Test == GymTest.HeavyLoad ? HeavyHop : null).Plan;
        if (within is not { } most) return Make(0, null).Plan;

        var fastest = Legs[0];
        double[] hops = choice.Way == GymWay.Fast && choice.Test > GymTest.HomeMark ? [fastest]
            : choice.Test == GymTest.CableCheck ? [world.Speeds.CableCheck.Degrees, world.Speeds.Gentle.Degrees, .. Legs.Reverse()]
            : [world.Speeds.Gentle.Degrees, .. Legs.Reverse()];
        if (choice.Test == GymTest.FillGaps)
        {
            // As gently as there is time for, or else as fast as it can.
            GymPlan? plan = null;
            foreach (var hop in hops)
            {
                plan = Make(0, hop).Plan;
                if (plan.Expected <= most) break;
            }
            return plan!;
        }

        var styles = choice.Test switch
        {
            GymTest.CableCheck => Spacings.Length + Patterns.Length,
            GymTest.Axis2Sweep or GymTest.BothSweep => 2,
            _ => 1
        };
        var quick = new GymPlan?[styles];
        // First those that leave time to see what happens: a stop at least every 15 degrees.
        foreach (var least in (double[])[15, fastest])
        {
            for (var style = 0; style < styles; style++)
            {
                var plan = quick[style] ??= Make(style, fastest).Plan;
                if (plan.CannotRun is not null || plan.Moves.Count == 0) return plan;
                foreach (var hop in hops)
                {
                    if (hop > least && hop < fastest) continue;
                    if (hop > least) break;
                    if (Time(world.Speeds, from, plan.Moves, hop) > most) continue;
                    var made = Make(style, hop).Plan;
                    if (made.CannotRun is null && made.Expected <= most) return made;
                }
            }
        }
        return quick[^1]!;
    }

    /// <summary>A test goes faster, or to fewer places, to keep a loop within <see cref="MeantLoop"/>.</summary>
    /// <param name="test">Which.</param>
    public static bool SharesTime(GymTest test) => test <= GymTest.FillGaps;

    /// <summary>
    /// Works out a test as one of several that together are meant to take no longer than <see cref="MeantLoop"/>: each
    /// has an equal share of what is left, or as much more as it needs.
    /// </summary>
    /// <param name="choice">The test.</param>
    /// <param name="world">What it is planned in.</param>
    /// <param name="from">Where the mount stands, in mount angles.</param>
    /// <param name="used">How long the tests before it in the loop are expected to take.</param>
    /// <param name="left">How many tests that share the time there are still, with this one.</param>
    public static GymPlan PlanNext(GymChoice choice, GymWorld world, AxisPosition from, TimeSpan used, int left)
    {
        if (choice.Test == GymTest.CableCheck) return Plan(choice, world, from, LongestCheck);
        var rest = MeantLoop > used ? MeantLoop - used : TimeSpan.Zero;
        var share = rest / Math.Max(1, left);
        while (true)
        {
            var plan = Plan(choice, world, from, share);
            if (share >= rest || plan.Expected <= share) return plan;
            share = share * 1.25 < rest ? share * 1.25 : rest;
        }
    }

    // How long moves take, as they are or cut into hops of a length.
    private static TimeSpan Time(GymSpeeds speeds, AxisPosition from, IEnumerable<GymMove> moves, double? hop = null)
    {
        var (sum, at) = (TimeSpan.Zero, from);
        foreach (var move in moves)
        {
            if (move.Rate is not null)
            {
                sum += TimeOf(speeds, move, at);
                at = move.To;
                continue;
            }
            var parts = hop is { } longest ? Math.Max(1, (int)Math.Ceiling(Turn(at, move.To) / longest - 1e-9)) : 1;
            var way = hop is { } length ? WayOf(speeds, length) : move.Way;
            sum += parts * TimeOf(speeds, way, at, parts == 1 ? move.To : Between(at, move.To, 1, parts));
            at = move.To;
        }
        return sum;
    }

    // Hops that are longer than those of a gentle sweep get to the mount's full speed, or near it.
    private static GymWay WayOf(GymSpeeds speeds, double hop) =>
        hop > speeds.Gentle.Degrees ? GymWay.Fast : GymWay.Gentle;

    /// <summary>
    /// The way back to the origin, where every run starts, for a mount that stands anywhere else: in the hops of a gentle
    /// sweep. Null if every way there is refused; none if it is there.
    /// </summary>
    public static IReadOnlyList<GymMove>? ToOrigin(GymWorld world, AxisPosition from)
    {
        var route = new Route(world, true, GymWay.Gentle, from, world.Speeds.Gentle.Degrees);
        return route.Travel(world.Origin) ? route.Moves : null;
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

    /// <summary>What to say of a steady move that has no room to run on.</summary>
    /// <param name="rate">How fast it was to be.</param>
    public static GymReason NoRoomToRunOn(double rate) =>
        new("GymNoRoomToRunOn", rate, Math.Round(GymSteady.Room(rate), 1));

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
    public static TimeSpan TimeOf(GymSpeeds speeds, GymMove move, AxisPosition from) => move.Rate is { } rate
        ? TimeSpan.FromSeconds(Turn(from, move.To) / rate + rate / speeds.Acceleration) + speeds.Gentle.Pause
        : TimeOf(speeds, move.Way, from, move.To);

    /// <summary>About how long a move that ends by itself takes, with the pause after it.</summary>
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

    // The corners that the cable check goes round by, one after another, when there is no time for sweeps side by side:
    // all four, three that take in a sweep and a way across, and two across from each other.
    private static readonly (int Axis1, int Axis2)[][] Patterns =
        [[(1, 1), (1, -1), (-1, -1), (-1, 1)], [(1, 1), (1, -1), (-1, 1)], [(1, 1), (-1, -1)]];

    private static GymReason? CableCheck(Route route, int style)
    {
        var (world, origin, hop) = (route.World, route.World.Origin, route.World.Speeds.CableCheck.Degrees);
        int Reach(AxisPosition middle, Axis axis, bool plus) => (int)Math.Round(
            Turn(middle, Furthest(world, null, middle, RangeEnd(world, middle, axis, plus), hop)));

        var spacing = Spacings[Math.Min(style, Spacings.Length - 1)];
        // Axis 1 from the origin outwards, first one way and then the other, as far as it goes.
        var places = new List<int> { 0 };
        foreach (var way in (int[])[1, -1])
        {
            var far = Reach(origin, Axis.Axis1, way > 0);
            for (var away = spacing; away < far; away += spacing) places.Add(way * away);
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
        if (style >= Spacings.Length)
        {
            Round(Patterns[style - Spacings.Length]);
            return null;
        }

        var (at1, at2) = (0, 0);
        void To(Axis axis, int to)
        {
            // Where a limit is in the way, by the angle of axis 2 that all the sweeps have.
            var middle = At(world, at1, 0);
            if (axis == Axis.Axis1) at1 = to;
            else at2 = to;
            route.Go(At(world, at1, at2), [middle, At(world, at1, 0)]);
        }

        // Where it stands may not have been looked at yet.
        var start = route.At;
        route.Travel(origin);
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

        void Round((int Axis1, int Axis2)[] corners)
        {
            var goals = new List<(int Axis1, int Axis2)>();
            void Add(int axis1, int way)
            {
                var goal = (axis1, way * Reach(At(world, axis1, 0), Axis.Axis2, way > 0));
                if (goal != (0, 0) && !goals.Contains(goal)) goals.Add(goal);
            }
            foreach (var (way1, way2) in corners) Add(way1 * Reach(origin, Axis.Axis1, way1 > 0), way2);
            // A limit may leave axis 2 less room there than it has in the middle.
            foreach (var way in (int[])[1, -1])
            {
                if (goals.Select(g => way * g.Axis2).DefaultIfEmpty().Max() < Reach(origin, Axis.Axis2, way > 0)) Add(0, way);
            }

            var began = route.At;
            route.Travel(origin);
            var stands = 0;
            foreach (var (axis1, axis2) in goals)
            {
                route.Go(At(world, axis1, axis2), [At(world, stands, 0), At(world, axis1, 0)]);
                stands = axis1;
            }
            route.Go(origin, [At(world, stands, 0)]);
            route.Travel(began);
        }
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

    private static GymReason? Sweep(Route route, Axis axis, int passes, bool onlyMiddle)
    {
        var world = route.World;
        var lines = Lines(world, axis, world.Cleared);
        if (lines.Count == 0) return NoRoom(world, axis);

        var start = route.At;
        route.Travel(world.Origin);
        foreach (var line in onlyMiddle ? lines.Take(1) : lines)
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

    private static GymReason? BothSweep(Route route, int passes, bool onlyTwo)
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
            foreach (var corner in onlyTwo ? corners.Take(2) : corners)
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
                var (done, before) = (route.Moves.Count, route.At);
                // In at the nearer end, and no further than is wanted.
                var (low, high) = (Math.Max(next.First, next.Line.Low), Math.Min(next.Last + 1, next.Line.High));
                var wanted = Math.Min(target - used, next.Last - next.First + 1);
                if (next.Line.Middle != middle)
                {
                    route.Go(middle);
                    route.Go(origin);
                    route.Go(next.Line.Middle);
                    middle = next.Line.Middle;
                }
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

    private sealed class Route(GymWorld world, bool clearing, GymWay way, AxisPosition from, double? longest = null)
    {
        private readonly GymArea? _cleared = clearing ? null : world.Cleared;

        // The longest hop; where there is time for any, those of its way.
        private readonly double _hop = longest ?? (clearing ? world.Speeds.CableCheck.Degrees
            : way == GymWay.Fast ? Legs[0] : world.Speeds.Gentle.Degrees);

        // On its way to the origin and back it turns no faster than a gentle sweep, unless there is no time for that.
        private readonly double _travel = longest ?? (clearing ? world.Speeds.CableCheck.Degrees : world.Speeds.Gentle.Degrees);

        public GymWorld World => world;

        public List<GymMove> Moves { get; } = [];

        public AxisPosition At { get; private set; } = from;

        /// <summary>The speeds that there is no room for.</summary>
        public List<(Axis Axis, double Rate)> LeftOut { get; } = [];

        /// <summary>The whole turns of the worm of each axis.</summary>
        public List<(Axis Axis, int Turns)> Turns { get; } = [];

        /// <summary>Why a move that had to be made was refused, or null.</summary>
        public GymReason? Blocked { get; private set; }

        /// <summary>Goes straight to a place or, if that is refused, by way of others.</summary>
        public void Go(AxisPosition to, AxisPosition[]? via = null)
        {
            if (Blocked is not null) return;
            if (!Through([to]) && !(via is not null && Through([.. via, to])))
            {
                Blocked = Why(GymPath.Check(world.Limits, world.Range, _cleared, world.Origin, At, to), At.Axis1Degrees);
                return;
            }
        }

        /// <summary>Turns one axis to a place at a rate, if there is room to run on past it.</summary>
        public void Steady(AxisPosition to, double rate)
        {
            if (Blocked is not null) return;
            var furthest = GymSteady.Furthest(At, to, rate);
            if (GymPath.Check(world.Limits, world.Range, _cleared, world.Origin, At, furthest).Why != GymRefusal.None)
            {
                Blocked = NoRoomToRunOn(rate);
                return;
            }
            Moves.Add(new GymMove(to, GymWay.Steady, Rate: rate));
            At = to;
        }

        /// <summary>
        /// Goes to a place gently: straight or, if that is refused, with one axis after the other. Does nothing if
        /// every way is refused.
        /// </summary>
        /// <param name="to">The place.</param>
        public bool Travel(AxisPosition to)
        {
            foreach (var turns in (AxisPosition[][])
                     [[to], [At with { Axis1Degrees = to.Axis1Degrees }, to], [At with { Axis2Degrees = to.Axis2Degrees }, to]])
            {
                var moves = new List<GymMove>();
                var at = At;
                var good = true;
                foreach (var turn in turns)
                {
                    if (Straight(at, turn, _travel) is not { } leg)
                    {
                        good = false;
                        break;
                    }
                    moves.AddRange(leg.Places.Select(place => new GymMove(place, leg.Way)));
                    at = turn;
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
                if (Straight(at, turn, _hop) is not { } leg) return false;
                moves.AddRange(leg.Places.Select(place => new GymMove(place, leg.Way)));
                at = turn;
            }
            Moves.AddRange(moves);
            At = at;
            return true;
        }

        private (List<AxisPosition> Places, GymWay Way)? Straight(AxisPosition start, AxisPosition to, double longest)
        {
            foreach (var leg in Legs.Where(leg => leg <= longest))
            {
                if (Walk(world, _cleared, start, to, leg) is { } legs) return (legs, GymWay.Fast);
            }
            var hop = clearing && longest < world.Speeds.Gentle.Degrees ? longest : world.Speeds.Gentle.Degrees;
            return Walk(world, _cleared, start, to, hop) is { } hops ? (hops, GymWay.Gentle) : null;
        }
    }
}
