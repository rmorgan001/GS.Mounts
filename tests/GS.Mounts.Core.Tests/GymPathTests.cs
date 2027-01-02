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

/// <summary>Where a run of Gym may send the mount.</summary>
public sealed class GymPathTests
{
    private static readonly GymRange Widest = new(180, 180, 180, 180);

    // As a mount of the type has them when nothing is changed in Setup.
    private static PointingOptions Options(
        AlignmentMode mode, double latitude = 40, double? lowest = null, bool mirrored = false, AxisPosition? home = null)
    {
        var geometry = new GeometryOptions(mode, latitude)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15, NorthernDeclinationMirrored = mirrored
        };
        if (mode == AlignmentMode.Polar)
            geometry = geometry with { AxisLimitXDegrees = 115, LowerLimitYDegrees = -90, UpperLimitYDegrees = 90 };
        var at = home ?? DefaultPositions.Home(new AxisGeometry(geometry));
        return new PointingOptions
        {
            Geometry = geometry, Site = new ObservingSite(latitude, 0, 0), HomePosition = at, ParkPosition = at,
            MinimumAltitudeDegrees = lowest
        };
    }

    private static GymLimits Limits(
        AlignmentMode mode, double latitude = 40, double? lowest = null, bool mirrored = false,
        AxisPosition? home = null) =>
        GymLimits.From(Options(mode, latitude, lowest, mirrored, home));

    private static GymPathAnswer Check(
        GymLimits limits, AxisPosition from, AxisPosition to, GymRange? range = null, GymArea? cleared = null,
        AxisPosition? origin = null) =>
        GymPath.Check(limits, range ?? Widest, cleared, origin ?? limits.Home, from, to);

    // ---- Limits ------------------------------------------------------------------------------------------

    [Fact]
    public void A_path_that_crosses_a_limit_is_refused_though_both_ends_are_inside()
    {
        var limits = Limits(AlignmentMode.GermanPolar, lowest: 20);
        AxisPosition from = new(45, -10), to = new(140, 75);
        limits.Margin(from)!.Value.ShouldBeGreaterThan(1);
        limits.Margin(to)!.Value.ShouldBeGreaterThan(1);

        var answer = Check(limits, from, to);

        answer.Why.ShouldBe(GymRefusal.Limit);
        answer.Limit.ShouldBe(LimitKind.Horizon);
        limits.Margin(answer.Where!.Value)!.Value.ShouldBeLessThan(1);
        answer.Reaches!.Value.ShouldBeInRange(45, 140);
    }

    // The axes need not finish together, so the corners of the move count and not only the line between its ends.
    [Fact]
    public void A_limit_off_the_straight_line_refuses_too()
    {
        var limits = Limits(AlignmentMode.GermanPolar, lowest: 20);
        AxisPosition from = new(20, 30), to = new(160, 150);
        for (var part = 0.0; part <= 1; part += 0.005)
        {
            limits.Margin(new(20 + 140 * part, 30 + 120 * part))!.Value.ShouldBeGreaterThan(1, $"{part}");
        }

        Check(limits, from, to).Limit.ShouldBe(LimitKind.Horizon);
    }

    [Fact]
    public void A_path_stops_a_degree_short_of_a_limit()
    {
        var limits = Limits(AlignmentMode.AltAz);

        Check(limits, new(0, 5), new(0, 79)).Why.ShouldBe(GymRefusal.None);
        Check(limits, new(0, 5), new(0, 79.5)).ShouldBe(
            new GymPathAnswer(GymRefusal.Limit, LimitKind.Axis2, new AxisPosition(0, 79.5), 79));
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(0.2, 0.65)] // a hop that does not get far enough away by itself
    [InlineData(-3, -2)]    // past it, and coming back
    public void A_move_that_only_leaves_a_limit_is_allowed(double near, double far)
    {
        var limits = Limits(AlignmentMode.AltAz, lowest: 0);

        Check(limits, new(0, near), new(0, far)).Why.ShouldBe(GymRefusal.None);

        var back = Check(limits, new(0, far), new(0, near));
        back.Why.ShouldBe(GymRefusal.Limit);
        back.Limit.ShouldBe(LimitKind.Horizon);
    }

    [Fact]
    public void A_move_along_a_limit_that_is_too_near_is_refused()
    {
        var limits = Limits(AlignmentMode.AltAz, lowest: 0);

        Check(limits, new(0, 0.5), new(10, 0.5)).Limit.ShouldBe(LimitKind.Horizon);
    }

    // Nearer to the other than the 1 degree allowed, though further from it than the start was from the first.
    [Fact]
    public void A_move_that_leaves_one_limit_may_not_come_near_another()
    {
        var limits = Limits(AlignmentMode.AltAz, lowest: 0);

        Check(limits, new(0, 0.2), new(0, 79.5)).Limit.ShouldBe(LimitKind.Axis2);
    }

    [Fact]
    public void A_move_that_leaves_a_limit_may_not_come_nearer_to_it_on_the_way()
    {
        var limits = Limits(AlignmentMode.GermanPolar, lowest: 24.5);
        AxisPosition from = new(45, -10), to = new(140, 75);
        limits.Margin(from)!.Value.ShouldBeInRange(0, 0.9);
        limits.Margin(to)!.Value.ShouldBeGreaterThan(1);

        Check(limits, from, to).Limit.ShouldBe(LimitKind.Horizon);
    }

    [Fact]
    public void The_end_of_the_axis_that_turns_less_is_looked_at_too()
    {
        var limits = Limits(AlignmentMode.AltAz);

        Check(limits, new(0, 74.5), new(10, 78.5)).Why.ShouldBe(GymRefusal.None);
        Check(limits, new(0, 74.5), new(10, 79.5)).Limit.ShouldBe(LimitKind.Axis2);
    }

    [Theory]
    [InlineData(40, 195, LimitKind.HourAngleWest)]
    [InlineData(40, -15, LimitKind.HourAngleEast)]
    [InlineData(-40, 195, LimitKind.HourAngleEast)]
    [InlineData(-40, -15, LimitKind.HourAngleWest)]
    public void The_hour_angle_limit_is_named_by_its_side(double latitude, double axis1, LimitKind limit)
    {
        var limits = Limits(AlignmentMode.GermanPolar, latitude);

        Check(limits, limits.Home, new(axis1, 90)).Limit.ShouldBe(limit);
    }

    // An axis sent to an angle stops a step or two away from it.
    [Fact]
    public void Standing_a_hair_nearer_than_a_degree_does_not_stop_the_next_move()
    {
        var limits = Limits(AlignmentMode.AltAz, lowest: 0);

        Check(limits, new(0, 0.999), new(10, 0.999)).Why.ShouldBe(GymRefusal.None);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void An_angle_that_is_no_number_is_an_error(double angle)
    {
        var limits = Limits(AlignmentMode.AltAz);

        Should.Throw<ArgumentOutOfRangeException>(() => Check(limits, new(0, 5), new(angle, 5)));
        Should.Throw<ArgumentOutOfRangeException>(() => Check(limits, new(0, angle), new(0, 5)));
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 40)]
    [InlineData(AlignmentMode.GermanPolar, -40)]
    [InlineData(AlignmentMode.Polar, 40)]
    [InlineData(AlignmentMode.AltAz, -40)]
    public void The_limits_taken_one_by_one_agree_with_the_least_of_them(AlignmentMode mode, double latitude)
    {
        var limits = Limits(mode, latitude, lowest: 10);
        var spares = new double[GymLimits.Kinds.Length];
        for (var axis1 = -180; axis1 <= 260; axis1 += 20)
        {
            for (var axis2 = -180; axis2 <= 260; axis2 += 20)
            {
                limits.Spares(new(axis1, axis2), spares);
                spares.Min().ShouldBe(limits.Margin(new(axis1, axis2))!.Value, 1e-9, $"{axis1}, {axis2}");
            }
        }
    }

    // ---- The range ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(40, 35, true)]
    [InlineData(40, 20, true)]
    [InlineData(40, 45, false)]
    [InlineData(40, 40.5, false)]
    [InlineData(40, -35, false)] // through the range and out at the other side
    [InlineData(20, 30, true)]
    [InlineData(20, 31, false)]
    public void A_start_outside_the_range_may_only_come_nearer(double from, double to, bool allowed)
    {
        var limits = Limits(AlignmentMode.AltAz, home: new(0, 40));

        var answer = Check(limits, new(from, 40), new(to, 40), GymWorlds.Narrow);

        answer.Why.ShouldBe(allowed ? GymRefusal.None : GymRefusal.OutsideRange);
    }

    [Fact]
    public void Each_side_of_the_range_has_its_own_width()
    {
        var limits = Limits(AlignmentMode.AltAz, home: new(0, 40));
        AxisPosition home = new(0, 40);
        var range = new GymRange(10, 20, 15, 25);
        bool Allowed(double axis1, double axis2) =>
            Check(limits, home, new(axis1, axis2), range).Why == GymRefusal.None;

        Allowed(-10, 40).ShouldBeTrue();
        Allowed(-11, 40).ShouldBeFalse();
        Allowed(20, 40).ShouldBeTrue();
        Allowed(21, 40).ShouldBeFalse();
        Allowed(0, 25).ShouldBeTrue();
        Allowed(0, 24).ShouldBeFalse();
        Allowed(0, 65).ShouldBeTrue();
        Allowed(0, 66).ShouldBeFalse();
    }

    [Theory]
    [InlineData(80, 105, true)]
    [InlineData(110, 125, true)]
    [InlineData(79.995, 90, true)] // an axis stops a hair from where it was sent
    [InlineData(79, 90, false)]
    [InlineData(111, 90, false)]
    [InlineData(90, 74, false)]
    [InlineData(90, 126, false)]
    public void The_range_holds_what_is_inside_it(double axis1, double axis2, bool inside) =>
        new GymRange(10, 20, 25, 25).Holds(new(90, 100), new(axis1, axis2)).ShouldBe(inside);

    [Fact]
    public void The_range_holds_nothing_over_180_degrees_away() =>
        new GymRange(300, 300, 300, 300).Holds(new(0, 0), new(181, 0)).ShouldBeFalse();

    [Fact]
    public void The_range_never_passes_180_degrees_from_home()
    {
        var limits = Limits(AlignmentMode.AltAz, home: new(0, 40));
        bool Allowed(double to, double origin) => Check(limits, new(0, 40), new(to, 40),
            new GymRange(300, 300, 10, 10), origin: new(origin, 40)).Why == GymRefusal.None;

        Allowed(180, 0).ShouldBeTrue();
        Allowed(181, 0).ShouldBeFalse();
        Allowed(-180, 0).ShouldBeTrue();
        Allowed(-181, 0).ShouldBeFalse();
        // Nor when the range is counted from somewhere else.
        Allowed(180, 10).ShouldBeTrue();
        Allowed(181, 10).ShouldBeFalse();
        Allowed(-181, -10).ShouldBeFalse();
        // Nor from there, though home is nearer.
        Allowed(170, -10).ShouldBeTrue();
        Allowed(171, -10).ShouldBeFalse();
    }

    // ---- What the cable check cleared --------------------------------------------------------------------

    [Fact]
    public void A_pair_of_angles_the_cable_check_did_not_visit_is_refused()
    {
        var limits = Limits(AlignmentMode.AltAz, home: new(0, 40));
        AxisPosition home = new(0, 40);
        var cleared = new GymArea();
        for (var axis1 = -30; axis1 <= 30; axis1 += 15) cleared.Swept(axis1, -30, 30);

        Check(limits, home, new(30, 70), cleared: cleared).Why.ShouldBe(GymRefusal.None);
        Check(limits, home, new(35, 40), cleared: cleared).ShouldBe(
            new GymPathAnswer(GymRefusal.NotCleared, null, new AxisPosition(31, 40), 30));
        // The cable check itself has nothing to go by.
        Check(limits, home, new(35, 40)).Why.ShouldBe(GymRefusal.None);
    }

    [Fact]
    public void Every_pair_of_angles_is_looked_at_and_not_only_the_straight_line()
    {
        var limits = Limits(AlignmentMode.AltAz, home: new(0, 40));
        var cleared = new GymArea();
        for (var axis1 = 0; axis1 <= 10; axis1++) cleared.Swept(axis1, axis1 == 10 ? 1 : 0, 10);
        for (var step = 0; step <= 10; step++) cleared.IsClear(new(step, step)).ShouldBeTrue();

        var answer = Check(limits, new(0, 40), new(10, 50), cleared: cleared);

        answer.ShouldBe(new GymPathAnswer(GymRefusal.NotCleared, null, new AxisPosition(10, 40), 9));
    }

    // ---- Where a run starts ------------------------------------------------------------------------------

    [Fact]
    public void An_alt_az_mount_with_home_on_its_horizon_limit_is_given_a_place_to_start()
    {
        var limits = Limits(AlignmentMode.AltAz, lowest: 0);
        limits.Home.ShouldBe(new AxisPosition(0, 0));

        limits.Origin().ShouldBe(new AxisPosition(0, 1));

        Check(limits, limits.Home, limits.Origin()!.Value, GymWorlds.Narrow, origin: limits.Origin())
            .Why.ShouldBe(GymRefusal.None);
    }

    [Fact]
    public void Home_is_where_a_run_starts_if_it_has_enough_to_spare()
    {
        Limits(AlignmentMode.GermanPolar).Origin().ShouldBe(new AxisPosition(90, 90));
        Limits(AlignmentMode.AltAz, lowest: 29, home: new(3.5, 0)).Origin().ShouldBe(new AxisPosition(3.5, 30));
        Limits(AlignmentMode.AltAz, lowest: 30, home: new(3.5, 0)).Origin().ShouldBeNull();
    }

    [Fact]
    public void The_limits_do_not_change_with_the_geometry_they_came_from()
    {
        var options = Options(AlignmentMode.AltAz);
        var geometry = new AxisGeometry(options.Geometry);
        var limits = GymLimits.From(options);
        var before = limits.Margin(new(0, 5));

        geometry.Use(options.Geometry with { UpperLimitYDegrees = 6, LowerLimitYDegrees = 4 });

        limits.Margin(new(0, 5)).ShouldBe(before);
    }

    // ---- The table of mount types in the design ----------------------------------------------------------

    // The travel between the limits is the table's. A degree is kept clear at each end where a limit is what stops it.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar, false, 210, 208)]
    [InlineData(AlignmentMode.GermanPolar, true, 210, 208)]
    [InlineData(AlignmentMode.Polar, false, 230, 228)]
    [InlineData(AlignmentMode.Polar, true, 230, 228)]
    [InlineData(AlignmentMode.AltAz, false, 360, 360)]
    [InlineData(AlignmentMode.AltAz, true, 360, 360)]
    public void The_same_range_is_cut_alike_on_both_sides_of_the_equator(
        AlignmentMode mode, bool mirrored, int table, int reach)
    {
        foreach (var latitude in (double[])[40, -40])
        {
            var limits = Limits(mode, latitude, mirrored: mirrored);
            var (x, y) = (limits.Home.Axis1Degrees, limits.Home.Axis2Degrees);
            int Inside(int way) => Enumerable.Range(1, 180)
                .TakeWhile(d => limits.Margin(new(x + way * d, y)) >= 0).Count();
            int Reach(int way) => Enumerable.Range(1, 200)
                .TakeWhile(d => Check(limits, limits.Home, new(x + way * d, y)).Why == GymRefusal.None).Count();

            (Inside(-1) + Inside(1)).ShouldBe(table, $"{latitude}");
            Reach(-1).ShouldBe(reach / 2, $"{latitude}, minus");
            Reach(1).ShouldBe(reach / 2, $"{latitude}, plus");
        }
    }
}
