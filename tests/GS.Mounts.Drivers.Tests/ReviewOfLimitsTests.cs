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
using GS.Mounts.Core.Pointing;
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
        // These tests are of the limit and not of the guard before it, which would send the second GoTo to the other
        // side of the pier: so there is no margin.
        actions = actions with { TrackingLimitMarginMinutes = 0 };
        var h = new LayerHarness(slot: s => s with { Park = Parks, LimitActions = actions });
        h.SlewTo(h.At(-0.5, 20));
        h.SlewTo(h.At(19.75 / 15, 20));
        h.Faults.ShouldBeEmpty();
        return h;
    }

    private static readonly LimitActionSettings ParkAtSafe =
        new() { Meridian = LimitAction.Park, MeridianPark = "Safe" };

    private static List<LayerNote> Notes(LayerHarness h)
    {
        var notes = new List<LayerNote>();
        h.Layer.Noted += (_, note) =>
        {
            lock (notes) notes.Add(note);
        };
        return notes;
    }

    [Fact]
    public void Tracking_turned_off_by_stopping_an_axis_is_logged_and_so_is_turning_it_on_again()
    {
        using var h = new LayerHarness();
        var notes = Notes(h);

        h.Layer.Tracking = true;
        h.Layer.StopAxis(Axis.Axis1, instant: false);
        h.Layer.Tracking = true;

        notes.Where(n => n.Method == "set_Tracking").Select(n => n.Message).ShouldBe(["True", "False", "True"]);
    }

    [Fact]
    public void A_limit_met_by_a_move_command_is_not_logged_as_parking()
    {
        using var h = NearTheMeridianLimit(ParkAtSafe);
        var notes = Notes(h);
        h.Layer.MoveAxis(Axis.Axis1, 0.05);

        h.Elapse(30, 1);

        h.Faults.ShouldHaveSingleItem();
        notes.Single(n => n.Method == "CheckAxisLimits").Message
            .ShouldEndWith("Park: False | Position:  | Stop Tracking: True");
    }

    [Fact]
    public void A_guide_rate_that_is_too_high_says_how_high_it_may_be()
    {
        using var h = new LayerHarness();

        var refused = Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.GuideRateRightAscension = 1000);

        refused.Message.ShouldContain($"no more than {h.Options.MaximumAxisRate}");
    }

    // The stop arrives as the limit is reported, before the park it asked for has begun.
    [Theory]
    [InlineData("abort")]
    [InlineData("axis")]
    [InlineData("emergency")]
    public void A_stop_that_follows_the_limit_prevents_its_park(string stop)
    {
        using var h = NearTheMeridianLimit(ParkAtSafe);
        var parking = new List<string>();
        h.Layer.ParkingAtLimit += (_, started) => parking.Add(started.Name);
        h.Layer.Faulted += (_, _) =>
        {
            if (stop == "abort") h.Layer.AbortSlew();
            else if (stop == "axis") h.Layer.StopAxis(Axis.Axis1, instant: true);
            else h.Layer.EmergencyStop();
        };

        h.Elapse(180, 5);

        // The park a limit asks for is made or let go on another thread, and no wait of a length shows that it was let
        // go. The asking is over, as every look was made on this thread: so when as many have been settled as were
        // asked for, none is still to come.
        h.Layer.LimitParksAsked.ShouldBeGreaterThan(0, "the limit asked for no park");
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == h.Layer.LimitParksAsked, TimeSpan.FromSeconds(30))
            .ShouldBeTrue("the park the limit asked for was neither made nor let go");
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

        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The west hour angle limit was passed; the mount was stopped");
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_nudge_with_stop_tracking_stops_at_the_limit_itself()
    {
        using var h = NearTheMeridianLimit(new LimitActionSettings());
        h.Layer.MoveAxis(Axis.Axis2, 0.001);

        h.Elapse(180, 5);

        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The west hour angle limit was passed; the mount was stopped");
    }

    [Fact]
    public void The_commanded_axis_may_not_go_further_past_whatever_tracking_is_allowed()
    {
        using var h = NearTheMeridianLimit(new LimitActionSettings { TrackingLimitDegrees = 5 });
        h.Elapse(180, 5);

        // Westward, further past the flip angle, which a move is held to whatever tracking is allowed. Refused, it
        // leaves the mount tracking.
        Should.Throw<InvalidOperationException>(
                () => h.Layer.MoveAxis(Axis.Axis1, h.Layer.DesiredRate(Axis.Axis1) * 20))
            .Message.ShouldBe("The move would go further past the west hour angle limit");
        h.Elapse(10, 1);

        h.Faults.ShouldBeEmpty();
        h.Layer.Tracking.ShouldBeTrue();
    }
}
