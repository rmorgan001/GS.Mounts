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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>The moves of each test of Gym.</summary>
public sealed class GymPlannerTests
{
    private static readonly GymTest[] Tests =
        [GymTest.CableCheck, GymTest.HomeMark, GymTest.Axis1Sweep, GymTest.Axis2Sweep, GymTest.BothSweep, GymTest.FillGaps];

    private static GymPlan Plan(GymWorld world, GymTest test, GymWay way = GymWay.Gentle, AxisPosition? from = null) =>
        GymPlanner.Plan(new GymChoice(test, way), world, from ?? world.Origin);

    private static (double Low, double High) Reach(IEnumerable<double> angles) => (angles.Min(), angles.Max());

    public static TheoryData<AlignmentMode, double, int, double?> Mounts
    {
        get
        {
            var rows = new TheoryData<AlignmentMode, double, int, double?>();
            foreach (var mode in Enum.GetValues<AlignmentMode>())
                foreach (var latitude in (double[])[40, -40])
                    foreach (var range in (int[])[30, 180])
                        foreach (var lowest in (double?[])[null, 20])
                            rows.Add(mode, latitude, range, lowest);
            return rows;
        }
    }

    private static GymWorld World(AlignmentMode mode, double latitude, int range, double? lowest) =>
        GymWorlds.Of(mode, latitude, new GymRange(range, range, range, range), lowest);

    // ---- All of them -------------------------------------------------------------------------------------

    [Theory, MemberData(nameof(Mounts))]
    public void Every_move_of_every_test_passes_the_path_check(
        AlignmentMode mode, double latitude, int range, double? lowest)
    {
        var fresh = World(mode, latitude, range, lowest);
        var world = fresh.Checked();
        foreach (var test in Tests)
        {
            foreach (var way in (GymWay[])[GymWay.Gentle, GymWay.Fast])
            {
                var check = test == GymTest.CableCheck;
                var plan = Plan(check ? fresh : world, test, way);

                if (test != GymTest.HomeMark || lowest is null) plan.CannotRun.ShouldBeNull($"{test}");
                if (plan.CannotRun is null) plan.Moves.ShouldNotBeEmpty($"{test}");
                foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
                {
                    var answer = GymPath.Check(
                        world.Limits, world.Range, check ? null : world.Cleared, world.Origin, from, move.To);
                    if (answer.Why != GymRefusal.None) Assert.Fail($"{test}, {way}, {from} to {move.To}: {answer}");
                }
                if (plan.Moves.Count > 0) GymWorlds.Turn(plan.Moves[^1].To, world.Origin).ShouldBe(0, 1e-9, $"{test}");
            }
        }
    }

    [Theory, MemberData(nameof(Mounts))]
    public void No_hop_is_longer_than_it_may_be(AlignmentMode mode, double latitude, int range, double? lowest)
    {
        var fresh = World(mode, latitude, range, lowest);
        var world = fresh.Checked();
        double Longest(GymPlan plan) => GymWorlds.Steps(plan.Moves, world.Origin)
            .Select(s => GymWorlds.Turn(s.From, s.Move.To)).DefaultIfEmpty().Max();

        Longest(Plan(fresh, GymTest.CableCheck)).ShouldBeLessThanOrEqualTo(0.45 + 1e-9);
        Longest(Plan(fresh, GymTest.CableCheck, GymWay.Fast)).ShouldBeLessThanOrEqualTo(0.45 + 1e-9);
        foreach (var test in Tests.Skip(1))
        {
            Longest(Plan(world, test)).ShouldBeLessThanOrEqualTo(2.5 + 1e-9, $"{test}");
            Longest(Plan(world, test, GymWay.Fast)).ShouldBeLessThanOrEqualTo(90 + 1e-9, $"{test}");
        }
    }

    [Theory]
    [InlineData(5, -3)]
    [InlineData(4.3, 2.6)]
    public void Each_test_ends_where_it_began(double axis1, double axis2)
    {
        var fresh = GymWorlds.Of(AlignmentMode.GermanPolar);
        var world = fresh.Checked();
        var from = world.At(axis1, axis2);

        foreach (var test in Tests)
        {
            var plan = Plan(test == GymTest.CableCheck ? fresh : world, test, from: from);

            plan.CannotRun.ShouldBeNull($"{test}");
            GymWorlds.Turn(plan.Moves[^1].To, from).ShouldBe(0, 1e-9, $"{test}");
        }
    }

    [Fact]
    public void Steady_and_the_tests_of_later_stages_do_not_run_yet()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();

        Plan(world, GymTest.Axis1Sweep, GymWay.Steady).CannotRun!.Key.ShouldBe("GymNotYet");
        Plan(world, GymTest.Tracking).CannotRun!.Key.ShouldBe("GymNotYet");
    }

    // ---- The cable check ---------------------------------------------------------------------------------

    [Theory, MemberData(nameof(Mounts))]
    public void The_cable_check_leaves_no_more_than_15_degrees_between_sweeps(
        AlignmentMode mode, double latitude, int range, double? lowest)
    {
        var world = World(mode, latitude, range, lowest);

        var area = world.Checked().Cleared;

        // At the axis 2 angle of the origin, all that is in reach of axis 1 without a break has been cleared.
        foreach (var way in (int[])[-1, 1])
        {
            for (var offset = 0; offset <= range; offset++)
            {
                var at = world.At(way * offset, 0);
                if (GymPath.Check(world.Limits, world.Range, null, world.Origin, world.Origin, at).Why != GymRefusal.None)
                    break;
                area.IsClear(new(way * offset, 0)).ShouldBeTrue($"{way * offset}");
            }
        }
    }

    [Fact]
    public void Without_a_limit_in_the_way_the_cable_check_clears_the_whole_range()
    {
        var area = GymWorlds.Of(AlignmentMode.GermanPolar, range: new(20, 40, 30, 50)).Checked().Cleared;

        for (var axis1 = -20; axis1 <= 40; axis1++)
            for (var axis2 = -30; axis2 <= 50; axis2++)
                area.IsClear(new(axis1, axis2)).ShouldBeTrue($"{axis1}, {axis2}");
        area.IsClear(new(41, 0)).ShouldBeFalse();
        area.IsClear(new(0, 51)).ShouldBeFalse();
    }

    // 300 degrees of sweeps, 30 more to begin at an end, and about 150 to get from one to the next and back.
    [Fact]
    public void The_cable_check_sweeps_each_angle_once()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar);

        GymWorlds.Steps(Plan(world, GymTest.CableCheck).Moves, world.Origin)
            .Sum(s => GymWorlds.Turn(s.From, s.Move.To)).ShouldBeLessThan(500);
    }

    [Fact]
    public void A_wider_range_is_swept_only_where_it_is_new()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, range: new(60, 60, 60, 60)).Checked();
        var wider = world with { Range = new(60, 75, 60, 60) };

        var plan = Plan(wider, GymTest.CableCheck);

        // Only the new part is swept.
        GymWorlds.Steps(plan.Moves, wider.Origin)
            .Where(s => Math.Abs(s.Move.To.Axis2Degrees - s.From.Axis2Degrees) > 1e-9)
            .Sum(s => GymWorlds.Turn(s.From, s.Move.To)).ShouldBeLessThanOrEqualTo(240 + 1e-6);
        var all = wider.Checked().Cleared;
        all.IsClear(new(75, 60)).ShouldBeTrue();
        all.IsClear(new(68, -60)).ShouldBeTrue();
    }

    [Fact]
    public void A_cable_check_with_nothing_new_to_clear_has_no_moves()
    {
        var plan = Plan(GymWorlds.Of(AlignmentMode.GermanPolar).Checked(), GymTest.CableCheck);

        plan.Moves.ShouldBeEmpty();
        plan.CannotRun.ShouldBeNull();
        plan.Expected.ShouldBe(TimeSpan.Zero);
    }

    // ---- The sweeps --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(GymWay.Gentle)]
    [InlineData(GymWay.Fast)]
    public void A_sweep_goes_to_both_ends_of_what_is_in_reach_as_often_as_chosen(GymWay way)
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, range: GymWorlds.Widest).Checked();

        var plan = GymPlanner.Plan(new GymChoice(GymTest.Axis1Sweep, way, Passes: 2), world, world.Origin);

        Reach(plan.Moves.Select(m => m.To.Axis1Degrees)).ShouldBe((-14, 194));
        plan.Moves.ShouldAllBe(m => m.To.Axis2Degrees == 90);
        plan.Moves.Count(m => m.To.Axis1Degrees == 194).ShouldBe(2);
        plan.Moves.Count(m => m.To.Axis1Degrees == -14).ShouldBe(2);
    }

    [Fact]
    public void The_sweep_of_declination_uses_both_sides_when_the_range_reaches_them()
    {
        // With a horizon limit of 20 degrees no one place reaches all that the three do.
        var wide = GymWorlds.Of(AlignmentMode.GermanPolar, range: GymWorlds.Widest, lowest: 20).Checked();
        var narrow = GymWorlds.Of(AlignmentMode.GermanPolar, lowest: 20).Checked();
        double[] Places(GymWorld world) =>
        [
            .. GymWorlds.Steps(Plan(world, GymTest.Axis2Sweep).Moves, world.Origin)
                .Where(s => Math.Abs(s.Move.To.Axis2Degrees - s.From.Axis2Degrees) > 1e-9)
                .Select(s => Math.Round(s.Move.To.Axis1Degrees, 6)).Distinct().Order()
        ];

        Places(wide).ShouldBe([0, 90, 180]);
        Places(narrow).ShouldBe([90]);
        var (low, high) = Reach(Plan(wide, GymTest.Axis2Sweep).Moves.Select(m => m.To.Axis2Degrees));
        (high - low).ShouldBeGreaterThan(200);
    }

    [Fact]
    public void Both_axes_turn_at_once_to_all_four_corners()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();

        var plan = Plan(world, GymTest.BothSweep);

        foreach (var (axis1, axis2) in ((int, int)[])[(30, 30), (30, -30), (-30, 30), (-30, -30)])
            plan.Moves.ShouldContain(m => GymWorlds.Turn(m.To, world.At(axis1, axis2)) < 1e-9, $"{axis1}, {axis2}");
        foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
        {
            Math.Abs(move.To.Axis1Degrees - from.Axis1Degrees).ShouldBeGreaterThan(0.1);
            Math.Abs(move.To.Axis2Degrees - from.Axis2Degrees).ShouldBeGreaterThan(0.1);
        }
    }

    [Fact]
    public void The_home_mark_is_asked_about_at_home()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();

        foreach (var from in (AxisPosition[])[world.Origin, world.At(10, 5)])
        {
            var asked = Plan(world, GymTest.HomeMark, from: from).Moves.Where(m => m.AskThere != GymAsk.None)
                .ShouldHaveSingleItem();
            asked.AskThere.ShouldBe(GymAsk.HomeMark);
            asked.To.ShouldBe(new AxisPosition(90, 90));
        }

        // Home is on the limit, so a run starts beside it and cannot go there.
        var near = GymWorlds.Of(AlignmentMode.AltAz, lowest: 0).Checked();
        Plan(near, GymTest.HomeMark).CannotRun!.Key.ShouldBe("GymHomeOutOfReach");
    }

    [Fact]
    public void A_test_keeps_to_what_was_cleared_on_its_way_to_the_origin()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar);
        // Out along axis 1, and there along axis 2: not straight across.
        for (var axis1 = 0; axis1 <= 20; axis1++) world.Cleared.Swept(axis1, 0, 0);
        world.Cleared.Swept(20, 0, 20);

        var plan = Plan(world, GymTest.HomeMark, from: world.At(20, 20));

        plan.CannotRun.ShouldBeNull();
        foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.At(20, 20)))
            GymPath.Check(world.Limits, world.Range, world.Cleared, world.Origin, from, move.To)
                .Why.ShouldBe(GymRefusal.None);
    }

    // ---- Filling the gaps --------------------------------------------------------------------------------

    private static GearMap After(GymWorld world, GymPlan plan)
    {
        var map = world.Map.Copy();
        foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
        {
            map.Turned(Axis.Axis1, from.Axis1Degrees, move.To.Axis1Degrees);
            map.Turned(Axis.Axis2, from.Axis2Degrees, move.To.Axis2Degrees);
        }
        return map;
    }

    [Fact]
    public void Filling_the_gaps_goes_to_the_least_used_part_first_and_stops_at_its_target()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();
        // All of axis 2, and axis 1 but for 65 to 80 degrees and a smaller gap at the other end.
        world.Map.Turned(Axis.Axis2, 60, 120);
        world.Map.Turned(Axis.Axis1, 60, 65);
        world.Map.Turned(Axis.Axis1, 80, 115);

        var plan = GymPlanner.Plan(new GymChoice(GymTest.FillGaps, TargetPercent: 90), world, world.Origin);

        plan.Moves[0].To.Axis1Degrees.ShouldBeLessThan(90);
        // 54 of 60 are wanted and 40 are used: 14 more, and no further.
        After(world, plan).Figures(Axis.Axis1, world).DegreesUsed.ShouldBe(54);
        plan.Moves.Max(m => m.To.Axis1Degrees).ShouldBe(90);
        plan.Moves.ShouldAllBe(m => m.To.Axis2Degrees == 90);
    }

    [Fact]
    public void There_is_nothing_to_fill_once_the_target_is_reached()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();
        world.Map.Turned(Axis.Axis1, 60, 120);
        world.Map.Turned(Axis.Axis2, 60, 120);

        var plan = Plan(world, GymTest.FillGaps);

        plan.Moves.ShouldBeEmpty();
        plan.CannotRun.ShouldBeNull();
    }

    [Theory, MemberData(nameof(Mounts))]
    public void Filling_the_gaps_reaches_its_target(AlignmentMode mode, double latitude, int range, double? lowest)
    {
        var world = World(mode, latitude, range, lowest).Checked();

        var map = After(world, Plan(world, GymTest.FillGaps));

        foreach (var axis in Enum.GetValues<Axis>())
        {
            var figures = map.Figures(axis, world);
            (figures.DegreesUsed * 100).ShouldBeGreaterThanOrEqualTo(figures.DegreesInReach * 90, $"{axis}: {figures}");
        }
    }

    // ---- Nowhere to go -----------------------------------------------------------------------------------

    [Fact]
    public void A_test_with_nowhere_to_go_says_why()
    {
        // An alt-az mount that may go up no further than 2 degrees from where it stands has no room either way.
        var limited = GymWorlds.Of(AlignmentMode.AltAz, lowest: 77.5, home: new(0, 78.7));
        var reason = Plan(limited.Checked(), GymTest.Axis2Sweep).CannotRun!;
        reason.Key.ShouldBe("GymNoRoomHorizon");
        reason.Figures.ShouldBe([78.7]);

        var still = GymWorlds.Of(AlignmentMode.GermanPolar, range: new(0, 0, 30, 30));
        Plan(still.Checked(), GymTest.Axis1Sweep).CannotRun!.Key.ShouldBe("GymNoRoomRange");
        Plan(still.Checked(), GymTest.Axis2Sweep).CannotRun.ShouldBeNull();

        var unchecked_ = GymWorlds.Of(AlignmentMode.GermanPolar);
        foreach (var test in Tests.Skip(1)) Plan(unchecked_, test).CannotRun!.Key.ShouldBe("GymNoRoomCables", $"{test}");
    }

    [Fact]
    public void A_test_does_not_begin_outside_the_range_or_near_a_limit()
    {
        var world = GymWorlds.Of(AlignmentMode.AltAz, lowest: 0).Checked();

        Plan(world, GymTest.Axis1Sweep, from: world.At(31, 0)).CannotRun!.Key.ShouldBe("GymOutsideRange");
        Plan(world, GymTest.Axis1Sweep, from: new(0, 0)).CannotRun!.Key.ShouldBe("GymTooNearLimit");
        Plan(world, GymTest.CableCheck, from: new(0, 0)).CannotRun!.Key.ShouldBe("GymTooNearLimit");
    }

    // ---- Back to where a run starts ----------------------------------------------------------------------

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 50, -45)] // outside the range on both axes
    [InlineData(AlignmentMode.GermanPolar, 0, 31)]
    [InlineData(AlignmentMode.AltAz, 0, -1)]         // home, on the limit
    public void The_way_to_the_origin_is_in_short_hops(AlignmentMode mode, double axis1, double axis2)
    {
        var world = GymWorlds.Of(mode, lowest: 0);
        var from = world.At(axis1, axis2);

        var moves = GymPlanner.ToOrigin(world, from).ShouldNotBeNull();

        GymWorlds.Turn(moves[^1].To, world.Origin).ShouldBe(0, 1e-9);
        foreach (var (start, move) in GymWorlds.Steps(moves, from))
        {
            GymWorlds.Turn(start, move.To).ShouldBeLessThanOrEqualTo(2.5 + 1e-9);
            GymPath.Check(world.Limits, world.Range, null, world.Origin, start, move.To).Why.ShouldBe(GymRefusal.None);
        }
    }

    // Straight there would dip below the horizon limit, so one axis goes first.
    [Fact]
    public void The_way_to_the_origin_goes_round_a_limit()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, lowest: 20, range: GymWorlds.Widest, home: new(140, 75));
        var from = new AxisPosition(45, -10);

        var moves = GymPlanner.ToOrigin(world, from).ShouldNotBeNull();

        GymWorlds.Turn(moves[^1].To, world.Origin).ShouldBe(0, 1e-9);
        foreach (var (start, move) in GymWorlds.Steps(moves, from))
            GymPath.Check(world.Limits, world.Range, null, world.Origin, start, move.To).Why.ShouldBe(GymRefusal.None);
    }

    [Fact]
    public void There_may_be_no_way_to_the_origin_or_none_needed()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, lowest: 20);

        GymPlanner.ToOrigin(world, world.Origin).ShouldNotBeNull().ShouldBeEmpty();
        // Far below the horizon limit, where turning either axis towards this origin goes further below it first.
        var aside = GymWorlds.Of(AlignmentMode.GermanPolar, lowest: 20, range: GymWorlds.Widest, home: new(140, 75));
        GymPlanner.ToOrigin(aside, new(150, -70)).ShouldBeNull();
    }

    // ---- Times -------------------------------------------------------------------------------------------

    [Fact]
    public void The_time_is_that_of_the_moves_as_they_were_measured()
    {
        var speeds = GymSpeeds.Measured(4, 4);
        double Seconds(GymWay way, double degrees) =>
            GymPlanner.TimeOf(speeds, way, new(0, 0), new(degrees, degrees / 2)).TotalSeconds;

        Seconds(GymWay.Gentle, 2.5).ShouldBe(2.65, 1e-6);
        Seconds(GymWay.Gentle, 0.45).ShouldBe(1.2, 1e-6);
        Seconds(GymWay.Gentle, 0).ShouldBe(0);
        // A second to speed up and one to slow down, with 86 degrees between at 4 degrees a second.
        Seconds(GymWay.Fast, 90).ShouldBe(2 + 86 / 4.0 + 0.45, 1e-6);
        // Too short to reach full speed.
        Seconds(GymWay.Fast, 1).ShouldBe(1 + 0.45, 1e-6);

        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();
        var plan = Plan(world, GymTest.Axis1Sweep);
        // 120 degrees there and back, in 48 hops.
        plan.Moves.Count.ShouldBe(48);
        plan.Expected.TotalSeconds.ShouldBe(48 * 2.65, 1e-6);
    }

    // ---- In time -----------------------------------------------------------------------------------------

    private static (TimeSpan Took, List<GymPlan> Plans) Loop(GymWorld world, params GymTest[] tests)
    {
        var (used, plans) = (TimeSpan.Zero, new List<GymPlan>());
        foreach (var test in tests)
        {
            var plan = GymPlanner.PlanNext(new GymChoice(test), world, world.Origin, used, tests.Length - plans.Count);
            plans.Add(plan);
            used += plan.Expected;
            foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
            {
                world.Map.Turned(Axis.Axis1, from.Axis1Degrees, move.To.Axis1Degrees);
                world.Map.Turned(Axis.Axis2, from.Axis2Degrees, move.To.Axis2Degrees);
            }
            if (test == GymTest.CableCheck) world.Cleared.Finished(world.Range);
        }
        return (used, plans);
    }

    public static TheoryData<AlignmentMode, int, double?> Timed
    {
        get
        {
            var rows = new TheoryData<AlignmentMode, int, double?>();
            foreach (var mode in Enum.GetValues<AlignmentMode>())
                foreach (var range in (int[])[30, 90, 150, 180])
                    foreach (var lowest in (double?[])[null, 20])
                        rows.Add(mode, range, lowest);
            return rows;
        }
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 40)]
    [InlineData(AlignmentMode.GermanPolar, -35)]
    [InlineData(AlignmentMode.Polar, 40)]
    public void A_slow_crawl_goes_there_and_back_over_its_section_on_each_axis(AlignmentMode mode, double latitude)
    {
        var world = GymWorlds.Of(mode, latitude, GymRange.Gentle, null).Checked();

        var plan = Plan(world, GymTest.SlowCrawl);

        plan.CannotRun.ShouldBeNull();
        var steady = GymWorlds.Steps(plan.Moves, world.Origin).Where(s => s.Move.Rate is not null).ToList();
        steady.Select(s => (GymSteady.AxisOf(s.From, s.Move.To), Math.Round(GymWorlds.Turn(s.From, s.Move.To)), s.Move.Rate))
            .ShouldBe([(Axis.Axis1, 30, 0.25), (Axis.Axis1, 30, 0.25), (Axis.Axis2, 30, 0.25), (Axis.Axis2, 30, 0.25)]);
        plan.Moves[^1].To.ShouldBe(world.Origin);
        plan.Expected.ShouldBeInRange(TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(10));
    }

    [Theory, MemberData(nameof(Timed))]
    public void A_loop_keeps_to_10_minutes_where_it_can_and_leaves_no_test_out(AlignmentMode mode, int range, double? lowest)
    {
        var world = World(mode, 40, range, lowest) with { Speeds = GymSpeeds.Measured(3.3, 3) };
        GymTest[] tests = [.. Tests.Where(t => t != GymTest.HomeMark)];

        var (first, plans) = Loop(world, tests);

        plans[0].Moves.ShouldNotBeEmpty();
        plans[0].Expected.ShouldBeLessThan(TimeSpan.FromMinutes(5));
        // Beyond it only as far as the tests need at their fastest.
        first.ShouldBeLessThan(TimeSpan.FromMinutes(range <= 30 ? 10 : 16));
        foreach (var plan in plans)
        {
            plan.CannotRun.ShouldBeNull($"{plan.Choice.Test}");
            foreach (var (from, move) in GymWorlds.Steps(plan.Moves, world.Origin))
                GymPath.Check(world.Limits, world.Range, null, world.Origin, from, move.To).Why.ShouldBe(GymRefusal.None);
            if (plan.Moves.Count > 0) GymWorlds.Turn(plan.Moves[^1].To, world.Origin).ShouldBe(0, 1e-9);
        }
        // The next one has nothing left to check, and more time for the rest.
        var (second, later) = Loop(world with { Map = new GearMap() }, tests);
        later[0].Moves.ShouldBeEmpty();
        later.ShouldAllBe(p => p.CannotRun == null);
        second.ShouldBeLessThan(TimeSpan.FromMinutes(12));
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, null)]
    [InlineData(AlignmentMode.GermanPolar, 20.0)]
    [InlineData(AlignmentMode.Polar, null)]
    [InlineData(AlignmentMode.Polar, 20.0)]
    [InlineData(AlignmentMode.AltAz, null)]
    [InlineData(AlignmentMode.AltAz, 20.0)]
    public void At_the_range_a_new_mount_has_every_test_is_done_in_about_10_minutes(AlignmentMode mode, double? lowest)
    {
        // The speeds of a real mount.
        var world = GymWorlds.Of(mode, 40, GymRange.Start, lowest) with { Speeds = GymSpeeds.Measured(3.3, 3) };

        var (took, plans) = Loop(world, [.. Tests.Where(t => t != GymTest.HomeMark)]);

        plans.ShouldAllBe(p => p.CannotRun == null);
        plans.Single(p => p.Choice.Test == GymTest.BothSweep).Moves.ShouldNotBeEmpty();
        took.ShouldBeLessThan(TimeSpan.FromMinutes(lowest is null ? 13 : 10));

        var (gentle, all) = Loop(world with { Range = GymRange.Gentle }, GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep);
        all.ShouldAllBe(p => p.CannotRun == null);
        gentle.ShouldBeLessThan(TimeSpan.FromMinutes(10));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(150)]
    [InlineData(180)]
    public void A_quick_cable_check_still_goes_as_far_as_each_axis_can(int range)
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, range: new(range, range, range, range));

        var plan = GymPlanner.PlanNext(new GymChoice(GymTest.CableCheck), world, world.Origin, TimeSpan.Zero, 3);

        Reach(plan.Moves.Select(m => m.To.Axis1Degrees)).ShouldBe((Math.Max(90 - range, -14), Math.Min(90 + range, 194)));
        Reach(plan.Moves.Select(m => m.To.Axis2Degrees)).ShouldBe((90 - range, 90 + range));
    }

    [Fact]
    public void With_more_time_the_hops_are_shorter_and_without_enough_it_goes_as_fast_as_it_can()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar).Checked();
        double Longest(double seconds)
        {
            var plan = GymPlanner.Plan(new GymChoice(GymTest.Axis1Sweep), world, world.Origin, TimeSpan.FromSeconds(seconds));
            plan.Expected.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(seconds));
            return GymWorlds.Steps(plan.Moves, world.Origin).Max(s => GymWorlds.Turn(s.From, s.Move.To));
        }

        Longest(300).ShouldBeLessThanOrEqualTo(2.5 + 1e-9);
        Longest(60).ShouldBeGreaterThan(2.5);
        var hurried = GymPlanner.Plan(new GymChoice(GymTest.Axis1Sweep), world, world.Origin, TimeSpan.FromSeconds(5));
        hurried.CannotRun.ShouldBeNull();
        hurried.Expected.ShouldBeGreaterThan(TimeSpan.FromSeconds(5));
        // All of it, as with time enough.
        Reach(hurried.Moves.Select(m => m.To.Axis1Degrees)).ShouldBe(Reach(Plan(world, GymTest.Axis1Sweep).Moves.Select(m => m.To.Axis1Degrees)));
        GymWorlds.Steps(hurried.Moves, world.Origin).Max(s => GymWorlds.Turn(s.From, s.Move.To)).ShouldBeGreaterThan(15);
    }

    [Fact]
    public void Filling_the_gaps_fills_all_of_them_however_little_time_there_is()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar, range: new(60, 60, 60, 60)).Checked();

        var plan = GymPlanner.Plan(new GymChoice(GymTest.FillGaps), world, world.Origin, TimeSpan.FromSeconds(40));

        plan.Expected.ShouldBeGreaterThan(TimeSpan.FromSeconds(40));
        plan.Expected.ShouldBeLessThan(Plan(world, GymTest.FillGaps).Expected);
        var full = After(world, Plan(world, GymTest.FillGaps));
        foreach (var axis in (Axis[])[Axis.Axis1, Axis.Axis2])
            After(world, plan).Figures(axis, world).DegreesUsed.ShouldBe(full.Figures(axis, world).DegreesUsed);
        GymWorlds.Turn(plan.Moves[^1].To, world.Origin).ShouldBe(0, 1e-9);
    }
}
