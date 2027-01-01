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

namespace GS.Mounts.Core.Tests;

/// <summary>
/// Axis geometry ported from GSServer Axes.cs with its simulator axis convention. Expected axis values are
/// worked by hand from those formulae; the round trips check that every solution points at its target.
/// </summary>
public sealed class AxisGeometryTests
{
    private static AxisGeometry Geometry(
        AlignmentMode mode = AlignmentMode.GermanPolar, double latitude = 51.5, double hourAngleLimit = 15,
        double axisLimitX = 210, double lowerY = -10, double upperY = 190, double? westLimit = null) =>
        new(new GeometryOptions(mode, latitude)
        {
            HourAngleLimitEastDegrees = hourAngleLimit, HourAngleLimitWestDegrees = westLimit ?? hourAngleLimit,
            AxisLimitXDegrees = axisLimitX,
            LowerLimitYDegrees = lowerY, UpperLimitYDegrees = upperY
        });

    private static void ShouldBeAt(AxisPosition actual, double x, double y)
    {
        actual.Axis1Degrees.ShouldBe(x, 1e-9);
        actual.Axis2Degrees.ShouldBe(y, 1e-9);
    }

    [Fact]
    public void Defaults_are_GSServers()
    {
        var options = new GeometryOptions(AlignmentMode.GermanPolar, 50);

        options.HourAngleLimitEastDegrees.ShouldBe(0);
        options.HourAngleLimitWestDegrees.ShouldBe(0);
        options.AxisLimitXDegrees.ShouldBe(210);
        options.LowerLimitYDegrees.ShouldBe(-10);
        options.UpperLimitYDegrees.ShouldBe(80);
    }

    [Theory]
    [InlineData(51.5, 2, 20, 30, 20)]     // west of the meridian: normal pointing state
    [InlineData(51.5, -2, 20, 150, 160)]  // east of the meridian: through the pole
    [InlineData(51.5, 0, -10, 0, -10)]
    [InlineData(-33.0, 2, -30, 150, 30)]  // southern hemisphere
    public void German_equatorial_axes(double latitude, double ha, double dec, double x, double y) =>
        ShouldBeAt(Geometry(latitude: latitude).PrimaryFromHourAngle(ha, dec), x, y);

    [Theory]
    [InlineData(51.5, -6, 45, 90, 135)]
    [InlineData(51.5, 3, 45, 45, 45)]
    [InlineData(-33.0, 3, -45, -45, 45)]
    public void Fork_axes(double latitude, double ha, double dec, double x, double y) =>
        ShouldBeAt(Geometry(AlignmentMode.Polar, latitude).PrimaryFromHourAngle(ha, dec), x, y);

    [Theory]
    [InlineData(270, 40, -90, 40)]
    [InlineData(90, 10, 90, 10)]
    [InlineData(180, 0, 180, 0)]
    public void Altazimuth_axes(double azimuth, double altitude, double x, double y) =>
        ShouldBeAt(Geometry(AlignmentMode.AltAz).PrimaryFromHorizontal(new(azimuth, altitude)), x, y);

    public static TheoryData<AlignmentMode, double, double, double> Targets()
    {
        var data = new TheoryData<AlignmentMode, double, double, double>();
        foreach (var mode in Enum.GetValues<AlignmentMode>())
        foreach (var latitude in new[] { 51.5, -33.0 })
        foreach (var ha in new[] { -11.5, -6.0, -1.0, 0.0, 0.5, 5.9, 11.5 })
        foreach (var dec in new[] { -75.0, -20.0, 0.0, 35.0, 80.0 })
            data.Add(mode, latitude, ha, dec);
        return data;
    }

    [Theory, MemberData(nameof(Targets))]
    public void Both_solutions_point_at_the_target(AlignmentMode mode, double latitude, double ha, double dec)
    {
        var geometry = Geometry(mode, latitude);
        const double lst = 7.25;
        var target = new EquatorialCoordinates(Angles.Normalize24(lst - ha), dec);
        var primary = geometry.PrimaryFromHourAngle(ha, dec);

        foreach (var mount in new[] { primary, geometry.Alternate(primary) })
        {
            var back = geometry.ToEquatorial(geometry.MountToApp(mount), lst);

            back.DeclinationDegrees.ShouldBe(dec, 1e-7);
            Angles.Normalize12(back.RightAscensionHours - target.RightAscensionHours).ShouldBe(0, 1e-7);
        }
    }

    [Theory, MemberData(nameof(Targets))]
    public void Horizontal_position_agrees_with_the_astronomy(AlignmentMode mode, double latitude, double ha, double dec)
    {
        var geometry = Geometry(mode, latitude);
        var expected = CoordinateTransforms.ToHorizontal(ha, dec, latitude);

        var actual = geometry.ToHorizontal(geometry.MountToApp(geometry.PrimaryFromHourAngle(ha, dec)));

        actual.AltitudeDegrees.ShouldBe(expected.AltitudeDegrees, 1e-7);
        (Angles.Normalize12((actual.AzimuthDegrees - expected.AzimuthDegrees) / 15) * 15 *
            Math.Cos(expected.AltitudeDegrees * Math.PI / 180)).ShouldBe(0, 1e-6);
    }

    [Theory]
    [InlineData(51.5, 2, PierSide.East)]
    [InlineData(51.5, -2, PierSide.West)]
    [InlineData(-33.0, 2, PierSide.East)]
    [InlineData(-33.0, -2, PierSide.West)]
    public void German_equatorial_pier_side_follows_GSServer_in_both_hemispheres(
        double latitude, double ha, PierSide expected)
    {
        var geometry = Geometry(latitude: latitude);
        var mount = geometry.PrimaryFromHourAngle(ha, latitude > 0 ? 20 : -20);

        geometry.SideOfPier(geometry.MountToApp(mount)).ShouldBe(expected);
        PierSideRules.ForHourAngle(ha).ShouldBe(expected);
        geometry.SideOfPier(geometry.MountToApp(geometry.Alternate(mount))).ShouldNotBe(expected);
    }

    [Theory]
    [InlineData(AlignmentMode.Polar, 0, 45, PierSide.East)]
    [InlineData(AlignmentMode.Polar, 0, 135, PierSide.West)]
    // A whole turn on, as a mirrored declination axis gives it: 5° below the equator, not beyond the pole.
    [InlineData(AlignmentMode.Polar, 0, 355, PierSide.East)]
    [InlineData(AlignmentMode.AltAz, 10, 45, PierSide.East)]
    [InlineData(AlignmentMode.AltAz, -10, 45, PierSide.West)]
    public void Pier_side_of_other_mounts(AlignmentMode mode, double x, double y, PierSide expected) =>
        Geometry(mode).SideOfPier(new AxisPosition(x, y)).ShouldBe(expected);

    [Theory]
    [InlineData(0, true)]
    [InlineData(14.9, true)]
    [InlineData(15.1, false)]
    [InlineData(-14.9, true)]
    [InlineData(165.1, true)]
    [InlineData(194.9, true)]
    [InlineData(195.1, false)]
    public void Flip_limits_surround_both_meridian_positions(double x, bool within) =>
        Geometry().IsWithinFlipLimits(new AxisPosition(x, 0)).ShouldBe(within);

    // East limit 5 degrees, west limit 20 degrees. One hour of hour angle is 15 degrees.
    [Theory]
    [InlineData(51.5, -0.3, true)]    // 4.5 degrees east
    [InlineData(51.5, -0.4, false)]   // 6 degrees east
    [InlineData(51.5, 1.3, true)]     // 19.5 degrees west
    [InlineData(51.5, 1.4, false)]    // 21 degrees west
    [InlineData(51.5, 0.0, true)]
    [InlineData(-33.0, -0.3, true)]   // the same sides of the meridian in the southern hemisphere
    [InlineData(-33.0, -0.4, false)]
    [InlineData(-33.0, 1.3, true)]
    [InlineData(-33.0, 1.4, false)]
    public void Each_side_of_the_meridian_has_its_own_hour_angle_limit(double latitude, double ha, bool choice)
    {
        var geometry = Geometry(latitude: latitude, hourAngleLimit: 5, westLimit: 20);
        var primary = geometry.PrimaryFromHourAngle(ha, latitude > 0 ? 20 : -20);

        geometry.IsWithinFlipLimits(primary).ShouldBe(choice);
        geometry.IsWithinFlipLimits(geometry.Alternate(primary)).ShouldBe(choice);
        var forced = geometry.SlewTarget(primary, primary, forceFlip: true)!.Value;
        (forced != primary).ShouldBe(choice);
    }

    [Theory]
    [InlineData(0, 10, -0.2, false)]  // an east limit of 0 closes the east side only
    [InlineData(0, 10, 0.2, true)]
    [InlineData(10, 0, -0.2, true)]   // a west limit of 0 closes the west side only
    [InlineData(10, 0, 0.2, false)]
    public void A_zero_limit_closes_only_its_own_side(double east, double west, double ha, bool within)
    {
        var geometry = Geometry(hourAngleLimit: east, westLimit: west);

        geometry.IsWithinFlipLimits(geometry.PrimaryFromHourAngle(ha, 20)).ShouldBe(within);
    }

    [Fact]
    public void Away_from_the_flip_zone_a_slew_uses_the_primary_solution()
    {
        var geometry = Geometry();

        var target = geometry.SlewTarget(geometry.PrimaryFromHourAngle(3, 20), new AxisPosition(170, 0));

        ShouldBeAt(target!.Value, 45, 20);
    }

    // Hour angle 0.5 h, declination 20: normal side (7.5, 20), through the pole (187.5, 160).
    [Theory]
    [InlineData(0, 20, false, 7.5, 20)]       // keep the normal side
    [InlineData(180, 160, false, 187.5, 160)] // keep the through-pole side
    [InlineData(180, 20, false, 7.5, 20)]     // keep the side although the other solution is nearer on axis 1
    [InlineData(20, 160, false, 187.5, 160)]
    [InlineData(0, 20, true, 187.5, 160)]     // a forced flip goes to the other side
    [InlineData(20, 160, true, 7.5, 20)]      // even when that is the nearer one on axis 1
    [InlineData(60, 90, false, 7.5, 20)]      // at the pole, outside the flip zone: normal side
    [InlineData(150, 90.5, false, 7.5, 20)]   // within a degree of the pole counts as at it
    [InlineData(7.5, 90.5, false, 187.5, 160)] // near the pole inside the flip zone the mount has a side
    [InlineData(90, 90, true, 187.5, 160)]    // a forced flip from the pole leaves the normal side
    public void In_the_flip_zone_a_German_mount_keeps_its_side_unless_a_flip_is_forced(
        double currentX, double currentY, bool forceFlip, double x, double y)
    {
        var geometry = Geometry();

        var target = geometry.SlewTarget(
            geometry.PrimaryFromHourAngle(0.5, 20), new AxisPosition(currentX, currentY), forceFlip);

        ShouldBeAt(target!.Value, x, y);
    }

    // In the southern hemisphere mount angles (172.5, 20) are through the pole and (-7.5, 160) are not.
    [Theory]
    [InlineData(0, 20, false, 172.5, 20)]
    [InlineData(180, 160, false, -7.5, 160)]
    [InlineData(0, 20, true, -7.5, 160)]
    public void The_southern_hemisphere_keeps_the_side_too(
        double currentX, double currentY, bool forceFlip, double x, double y)
    {
        var geometry = Geometry(latitude: -33);

        var target = geometry.SlewTarget(
            geometry.PrimaryFromHourAngle(0.5, -20), new AxisPosition(currentX, currentY), forceFlip);

        ShouldBeAt(target!.Value, x, y);
    }

    [Fact]
    public void A_target_at_the_pole_has_no_other_side()
    {
        var geometry = Geometry();
        var primary = geometry.PrimaryFromHourAngle(0.5, 90);

        ShouldBeAt(geometry.SlewTarget(primary, new(0, 20), forceFlip: true)!.Value, 7.5, 90);
        ShouldBeAt(geometry.SlewTarget(primary, new(180, 160))!.Value, 7.5, 90);
    }

    [Fact]
    public void With_no_hour_angle_limit_there_is_never_a_choice()
    {
        var geometry = Geometry(hourAngleLimit: 0);

        ShouldBeAt(geometry.SlewTarget(geometry.PrimaryFromHourAngle(0.01, 20), new(180, 0), true)!.Value, 0.15, 20);
    }

    [Theory]
    [InlineData(170, 190, false)]   // near +180 take the same side
    [InlineData(-170, -170, false)] // near -180 take the wrapped side
    [InlineData(170, -170, true)]   // unless forced
    public void Altazimuth_chooses_the_azimuth_wrap_nearest_the_mount(double currentX, double x, bool forceFlip)
    {
        var geometry = Geometry(AlignmentMode.AltAz);
        var primary = geometry.PrimaryFromHorizontal(new(190, 30)); // -170

        ShouldBeAt(geometry.SlewTarget(primary, new(currentX, 30), forceFlip)!.Value, x, 30);
    }

    [Fact]
    public void A_fork_chooses_the_solution_nearest_both_axes()
    {
        var geometry = Geometry(AlignmentMode.Polar);
        var primary = geometry.PrimaryFromHourAngle(1, 45); // (15, 45) or (-165, 135)

        ShouldBeAt(geometry.SlewTarget(primary, new(0, 40))!.Value, 15, 45);
        ShouldBeAt(geometry.SlewTarget(primary, new(-150, 130))!.Value, -165, 135);
        ShouldBeAt(geometry.SlewTarget(primary, new(0, 40), forceFlip: true)!.Value, -165, 135);
    }

    [Fact]
    public void A_fork_respects_its_hardware_limits()
    {
        var geometry = Geometry(AlignmentMode.Polar, upperY: 80);
        var primary = geometry.PrimaryFromHourAngle(1, 45);

        // Through the pole needs 135 degrees on axis 2, beyond the limit, so there is only one way to go.
        ShouldBeAt(geometry.SlewTarget(primary, new(-150, 79))!.Value, 15, 45);
        geometry.SlewTarget(primary, new(0, 40), forceFlip: true).ShouldBeNull();
        geometry.SlewTarget(geometry.PrimaryFromHourAngle(1, -45), new(0, 0)).ShouldBeNull();
    }

    [Theory]
    [InlineData(210, 0, true)]
    [InlineData(210.01, 0, false)]
    [InlineData(-210, 80, true)]
    [InlineData(0, 80.01, false)]
    [InlineData(0, -10.01, false)]
    public void Axis_limits(double x, double y, bool within) =>
        Geometry(AlignmentMode.Polar, upperY: 80).IsWithinAxisLimits(new AxisPosition(x, y)).ShouldBe(within);

    [Theory]
    [InlineData(0.5, 0, 20, PierSide.East)]
    [InlineData(0.5, 180, 160, PierSide.West)]
    [InlineData(3.0, 180, 160, PierSide.East)]
    [InlineData(-3.0, 0, 20, PierSide.West)]
    public void Destination_pier_side_is_that_of_the_solution_a_slew_would_take(
        double ha, double currentX, double currentY, PierSide expected) =>
        Geometry().DestinationSideOfPier(ha, 20, new AxisPosition(currentX, currentY)).ShouldBe(expected);

    [Fact]
    public void Destination_pier_side_is_unknown_for_altazimuth_and_unreachable_targets()
    {
        Geometry(AlignmentMode.AltAz).DestinationSideOfPier(1, 20, new(0, 0)).ShouldBe(PierSide.Unknown);
        Geometry(AlignmentMode.Polar, upperY: 80).DestinationSideOfPier(1, -45, new(0, 0))
            .ShouldBe(PierSide.Unknown);
    }
}