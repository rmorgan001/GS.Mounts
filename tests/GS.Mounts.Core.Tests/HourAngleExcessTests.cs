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
