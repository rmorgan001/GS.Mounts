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

/// <summary>The tests to listen to, and those of the motors and the small gears.</summary>
public static partial class GymPlanner
{
    // For how long each speed of the ladder is kept: the axis has to get there first, and then be seen for a while.
    private const double RungSeconds = 5;
    // And how far it turns at the most, in degrees: a run that a stop comes late to is not to be a long one as well.
    private const double LongestRung = 20, LongestStop = 10;
    // The slowest rung. A slower one would hardly move in that time.
    private const double SlowestRung = 0.1;
    // Whole turns of the worm at each place, and the places.
    private const int Turns = 2, Places = 5;
    // How far a reversal goes, and one of the starts and stops, which is 2 seconds at 1 degree a second.
    private const double Short = 2, Brisk = 1;
    // How often each stop is measured.
    private const int Stops = 3;
    // The bar counts as level up to here from it, and declination turns this far each way there.
    private const int NearlyLevel = 30, HeavySweep = 15;
    // The motors are to lift it at speed, and yet stop often enough to see what happens.
    private const double HeavyHop = 15;
    // A section is at least this long.
    private const int LeastSection = 2;

    private static GymReason? Motors(Route route, GymChoice choice)
    {
        var values = (choice.Values ?? GymValues.For(choice.Test)).Sane();
        var start = route.At;
        route.Travel(route.World.Origin);
        Axis[] axes = values.Axis is { } one ? [one] : [Axis.Axis1, Axis.Axis2];
        var why = choice.Test switch
        {
            GymTest.SlowCrawl => Section(route, axes, choice.Values is null, values, Within(route, values.Speed)),
            GymTest.OneSection => Section(route, axes, choice.Values is null, values, null),
            GymTest.HeavyLoad => HeavyLoad(route, values.Count),
            _ => axes.Select(axis => choice.Test switch
            {
                GymTest.WormTurns => WormTurns(route, axis, values.WormTeeth),
                GymTest.SpeedLadder => SpeedLadder(route, axis),
                GymTest.Reversals => Reversals(route, axis, values.Count),
                GymTest.StartsAndStops => StartsAndStops(route, axis, values.Count),
                GymTest.StoppingDistance => StoppingDistance(route, axis),
                _ => Endurance(route, axis, Within(route, values.Speed), values.Minutes * 60.0 / axes.Length)
            }).ToList().FirstOrDefault(reason => reason is not null)
        };
        if (why is not null) return why;
        if (route.LeftOut.Count > 0 && route.Moves.All(move => move.Rate is null))
            return NoRoomToRunOn(route.LeftOut.Min(left => left.Rate));
        route.Travel(start);
        return null;
    }

    private static double Within(Route route, double rate) => Math.Min(rate, route.World.Motors.Fastest);

    // How far an axis can go each way from the origin and have some degrees left, in whole degrees from there.
    private static (int Low, int High) Open(GymWorld world, GymArea? cleared, Axis axis, double left = 0)
    {
        var (origin, hop) = (world.Origin, world.Speeds.Gentle.Degrees);
        double Far(bool plus) => Turn(origin, Furthest(world, cleared, origin, RangeEnd(world, origin, axis, plus), hop));
        return ((int)Math.Ceiling(left - Far(false) - 1e-9), (int)Math.Floor(Far(true) - left + 1e-9));
    }

    private static void To(Route route, Axis axis, double degrees) => route.Go(Off(route, axis, degrees));

    private static void Steady(Route route, Axis axis, double degrees, double rate) => route.Steady(Off(route, axis, degrees), rate);

    private static AxisPosition Off(Route route, Axis axis, double degrees) =>
        With(route.World.Origin, axis, Along(route.World.Origin, axis) + degrees);

    /// <summary>
    /// A section of 20 degrees around a place, as far as it fits, in degrees from the origin; null if none does.
    /// </summary>
    /// <param name="world">What it is for. What is cleared is not looked at: that is checked before every run.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="degrees">The place, in mount angles.</param>
    public static (int From, int To)? SectionAround(GymWorld world, Axis axis, double degrees)
    {
        var (low, high) = Open(world, null, axis, GymSteady.Room(new GymValues().Speed));
        var middle = (int)Math.Round(degrees - Along(world.Origin, axis));
        var (from, to) = (Math.Max(low, middle - 10), Math.Min(high, middle + 10));
        return to - from >= LeastSection ? (from, to) : null;
    }

    // There and back over a part of each axis: without a stop at a rate or, without one, as often as asked. One that
    // nobody chose is as long as there is room for.
    private static GymReason? Section(Route route, Axis[] axes, bool usual, GymValues values, double? rate)
    {
        var world = route.World;
        var open = axes.Select(axis => Open(world, world.Cleared, axis, rate is { } r ? GymSteady.Room(r) : 0)).ToList();
        for (var i = 0; i < axes.Length; i++)
        {
            if (open[i].High - open[i].Low < LeastSection || open[i].Low > 0 || open[i].High < 0)
                return rate is { } fast ? NoRoomToRunOn(fast) : NoRoom(world, axes[i]);
        }
        var (low, high) = (open.Max(o => o.Low), open.Min(o => o.High));
        if (!usual && (values.To - values.From < LeastSection || values.From < low || values.To > high))
            return new GymReason("GymValueSection", low, high);
        for (var i = 0; i < axes.Length; i++)
        {
            var (from, to) = (Math.Max(values.From, open[i].Low), Math.Min(values.To, open[i].High));
            To(route, axes[i], from);
            for (var pass = 0; pass < (rate is null ? values.Count : 1); pass++)
            {
                foreach (var end in (int[])[to, from])
                {
                    if (rate is { } speed) Steady(route, axes[i], end, speed);
                    else To(route, axes[i], end);
                }
            }
            route.Go(world.Origin);
        }
        return null;
    }

    private static GymReason? WormTurns(Route route, Axis axis, int? teeth)
    {
        var world = route.World;
        if ((world.Motors.Worm(axis) ?? 360.0 / teeth) is not { } turn) return new GymReason("GymWormUnknown");
        var (way, (low, high)) = (Turns * turn, Open(world, world.Cleared, axis));
        var places = Math.Min(Places, (int)((high - low) / way));
        if (places < 1) return NoRoom(world, axis);
        for (var place = 0; place < places; place++)
        {
            var begin = places == 1 ? (low + high - way) / 2 : low + place * (high - low - way) / (places - 1);
            To(route, axis, begin);
            To(route, axis, begin + way);
            To(route, axis, begin);
        }
        route.Turns.Add((axis, 2 * Turns * places));
        route.Go(world.Origin);
        return null;
    }

    private static GymReason? SpeedLadder(Route route, Axis axis)
    {
        foreach (var rate in Rungs(route.World))
        {
            if (Stretch(route.World, axis, rate, Math.Min(LongestRung, rate * RungSeconds)) is not { } part)
            {
                route.LeftOut.Add((axis, rate));
                continue;
            }
            To(route, axis, part.From);
            Steady(route, axis, part.To, rate);
            Steady(route, axis, part.From, rate);
        }
        route.Go(route.World.Origin);
        return null;
    }

    private static IEnumerable<double> Rungs(GymWorld world) =>
        world.Motors.Rates.Where(rate => rate >= SlowestRung && rate <= world.Motors.Fastest).Distinct().Order();

    // A part of an axis of some length, as near to the origin as there is room to run on past both its ends.
    private static (double From, double To)? Stretch(GymWorld world, Axis axis, double rate, double length)
    {
        var (low, high) = Open(world, world.Cleared, axis, GymSteady.Room(rate));
        if (high - low < length) return null;
        var middle = Math.Clamp(0, low + length / 2, high - length / 2);
        return (middle - length / 2, middle + length / 2);
    }

    private static GymReason? Reversals(Route route, Axis axis, int count)
    {
        To(route, axis, Short / 2);
        for (var i = 0; i < count; i++) To(route, axis, i % 2 == 0 ? -Short / 2 : Short / 2);
        route.Go(route.World.Origin);
        return null;
    }

    // Several one way, each from rest, and then back.
    private static GymReason? StartsAndStops(Route route, Axis axis, int count)
    {
        var rate = Within(route, Brisk);
        var (low, high) = Open(route.World, route.World.Cleared, axis, GymSteady.Room(rate));
        (low, high) = (Math.Max(low, -5), Math.Min(high, 5));
        if (high - low < Short) return NoRoomToRunOn(rate);
        double at = low;
        To(route, axis, at);
        var way = Short;
        for (var i = 0; i < count; i++)
        {
            if (at + way > high || at + way < low) way = -way;
            at += way;
            Steady(route, axis, at, rate);
        }
        route.Go(route.World.Origin);
        return null;
    }

    private static GymReason? StoppingDistance(Route route, Axis axis)
    {
        var (world, rate) = (route.World, Within(route, Brisk));
        // Two seconds at speed, and the way it takes to get there.
        (double From, double To)? Room(double at) =>
            Stretch(world, axis, at, Math.Min(LongestStop, at * (2 + at / world.Speeds.Acceleration)));
        var rates = new List<double> { rate };
        if (Rungs(world).Where(r => r > rate).OrderDescending().Cast<double?>().FirstOrDefault(r => Room(r!.Value) is not null) is { } most)
            rates.Add(most);
        foreach (var at in rates)
        {
            if (Room(at) is not { } part)
            {
                route.LeftOut.Add((axis, at));
                continue;
            }
            To(route, axis, part.From);
            for (var i = 0; i < Stops; i++)
            {
                Steady(route, axis, part.To, at);
                Steady(route, axis, part.From, at);
            }
        }
        route.Go(world.Origin);
        return null;
    }

    // To and fro over the middle half of what is in reach, or as much of that as can be gone over twice in the time: only
    // a second round shows an axis that gets slower.
    private static GymReason? Endurance(Route route, Axis axis, double rate, double seconds)
    {
        var world = route.World;
        var (all, room) = (Open(world, world.Cleared, axis), Open(world, world.Cleared, axis, GymSteady.Room(rate)));
        var (low, high) = (Math.Max(all.Low / 2, room.Low), Math.Min(all.High / 2, room.High));
        if (high - low < LeastSection) return NoRoomToRunOn(rate);
        if (Math.Max(LeastSection, (int)(seconds * rate / 4)) is var most && high - low > most)
            (low, high) = (low + (high - low - most) / 2, low + (high - low - most) / 2 + most);
        To(route, axis, low);
        for (var i = 0; i < Math.Max(2, Math.Round(seconds * rate / (2.0 * (high - low)))); i++)
        {
            Steady(route, axis, high, rate);
            Steady(route, axis, low, rate);
        }
        route.Go(world.Origin);
        return null;
    }

    private static GymReason? HeavyLoad(Route route, int count)
    {
        var (world, origin) = (route.World, route.World.Origin);
        if (!world.Limits.IsGerman) return new GymReason("GymHeavyGermanOnly");
        var (low, high) = Open(world, world.Cleared, Axis.Axis1);
        var any = false;
        foreach (var level in (double[])[0, 180])
        {
            // As far as the range and the limits let it, and no further than level.
            var out1 = Math.Clamp(level - origin.Axis1Degrees, low, high);
            var middle = Off(route, Axis.Axis1, out1);
            if (Math.Abs(level - middle.Axis1Degrees) > NearlyLevel || out1 == 0) continue;
            any = true;
            route.Go(middle);
            AxisPosition End(int way) =>
                Furthest(world, world.Cleared, middle, With(middle, Axis.Axis2, middle.Axis2Degrees + way), world.Speeds.Gentle.Degrees);
            var (up, down) = (End(HeavySweep), End(-HeavySweep));
            for (var i = 0; i < count; i++)
            {
                route.Go(up, [middle]);
                route.Go(down, [middle]);
            }
            route.Go(middle);
            route.Go(origin);
        }
        return any ? null : new GymReason("GymHeavyNoRoom", 2 * (90 - NearlyLevel));
    }
}
