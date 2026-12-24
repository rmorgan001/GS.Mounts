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

namespace GS.Mounts.Drivers.Tests;

/// <summary>How far the mount is from a limit, for health (docs/specs/mount-health.md).</summary>
public sealed class LimitMarginTests
{
    private static void Reconfigure(LayerHarness h, Func<PointingOptions, PointingOptions> change) =>
        h.Layer.Reconfigure(change(h.Layer.Options));

    private static double Altitude(LayerHarness h) =>
        h.Geometry.ToHorizontal(h.Geometry.MountToApp(h.Position())).AltitudeDegrees;

    private static LayerHarness OnTheMeridian()
    {
        var h = new LayerHarness();
        h.SlewTo(h.At(0, 20));
        return h;
    }

    private static PointingOptions HourAngle(PointingOptions options, double degrees) => options with
    {
        Geometry = options.Geometry with
        {
            HourAngleLimitEastDegrees = degrees, HourAngleLimitWestDegrees = degrees
        }
    };

    [Theory]
    // The sky moves on a little between asking for the meridian and measuring.
    [InlineData(3)]
    [InlineData(20)]
    public void A_German_mount_on_the_meridian_is_its_hour_angle_limit_away(double limit)
    {
        using var h = OnTheMeridian();

        Reconfigure(h, o => HourAngle(o, limit));

        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(limit, 0.2);
    }

    // A tracking mount is let past an hour angle limit by the allowance chosen: it is not at a limit until that is used.
    [Fact]
    public void A_tracking_mount_has_its_allowance_past_the_hour_angle_limit()
    {
        using var h = OnTheMeridian();
        Reconfigure(h, o => HourAngle(o, 3) with { TrackingLimitDegrees = 10, MeridianAction = LimitAction.StopTracking });

        h.Layer.Tracking = true;
        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(13, 0.3);

        h.Layer.Tracking = false;
        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(3, 0.3);

        Reconfigure(h, o => o with { MeridianAction = LimitAction.Nothing });
        h.Layer.Tracking = true;
        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(3, 0.3);
    }

    // A hand move is stopped at the limit itself, tracking on or not: the dial must not promise it the allowance.
    [Fact]
    public void A_hand_move_has_no_allowance_though_tracking_is_on()
    {
        using var h = OnTheMeridian();
        Reconfigure(h, o => HourAngle(o, 3) with { TrackingLimitDegrees = 10, MeridianAction = LimitAction.StopTracking });
        h.Layer.Tracking = true;
        h.Layer.Headroom(h.Position()).ShouldNotBeNull().Degrees.ShouldBe(13, 0.3);

        h.Layer.MoveAxis(Axis.Axis2, 0.001);

        h.Layer.Headroom(h.Position()).ShouldNotBeNull().Degrees.ShouldBe(3, 0.3);
        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(3, 0.3);
    }

    [Fact]
    public void A_limit_passed_leaves_nothing()
    {
        using var h = OnTheMeridian();

        Reconfigure(h, o => o with { MinimumAltitudeDegrees = Altitude(h) + 2 });

        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBeLessThanOrEqualTo(0);
    }

    [Fact]
    public void The_horizon_limit_counts_when_it_is_the_nearest()
    {
        using var h = OnTheMeridian();

        Reconfigure(h, o => o with { MinimumAltitudeDegrees = Altitude(h) - 2 });

        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(2, 0.1);
    }

    [Fact]
    public void A_fork_mount_counts_its_axis_travel()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 40));
        var azimuth = Math.Abs(h.Position().Axis1Degrees);

        Reconfigure(h, o => o with
        {
            MinimumAltitudeDegrees = null,
            Geometry = o.Geometry with
            {
                AxisLimitXDegrees = azimuth + 4, LowerLimitYDegrees = -180, UpperLimitYDegrees = 180
            }
        });

        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBe(4, 0.1);
    }

    // Past two limits, the deeper one with nothing done at it: what the other does is still done.
    [Fact]
    public void Past_two_limits_tracking_is_stopped_if_either_stops_it()
    {
        using var h = OnTheMeridian();
        h.Layer.Tracking = false;

        // Ten degrees past the hour angle limits, two under the horizon.
        Reconfigure(h, o => HourAngle(o, -10) with
        {
            MeridianAction = LimitAction.Nothing, HorizonAction = LimitAction.StopTracking,
            MinimumAltitudeDegrees = Altitude(h) + 2
        });

        var deeper = h.Layer.Headroom(h.Position()).ShouldNotBeNull();
        deeper.Kind.ShouldBeOneOf(LimitKind.HourAngleEast, LimitKind.HourAngleWest);
        (deeper.Degrees < -5, deeper.Acts).ShouldBe((true, false));
        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBeLessThan(0);
        h.Layer.TrackingStopsAtLimitReached(h.Position()).ShouldBeTrue();

        // With nothing done at the horizon either, it is not.
        Reconfigure(h, o => o with { HorizonAction = LimitAction.Nothing });
        h.Layer.TrackingStopsAtLimitReached(h.Position()).ShouldBeFalse();

        // And the horizon alone, with something done there, stops it.
        Reconfigure(h, o => HourAngle(o, 90) with { HorizonAction = LimitAction.Park });
        h.Layer.TrackingStopsAtLimitReached(h.Position()).ShouldBeTrue();
    }

    [Fact]
    public void Short_of_every_limit_nothing_is_said_of_stopping()
    {
        using var h = OnTheMeridian();
        Reconfigure(h, o => HourAngle(o, 20) with
        {
            MeridianAction = LimitAction.Nothing, HorizonAction = LimitAction.Nothing,
            MinimumAltitudeDegrees = Altitude(h) - 2
        });

        h.Layer.LimitMargin(h.Position()).ShouldNotBeNull().ShouldBeGreaterThan(0);
        h.Layer.TrackingStopsAtLimitReached(h.Position()).ShouldBeTrue();
    }

    [Fact]
    public void With_limits_off_there_is_no_distance_to_tell()
    {
        using var h = OnTheMeridian();

        Reconfigure(h, o => o with { LimitsOn = false });

        h.Layer.LimitMargin(h.Position()).ShouldBeNull();
    }

    [Fact]
    public async Task A_parked_mount_has_none()
    {
        using var h = new LayerHarness();

        await h.Layer.Park();
        h.WaitWhileSlewing();

        h.Layer.AtPark.ShouldBeTrue();
        h.Layer.LimitMargin(h.Position()).ShouldBeNull();
    }
}
