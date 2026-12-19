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

/// <summary>The log line for each change of a check's status, and the seconds each check spends amber and red.</summary>
public sealed class HealthHistoryTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
    private readonly List<string> _lines = [];
    private readonly MountHealthService _health;
    private HealthInputs _inputs = Healthy();

    public HealthHistoryTests() =>
        _health = new MountHealthService(2, () => _inputs, _time, new Words(), _lines.Add);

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
    public void A_healthy_mount_writes_nothing_and_has_no_seconds()
    {
        _health.Evaluate();
        Seconds(5);

        _lines.ShouldBeEmpty();
        _health.StatusSeconds.Values.ShouldAllBe(s => s.Amber == 0 && s.Red == 0);
    }

    [Fact]
    public void A_check_forced_amber_for_four_seconds_has_four_seconds_and_one_line_each_way()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(1);
        Seconds(3);
        _inputs = Healthy();
        Seconds(1);
        Seconds(5);

        _health.StatusSeconds[HealthCheckNames.Limits].Amber.ShouldBe(4, 0.1);
        _health.StatusSeconds[HealthCheckNames.Limits].Red.ShouldBe(0);
        var limits = _lines.Where(l => l.Contains("|limits|")).ToList();
        limits.Count.ShouldBe(2);
        limits[0].ShouldStartWith("2|limits|ok->warning|3 deg|");
        limits[1].ShouldStartWith("2|limits|warning->ok|");
    }

    [Fact]
    public void Red_seconds_are_kept_apart_from_amber_ones()
    {
        _health.Evaluate();
        _inputs = Red();
        Seconds(6);

        var link = _health.StatusSeconds[HealthCheckNames.Link];
        link.Red.ShouldBe(5, 1.01);
        link.Amber.ShouldBe(0);
        _lines.ShouldContain(l => l.StartsWith("2|link|ok->error|"));
    }

    [Fact]
    public void The_line_has_the_thresholds_after_the_value()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(1);

        var line = _lines.Single(l => l.Contains("|limits|"));
        line.Split('|').Length.ShouldBe(6);
    }

    [Fact]
    public void A_check_first_seen_amber_is_logged_from_unknown_but_one_first_seen_well_is_not()
    {
        _inputs = Amber();

        _health.Evaluate();

        _lines.ShouldContain(l => l.StartsWith("2|limits|unknown->warning|"));
        _lines.ShouldNotContain(l => l.Contains("->ok"));
    }

    [Fact]
    public void Reset_clears_the_seconds_and_counting_starts_again()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(5);
        _health.StatusSeconds[HealthCheckNames.Limits].Amber.ShouldBeGreaterThan(3);

        _health.ResetStatusSeconds();
        Seconds(2);

        _health.StatusSeconds[HealthCheckNames.Limits].Amber.ShouldBe(2, 0.1);
    }

    [Fact]
    public void A_long_gap_with_no_readings_is_not_counted_as_time_spent_amber()
    {
        _health.Evaluate();
        _inputs = Amber();
        Seconds(1);

        _time.Advance(TimeSpan.FromHours(1));
        _health.Evaluate();

        _health.StatusSeconds[HealthCheckNames.Limits].Amber.ShouldBeLessThan(11);
    }

    [Fact]
    public void A_logger_that_throws_does_not_stop_the_health()
    {
        using var broken = new MountHealthService(2, () => Amber(), _time, new Words(), _ => throw new IOException("x"));

        Should.NotThrow(() => broken.Evaluate());
    }
}
