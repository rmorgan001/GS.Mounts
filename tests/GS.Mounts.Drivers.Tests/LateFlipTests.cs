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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// A flip asked for past the west limit, and the ways out for a mount that the meridian limit has stopped. The west
/// limit is 15 degrees, with 10 more allowed to tracking where a test does not say otherwise.
/// </summary>
public sealed class LateFlipTests
{
    [Fact]
    public void Past_the_west_limit_with_the_counterweight_up_a_write_of_the_other_side_flips_the_mount()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = TrackedTo18West(latitude);
            using var _ = h;
            var wanted = Other(h.Layer.SideOfPier);

            FlipWatched(h);

            EndsCounterweightDown(h, target);
            h.Layer.SideOfPier.ShouldBe(wanted);
        }
    }

    // The way over passes near the pole, here below the horizon limit, on the side where that limit counts: there the
    // watch would stop a mount that was only tracking. Turning away from the meridian limit, it is never past that one.
    [Fact]
    public void The_watch_over_the_limits_leaves_a_late_flip_alone()
    {
        foreach (var latitude in Latitudes)
        {
            const double horizon = 50;
            var (h, target) = TrackedTo18West(latitude, o => o with { MinimumAltitudeDegrees = horizon });
            using var _ = h;
            h.Options.HorizonAction.ShouldBe(LimitAction.StopTracking);
            var stopping = 0;

            FlipWatched(h, at =>
            {
                if (LimitExcess.Reached(h.Geometry, at, horizon, tracking: true, allowance: 10).Horizon) stopping++;
            });

            stopping.ShouldBeGreaterThan(1, "the watch never saw a limit passed twice");
            EndsCounterweightDown(h, target);
        }
    }

    [Fact]
    public void The_flip_button_is_offered_there()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _) = TrackedTo18West(latitude);
            using var disposing = h;

            h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();
        }
    }

    [Fact]
    public void A_write_of_the_side_the_mount_is_on_does_nothing_and_is_no_error()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _) = TrackedTo18West(latitude);
            using var disposing = h;

            WritingTheSideItIsOnDoesNothing(h);

            h.Layer.Tracking.ShouldBeTrue();
        }
    }

    [Fact]
    public void From_the_counterweight_down_side_past_the_limit_a_write_is_refused()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude);
            Stand(h, Normal(h, 18.0 / 15));

            AFlipIsRefused(h);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void Past_the_tracking_limit_a_write_of_the_other_side_is_refused(double trackingLimit)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _) = StoppedByTheLimit(latitude, trackingLimit);
            using var disposing = h;

            AFlipIsRefused(h);
            WritingTheSideItIsOnDoesNothing(h);
        }
    }

    [Theory]
    [InlineData(false, LimitAction.StopTracking)]
    [InlineData(true, LimitAction.Nothing)]
    public void With_no_tracking_allowance_a_write_past_the_limit_is_refused_as_before(bool on, LimitAction action)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _) = TrackedTo18West(latitude, o => o with { LimitsOn = on, MeridianAction = action });
            using var disposing = h;

            AFlipIsRefused(h);
        }
    }

    [Fact]
    public void With_tracking_off_the_flip_is_made_too_and_tracking_stays_off()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _) = TrackedTo18West(latitude);
            using var disposing = h;
            h.Layer.Tracking = false;
            var before = h.Horizontal();
            h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();

            FlipWatched(h);

            Letter(h).ShouldBe('N');
            h.Horizontal().AltitudeDegrees.ShouldBe(before.AltitudeDegrees, 0.01);
            h.Horizontal().AzimuthDegrees.ShouldBe(before.AzimuthDegrees, 0.01);
            h.Layer.Tracking.ShouldBeFalse();
            h.Faults.ShouldBeEmpty();
        }
    }

    // 18 degrees past lower culmination: there the target is east by its hour angle, and axis 1 past the west limit.
    [Fact]
    public void Below_the_pole_a_late_flip_is_made_as_well()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude);
            Stand(h, Up(h, 18.0 / 15 - 12, 70));
            var target = At(h, 18.0 / 15 - 12, 70);
            h.Elapse(5);
            h.Layer.Tracking.ShouldBeTrue();
            h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();

            FlipWatched(h);

            EndsCounterweightDown(h, target);
        }
    }

    [Fact]
    public void The_button_and_the_write_agree_on_both_sides_of_every_limit()
    {
        double[] west = [-26, -18, -15.01, -14.99, -1, 1, 14.99, 15.01, 18, 24.99, 25.01, 26];
        foreach (var latitude in Latitudes)
        foreach (var degrees in west)
        foreach (var up in new[] { true, false })
        foreach (var tracking in new[] { true, false })
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude);
            Stand(h, up ? Up(h, degrees / 15) : Normal(h, degrees / 15));
            h.Layer.Tracking = tracking;
            var place = $"{degrees} up {up} tracking {tracking} {latitude}";

            var offered = h.Layer.CanFlipSideOfPier(h.Position());
            var before = h.Layer.SideOfPier;
            var refused = Record.Exception(() => h.Layer.SideOfPier = Other(h.Layer.SideOfPier));
            h.WaitWhileSlewing();

            offered.ShouldBe(Math.Abs(degrees) < 15 || (up && degrees is > 15 and < 25), place);
            (refused is null).ShouldBe(offered, $"{place}: {refused?.Message}");
            h.Layer.SideOfPier.ShouldBe(offered ? Other(before) : before, place);
        }
    }

    [Theory]
    [InlineData(15.01, true)]
    [InlineData(24.99, true)]
    [InlineData(25.01, false)]
    public void A_late_flip_is_offered_until_the_limit_stops_the_mount(double west, bool still)
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude);
            Stand(h, Up(h, west / 15));

            h.Elapse(1); // two looks at the limits: the second stops a mount past them

            h.Layer.Tracking.ShouldBe(still, $"{latitude}");
            h.Layer.CanFlipSideOfPier(h.Position()).ShouldBe(still, $"{latitude}");
        }
    }

    // ---- What a user can do once the limit has stopped the mount: what the help tells of ---------------------

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void Stopped_by_the_limit_a_GoTo_with_tracking_off_is_refused(double trackingLimit)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = StoppedByTheLimit(latitude, trackingLimit);
            using var _ = h;
            var from = h.Position();

            AGoToIsRefusedForTracking(h, target);

            h.Position().ShouldBe(from);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void Stopped_by_the_limit_tracking_switched_on_is_stopped_again_before_a_later_GoTo(double trackingLimit)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = StoppedByTheLimit(latitude, trackingLimit);
            using var _ = h;

            h.Layer.Tracking = true;
            h.Elapse(1); // two looks at the limits

            h.Layer.Tracking.ShouldBeFalse();
            h.Faults.Count.ShouldBe(2);
            h.Faults[1].ShouldBe("The west hour angle limit was passed; the mount was stopped");
            AGoToIsRefusedForTracking(h, target);
            Letter(h).ShouldBe('U');
        }
    }

    // Only a program is this quick: the limits are looked at with every poll, several times a second.
    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void Stopped_by_the_limit_a_GoTo_sent_before_the_limits_are_looked_at_twice_is_made(double trackingLimit)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = StoppedByTheLimit(latitude, trackingLimit);
            using var _ = h;
            h.Faults.Clear();

            h.Layer.Tracking = true;
            h.Elapse(0.5); // one look
            h.Layer.SlewToCoordinatesAsync(target);
            h.WaitWhileSlewing();

            EndsCounterweightDown(h, target);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public async Task Stopped_by_the_limit_home_then_tracking_then_the_GoTo_ends_counterweight_down(
        double trackingLimit)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = StoppedByTheLimit(latitude, trackingLimit);
            using var _ = h;
            h.Faults.Clear();

            await h.Layer.FindHome();
            h.Layer.AtHome.ShouldBeTrue();
            h.Layer.Tracking = true;
            h.Elapse(60); // a user takes a while
            h.Layer.Tracking.ShouldBeTrue();
            await h.Layer.SlewToCoordinatesAsync(target);

            EndsCounterweightDown(h, target);
        }
    }

    // The meridian action Park: the mount stops at the limit and goes to its park position by itself.
    [Theory]
    [InlineData(10, true)]
    [InlineData(10, false)]
    [InlineData(0, true)]
    [InlineData(0, false)]
    public async Task Parked_by_the_limit_unpark_then_the_GoTo_ends_counterweight_down_once_tracking_is_on(
        double trackingLimit, bool tracksAfterUnpark)
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = OnATarget14West(latitude, trackingLimit, o => o with
            {
                MeridianAction = LimitAction.Park, MeridianPark = new LimitPark("Safe", new AxisPosition(90, 60)),
                TrackAfterUnpark = tracksAfterUnpark
            });
            using var _ = h;
            h.ElapseUntilStoppedByALimit((trackingLimit + 3) * SecondsADegree);
            SpinWait.SpinUntil(() => h.Layer.AtPark, TimeSpan.FromSeconds(30)).ShouldBeTrue("not parked");
            h.Faults.ShouldBe(["The west hour angle limit was passed; the mount was stopped"]);
            h.Position().Axis2Degrees.ShouldBe(60, 0.01);
            Should.Throw<MountParkedException>(() => { h.Layer.SlewToCoordinatesAsync(target); });
            h.Faults.Clear();

            h.Layer.Unpark();
            h.Layer.Tracking.ShouldBe(tracksAfterUnpark);
            if (!tracksAfterUnpark)
            {
                AGoToIsRefusedForTracking(h, target);
                h.Layer.Tracking = true;
            }
            h.Elapse(60); // a user takes a while
            h.Layer.Tracking.ShouldBeTrue();
            await h.Layer.SlewToCoordinatesAsync(target);

            EndsCounterweightDown(h, target);
        }
    }

    // Tracking, counterweight up, on a target that has gone from 14 degrees west to 18.
    private static (LayerHarness Harness, EquatorialCoordinates Target) TrackedTo18West(
        double latitude, Func<PointingOptions, PointingOptions>? more = null)
    {
        var (h, target) = OnATarget14West(latitude, 10, more);
        h.Elapse(4 * SecondsADegree, 5);
        West(h).ShouldBe(18, 0.05);
        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
        return (h, target);
    }

    // The same target, followed until the limit action stopped the mount, and the sky gone on without it.
    private static (LayerHarness Harness, EquatorialCoordinates Target) StoppedByTheLimit(
        double latitude, double trackingLimit)
    {
        var (h, target) = OnATarget14West(latitude, trackingLimit);
        h.Elapse((trackingLimit + 3) * SecondsADegree, 5);
        h.Layer.Tracking.ShouldBeFalse();
        h.Faults.ShouldBe(["The west hour angle limit was passed; the mount was stopped"]);
        West(h).ShouldBe(15 + trackingLimit, 0.1);
        West(h).ShouldBeGreaterThan(15 + trackingLimit);
        Letter(h).ShouldBe('U');
        return (h, target);
    }

    private static (LayerHarness Harness, EquatorialCoordinates Target) OnATarget14West(
        double latitude, double trackingLimit, Func<PointingOptions, PointingOptions>? more = null)
    {
        // With no margin, or the GoTo would avoid a side that is minutes from the limit.
        var h = Harness(GotoSide.KeepCurrent, latitude, margin: 0, trackingLimit, more);
        Stand(h, Up(h, 13.0 / 15));
        var target = At(h, 14.0 / 15);
        h.Layer.SlewToCoordinates(target);
        Letter(h).ShouldBe('U');
        return (h, target);
    }

    private const double SecondsADegree = 3600 / 15.041;

    private static double West(LayerHarness h) => h.Layer.Meridian(h.Position())!.HourAngleHours * 15;

    // Flips the mount with the limits looked at as often as it is waited for, as the polls do. The first look past a
    // limit is only doubted, so at least two must find the mount still past the west one.
    private static void FlipWatched(LayerHarness h, Action<AxisPosition>? look = null)
    {
        var past = 0;
        h.OnPause = _ =>
        {
            var at = h.Position();
            if (h.Geometry.IsPastWestLimitWithin(at, 10)) past++;
            look?.Invoke(at);
            h.Layer.Update();
        };

        h.Layer.SideOfPier = Other(h.Layer.SideOfPier);
        h.WaitWhileSlewing();
        h.OnPause = null;

        past.ShouldBeGreaterThan(1, "the limits were not looked at twice past the west limit");
    }

    // And stays there: the watch over the limits is given time to object.
    private static void EndsCounterweightDown(LayerHarness h, EquatorialCoordinates target)
    {
        h.Elapse(60);
        Letter(h).ShouldBe('N');
        h.ErrorArcseconds(target).ShouldBeLessThan(20);
        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
        h.Layer.LastError.ShouldBeNull();
    }

    private static void AFlipIsRefused(LayerHarness h)
    {
        var from = h.Position();
        var other = Other(h.Layer.SideOfPier);

        h.Layer.CanFlipSideOfPier(from).ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => h.Layer.SideOfPier = other)
            .Message.ShouldBe($"SideOfPier: {other} is outside the west hour angle limit");

        h.Layer.Slewing.ShouldBeFalse();
        h.Position().ShouldBe(from);
    }

    private static void WritingTheSideItIsOnDoesNothing(LayerHarness h)
    {
        var from = h.Position();

        h.Layer.SideOfPier = h.Layer.SideOfPier;

        h.Layer.Slewing.ShouldBeFalse();
        h.Position().ShouldBe(from);
    }

    private static void AGoToIsRefusedForTracking(LayerHarness h, EquatorialCoordinates target) =>
        Should.Throw<InvalidOperationException>(() => { h.Layer.SlewToCoordinatesAsync(target); })
            .Message.ShouldBe("SlewToCoordinatesAsync needs tracking to be on");
}
