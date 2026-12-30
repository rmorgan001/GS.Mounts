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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Start up, tracking and the limits enforced while tracking (spec sections 9.2 and 15).</summary>
public sealed class PointingLayerTrackingTests
{
    private const double Sidereal = 15.0410671787 / 3600; // degrees per second

    public static TheoryData<AlignmentMode, double> Mounts => new()
    {
        { AlignmentMode.GermanPolar, 51.5 }, { AlignmentMode.GermanPolar, -33 },
        { AlignmentMode.Polar, 51.5 }, { AlignmentMode.Polar, -33 },
        { AlignmentMode.AltAz, 51.5 }, { AlignmentMode.AltAz, -33 }
    };

    /// <summary>A target every mount can reach: an hour west of the meridian, near the zenith side of the equator.</summary>
    private static EquatorialCoordinates Easy(LayerHarness h) => h.At(1, h.Options.Geometry.LatitudeDegrees > 0 ? 20 : -5);

    [Theory]
    [MemberData(nameof(Mounts))]
    public void A_mount_just_switched_on_is_set_to_its_home_position(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);

        var position = h.Position();

        position.Axis1Degrees.ShouldBe(h.Options.HomePosition.Axis1Degrees, 1e-3);
        position.Axis2Degrees.ShouldBe(h.Options.HomePosition.Axis2Degrees, 1e-3);
        h.Layer.AtHome.ShouldBeTrue();
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_mount_that_kept_its_position_is_left_alone()
    {
        using var h = new LayerHarness(beforeStart: x => x.Driver.SetAxisPosition(Axis.Axis1, 36_000 * 40));

        h.Position().Axis1Degrees.ShouldBe(40, 1e-6);
    }

    [Fact]
    public void A_parked_mount_is_set_to_its_park_position_whatever_it_says()
    {
        using var h = new LayerHarness(
            slot: s => s with
            {
                Park = new ParkSettings { AtPark = true, Name = "Roof", Positions = [new ParkPosition("Roof", new(60, 70))] }
            },
            beforeStart: x => x.Driver.SetAxisPosition(Axis.Axis1, 36_000 * 40));

        h.Position().ShouldBe(new AxisPosition(60, 70));
        h.Layer.AtPark.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Mounts))]
    public void Tracking_holds_the_target(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        var target = Easy(h);
        h.SlewTo(target);
        // An altazimuth mount follows the target itself; an equatorial one holds wherever the slew left it.
        var held = mode == AlignmentMode.AltAz ? target : h.Pointing();

        h.Elapse(600);

        h.ErrorArcseconds(held).ShouldBeLessThan(1);
        h.Faults.ShouldBeEmpty();
    }

    // A slew ends within its precision, not exactly on target. The correction an altazimuth mount then makes is
    // part of the slew: once it has stopped slewing, what it reports must not still be moving to the target.
    [Theory]
    [MemberData(nameof(Mounts))]
    public void Nothing_moves_across_the_sky_after_a_slew_has_ended(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude, options: o => o with
        {
            Slew = o.Slew with { PrecisionDegrees = 0.02 }
        });
        var target = Easy(h);
        h.SlewTo(target);
        var arrived = h.Pointing();

        h.Elapse(10);

        h.ErrorArcseconds(arrived).ShouldBeLessThan(1);
        if (mode == AlignmentMode.AltAz) h.ErrorArcseconds(target).ShouldBeLessThan(2);
    }

    // Altazimuth rates are aimed from where the axes were when measured, whenever that was.
    [Fact]
    public void An_older_sample_does_not_bias_altazimuth_tracking()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        var target = Easy(h);
        h.SlewTo(target);

        for (var i = 0; i < 40; i++)
        {
            var sent = h.Clock.GetTimestamp() + 1;
            h.Clock.Advance(0.001);
            var position = h.Position();
            h.Clock.Advance(2.5); // acted on long after it was measured
            h.Layer.Update(position, sent);
        }
        h.Clock.Advance(1);

        h.ErrorArcseconds(target).ShouldBeLessThan(2);
    }

    [Theory]
    [MemberData(nameof(Mounts))]
    public void Switching_tracking_off_stops_the_axes(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        h.SlewTo(Easy(h));

        h.Layer.Tracking = false;
        var before = h.Position();
        h.Elapse(60);

        h.Position().ShouldBe(before);
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(Mounts))]
    public void Rate_offsets_move_the_pointing(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        var target = Easy(h);
        h.SlewTo(target);

        h.Layer.RightAscensionRate = 0.1;  // seconds of RA per sidereal second
        h.Layer.DeclinationRate = 1.5;     // arcseconds per second
        h.Elapse(600);

        var moved = new EquatorialCoordinates(
            Angles.Normalize24(target.RightAscensionHours + 0.1 * 600 * 1.0027379 / 3600),
            target.DeclinationDegrees + 1.5 * 600 / 3600);
        h.ErrorArcseconds(moved).ShouldBeLessThan(8);
    }

    [Theory]
    [InlineData(Axis.Axis1)]
    [InlineData(Axis.Axis2)]
    public void Move_axis_set_to_zero_restores_tracking_with_its_offsets(Axis axis)
    {
        using var h = new LayerHarness();
        h.SlewTo(Easy(h));
        h.Layer.RightAscensionRate = 0.1;
        h.Layer.DeclinationRate = 1.5;
        var before = h.Layer.DesiredRate(axis);

        h.Layer.MoveAxis(axis, 0.5);
        h.Elapse(2);
        h.Layer.MoveAxis(axis, 0);

        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.DesiredRate(axis).ShouldBe(before, 1e-9);
    }

    [Fact]
    public async Task Move_axis_set_to_zero_leaves_a_slew_going()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));

        h.Layer.MoveAxis(Axis.Axis2, 0);

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldNotBe(SlewState.MoveAxis);
        await h.Interrupt(slew, h.Layer.AbortSlew);
    }

    [Fact]
    public void The_tracking_rate_can_be_changed_while_tracking()
    {
        using var h = new LayerHarness();
        h.SlewTo(Easy(h));

        h.Layer.TrackingRate = TrackingRate.Lunar;

        h.Layer.DesiredRate(Axis.Axis1)
            .ShouldBe(TrackingRates.ArcsecondsPerSecond(TrackingRate.Lunar) / 3600, 1e-12);
    }

    [Fact]
    public void Rate_offsets_are_refused_away_from_the_sidereal_rate()
    {
        using var h = new LayerHarness();
        h.Layer.TrackingRate = TrackingRate.Solar;

        Should.Throw<InvalidOperationException>(() => h.Layer.RightAscensionRate = 0.1);
        Should.Throw<InvalidOperationException>(() => h.Layer.DeclinationRate = 0.1);
    }

    // ITelescopeV4: the offsets apply to the sidereal rate only, and read zero at any other.
    [Theory]
    [InlineData(TrackingRate.Lunar)]
    [InlineData(TrackingRate.Solar)]
    [InlineData(TrackingRate.King)]
    public void Leaving_the_sidereal_rate_clears_the_rate_offsets(TrackingRate rate)
    {
        using var h = new LayerHarness();
        h.Layer.RightAscensionRate = 0.1;
        h.Layer.DeclinationRate = 0.5;

        h.Layer.TrackingRate = rate;

        h.Layer.RightAscensionRate.ShouldBe(0);
        h.Layer.DeclinationRate.ShouldBe(0);
        h.Layer.TrackingRate = TrackingRate.Sidereal;
        h.Layer.RightAscensionRate.ShouldBe(0);
        h.Layer.DeclinationRate.ShouldBe(0);
    }

    [Fact]
    public void An_unknown_tracking_rate_is_refused()
    {
        using var h = new LayerHarness();

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.TrackingRate = (TrackingRate)9);
    }

    [Fact]
    public void A_rate_changed_during_a_pulse_waits_for_the_pulse_to_end()
    {
        using var h = new LayerHarness();
        h.SlewTo(Easy(h));
        h.Layer.PulseGuide(GuideDirection.East, 1000);
        h.Link.Sent.Clear();

        h.Layer.TrackingRate = TrackingRate.Lunar;
        h.Layer.Update();

        h.Link.Sent.ShouldNotContain(c => c.StartsWith("tracking|1|"));
        var lunar = TrackingRates.ArcsecondsPerSecond(TrackingRate.Lunar) / 3600;
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(lunar, 1e-12);

        h.Pulses.Finish(Axis.Axis1);
        h.Layer.Update();

        h.Link.Sent.ShouldContain(c => c.StartsWith("tracking|1|"));
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33)]
    public void Tracking_stops_with_a_fault_past_the_hour_angle_limit(double latitude)
    {
        using var h = new LayerHarness(latitude: latitude, slot: s => s with { Limits = new LimitSettings(-90, 5, 5) });
        // East of the meridian but inside the limit, so the mount takes the side that tracks towards the west limit.
        h.Layer.Tracking = true;
        h.Layer.SlewToCoordinates(h.At(-0.2, 10));
        if (h.Layer.SideOfPier != PierSide.West) h.Layer.SideOfPier = PierSide.West;

        h.Elapse(3600, step: 5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The west hour angle limit was passed; the mount was stopped");
        h.Layer.Fault.ShouldBe(h.Faults[0]);
        // Stopped at the limit: 5 degrees of hour angle, within one update.
        (Angles.Normalize12(h.Lst() - h.Pointing().RightAscensionHours) * 15).ShouldBeLessThan(15);
        var stopped = h.Position();
        h.Elapse(60);
        h.Position().ShouldBe(stopped);
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public void Tracking_stops_with_a_fault_at_the_horizon_limit(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode, slot: s => s with { Limits = new LimitSettings(30, 20, 20) });
        var target = h.At(2.5, 20); // in the west and setting, about 40 degrees up
        h.SlewTo(target);

        h.Elapse(2 * 3600, step: 2.5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem().ShouldBe("The horizon limit was passed; the mount was stopped");
        h.Horizontal().AltitudeDegrees.ShouldBe(30, 0.1);
    }

    [Fact]
    public void An_altazimuth_mount_stops_tracking_at_its_axis_limit()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(-1.5, 45)); // rising towards 80 degrees and beyond

        h.Elapse(3 * 3600, step: 2.5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The axis 2 limit was passed; the mount was stopped");
        h.Horizontal().AltitudeDegrees.ShouldBeLessThan(80.5);
    }

    [Fact]
    public void The_next_motion_command_clears_a_fault()
    {
        using var h = new LayerHarness(slot: s => s with { Limits = new LimitSettings(30, 20, 20) });
        h.SlewTo(h.At(2.5, 20));
        h.Elapse(2 * 3600, step: 10);

        h.SlewTo(h.At(0.5, 30));

        h.Layer.Fault.ShouldBeNull();
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_pulse_that_could_not_be_ended_stops_tracking()
    {
        using var h = new LayerHarness();
        h.SlewTo(Easy(h));

        h.Layer.ReportFault("The Axis1 pulse could not be ended");

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldBe("The Axis1 pulse could not be ended");
    }

    [Fact]
    public void Altazimuth_rates_are_refreshed_at_the_interval_only()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(Easy(h));
        h.Link.Sent.Clear();

        h.Elapse(10, step: 0.25);

        h.Link.Sent.Count(c => c.StartsWith("tracking|1|")).ShouldBeInRange(3, 5); // every 2.5 s
    }

    [Fact]
    public void Equatorial_rates_are_not_resent_while_nothing_changes()
    {
        using var h = new LayerHarness();
        h.SlewTo(Easy(h));
        h.Link.Sent.Clear();

        h.Elapse(10);

        h.Link.Sent.ShouldNotContain(c => c.StartsWith("tracking"));
    }

    [Fact]
    public void Disposing_stops_the_mount()
    {
        var h = new LayerHarness();
        h.SlewTo(Easy(h));

        h.Layer.Dispose();
        h.Clock.Advance(10);
        var stopped = h.Position();
        h.Clock.Advance(60);

        h.Position().ShouldBe(stopped);
    }
}
