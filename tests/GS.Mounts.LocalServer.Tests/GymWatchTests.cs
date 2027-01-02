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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>When a move of Gym ends the run.</summary>
public sealed class GymWatchTests
{
    private static readonly object Connection = new();
    private static readonly GymLimits Limits = LimitsWith(lowest: 0);

    // Ten seconds for it: 1 degree a second on axis 1, half of that on axis 2.
    private static readonly GymLeg Leg = new(
        new AxisPosition(90, 90), new AxisPosition(100, 95), TimeSpan.FromSeconds(10), StopsBefore: 5, Connection);

    private static GymLimits LimitsWith(double lowest) => GymLimits.From(new PointingOptions
    {
        Geometry = new GeometryOptions(AlignmentMode.GermanPolar, 40)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15
        },
        Site = new ObservingSite(40, 0, 0), HomePosition = new(90, 90), ParkPosition = new(90, 90),
        MinimumAltitudeDegrees = lowest
    });

    private static GymMountInfo At(double axis1, double axis2) => new(
        Connection, new AxisPosition(axis1, axis2), Stale: false, Moving: true, Tracking: false, Parked: false,
        Fault: null, Linked: true, Stops: 5, OtherClient: false, SupplyLow: false, Busy: null);

    private static GymEnd Look(GymWatch watch, GymMountInfo? now, double seconds) =>
        watch.Look(now, Limits, TimeSpan.FromSeconds(seconds));

    public static TheoryData<GymEnd, GymMountInfo?> Ends => new()
    {
        { GymEnd.LinkLost, null },
        { GymEnd.LinkLost, At(91, 90.5) with { Linked = false, Stale = true } },
        { GymEnd.LinkLost, At(91, 90.5) with { Connection = new object() } },
        { GymEnd.Stopped, At(91, 90.5) with { Stops = 6 } },
        // A fault stops the mount too, and says more.
        { GymEnd.Fault, At(91, 90.5) with { Fault = "The axis did not stop", Stops = 6 } },
        { GymEnd.Stale, At(91, 90.5) with { Stale = true } },
        { GymEnd.Stale, At(double.NaN, 90.5) },
        { GymEnd.LeftPath, At(88.9, 90.5) },
        { GymEnd.LeftPath, At(101.1, 90.5) },
        { GymEnd.LeftPath, At(91, 88.9) },
        { GymEnd.LeftPath, At(91, 96.1) },
        { GymEnd.OtherClient, At(91, 90.5) with { OtherClient = true } },
        // That only brakes: what has to stop at once comes first.
        { GymEnd.LeftPath, At(91, 96.1) with { OtherClient = true } }
    };

    [Theory, MemberData(nameof(Ends))]
    public void A_move_is_ended(GymEnd end, GymMountInfo? now) => Look(new GymWatch(Leg), now, 1).ShouldBe(end);

    [Fact]
    public void A_limit_set_during_the_move_ends_it()
    {
        var watch = new GymWatch(Leg);
        Look(watch, At(91, 90.5), 1).ShouldBe(GymEnd.None);

        // The pole stands at 40 degrees.
        watch.Look(At(92, 91), LimitsWith(lowest: 50), TimeSpan.FromSeconds(2)).ShouldBe(GymEnd.PastLimit);
    }

    // It began past the limit, which the check of the path allows only for a move away from it.
    [Fact]
    public void A_move_away_from_a_limit_is_left_alone_until_it_turns_back()
    {
        var watch = new GymWatch(Leg with { From = new(-20, 90), To = new(-10, 90) });

        Look(watch, At(-20, 90), 0.1).ShouldBe(GymEnd.None);
        Look(watch, At(-19, 90), 1).ShouldBe(GymEnd.None);
        Look(watch, At(-20.5, 90), 2).ShouldBe(GymEnd.PastLimit);
    }

    [Fact]
    public void A_steady_move_may_run_on_within_its_room_and_no_further()
    {
        // 5 degrees of room, past its end only.
        var steady = Leg with { To = new(100, 90), Rate = 1 };
        var watch = new GymWatch(steady);
        for (var second = 1; second <= 14; second++)
            Look(watch, At(90 + second, 90), second).ShouldBe(GymEnd.None, $"{second}");

        Look(watch, At(105.1, 90), 15.1).ShouldBe(GymEnd.LeftPath);
        Look(new GymWatch(steady), At(88.9, 90), 0.1).ShouldBe(GymEnd.LeftPath);
    }

    [Fact]
    public void A_move_that_goes_as_planned_is_left_alone()
    {
        var watch = new GymWatch(Leg);

        for (var second = 0.0; second <= 10; second += 0.1)
            Look(watch, At(90 + second, 90 + second / 2), second).ShouldBe(GymEnd.None, $"{second}");
        Look(watch, At(100.9, 95.9), 10.1).ShouldBe(GymEnd.None);
    }

    [Theory]
    [InlineData(91, 90)]
    [InlineData(90, 91)]
    public void An_axis_that_does_not_move_for_3_seconds_ends_it(double axis1, double axis2)
    {
        var watch = new GymWatch(Leg);
        // The other axis goes on all the while.
        GymMountInfo Reading(double since) => At(
            axis1 == 90 ? 90 : 91 + since, axis2 == 90 ? 90 : 91 + since);

        Look(watch, At(axis1, axis2), 0.1).ShouldBe(GymEnd.None);
        Look(watch, Reading(2), 2.9).ShouldBe(GymEnd.None);
        Look(watch, Reading(2.1), 3).ShouldBe(GymEnd.NotMoving);
    }

    [Fact]
    public void An_axis_that_stops_on_the_way_ends_it_3_seconds_later()
    {
        var watch = new GymWatch(Leg);
        Look(watch, At(93, 91.5), 3).ShouldBe(GymEnd.None);

        // A hair's movement is not the axis going on.
        Look(watch, At(93.001, 92), 5.9).ShouldBe(GymEnd.None);
        Look(watch, At(93.002, 92.1), 6).ShouldBe(GymEnd.NotMoving);
    }

    [Fact]
    public void An_axis_that_has_arrived_is_not_taken_to_be_stuck()
    {
        var watch = new GymWatch(Leg);

        for (var second = 1; second <= 25; second++)
            Look(watch, At(90 + second * 0.4, 95), second).ShouldBe(GymEnd.None, $"{second}");

        // Nor one that was not told to move.
        var one = new GymWatch(Leg with { To = new(100, 90) });
        for (var second = 1; second <= 10; second++)
            Look(one, At(90 + second, 90), second).ShouldBe(GymEnd.None, $"{second}");
    }

    [Fact]
    public void A_move_over_twice_its_time_and_10_seconds_ends_it()
    {
        var watch = new GymWatch(Leg);
        for (var second = 1; second <= 30; second++)
            Look(watch, At(90 + second * 0.3, 90 + second * 0.15), second).ShouldBe(GymEnd.None, $"{second}");

        Look(watch, At(99.1, 94.6), 30.1).ShouldBe(GymEnd.TooLong);
    }

    [Fact]
    public void Only_three_endings_brake_in_the_usual_way() =>
        Enum.GetValues<GymEnd>().Where(GymWatch.IsMild).ShouldBe(
            [GymEnd.OtherClient, GymEnd.PageLeft, GymEnd.NotWatching], ignoreOrder: true);
}
