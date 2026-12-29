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

namespace GS.Mounts.Core.Tests;

/// <summary>How far past its hour angle limits a German mount is, measured as its counterweight rises.</summary>
public sealed class HourAngleExcessTests
{
    // East limit 5 degrees, west limit 15 degrees. Axis 1 is on the meridian at 0 and 180 degrees.
    [Theory]
    [InlineData(51.5, 90, 90, 0)]
    [InlineData(51.5, -1, 120, 0)]      // lower culmination, through the pole, inside the east limit
    [InlineData(51.5, -6, 120, 1)]
    [InlineData(51.5, -6, 20, 1)]
    [InlineData(51.5, 180.05, 20, 0)]   // just past axis 1 = 180, inside the west limit
    [InlineData(51.5, 194, 20, 0)]
    [InlineData(51.5, 196, 20, 1)]
    [InlineData(51.5, 196, 120, 1)]
    [InlineData(-33.0, -14, 120, 0)]    // in the south the two limits change ends
    [InlineData(-33.0, -16, 20, 1)]
    [InlineData(-33.0, 184, 20, 0)]
    [InlineData(-33.0, 186, 120, 1)]
    public void The_excess_is_measured_from_axis_1_whichever_the_pointing_state(
        double latitude, double x, double y, double past)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 15
        });

        var excess = LimitExcess.Measure(geometry, new AxisPosition(x, y), null, tracking: true);

        excess.HourAngle.ShouldBe(past, 1e-9);
    }

    // The west limit is at axis 1 = 195 in the north and -15 in the south. All these angles are exact in a double.
    [Theory]
    [InlineData(194.5, 10, false)]
    [InlineData(195, 10, true)]
    [InlineData(204.5, 10, true)]
    [InlineData(205, 10, false)]
    [InlineData(195, 0, false)]
    [InlineData(195.5, 0, false)]
    [InlineData(15.5, 10, false)]   // as far west, counterweight down
    [InlineData(-15.5, 10, false)]  // past the east limit
    public void Past_the_west_limit_runs_from_the_limit_itself_to_short_of_the_allowance(
        double x, double allowance, bool expected)
    {
        foreach (var (latitude, axis1) in new[] { (51.5, x), (-33.0, 180 - x) })
        {
            var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
            {
                HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 15
            });

            geometry.IsPastWestLimitWithin(new AxisPosition(axis1, 20), allowance).ShouldBe(expected, $"{latitude}");
        }
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, true)]
    [InlineData(AlignmentMode.Polar, false)]
    [InlineData(AlignmentMode.AltAz, false)]
    public void Only_a_German_mount_is_past_a_west_limit(AlignmentMode mode, bool expected)
    {
        var geometry = new AxisGeometry(new GeometryOptions(mode, 51.5) { HourAngleLimitWestDegrees = 15 });

        geometry.IsPastWestLimitWithin(new AxisPosition(200, 20), 10).ShouldBe(expected);
    }

    [Theory]
    [InlineData(51.5, 2.0, false, false)]    // normal pointing state, well west
    [InlineData(51.5, -2.0, false, false)]   // normal pointing state, well east
    [InlineData(51.5, -0.9, false, false)]
    [InlineData(51.5, 0.9, true, false)]     // flipped side taken 13.5 degrees past the meridian
    [InlineData(51.5, 1.1, true, true)]      // 16.5 degrees past
    [InlineData(-33.0, 0.9, true, false)]
    [InlineData(-33.0, 1.1, true, true)]
    public void The_limit_follows_the_pointing_state(
        double latitude, double hourAngleNow, bool stayedOnEasternState, bool past)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 15
        });
        // A mount that began tracking east of the meridian keeps that pointing state as the target crosses.
        var position = geometry.PrimaryFromHourAngle(hourAngleNow, latitude > 0 ? 20 : -20);
        if (stayedOnEasternState) position = geometry.Alternate(position);

        var excess = LimitExcess.Measure(geometry, position, null, tracking: true);

        (excess.HourAngle > 0).ShouldBe(past);
    }

    [Fact]
    public void Only_German_mounts_have_an_hour_angle_limit()
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, 51.5));

        LimitExcess.Measure(geometry, new AxisPosition(170, 20), null, tracking: true).HourAngle.ShouldBe(0);
    }
}
