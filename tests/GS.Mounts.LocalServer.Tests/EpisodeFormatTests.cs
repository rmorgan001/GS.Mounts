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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>How the details of each Amber or Red run are worded.</summary>
public sealed class EpisodeFormatTests
{
    private static string Said(string key, object[] arguments) => $"{key}:{string.Join("|", arguments)}";

    [Theory]
    [InlineData(0, "EpisodesSeconds:0")]
    [InlineData(45, "EpisodesSeconds:45")]
    [InlineData(59.9, "EpisodesSeconds:59")]
    [InlineData(60, "EpisodesMinutes:1")]
    [InlineData(660, "EpisodesMinutes:11")]
    [InlineData(3599, "EpisodesMinutes:59")]
    [InlineData(3900, "EpisodesHours:1|5")]
    [InlineData(7260, "EpisodesHours:2|1")]
    public void A_time_is_said_in_seconds_minutes_or_hours(double seconds, string said) =>
        EpisodeFormat.Span(TimeSpan.FromSeconds(seconds), Said).ShouldBe(said);

    [Fact]
    public void A_start_today_is_the_time_alone()
    {
        var now = new DateTime(2026, 12, 21, 15, 0, 0, DateTimeKind.Local);

        EpisodeFormat.When(new DateTime(2026, 12, 21, 2, 14, 0, DateTimeKind.Local), now).ShouldBe("02:14");
    }

    [Fact]
    public void A_start_on_another_day_has_its_date()
    {
        var now = new DateTime(2026, 12, 21, 15, 0, 0, DateTimeKind.Local);

        EpisodeFormat.When(new DateTime(2026, 12, 19, 23, 5, 0, DateTimeKind.Local), now)
            .ShouldBe(new DateTime(2026, 12, 19, 23, 5, 0).ToString("d MMM HH:mm"));
    }
}
