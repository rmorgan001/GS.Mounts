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
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Health;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using static GS.Mounts.Infrastructure.Tests.HealthInputsBuilder;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The episode log is fed with the colour the health service shows, not the one it finds.</summary>
public sealed class HealthEpisodeWiringTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero));
    private readonly HealthEpisodeLog _episodes;
    private readonly MountHealthService _health;
    private HealthInputs _inputs = Healthy();

    public HealthEpisodeWiringTests()
    {
        _episodes = new HealthEpisodeLog(_time);
        _health = new MountHealthService(2, () => _inputs, _time, new Words(), episodes: _episodes);
    }

    public void Dispose() => _health.Dispose();

    private void Seconds(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _health.Evaluate();
        }
    }

    private static HealthInputs Amber() => Healthy() with { LimitMargin = 3 };

    private static HealthInputs Red() => Healthy() with { Link = LinkState.SerialFault };

    [Fact]
    public void A_healthy_mount_leaves_no_record()
    {
        _health.Evaluate();
        Seconds(60);

        _episodes.Of(2).ShouldBeNull();
    }

    [Fact]
    public void A_warning_is_one_amber_episode_and_it_is_the_slots_own()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(5);
        _inputs = Healthy();
        Seconds(60);

        var e = _episodes.Of(2).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Amber);
        _episodes.Of(1).ShouldBeNull();
    }

    [Fact]
    public void A_short_blip_is_shown_amber_for_the_whole_recovery_wait_and_that_time_counts()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(2);
        _inputs = Healthy();
        Seconds(60);

        _episodes.Of(2)!.AmberTime.ShouldBeGreaterThanOrEqualTo(MountHealthService.Recovery);
    }

    [Fact]
    public void A_flicker_that_comes_back_inside_the_recovery_wait_is_one_episode()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(2);
        _inputs = Healthy();
        Seconds(10);
        _inputs = Amber();
        Seconds(2);
        _inputs = Healthy();
        Seconds(60);

        _episodes.Of(2)!.Count.ShouldBe(1);
    }

    [Fact]
    public void Amber_that_becomes_red_is_one_episode_whose_worst_is_red()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(3);
        _inputs = Red();
        Seconds(3);

        var e = _episodes.Of(2).ShouldNotBeNull();
        e.Count.ShouldBe(1);
        e.Worst.ShouldBe(OverallHealth.Red);
        e.RedTime.ShouldBeGreaterThan(TimeSpan.Zero);
    }

    [Fact]
    public void Acknowledging_does_not_change_the_colour_shown()
    {
        _health.Evaluate();
        _inputs = Red();
        Seconds(3);

        _episodes.Acknowledge(2);
        Seconds(3);

        _health.Current.Overall.ShouldBe(OverallHealth.Red);
        _episodes.Of(2).ShouldBeNull();
    }

    [Fact]
    public void A_service_without_a_log_still_works()
    {
        using var alone = new MountHealthService(2, () => Amber(), _time, new Words());

        alone.Evaluate().Overall.ShouldBe(OverallHealth.Amber);
    }
}
