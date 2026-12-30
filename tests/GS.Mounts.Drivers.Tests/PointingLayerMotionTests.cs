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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Slews, abort, move axis and pier side.</summary>
public sealed class PointingLayerMotionTests
{
    private static double Declination(double latitude) => latitude > 0 ? 20 : -5;

    // A park marks the mount parked and saves that before it is over, and until it is over an unpark is refused. A
    // caller who reads "parked" and commands the mount at once must not be refused, so it is not said until then.
    [Fact]
    public async Task A_mount_is_not_said_to_be_parked_until_it_can_be_unparked()
    {
        using var h = new LayerHarness();
        bool? saidWhileSaving = null;
        h.Layer.ParkedChanged += (_, parked) =>
        {
            if (parked) saidWhileSaving = h.Layer.AtPark;
        };

        await h.Layer.Park();

        saidWhileSaving.ShouldBe(false);
        h.Layer.AtPark.ShouldBeTrue();
        h.Layer.Unpark();
        h.Layer.AtPark.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public void A_slew_ends_on_target_and_tracking_continues(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        var target = h.At(-1, Declination(latitude));
        h.Layer.Tracking = true;

        h.Layer.SlewToCoordinates(target);

        h.ErrorArcseconds(target).ShouldBeLessThan(20);
        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.LastError.ShouldBeNull();
        h.Layer.TargetRightAscension.ShouldBe(target.RightAscensionHours);
        h.Layer.TargetDeclination.ShouldBe(target.DeclinationDegrees);
    }

    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public void A_horizontal_slew_ends_on_target_with_tracking_off(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        var target = new HorizontalCoordinates(latitude > 0 ? 150 : 30, 40);

        h.Layer.SlewToAltAz(target);

        h.Horizontal().AzimuthDegrees.ShouldBe(target.AzimuthDegrees, 0.01);
        h.Horizontal().AltitudeDegrees.ShouldBe(target.AltitudeDegrees, 0.01);
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void An_asynchronous_slew_returns_while_the_mount_moves()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();

        var slew = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));

        slew.IsCompleted.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldBe(SlewState.RaDec);
        h.Layer.Tracking.ShouldBeTrue(); // as GSServer: tracking reads true during an equatorial slew
        h.Link.Sent.ShouldContain(c => c.StartsWith("gototarget|"));

        h.Run.Set();
        h.WaitWhileSlewing();
        h.Layer.SlewState.ShouldBe(SlewState.None);
    }

    [Fact]
    public void An_equatorial_slew_needs_tracking_on_and_a_horizontal_one_off()
    {
        using var h = new LayerHarness();

        Should.Throw<InvalidOperationException>(() => h.Layer.SlewToCoordinates(h.At(1, 20)));
        h.Layer.Tracking = true;
        Should.Throw<InvalidOperationException>(() => h.Layer.SlewToAltAz(new(150, 40)));
    }

    [Theory]
    [InlineData(24.5, 0)]
    [InlineData(-0.1, 0)]
    [InlineData(1, 90.5)]
    [InlineData(double.NaN, 0)]
    public void Coordinates_out_of_range_are_refused(double ra, double dec)
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.SlewToCoordinates(new(ra, dec)));
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 1, -45)]  // below the horizon limit
    [InlineData(AlignmentMode.AltAz, 0, 50)]         // 88.5 degrees up, past the altitude limit
    [InlineData(AlignmentMode.Polar, 9, 70)]         // beyond the fork's axis 1 travel
    public void A_target_out_of_reach_is_refused_and_nothing_moves(AlignmentMode mode, double hourAngle, double dec)
    {
        using var h = new LayerHarness(mode, slot: s => s with { Limits = new LimitSettings(0, 20, 20) });
        h.Layer.Tracking = true;
        h.Link.Sent.Clear();

        var refused = Should.Throw<SlewException>(() => h.Layer.SlewToCoordinates(h.At(hourAngle, dec)));

        refused.Reason.ShouldBe(SlewFailure.Unreachable);
        h.Link.Sent.ShouldNotContain(c => c.StartsWith("gototarget") || c.StartsWith("stop"));
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public async Task Abort_stops_the_slew_and_restores_tracking()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(3);

        await h.Interrupt(slew, h.Layer.AbortSlew);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.LastError.ShouldBeNull();
        slew.IsCompleted.ShouldBeTrue();
        h.Layer.DesiredRate(Axis.Axis1).ShouldNotBe(0);
        var after = h.Pointing();
        h.Elapse(60);
        h.ErrorArcseconds(after).ShouldBeLessThan(2); // tracking, not slewing
    }

    [Fact]
    public async Task A_new_slew_replaces_the_one_running()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var first = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        var second = h.At(-1, 30);

        await h.Interrupt(first, () => h.Layer.SlewToCoordinatesAsync(second));
        h.WaitWhileSlewing();

        first.IsCompleted.ShouldBeTrue();
        h.ErrorArcseconds(second).ShouldBeLessThan(20);
    }

    [Fact]
    public void A_slew_that_takes_too_long_faults_the_mount()
    {
        // The planner believes the mount is very fast, so a long slew overruns its time.
        using var h = new LayerHarness(options: o => o with
        {
            Slew = o.Slew with { RateDegreesPerSecond = 1000, AccelerationDegreesPerSecondSquared = 1000 }
        });
        h.Layer.Tracking = true;

        var failed = Should.Throw<SlewException>(() => h.Layer.SlewToCoordinates(h.At(5, 20)));

        failed.Reason.ShouldBe(SlewFailure.TimedOut);
        h.Layer.LastError.ShouldBe(failed);
        h.Layer.Fault.ShouldNotBeNull();
        h.Faults.Count.ShouldBe(1);
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void A_missed_target_is_reported_without_a_fault()
    {
        using var h = new LayerHarness(options: o => o with
        {
            Slew = o.Slew with { MaximumCorrections = 0, InitialLead = TimeSpan.Zero, PrecisionDegrees = 1e-9 }
        });
        h.Layer.Tracking = true;

        var missed = Should.Throw<SlewException>(() => h.Layer.SlewToCoordinates(h.At(2, 20)));

        missed.Reason.ShouldBe(SlewFailure.Missed);
        h.Layer.Fault.ShouldBeNull();
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void Slewing_to_the_target_needs_one()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        Should.Throw<TargetNotSetException>(() => h.Layer.SlewToTarget());
        Should.Throw<TargetNotSetException>(() => _ = h.Layer.TargetRightAscension);
        var target = h.At(1, 20);
        h.Layer.TargetRightAscension = target.RightAscensionHours;
        h.Layer.TargetDeclination = target.DeclinationDegrees;

        h.Layer.SlewToTarget();

        h.ErrorArcseconds(target).ShouldBeLessThan(20);
    }

    [Fact]
    public void J2000_targets_are_converted()
    {
        using var h = new LayerHarness(slot: s => s with { EquatorialSystem = EquatorialSystem.J2000 });
        var topocentric = h.At(1, 20);
        h.Layer.Tracking = true;

        // The test transform adds an hour of right ascension.
        h.Layer.SlewToCoordinates(topocentric with
        {
            RightAscensionHours = Angles.Normalize24(topocentric.RightAscensionHours - 1)
        });

        h.ErrorArcseconds(topocentric).ShouldBeLessThan(20);
    }

    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public void Move_axis_moves_one_axis_until_set_to_zero(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        h.SlewTo(h.At(1, Declination(latitude)));
        var start = h.Position();

        h.Layer.MoveAxis(Axis.Axis2, 0.5);
        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldBe(SlewState.MoveAxis);
        h.Elapse(4);
        h.Position().Axis2Degrees.ShouldBe(start.Axis2Degrees + 2, 0.1);

        h.Layer.MoveAxis(Axis.Axis2, 0);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
        var held = h.Pointing();
        h.Elapse(120);
        h.ErrorArcseconds(held).ShouldBeLessThan(6);
    }

    [Fact]
    public void Move_axis_replaces_tracking_on_that_axis_only()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));

        h.Layer.MoveAxis(Axis.Axis2, -1);

        h.Layer.DesiredRate(Axis.Axis2).ShouldBe(-1);
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(15.0410671787 / 3600, 1e-12);
    }

    [Theory]
    [InlineData(4.5)]
    [InlineData(-4.5)]
    [InlineData(double.NaN)]
    public void A_move_rate_beyond_the_mount_is_refused(double rate)
    {
        using var h = new LayerHarness();

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.MoveAxis(Axis.Axis1, rate));
    }

    [Fact]
    public async Task Move_axis_ends_a_slew_in_progress()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));

        await h.Interrupt(slew, () => h.Layer.MoveAxis(Axis.Axis2, 0.1));

        h.Layer.SlewState.ShouldBe(SlewState.MoveAxis);
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33)]
    public void Move_axis_is_stopped_going_past_a_limit_but_may_go_back(double latitude)
    {
        using var h = new LayerHarness(latitude: latitude, slot: s => s with { Limits = new LimitSettings(-90, 5, 5) });
        // From home, axis 1 at 90 degrees, down past the hour angle limit near axis angle 0.
        h.Layer.MoveAxis(Axis.Axis2, -2);
        h.Elapse(5);
        h.Layer.MoveAxis(Axis.Axis2, 0);
        var direction = latitude > 0 ? -2.0 : 2.0;

        h.Layer.MoveAxis(Axis.Axis1, direction);
        h.Elapse(80, step: 0.25);

        h.Layer.Slewing.ShouldBeFalse();
        h.Faults.ShouldHaveSingleItem()
            .ShouldBe("The east hour angle limit was passed; the mount was stopped");
        var stopped = h.Position().Axis1Degrees;

        h.Layer.MoveAxis(Axis.Axis1, -direction);
        h.Elapse(5, step: 0.25);

        h.Layer.Slewing.ShouldBeTrue();
        Math.Abs(h.Position().Axis1Degrees - stopped).ShouldBeGreaterThan(5);
        h.Faults.Count.ShouldBe(1);
    }

    // The poll loop keeps calling Update while a command waits for the axes to stop. A rate refresh must not
    // set an axis moving again.
    [Theory]
    [InlineData("move axis zero")]
    [InlineData("abort")]
    [InlineData("move axis during a slew")]
    public async Task A_stopping_axis_is_not_restarted_by_an_update(string command)
    {
        using var h = new LayerHarness(AlignmentMode.AltAz,
            options: o => o with { AltAzInterval = TimeSpan.FromMilliseconds(1) },
            simulator: new SimulatorSettings { Acceleration = 0.5 });
        h.SlewTo(h.At(1, 20));
        Task? slew = null;
        if (command == "move axis zero")
        {
            h.Layer.MoveAxis(Axis.Axis1, 2);
            h.Elapse(2);
        }
        else
        {
            h.Run.Reset();
            slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 30));
            h.Clock.Advance(3);
        }
        // The poll loop gets in straight after each stop the command sends.
        h.Link.Sending = sent =>
        {
            if (!sent.StartsWith("stop")) return;
            h.Clock.Advance(0.01); // a refresh falls due
            Task.Run(h.Layer.Update).Wait(TimeSpan.FromMilliseconds(200));
        };

        switch (command)
        {
            case "move axis zero":
                h.Layer.MoveAxis(Axis.Axis1, 0);
                break;
            case "abort":
                await h.Interrupt(slew!, h.Layer.AbortSlew);
                break;
            default:
                await h.Interrupt(slew!, () => h.Layer.MoveAxis(Axis.Axis2, 0.1));
                break;
        }

        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
    }

    [Fact]
    public void Emergency_stop_ends_everything()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(3);

        h.Layer.EmergencyStop();
        h.Run.Set();

        slew.IsCompleted.ShouldBeTrue();
        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
        var stopped = h.Position();
        h.Elapse(60);
        h.Position().ShouldBe(stopped);
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33)]
    public void Setting_the_pier_side_flips_the_mount_on_the_same_target(double latitude)
    {
        using var h = new LayerHarness(latitude: latitude);
        var target = h.At(0.5, 20);
        h.SlewTo(target);
        var before = h.Layer.SideOfPier;
        var wanted = before == PierSide.East ? PierSide.West : PierSide.East;
        h.Layer.DestinationSideOfPier(target).ShouldBe(before);

        h.Layer.SideOfPier = wanted;
        h.WaitWhileSlewing();

        h.Layer.SideOfPier.ShouldBe(wanted);
        h.ErrorArcseconds(target).ShouldBeLessThan(20);
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void Asking_for_the_present_pier_side_does_nothing()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(0.5, 20));
        h.Link.Sent.Clear();

        h.Layer.SideOfPier = h.Layer.SideOfPier;

        h.Link.Sent.ShouldNotContain(c => c.StartsWith("gototarget"));
    }

    [Fact]
    public void A_flip_outside_the_hour_angle_limits_is_refused()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(4, 20));
        var other = h.Layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East;

        Should.Throw<InvalidOperationException>(() => h.Layer.SideOfPier = other);
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33)]
    public void A_flip_is_offered_exactly_where_it_would_be_accepted(double latitude)
    {
        var offered = new List<bool>();
        foreach (var hourAngle in new[] { -4.0, -0.5, 0.5, 4.0 })
        {
            using var h = new LayerHarness(latitude: latitude);
            h.SlewTo(h.At(hourAngle, 20));
            var other = h.Layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East;
            h.Link.Sent.Clear();

            var here = h.Position();
            h.Link.Sent.Clear();

            var can = h.Layer.CanFlipSideOfPier(here);

            h.Link.Sent.ShouldBeEmpty(); // asked from a position already measured, the mount is asked nothing
            var refused = Record.Exception(() => h.Layer.SideOfPier = other);
            can.ShouldBe(refused is null, $"hour angle {hourAngle}: {refused?.Message}");
            offered.Add(can);
        }
        offered.ShouldContain(true);
        offered.ShouldContain(false);
    }

    [Fact]
    public void A_flip_under_way_is_told_apart_from_other_slews()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(0.5, 20));
        h.Layer.Motions.Flip.ShouldBeFalse();

        // Held, or on a busy machine the pretend clock can run the slew out before it is looked at.
        h.Run.Reset();

        h.Layer.SideOfPier = h.Layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East;

        h.Layer.Motions.Flip.ShouldBeTrue();
        h.Run.Set();
        h.WaitWhileSlewing();
        h.Layer.Motions.Flip.ShouldBeFalse();
        h.Run.Reset();
        _ = h.Layer.SlewToCoordinatesAsync(h.At(2, 20));
        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.Motions.Flip.ShouldBeFalse();
        h.Run.Set();
        h.WaitWhileSlewing();
    }

    [Fact]
    public void No_flip_is_offered_during_a_slew()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(0.5, 20));
        h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();

        h.Run.Reset();
        h.Layer.SideOfPier = h.Layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East;

        h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeFalse();
        h.Run.Set();
        h.WaitWhileSlewing();
        h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();
    }
}
