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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Faults found by the review of the limit options.</summary>
public sealed class ReviewOfLimitsTests
{
    private static readonly ParkSettings Parks = new()
    {
        Name = "Usual",
        Positions =
        [
            new ParkPosition("Usual", new AxisPosition(90, 90)),
            new ParkPosition("Safe", new AxisPosition(90, 60))
        ]
    };

    // Tracking a quarter of a degree short of the 20 degree hour angle limit, not having flipped.
    private static LayerHarness NearTheMeridianLimit(LimitActionSettings actions)
    {
        var h = new LayerHarness(slot: s => s with { Park = Parks, LimitActions = actions });
        h.SlewTo(h.At(-0.5, 20));
        h.SlewTo(h.At(19.75 / 15, 20));
        h.Faults.ShouldBeEmpty();
        return h;
    }

    private static readonly LimitActionSettings ParkAtSafe =
        new() { Meridian = LimitAction.Park, MeridianPark = "Safe" };

    // The stop arrives as the limit is reported, before the park it asked for has begun.
    [Theory]
    [InlineData("abort")]
    [InlineData("axis")]
    [InlineData("emergency")]
    public void A_stop_that_follows_the_limit_prevents_its_park(string stop)
    {
        using var h = NearTheMeridianLimit(ParkAtSafe);
        var parking = new List<string>();
        h.Layer.ParkingAtLimit += (_, name) => parking.Add(name);
        h.Layer.Faulted += (_, _) =>
        {
            if (stop == "abort") h.Layer.AbortSlew();
            else if (stop == "axis") h.Layer.StopAxis(Axis.Axis1, instant: true);
            else h.Layer.EmergencyStop();
        };

        h.Elapse(180, 5);

        Thread.Sleep(500);
        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        parking.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(LimitAction.StopTracking, 5.0)]
    [InlineData(LimitAction.Nothing, 0.0)]
    public void A_declination_nudge_does_not_stop_tracking_that_is_allowed_past_the_limit(
        LimitAction action, double allowance)
    {
        using var h = NearTheMeridianLimit(
            new LimitActionSettings { Meridian = action, TrackingLimitDegrees = allowance });
        h.Elapse(180, 5); // half a degree past the limit
        h.Layer.Tracking.ShouldBeTrue();

        h.Layer.MoveAxis(Axis.Axis2, 0.05);
        h.Elapse(60, 5);

        h.Faults.ShouldBeEmpty();
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.MoveAxis(Axis.Axis2, 0);
    }

    [Fact]
    public void Tracking_during_a_nudge_still_stops_at_the_end_of_its_allowance()
    {
        using var h = NearTheMeridianLimit(new LimitActionSettings { TrackingLimitDegrees = 1 });
        h.Elapse(120, 5);
        h.Layer.MoveAxis(Axis.Axis2, 0.001);

        h.Elapse(600, 5);

        h.Faults.ShouldHaveSingleItem().ShouldContain("hour angle");
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_nudge_with_stop_tracking_stops_at_the_limit_itself()
    {
        using var h = NearTheMeridianLimit(new LimitActionSettings());
        h.Layer.MoveAxis(Axis.Axis2, 0.001);

        h.Elapse(180, 5);

        h.Faults.ShouldHaveSingleItem().ShouldContain("hour angle");
    }

    [Fact]
    public void The_commanded_axis_is_still_stopped_going_further_past()
    {
        using var h = NearTheMeridianLimit(new LimitActionSettings { TrackingLimitDegrees = 5 });
        h.Elapse(180, 5);

        // Westward, further past the flip angle, which a move is held to whatever tracking is allowed.
        h.Layer.MoveAxis(Axis.Axis1, h.Layer.DesiredRate(Axis.Axis1) * 20);
        h.Elapse(10, 1);

        h.Faults.ShouldHaveSingleItem().ShouldContain("hour angle");
    }
}
