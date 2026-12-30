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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A site a program pushed to a mount: its name, its place compared, and what is warned of.</summary>
public sealed class PushedSiteTests
{
    private const string Pushed = "Site (12-29 16-42-05)";

    private static readonly DateTimeOffset When = new(2026, 12, 29, 16, 42, 5, TimeSpan.FromHours(-7));

    private static CustomSite At(double latitude, double longitude, double elevation = 0) =>
        new() { LatitudeDeg = latitude, LongitudeDeg = longitude, ElevationM = elevation };

    [Fact]
    public void The_name_has_two_digits_each_month_first_and_24_hours()
    {
        PushedSiteName.Of(When).ShouldBe(Pushed);
        PushedSiteName.Of(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero)).ShouldBe("Site (01-02 03-04-05)");
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("zh-CN")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    public void The_name_is_the_same_in_every_region(string region)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(region);

            PushedSiteName.Of(When).ShouldBe(Pushed);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(Pushed, true)]
    [InlineData("Garden", false)]
    [InlineData("Site", false)]
    [InlineData(null, false)]
    [InlineData("My Site (12-29 16-42-05)", false)]
    [InlineData("Site (12-29 16-42-05) (2)", false)]
    public void Only_the_whole_form_is_a_pushed_name(string? name, bool pushed) =>
        PushedSiteName.Is(name).ShouldBe(pushed);

    [Fact]
    public void A_taken_name_gets_the_lowest_free_number()
    {
        PushedSiteName.Unused(Pushed, ["Garden"]).ShouldBe(Pushed);
        PushedSiteName.Unused(Pushed, [Pushed]).ShouldBe($"{Pushed} (2)");
        PushedSiteName.Unused(Pushed, [Pushed, $"{Pushed} (2)".ToUpperInvariant()]).ShouldBe($"{Pushed} (3)");
    }

    [Fact]
    public void The_same_place_is_told_without_the_name()
    {
        var place = At(48, 11, 500);
        var other = At(48.0002, 11.0002, 500.9) with { Name = "Garden", TemperatureC = 25, Horizon = [new(90, 20)] };

        place.IsSamePlaceAs(other).ShouldBeTrue();
        place.IsRoundingOf(other).ShouldBeFalse();
        place.IsSamePlaceAs(At(48.0004, 11, 500)).ShouldBeFalse();
        place.IsSamePlaceAs(At(48, 11.0004, 500)).ShouldBeFalse();
        place.IsSamePlaceAs(At(48, 11, 501)).ShouldBeFalse();
        At(48, 179.9999).IsSamePlaceAs(At(48, -179.9999)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(48.449, 11, null)]
    [InlineData(48.451, 11, 51)]
    [InlineData(48, 11.67, null)]
    [InlineData(48, 11.675, 51)]
    public void More_than_50_km_is_far_and_50_is_not(double latitude, double longitude, int? moved) =>
        SiteCheck.Of(At(48, 11), At(latitude, longitude), TimeSpan.FromHours(1)).MovedKm.ShouldBe(moved);

    [Fact]
    public void Nothing_is_far_from_no_site() =>
        SiteCheck.Of(null, At(48, 11), TimeSpan.FromHours(1)).MovedKm.ShouldBeNull();

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 0.1, false)]
    [InlineData(0.1, 0, false)]
    public void Exactly_zero_both_ways_is_told(double latitude, double longitude, bool zero) =>
        SiteCheck.Of(null, At(latitude, longitude), TimeSpan.Zero).Zero.ShouldBe(zero);

    [Fact]
    public void A_reversed_longitude_is_told()
    {
        var offset = TimeSpan.FromHours(-7);

        SiteCheck.Of(null, At(40, 105), offset).SuggestedLongitude.ShouldBe(-105);
        SiteCheck.Of(null, At(40, -105), offset).SuggestedLongitude.ShouldBeNull();
    }
}
