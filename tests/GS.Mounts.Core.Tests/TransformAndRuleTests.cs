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
using Shouldly;

namespace GS.Mounts.Core.Tests;

public sealed class TransformAndRuleTests
{
    [Fact] // Meeus example 13.b: Venus from Washington; Meeus measures azimuth from south
    public void Converts_to_horizontal_coordinates()
    {
        var jd = JulianDate.FromUtc(new DateTime(1987, 4, 10, 19, 21, 0, DateTimeKind.Utc));
        var lst = SiderealTime.LocalApparentHours(jd, -(77 + 3 / 60.0 + 56 / 3600.0));
        var ra = 23 + 9 / 60.0 + 16.641 / 3600;
        var dec = -(6 + 43 / 60.0 + 11.61 / 3600);

        var result = CoordinateTransforms.ToHorizontal(
            SiderealTime.HourAngleHours(lst, ra), dec, 38 + 55 / 60.0 + 17 / 3600.0);

        result.AzimuthDegrees.ShouldBe(68.0337 + 180, 0.001);
        result.AltitudeDegrees.ShouldBe(15.1249, 0.001);
    }

    [Theory]
    [InlineData(0, 0, 51.5, 180, 38.5)]   // on the meridian, south of the zenith
    [InlineData(-6, 0, 51.5, 90, 0)]      // the celestial equator rises due east
    [InlineData(6, 0, 51.5, 270, 0)]      // and sets due west
    [InlineData(0, 0, -30, 0, 60)]        // southern hemisphere: the equator is to the north
    public void Cardinal_positions(double ha, double dec, double latitude, double azimuth, double altitude)
    {
        var result = CoordinateTransforms.ToHorizontal(ha, dec, latitude);

        result.AzimuthDegrees.ShouldBe(azimuth, 1e-9);
        result.AltitudeDegrees.ShouldBe(altitude, 1e-9);
    }

    [Theory]
    [InlineData(-5.5, -20, 51.5)]
    [InlineData(2.25, 45, 51.5)]
    [InlineData(11, 80, 51.5)]
    [InlineData(-3, -60, -33)]
    public void Horizontal_conversion_round_trips(double ha, double dec, double latitude)
    {
        var back = CoordinateTransforms.ToHourAngle(CoordinateTransforms.ToHorizontal(ha, dec, latitude), latitude);

        back.HourAngleHours.ShouldBe(ha, 1e-9);
        back.DeclinationDegrees.ShouldBe(dec, 1e-9);
    }

    [Fact]
    public void The_pole_at_the_zenith_converts_without_producing_NaN()
    {
        var result = CoordinateTransforms.ToHorizontal(3, 90, 90);

        result.AltitudeDegrees.ShouldBe(90, 1e-6);
        double.IsNaN(result.AzimuthDegrees).ShouldBeFalse();
    }

    [Theory]
    [InlineData(TrackingRate.Sidereal, 15.0410671787)]
    [InlineData(TrackingRate.Lunar, 14.685)]
    [InlineData(TrackingRate.Solar, 15.0)]
    [InlineData(TrackingRate.King, 15.0369)]
    public void Tracking_rates_match_GSServer_defaults(TrackingRate rate, double expected) =>
        TrackingRates.ArcsecondsPerSecond(rate).ShouldBe(expected);

    [Fact]
    public void Unknown_tracking_rate_is_refused() =>
        Should.Throw<ArgumentOutOfRangeException>(() => TrackingRates.ArcsecondsPerSecond((TrackingRate)9));

    [Theory]
    [InlineData(2, PierSide.East)]
    [InlineData(0, PierSide.East)]
    [InlineData(-2, PierSide.West)]
    [InlineData(22, PierSide.West)]
    public void Pier_side_follows_the_hour_angle(double hourAngle, PierSide expected) =>
        PierSideRules.ForHourAngle(hourAngle).ShouldBe(expected);

    [Theory]
    [InlineData(10, 9.9, false)]
    [InlineData(10, 10, false)]
    [InlineData(10, 10.1, true)]
    public void Horizon_limit(double altitude, double minimum, bool below) =>
        Limits.IsBelowHorizonLimit(new HorizontalCoordinates(0, altitude), minimum).ShouldBe(below);

    // East limit 5 degrees, west limit 15 degrees.
    [Theory]
    [InlineData(PierSide.West, -3.0, false)]  // looking east: normal for this pointing state
    [InlineData(PierSide.West, 0.9, false)]   // 13.5 degrees past the meridian
    [InlineData(PierSide.West, 1.1, true)]    // 16.5 degrees past
    [InlineData(PierSide.East, 3.0, false)]   // looking west: normal
    [InlineData(PierSide.East, -0.3, false)]  // 4.5 degrees east of the meridian
    [InlineData(PierSide.East, -0.4, true)]   // 6 degrees east
    [InlineData(PierSide.Unknown, 5.0, false)]
    public void Meridian_limits_east_and_west(PierSide side, double hourAngle, bool past) =>
        Limits.IsPastMeridianLimit(side, hourAngle, 5, 15).ShouldBe(past);

    [Theory]
    [InlineData(Axis.Axis1, 2304000, 90)]
    [InlineData(Axis.Axis2, -1152000, -90)]
    public void Steps_and_degrees_convert_per_axis(Axis axis, long steps, double degrees)
    {
        var kinematics = new KinematicsConfig(AlignmentMode.GermanPolar, 9216000, 4608000);

        kinematics.StepsToDegrees(axis, steps).ShouldBe(degrees, 1e-9);
        kinematics.DegreesToSteps(axis, degrees).ShouldBe(steps);
    }

    [Fact]
    public void Converting_steps_needs_a_positive_resolution() =>
        Should.Throw<InvalidOperationException>(() =>
            new KinematicsConfig(AlignmentMode.GermanPolar, 0, 0).StepsToDegrees(Axis.Axis1, 1));
}
