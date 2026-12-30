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

/// <summary>What the limit settings make a tracking mount do.</summary>
public sealed class LimitOptionTests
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

    // Tracking a quarter of a degree short of the 20 degree hour angle limit: a minute of time reaches it.
    private static (LayerHarness Harness, List<string> Parked) NearTheMeridianLimit(
        LimitActionSettings actions, string chosen = "Usual")
    {
        // These tests are of the limit and not of the guard before it, which would send the second GoTo to the other
        // side of the pier: so there is no margin.
        actions = actions with { TrackingLimitMarginMinutes = 0 };
        var h = new LayerHarness(slot: s => s with
        {
            Park = Parks with { Name = chosen }, LimitActions = actions
        });
        var parked = new List<string>();
        h.Layer.ParkingAtLimit += (_, parking) => parked.Add(parking.Name);
        // First east of the meridian, so that the mount comes to the limit without having flipped.
        h.SlewTo(h.At(-0.5, 20));
        h.SlewTo(h.At(19.75 / 15, 20));
        h.Faults.ShouldBeEmpty();
        return (h, parked);
    }

    [Fact]
    public void Tracking_stops_at_the_limit_unless_chosen_otherwise()
    {
        var (h, parked) = NearTheMeridianLimit(new LimitActionSettings());
        using var disposing = h;

        h.Elapse(180, 5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The west hour angle limit was passed; the mount was stopped");
        parked.ShouldBeEmpty();
    }

    [Fact]
    public void A_tracking_limit_lets_it_run_on_by_that_much()
    {
        var (h, _) = NearTheMeridianLimit(new LimitActionSettings { TrackingLimitDegrees = 1 });
        using var disposing = h;

        h.Elapse(180, 5); // half a degree past the limit
        h.Layer.Tracking.ShouldBeTrue();
        h.Elapse(240, 5); // a degree and a half past it

        h.Layer.Tracking.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Doing_nothing_and_limits_off_leave_it_tracking(bool on)
    {
        var (h, _) = NearTheMeridianLimit(
            new LimitActionSettings { On = on, Meridian = on ? LimitAction.Nothing : LimitAction.StopTracking });
        using var disposing = h;

        h.Elapse(600, 10);

        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
    }

    [Fact]
    public void Park_stops_and_goes_to_the_chosen_position_once()
    {
        var (h, parked) = NearTheMeridianLimit(
            new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Safe" });
        using var disposing = h;

        h.ElapseUntilStoppedByALimit(180);

        SpinWait.SpinUntil(() => h.Layer.AtPark, TimeSpan.FromSeconds(30)).ShouldBeTrue("not parked");
        h.Position().Axis2Degrees.ShouldBe(60, 0.01);
        h.Elapse(60, 5); // the park is over: later looks at the limits ask for no other
        h.Layer.LimitParksAsked.ShouldBe(1);
        h.Faults.ShouldHaveSingleItem();
        SpinWait.SpinUntil(() => parked.Count > 0, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        parked.ShouldBe(["Safe"]);
    }

    // The mount's own chosen park is somewhere else, so that parking there instead would show.
    [Fact]
    public void A_limit_can_park_at_Default()
    {
        var (h, parked) = NearTheMeridianLimit(
            new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Default" }, chosen: "Safe");
        using var disposing = h;

        h.ElapseUntilStoppedByALimit(180);

        SpinWait.SpinUntil(() => h.Layer.AtPark, TimeSpan.FromSeconds(30)).ShouldBeTrue("not parked");
        h.Position().Axis1Degrees.ShouldBe(90, 0.01);
        h.Position().Axis2Degrees.ShouldBe(90, 0.01);
        h.Elapse(60, 5); // the park is over: later looks at the limits ask for no other
        h.Layer.LimitParksAsked.ShouldBe(1);
        h.Faults.ShouldHaveSingleItem();
        SpinWait.SpinUntil(() => parked.Count > 0, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        parked.ShouldBe(["Default"]);
    }

    [Fact]
    public void A_park_position_since_deleted_only_stops()
    {
        var (h, parked) = NearTheMeridianLimit(
            new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Gone" });
        using var disposing = h;

        h.ElapseUntilStoppedByALimit(180);

        // Asked for on this thread, though made on another: none asked for is none to come.
        h.Layer.LimitParksAsked.ShouldBe(0);
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        parked.ShouldBeEmpty();
    }

    // The horizon limit holds a German mount tracking in the western sky; this target is some 22 degrees up there.
    private static LayerHarness WithAHighHorizon(LimitActionSettings actions) => new(slot: s => s with
    {
        Limits = new LimitSettings(30, 90, 90), LimitActions = actions
    });

    [Fact]
    public void A_slew_below_the_horizon_limit_is_refused_unless_slews_are_left_out()
    {
        using (var held = WithAHighHorizon(new LimitActionSettings()))
        {
            held.Layer.Tracking = true;
            Should.Throw<Exception>(() => held.Layer.SlewToCoordinates(held.At(4.5, 10)));
        }
        using var free = WithAHighHorizon(
            new LimitActionSettings { HorizonLimitsSlews = false, Horizon = LimitAction.Nothing });
        free.Layer.Tracking = true;

        free.Layer.SlewToCoordinates(free.At(4.5, 10));

        free.Horizontal().AltitudeDegrees.ShouldBeLessThan(30);
        free.Elapse(30, 5);
        free.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_slew_allowed_below_the_horizon_limit_still_stops_tracking_there()
    {
        using var h = WithAHighHorizon(new LimitActionSettings { HorizonLimitsSlews = false });
        h.Layer.Tracking = true;

        h.Layer.SlewToCoordinates(h.At(4.5, 10));
        h.Elapse(5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem().ShouldBe("The horizon limit was passed; the mount was stopped");
    }

    [Fact]
    public void The_factory_takes_the_choices_from_the_slot()
    {
        using var h = new LayerHarness(slot: s => s with
        {
            Park = Parks,
            LimitActions = new LimitActionSettings
            {
                TrackingLimitDegrees = 5, Horizon = LimitAction.Park, HorizonPark = "Safe"
            }
        });

        h.Options.TrackingLimitDegrees.ShouldBe(5);
        h.Options.HorizonPark.ShouldBe(new LimitPark("Safe", new AxisPosition(90, 60)));
        h.Options.MeridianPark.ShouldBeNull();
    }
}
