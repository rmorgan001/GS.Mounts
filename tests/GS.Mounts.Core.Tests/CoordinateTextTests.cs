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
using System.Globalization;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Coordinates as people write them: decimal degrees, or degrees, minutes and seconds.</summary>
public class CoordinateTextTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Theory]
    [InlineData("51.5", 51.5)]
    [InlineData(" -33.9 ", -33.9)]
    [InlineData("+12", 12)]
    [InlineData("51.5 S", -51.5)]
    [InlineData("n 51.5", 51.5)]
    [InlineData("51:30:00 N", 51.5)]
    [InlineData("51:30:00S", -51.5)]
    [InlineData("S 51 30 00", -51.5)]
    [InlineData("51:30", 51.5)]
    [InlineData("51:30.6", 51.51)]
    [InlineData("-51:30:36", -51.51)]
    [InlineData("-0:30:00", -0.5)]
    [InlineData("51° 30′ 00.0″ N", 51.5)]
    [InlineData("51°30'36\"N", 51.51)]
    [InlineData("95", 95)] // the range is the validator's business
    public void Latitudes_are_read(string text, double expected)
    {
        CoordinateText.TryParse(text, CoordinateAxis.Latitude, English, out var degrees).ShouldBeTrue(text);

        degrees.ShouldBe(expected, 1e-9);
    }

    [Theory]
    [InlineData("1:30:00 W", -1.5)]
    [InlineData("151:12:00E", 151.2)]
    [InlineData("-1.5", -1.5)]
    public void Longitudes_are_read(string text, double expected)
    {
        CoordinateText.TryParse(text, CoordinateAxis.Longitude, English, out var degrees).ShouldBeTrue(text);

        degrees.ShouldBe(expected, 1e-9);
    }

    [Theory]
    [InlineData("51,5", 51.5)]
    [InlineData("51:30:18,0 N", 51.505)]
    [InlineData("51.5", 51.5)] // a point is read too, as it cannot mean anything else here
    public void The_decimal_mark_of_the_language_is_read(string text, double expected)
    {
        CoordinateText.TryParse(text, CoordinateAxis.Latitude, German, out var degrees).ShouldBeTrue(text);

        degrees.ShouldBe(expected, 1e-9);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("north")]
    [InlineData("51:60:00")]
    [InlineData("51:30:60")]
    [InlineData("51.5:30")]
    [InlineData("51:30.5:10")]
    [InlineData("51:-30")]
    [InlineData("51:30:00:00")]
    [InlineData("51 E")]
    [InlineData("-51 N")]
    [InlineData("N 51 S")]
    [InlineData("NaN")]
    [InlineData("51,5")] // in English a comma is not a decimal mark
    public void What_is_not_a_latitude_is_refused(string? text) =>
        CoordinateText.TryParse(text, CoordinateAxis.Latitude, English, out _).ShouldBeFalse(text);

    [Fact]
    public void A_longitude_takes_no_north_or_south() =>
        CoordinateText.TryParse("1 N", CoordinateAxis.Longitude, English, out _).ShouldBeFalse();

    [Theory]
    [InlineData(51.5, CoordinateAxis.Latitude, "51° 30′ 00.0″ N")]
    [InlineData(-33.9, CoordinateAxis.Latitude, "33° 54′ 00.0″ S")]
    [InlineData(0, CoordinateAxis.Latitude, "0° 00′ 00.0″ N")]
    [InlineData(-0.5, CoordinateAxis.Longitude, "0° 30′ 00.0″ W")]
    [InlineData(-180, CoordinateAxis.Longitude, "180° 00′ 00.0″ W")]
    // Seconds that round up carry into the minutes and degrees.
    [InlineData(10.999999999, CoordinateAxis.Longitude, "11° 00′ 00.0″ E")]
    public void Degrees_minutes_and_seconds_are_written(double degrees, CoordinateAxis axis, string expected) =>
        CoordinateText.Dms(degrees, axis, English).ShouldBe(expected);

    [Fact]
    public void What_is_written_is_read_back()
    {
        var text = CoordinateText.Dms(-33.86785, CoordinateAxis.Latitude, German);

        text.ShouldContain(",");
        CoordinateText.TryParse(text, CoordinateAxis.Latitude, German, out var degrees).ShouldBeTrue(text);
        degrees.ShouldBe(-33.86785, 0.05 / 3600);
    }
}
