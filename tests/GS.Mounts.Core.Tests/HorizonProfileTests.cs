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
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>A site's horizon profile: reading between points, tidying, and the plain text files.</summary>
public sealed class HorizonProfileTests
{
    private static readonly HorizonPoint[] Trees = [new(0, 10), new(90, 20), new(180, 0), new(270, 30)];

    [Fact]
    public void No_points_is_a_flat_horizon()
    {
        HorizonProfile.AltitudeAt(null, 123).ShouldBe(0);
        HorizonProfile.AltitudeAt([], 123).ShouldBe(0);
    }

    [Fact]
    public void One_point_holds_all_the_way_round()
    {
        HorizonProfile.AltitudeAt([new(40, 12)], 300).ShouldBe(12);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(45, 15)]
    [InlineData(90, 20)]
    [InlineData(135, 10)]
    [InlineData(180, 0)]
    [InlineData(225, 15)]
    [InlineData(270, 30)]
    public void Between_points_it_is_a_straight_line_in_azimuth(double azimuth, double expected)
    {
        HorizonProfile.AltitudeAt(Trees, azimuth).ShouldBe(expected, 1e-9);
    }

    [Theory]
    [InlineData(315, 20)]
    [InlineData(359.99, 10.0, 0.01)]
    [InlineData(360, 10)]
    [InlineData(-45, 20)]
    [InlineData(450, 20)]
    public void It_is_a_circle_so_past_the_last_point_it_runs_back_to_the_first(
        double azimuth, double expected, double tolerance = 1e-9)
    {
        HorizonProfile.AltitudeAt(Trees, azimuth).ShouldBe(expected, tolerance);
    }

    [Fact]
    public void A_profile_starting_after_north_still_wraps()
    {
        HorizonPoint[] points = [new(100, 5), new(200, 25)];

        HorizonProfile.AltitudeAt(points, 150).ShouldBe(15, 1e-9);
        // 200 to 100 round through north is 260 degrees; north is 100 degrees along.
        HorizonProfile.AltitudeAt(points, 0).ShouldBe(25 + (5 - 25) * (160.0 / 260), 1e-9);
    }

    [Fact]
    public void Tidying_sorts_wraps_360_to_0_and_keeps_the_points()
    {
        var tidy = HorizonProfile.Tidy([new(200, 3), new(360, 4), new(10, 5)]);

        tidy.ShouldBe([new HorizonPoint(0, 4), new HorizonPoint(10, 5), new HorizonPoint(200, 3)]);
    }

    [Theory]
    [InlineData(-1, 5)]
    [InlineData(361, 5)]
    [InlineData(10, -0.5)]
    [InlineData(10, 90.5)]
    [InlineData(double.NaN, 5)]
    [InlineData(10, double.PositiveInfinity)]
    public void A_point_out_of_range_or_not_a_number_is_refused(double azimuth, double altitude)
    {
        Should.Throw<ArgumentException>(() => HorizonProfile.Tidy([new HorizonPoint(azimuth, altitude)]));
    }

    [Fact]
    public void Two_points_in_one_direction_are_refused_and_so_are_0_and_360()
    {
        Should.Throw<ArgumentException>(() => HorizonProfile.Tidy([new(10, 1), new(10, 2)])).Message.ShouldContain("10");
        Should.Throw<ArgumentException>(() => HorizonProfile.Tidy([new(0, 1), new(360, 2)]));
    }

    [Fact]
    public void More_than_360_points_are_refused()
    {
        var many = Enumerable.Range(0, 361).Select(i => new HorizonPoint(i * 0.99, 1));

        Should.Throw<ArgumentException>(() => HorizonProfile.Tidy(many));
    }

    [Fact]
    public void A_text_file_is_read_with_notes_headings_and_any_separator()
    {
        const string text = "# my trees\r\n\r\nAzimuth Altitude\r\n0 10\r\n90\t20\r\n// a note\r\n180,0\r\n270;30\r\n";

        HorizonProfile.Parse(text).ShouldBe(Trees);
    }

    [Fact]
    public void A_line_that_is_not_two_numbers_is_named()
    {
        Should.Throw<FormatException>(() => HorizonProfile.Parse("0 10\n90 high\n")).Message.ShouldContain("Line 2");
        Should.Throw<FormatException>(() => HorizonProfile.Parse("0 10\n90\n")).Message.ShouldContain("Line 2");
    }

    [Fact]
    public void A_file_with_a_point_out_of_range_is_refused_with_the_reason()
    {
        Should.Throw<FormatException>(() => HorizonProfile.Parse("0 10\n400 5\n")).Message.ShouldContain("400");
    }

    [Fact]
    public void Writing_then_reading_gives_the_same_profile()
    {
        HorizonProfile.Parse(HorizonProfile.Format(Trees)).ShouldBe(Trees);
        HorizonProfile.Parse(HorizonProfile.Format([new(12.5, 7.25)])).ShouldBe([new HorizonPoint(12.5, 7.25)]);
    }

    [Fact]
    public void An_empty_file_is_an_empty_profile()
    {
        HorizonProfile.Parse("# nothing\n").ShouldBeEmpty();
    }
}
