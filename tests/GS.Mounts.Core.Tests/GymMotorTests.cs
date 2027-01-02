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
using GS.Mounts.Core.Gym;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>The tests of Gym to listen to, and those of the motors and the small gears.</summary>
public sealed class GymMotorTests
{
    private static readonly GymRange Usual = new(75, 75, 120, 120);

    private static GymWorld Of(AlignmentMode mode = AlignmentMode.GermanPolar, double latitude = 40, GymRange? range = null, double? lowest = null) =>
        GymWorlds.Of(mode, latitude, range ?? Usual, lowest).Checked() with { Motors = GymMotors.Usual with { Worm1Degrees = 2, Worm2Degrees = 2 } };

    private static GymPlan Plan(GymWorld world, GymTest test, GymValues? values = null, AxisPosition? from = null) =>
        GymPlanner.Plan(new GymChoice(test, Values: values), world, from ?? world.Origin);

    private static List<(AxisPosition From, GymMove Move)> Steady(GymWorld world, GymPlan plan) =>
        [.. GymWorlds.Steps(plan.Moves, world.Origin).Where(s => s.Move.Rate is not null)];

    public static TheoryData<AlignmentMode, double, int, double?> Mounts
    {
        get
        {
            var rows = new TheoryData<AlignmentMode, double, int, double?>();
            foreach (var mode in Enum.GetValues<AlignmentMode>())
                foreach (var latitude in (double[])[40, -40])
                    foreach (var range in (int[])[3, 30, 120])
                        foreach (var lowest in (double?[])[null, 20])
                            rows.Add(mode, latitude, range, lowest);
            return rows;
        }
    }

    [Theory, MemberData(nameof(Mounts))]
    public void Every_move_passes_the_path_check_with_its_room_and_the_test_ends_where_it_began(
        AlignmentMode mode, double latitude, int range, double? lowest)
    {
        var world = Of(mode, latitude, new(range, range, range, range), lowest);
        for (var test = GymTest.SlowCrawl; test <= GymTest.HeavyLoad; test++)
        {
            var plan = Plan(world, test);

            if (plan.CannotRun is not null)
            {
                plan.Moves.ShouldBeEmpty();
                // With room, only one is not for every mount.
                if (range == 120 && lowest is null) (test, mode).ShouldNotBe((GymTest.HeavyLoad, AlignmentMode.GermanPolar));
                if (range == 120 && lowest is null) test.ShouldBe(GymTest.HeavyLoad, plan.CannotRun.ToString());
                continue;
            }
            plan.Moves.ShouldNotBeEmpty($"{test}");
            foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
            {
                var to = move.Rate is { } rate ? GymSteady.Furthest(from, move.To, rate) : move.To;
                var answer = GymPath.Check(world.Limits, world.Range, world.Cleared, world.Origin, from, to);
                if (answer.Why != GymRefusal.None) Assert.Fail($"{test}, {from} to {move.To}, {move.Rate}: {answer}");
            }
            GymWorlds.Turn(plan.Moves[^1].To, world.Origin).ShouldBe(0, 1e-9, $"{test}");
        }
    }

    [Fact]
    public void The_ladder_has_each_speed_of_the_mount_both_ways_for_five_seconds()
    {
        var world = Of() with { Motors = new([0.004, 0.1, 1, 1, 3, 4, 6], 4) };

        var plan = Plan(world, GymTest.SpeedLadder, new GymValues { Axis = Axis.Axis1 });

        Steady(world, plan).Select(s => (s.Move.Rate!.Value, Math.Round(s.Move.To.Axis1Degrees - s.From.Axis1Degrees, 6)))
            .ShouldBe([(0.1, 0.5), (0.1, -0.5), (1, 5), (1, -5), (3, 15), (3, -15), (4, 20), (4, -20)]);
        plan.LeftOut.ShouldBeNull();
    }

    [Theory]
    [InlineData(GymTest.SpeedLadder, 20)]
    [InlineData(GymTest.StoppingDistance, 10)]
    public void However_fast_the_mount_is_a_run_is_no_longer_than_this(GymTest test, double most)
    {
        var world = Of() with { Motors = new([1, 4, 6], 6) };

        var runs = Steady(world, Plan(world, test, new GymValues { Axis = Axis.Axis1 }))
            .Select(s => (Rate: s.Move.Rate!.Value, Way: Math.Abs(s.Move.To.Axis1Degrees - s.From.Axis1Degrees))).ToList();

        runs.Max(run => run.Rate).ShouldBe(6);
        runs.Max(run => run.Way).ShouldBe(most, 1e-6);
    }

    [Fact]
    public void A_speed_without_room_is_left_out_and_named()
    {
        var world = Of(range: new(15, 15, 15, 15));

        var plan = Plan(world, GymTest.SpeedLadder, new GymValues { Axis = Axis.Axis2 });

        plan.CannotRun.ShouldBeNull();
        plan.LeftOut.ShouldBe([(Axis.Axis2, 3), (Axis.Axis2, 4)]);
        Steady(world, plan).Max(s => s.Move.Rate).ShouldBe(2);
        // And with room for none there is no test.
        Plan(Of(range: new(1, 1, 1, 1)), GymTest.SpeedLadder).CannotRun!.Key.ShouldBe("GymNoRoomToRunOn");
    }

    [Fact]
    public void A_section_that_is_chosen_must_fit_and_the_usual_one_is_cut()
    {
        var world = Of(range: new(10, 10, 40, 40));

        // 1.25 degrees are kept free at each end.
        var usual = Plan(world, GymTest.SlowCrawl);
        usual.CannotRun.ShouldBeNull();
        Steady(world, usual).Select(s => Math.Round(GymWorlds.Turn(s.From, s.Move.To))).ShouldBe([16, 16, 30, 30]);

        var chosen = Plan(world, GymTest.SlowCrawl, new GymValues { Axis = Axis.Axis1, From = -12, To = 5 }).CannotRun.ShouldNotBeNull();
        chosen.Key.ShouldBe("GymValueSection");
        chosen.Figures.ShouldBe([-8, 8]);
        Plan(world, GymTest.SlowCrawl, new GymValues { Axis = Axis.Axis1, From = 5, To = 5 }).CannotRun!.Key.ShouldBe("GymValueSection");
        Plan(world, GymTest.OneSection, new GymValues { Axis = Axis.Axis1, From = -10, To = 10, Count = 3 }).CannotRun.ShouldBeNull();
    }

    [Fact]
    public void One_section_is_gone_over_as_often_as_asked()
    {
        var world = Of();

        var plan = Plan(world, GymTest.OneSection, new GymValues { Axis = Axis.Axis2, From = 20, To = 30, Count = 4 });

        plan.Moves.Count(m => Math.Abs(m.To.Axis2Degrees - world.Origin.Axis2Degrees - 30) < 1e-6).ShouldBe(4);
        plan.Moves.ShouldAllBe(m => m.To.Axis1Degrees == world.Origin.Axis1Degrees && m.Rate == null);
    }

    [Fact]
    public void The_worm_turns_whole_turns_at_places_over_the_range()
    {
        var world = Of() with { Motors = GymMotors.Usual with { Worm1Degrees = 2.5 } };

        var plan = Plan(world, GymTest.WormTurns, new GymValues { Axis = Axis.Axis1 });

        plan.Turns.ShouldBe([(Axis.Axis1, 20)]);
        var at = plan.Moves.Select(m => m.To.Axis1Degrees - world.Origin.Axis1Degrees).ToList();
        (at.Min(), at.Max()).ShouldBe((-75, 75));
        // The mount does not say it of the other axis.
        Plan(world, GymTest.WormTurns).CannotRun!.Key.ShouldBe("GymWormUnknown");
        Plan(world, GymTest.WormTurns, new GymValues { WormTeeth = 180 }).Turns.ShouldBe([(Axis.Axis1, 20), (Axis.Axis2, 20)]);
    }

    [Theory]
    [InlineData(GymTest.Reversals, 7)]
    [InlineData(GymTest.StartsAndStops, 7)]
    public void Short_moves_of_2_degrees_are_as_many_as_asked(GymTest test, int count)
    {
        var world = Of();

        var plan = Plan(world, test, new GymValues { Axis = Axis.Axis1, Count = count });

        GymWorlds.Steps(plan.Moves, world.Origin).Count(s => Math.Abs(GymWorlds.Turn(s.From, s.Move.To) - 2) < 1e-6).ShouldBe(count);
        plan.Moves.ShouldAllBe(m => Math.Abs(m.To.Axis1Degrees - world.Origin.Axis1Degrees) <= 5);
    }

    [Fact]
    public void Stopping_is_measured_at_1_degree_a_second_and_the_fastest_with_room()
    {
        var world = Of(range: new(20, 20, 75, 75));

        var plan = Plan(world, GymTest.StoppingDistance);

        Steady(world, plan).GroupBy(s => (GymSteady.AxisOf(s.From, s.Move.To), s.Move.Rate)).Select(g => (g.Key.Item1, g.Key.Rate, g.Count()))
            .ShouldBe([(Axis.Axis1, 1, 6), (Axis.Axis1, 3, 6), (Axis.Axis2, 1, 6), (Axis.Axis2, 4, 6)]);
    }

    [Fact]
    public void Endurance_lasts_for_its_minutes_over_the_middle_half_of_the_range()
    {
        var world = Of();

        var plan = Plan(world, GymTest.Endurance, new GymValues { Axis = Axis.Axis1, Speed = 1, Minutes = 20 });

        plan.Expected.ShouldBeInRange(TimeSpan.FromMinutes(19), TimeSpan.FromMinutes(24));
        Steady(world, plan).ShouldAllBe(s => Math.Abs(s.Move.To.Axis1Degrees - world.Origin.Axis1Degrees) <= 38);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(60)]
    public void Endurance_keeps_to_its_minutes_and_goes_over_each_axis_twice(int minutes)
    {
        var world = Of();

        var plan = Plan(world, GymTest.Endurance, GymValues.For(GymTest.Endurance) with { Minutes = minutes });

        var steady = Steady(world, plan);
        steady.Sum(s => GymWorlds.Turn(s.From, s.Move.To) / s.Move.Rate!.Value / 60).ShouldBe(minutes, minutes * 0.15);
        steady.GroupBy(s => GymSteady.AxisOf(s.From, s.Move.To)).Select(g => g.Count()).ShouldAllBe(legs => legs >= 4);
    }

    [Theory]
    [InlineData(75)]
    [InlineData(120)]
    public void The_bar_goes_as_far_out_as_the_range_lets_it_and_no_further_than_level(int range)
    {
        var world = Of(range: new(range, range, 120, 120));

        var plan = Plan(world, GymTest.HeavyLoad);

        plan.CannotRun.ShouldBeNull();
        var out1 = plan.Moves.Select(m => m.To.Axis1Degrees - world.Origin.Axis1Degrees).ToList();
        (out1.Min(), out1.Max()).ShouldBe((-Math.Min(90, range), Math.Min(90, range)));
        plan.Moves.Count(m => Math.Abs(m.To.Axis2Degrees - world.Origin.Axis2Degrees - 15) < 1e-6).ShouldBe(6);
    }

    [Fact]
    public void The_heavy_load_says_why_it_cannot_be()
    {
        var narrow = Plan(Of(range: new(50, 50, 75, 75)), GymTest.HeavyLoad).CannotRun.ShouldNotBeNull();
        (narrow.Key, narrow.Figures[0]).ShouldBe(("GymHeavyNoRoom", 120));
        Plan(Of(AlignmentMode.AltAz), GymTest.HeavyLoad).CannotRun!.Key.ShouldBe("GymHeavyGermanOnly");
    }

    [Fact]
    public void The_usual_motor_tests_take_about_ten_minutes()
    {
        var world = Of();
        GymTest[] tests = [GymTest.SpeedLadder, GymTest.Reversals, GymTest.StartsAndStops, GymTest.StoppingDistance, GymTest.HeavyLoad];

        tests.Aggregate(TimeSpan.Zero, (sum, t) => sum + Plan(world, t).Expected).ShouldBeLessThan(TimeSpan.FromMinutes(13));
    }

    [Fact]
    public void A_section_around_a_place_is_cut_to_what_is_in_reach()
    {
        var world = Of(range: new(30, 30, 30, 30));
        var home = world.Origin.Axis1Degrees;

        GymPlanner.SectionAround(world, Axis.Axis1, home + 5.2).ShouldBe((-5, 15));
        GymPlanner.SectionAround(world, Axis.Axis1, home + 25).ShouldBe((15, 28));
        GymPlanner.SectionAround(world, Axis.Axis1, home + 60).ShouldBeNull();
    }

    // ---- Values ------------------------------------------------------------------------------------------

    [Fact]
    public void Values_are_brought_to_what_makes_sense()
    {
        new GymValues { From = -999, To = 999, Speed = 0, Count = 0, Minutes = 9999, WormTeeth = 1 }.Sane()
            .ShouldBe(new GymValues { From = -180, To = 180, Speed = 0.05, Count = 1, Minutes = 120, WormTeeth = 30 });
        new GymValues { Speed = double.NaN }.Sane().Speed.ShouldBe(0.25);
        (GymValues.For(GymTest.OneSection).Count, GymValues.For(GymTest.Endurance).Speed, GymValues.For(GymTest.HeavyLoad).Count)
            .ShouldBe((5, 1, 3));
    }

    // ---- A speed from readings ---------------------------------------------------------------------------

    private static List<(double, double)> Readings(double seconds, double every, Func<double, double> at) =>
        [.. Enumerable.Range(0, (int)(seconds / every) + 1).Select(i => (i * every, at(i * every)))];

    [Fact]
    public void A_speed_is_found_from_readings_uneven_in_time()
    {
        (double, double)[] readings = [.. ((double[])[0, 0.1, 0.5, 0.6, 1.4, 1.5, 2.2, 3]).Select(t => (t, 40 - 2 * t))];

        var speed = GymSpeedOf.From(readings).ShouldNotBeNull();

        speed.Mean.ShouldBe(-2, 1e-9);
        speed.Uneven.ShouldBe(0);
    }

    [Fact]
    public void There_is_no_speed_from_readings_that_do_not_tell_it()
    {
        GymSpeedOf.From(Readings(0.3, 0.1, t => t)).ShouldBeNull("too few");
        GymSpeedOf.From([.. Readings(2, 0.1, t => t), .. Readings(2, 0.1, t => t).Select(r => (r.Item1 + 3.1, r.Item2 + 3.1))]).ShouldBeNull("a gap");
        GymSpeedOf.From(Readings(3, 0.2, t => t + (Math.Round(t / 0.2) % 2 == 0 ? 0.2 : 0))).ShouldBeNull("too uneven");
        GymSpeedOf.From(Readings(3, 0.2, _ => 5)).ShouldBeNull("it stands still");
    }

    [Fact]
    public void A_long_move_says_how_even_its_speed_was()
    {
        // Twenty seconds at 1 degree a second, and then twenty a tenth slower.
        var speed = GymSpeedOf.From(Readings(40, 0.2, t => t <= 20 ? t : 20 + 0.9 * (t - 20))).ShouldNotBeNull();

        speed.Uneven.ShouldBeInRange(0.03, 0.08);
        GymSpeedOf.From(Readings(40, 0.2, t => t))!.Uneven.ShouldBe(0, 1e-9);
    }
}
