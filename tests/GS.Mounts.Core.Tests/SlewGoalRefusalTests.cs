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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Which limit is why a slew's goal has no answer, and which axis is past its travel.</summary>
public sealed class SlewGoalRefusalTests
{
    private static readonly DateTime Start = new(2026, 3, 1, 22, 0, 0, DateTimeKind.Utc);

    private static AxisGeometry Fork(double highestAxis2 = 80) =>
        new(new(AlignmentMode.Polar, 51.5)
        {
            AxisLimitXDegrees = 100, LowerLimitYDegrees = -10, UpperLimitYDegrees = highestAxis2
        });

    // A star at declination 20 whose hour angle is this many degrees more for each hour after the start.
    private static SlewGoal Star(AxisGeometry geometry, double hourAngle, double? lowest = null) =>
        SlewGoal.Equatorial(
            geometry, new(0, 20), utc => hourAngle / 15 + (utc - Start).TotalHours, lowest, forceFlip: false);

    [Fact]
    public void A_goal_out_of_reach_names_the_limit_until_it_has_an_answer()
    {
        var goal = Star(Fork(), 101);

        goal.At(Start, new(0, 20), first: true).ShouldBeNull();
        goal.Refused.ShouldBe(LimitKind.Axis1);

        goal.At(Start.AddHours(-1), new(0, 20), first: true).ShouldNotBeNull();
        goal.Refused.ShouldBeNull();
    }

    [Fact]
    public void A_goal_that_goes_out_of_reach_after_its_first_answer_names_the_limit()
    {
        var goal = Star(Fork(), 99);
        goal.At(Start, new(0, 20), first: true).ShouldNotBeNull();

        goal.At(Start.AddHours(1), new(99, 20), first: false).ShouldBeNull();
        goal.Refused.ShouldBe(LimitKind.Axis1);

        goal.At(Start, new(99, 20), first: false).ShouldNotBeNull();
        goal.Refused.ShouldBeNull();
    }

    // Past the travel of axis 1 as well: the horizon is looked at first.
    [Fact]
    public void A_goal_not_accepted_names_the_horizon()
    {
        var goal = Star(Fork(), 180, lowest: 0);

        goal.At(Start, new(0, 20), first: true).ShouldBeNull();

        goal.Refused.ShouldBe(LimitKind.Horizon);
    }

    [Fact]
    public void Fixed_axes_name_no_limit()
    {
        var goal = SlewGoal.Axes(new(400, 400));

        goal.At(Start, new(0, 0), first: true).ShouldNotBeNull();

        goal.Refused.ShouldBeNull();
    }

    // The ordinary way is open, and axis 2 cannot go through the pole. With axis 2 free to, axis 1 stops that way.
    [Theory]
    [InlineData(20, 80, LimitKind.Axis2)]
    [InlineData(20, 180, LimitKind.Axis1)]
    public void A_flip_of_a_fork_that_is_refused_names_the_axis_that_stops_the_other_way(
        double axis1, double highestAxis2, LimitKind kind)
    {
        var geometry = Fork(highestAxis2);
        var at = new AxisPosition(axis1, 20);
        var goal = SlewGoal.Horizontal(geometry, geometry.ToHorizontal(geometry.MountToApp(at)), forceFlip: true);

        goal.At(Start, at, first: true).ShouldBeNull();

        goal.Refused.ShouldBe(kind);
    }

    // Axis 1 may turn 100 degrees, with a tolerance of one arc second, and axis 2 may go up to 80 with none.
    [Theory]
    [InlineData(100, 80, null)]
    [InlineData(100.0002, 80, null)]
    [InlineData(-101, 20, LimitKind.Axis1)]
    [InlineData(20, -11, LimitKind.Axis2)]
    [InlineData(103, 82, LimitKind.Axis1)]
    [InlineData(102, 83, LimitKind.Axis2)]
    [InlineData(102, 82, LimitKind.Axis1)]
    [InlineData(100.0002, 80.0001, LimitKind.Axis2)]
    public void The_axis_past_its_travel_is_named(double axis1, double axis2, LimitKind? kind)
    {
        var geometry = Fork();
        var at = new AxisPosition(axis1, axis2);

        geometry.AxisPassed(at).ShouldBe(kind);

        geometry.IsWithinAxisLimits(at).ShouldBe(kind is null);
    }

    [Fact]
    public void A_German_mount_has_no_axis_past_its_travel()
    {
        var geometry = new AxisGeometry(new(AlignmentMode.GermanPolar, 51.5));
        var home = new AxisPosition(90, 90);
        geometry.IsWithinAxisLimits(home).ShouldBeFalse();

        geometry.AxisPassed(home).ShouldBeNull();
        geometry.OutOfReach(home).ShouldBeNull();
    }

    [Theory]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public void A_flip_of_another_mount_is_limited_by_axis_1(AlignmentMode mode) =>
        new AxisGeometry(new(mode, 51.5)).FlipLimit(new(-20, 20)).ShouldBe(LimitKind.Axis1);
}
