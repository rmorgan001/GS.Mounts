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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Infrastructure.Health;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The record of Amber and Red runs kept since the owner last acknowledged it.</summary>
public sealed class HealthEpisodeLogTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero));
    private readonly HealthEpisodeLog _log;

    public HealthEpisodeLogTests() => _log = new HealthEpisodeLog(_time);

    /// <summary>Lets <paramref name="seconds"/> pass, one tick a second, with the colour shown.</summary>
    private void Seconds(int slot, OverallHealth shown, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _log.Tick(slot, shown);
        }
    }

    private void Show(int slot, OverallHealth shown) => _log.Changed(slot, shown);

    [Fact]
    public void A_mount_that_was_green_throughout_has_no_record()
    {
        Show(1, OverallHealth.Green);
        Seconds(1, OverallHealth.Green, 30);

        _log.Of(1).ShouldBeNull();
    }

    [Fact]
    public void A_slot_never_seen_has_no_record()
    {
        _log.Of(4).ShouldBeNull();
    }

    [Fact]
    public void Amber_then_green_is_one_amber_episode_with_its_seconds()
    {
        Show(1, OverallHealth.Green);
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 4);
        Show(1, OverallHealth.Green);
        Seconds(1, OverallHealth.Green, 10);

        var e = _log.Of(1).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Amber);
        e.AmberTime.ShouldBe(TimeSpan.FromSeconds(4));
        e.RedTime.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Amber_turning_red_inside_one_run_is_one_red_episode_with_the_seconds_kept_apart()
    {
        Show(1, OverallHealth.Green);
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 3);
        Show(1, OverallHealth.Red);
        Seconds(1, OverallHealth.Red, 5);
        Show(1, OverallHealth.Green);

        var e = _log.Of(1).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Red);
        e.AmberTime.ShouldBe(TimeSpan.FromSeconds(3));
        e.RedTime.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Red_easing_to_amber_keeps_red_as_the_worst()
    {
        Show(1, OverallHealth.Red);
        Seconds(1, OverallHealth.Red, 2);
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);

        var e = _log.Of(1).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Red);
    }

    [Fact]
    public void Two_runs_are_two_episodes_and_the_last_start_is_the_second()
    {
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);
        Show(1, OverallHealth.Green);
        Seconds(1, OverallHealth.Green, 60);
        var secondStart = _time.GetUtcNow().UtcDateTime;
        Show(1, OverallHealth.Red);
        Seconds(1, OverallHealth.Red, 2);

        var e = _log.Of(1).ShouldNotBeNull();
        e.Count.ShouldBe(2);
        e.LastStartUtc.ShouldBe(secondStart);
        e.Worst.ShouldBe(OverallHealth.Red);
    }

    [Fact]
    public void Grey_ends_a_run_so_the_next_amber_is_a_new_episode()
    {
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);
        Show(1, OverallHealth.Grey);
        Seconds(1, OverallHealth.Grey, 5);
        Show(1, OverallHealth.Amber);

        _log.Of(1)!.Count.ShouldBe(2);
    }

    [Fact]
    public void Grey_adds_no_time()
    {
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);
        Show(1, OverallHealth.Grey);
        Seconds(1, OverallHealth.Grey, 30);

        var e = _log.Of(1)!;
        e.AmberTime.ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void A_gap_of_more_than_five_seconds_between_ticks_adds_nothing()
    {
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);
        _time.Advance(TimeSpan.FromSeconds(10));
        _log.Tick(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 1);

        _log.Of(1)!.AmberTime.ShouldBe(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Acknowledging_clears_one_slot_and_leaves_the_others()
    {
        Show(2, OverallHealth.Amber);
        Show(3, OverallHealth.Red);
        Show(2, OverallHealth.Green);
        Show(3, OverallHealth.Green);

        _log.Acknowledge(2);

        _log.Of(2).ShouldBeNull();
        _log.Of(3).ShouldNotBeNull();
    }

    [Fact]
    public void A_run_in_progress_when_acknowledged_is_not_counted_again_but_the_next_run_is()
    {
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 3);

        _log.Acknowledge(1);
        Seconds(1, OverallHealth.Amber, 5);
        Show(1, OverallHealth.Red);
        Seconds(1, OverallHealth.Red, 5);

        _log.Of(1).ShouldBeNull();

        Show(1, OverallHealth.Green);
        Seconds(1, OverallHealth.Green, 40);
        Show(1, OverallHealth.Amber);
        Seconds(1, OverallHealth.Amber, 2);

        var e = _log.Of(1).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Amber);
        e.AmberTime.ShouldBe(TimeSpan.FromSeconds(2));
        e.RedTime.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Acknowledging_a_slot_that_is_green_just_clears_it()
    {
        Show(1, OverallHealth.Amber);
        Show(1, OverallHealth.Green);

        _log.Acknowledge(1);
        Show(1, OverallHealth.Amber);

        _log.Of(1)!.Count.ShouldBe(1);
    }

    [Fact]
    public void Each_log_starts_empty()
    {
        Show(1, OverallHealth.Red);

        new HealthEpisodeLog(_time).Of(1).ShouldBeNull();
    }
}
