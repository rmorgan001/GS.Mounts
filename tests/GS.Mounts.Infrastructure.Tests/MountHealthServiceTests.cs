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
using GS.Mounts.Infrastructure.State;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using static GS.Mounts.Infrastructure.Tests.HealthInputsBuilder;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Worst of, anti-flicker, history and baseline (docs/specs/mount-health.md).</summary>
public sealed class MountHealthServiceTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now, TimeSpan.Zero));
    private readonly MountHealthService _health;
    private HealthInputs _inputs = Healthy();

    public MountHealthServiceTests() => _health = new MountHealthService(1, () => _inputs, _time, new Words());

    public void Dispose() => _health.Dispose();

    private MountHealth After(double seconds = 0)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        return _health.Evaluate();
    }

    private static HealthInputs Amber() => Healthy() with { LimitMargin = 3 };

    private static HealthInputs Red() => Healthy() with { Link = LinkState.SerialFault };

    [Fact]
    public void All_well_is_green_and_says_how_many_clients()
    {
        _inputs = Healthy() with { Clients = 3 };

        var health = After();

        (health.Slot, health.Overall, health.Reason).ShouldBe((1, OverallHealth.Green, "HealthOk|3"));
        health.EvaluatedUtc.ShouldBe(Now);
        _health.Current.ShouldBe(health);
    }

    [Fact]
    public void The_worst_check_decides_and_unknown_is_ignored()
    {
        _inputs = Healthy() with { LimitMargin = 3, SampleAge = null, ClockKnown = null };
        After().Overall.ShouldBe(OverallHealth.Amber);

        _inputs = _inputs with { Link = LinkState.SerialFault };
        var health = After();

        health.Overall.ShouldBe(OverallHealth.Red);
        health.Reason.ShouldBe("HealthReasonRed|HealthLinkSerialFault");
        health.Checks[0].Name.ShouldBe(HealthCheckNames.Link);
        health.Checks[1].Status.ShouldBe(HealthStatus.Warning);
        health.Checks[^1].Status.ShouldBe(HealthStatus.Unknown);
    }

    [Fact]
    public void A_slot_not_configured_or_not_connected_is_grey()
    {
        _inputs = Healthy() with { Configured = false, Connected = false };
        var none = After();
        (none.Overall, none.Reason).ShouldBe((OverallHealth.Grey, "HealthNotConfigured"));

        _inputs = Healthy() with { Connected = false };
        var away = After();

        (away.Overall, away.Reason).ShouldBe((OverallHealth.Grey, "HealthNotConnected"));
        away.Checks.ShouldHaveSingleItem().Name.ShouldBe(HealthCheckNames.Link);
    }

    [Fact]
    public void A_disconnect_caused_by_a_fault_is_red()
    {
        _inputs = Healthy() with { Connected = false, LostToFault = true };

        var health = After();

        (health.Overall, health.Reason).ShouldBe((OverallHealth.Red, "HealthReasonRed|HealthLinkLost"));
    }

    [Fact]
    public void Worse_applies_at_once_and_better_only_after_30_seconds()
    {
        After();
        _inputs = Red();
        After(1).Overall.ShouldBe(OverallHealth.Red);

        _inputs = Healthy();
        var waiting = After(1);
        waiting.Overall.ShouldBe(OverallHealth.Red);
        waiting.Reason.ShouldBe("HealthRecovering|HealthReasonRed|HealthLinkSerialFault");
        waiting.Checks.ShouldContain(c => c.Name == HealthCheckNames.Link && c.Status == HealthStatus.Ok);
        After(29).Overall.ShouldBe(OverallHealth.Red);

        After(1).Overall.ShouldBe(OverallHealth.Green);
    }

    [Fact]
    public void A_return_of_the_trouble_starts_the_wait_again()
    {
        _inputs = Red();
        After();
        _inputs = Healthy();
        After(1);
        _inputs = Red();
        After(20);

        _inputs = Healthy();
        After(1);

        After(29).Overall.ShouldBe(OverallHealth.Red);
        After(1).Overall.ShouldBe(OverallHealth.Green);
    }

    [Fact]
    public void Recovery_goes_no_further_than_the_worst_of_the_wait()
    {
        _inputs = Red();
        After();
        _inputs = Amber();
        After(1);
        _inputs = Healthy();
        After(20);

        var partWay = After(10);
        partWay.Overall.ShouldBe(OverallHealth.Amber);
        // The words are those of the warning, though it has gone by now.
        partWay.Reason.ShouldBe("HealthRecovering|HealthReasonAmber|HealthLimits|3");
        After(1).Overall.ShouldBe(OverallHealth.Amber);
        After(29).Overall.ShouldBe(OverallHealth.Green);
    }

    [Fact]
    public void Grey_comes_and_goes_at_once()
    {
        _inputs = Red();
        After();
        _inputs = Healthy() with { Connected = false };
        After(1).Overall.ShouldBe(OverallHealth.Grey);

        _inputs = Healthy();

        After(1).Overall.ShouldBe(OverallHealth.Green);
    }

    [Fact]
    public void A_held_slot_keeps_its_last_health()
    {
        var before = After();
        _inputs = Red() with { Held = true };

        After(5).ShouldBe(before);
    }

    [Fact]
    public void A_check_says_since_when_it_has_been_so()
    {
        After();
        _inputs = Amber();
        After(10);

        var later = After(10);

        later.Checks.Single(c => c.Name == HealthCheckNames.Limits).SinceUtc.ShouldBe(Now.AddSeconds(10));
        later.Checks.Single(c => c.Name == HealthCheckNames.Link).SinceUtc.ShouldBe(Now);
    }

    [Fact]
    public void The_history_holds_an_hour_of_changes_and_the_colour_it_began_with()
    {
        After();
        After(60);
        _inputs = Amber();
        After(60);
        _health.History.ShouldBe([(Now, OverallHealth.Green), (Now.AddSeconds(120), OverallHealth.Amber)]);

        _inputs = Red();
        After(3600);

        // Amber was in force when the hour began, so it stays; green had ended before it.
        _health.History.Select(h => h.Overall).ShouldBe([OverallHealth.Amber, OverallHealth.Red]);
    }

    private double? Baseline() =>
        _health.Current.Checks.Single(c => c.Name == HealthCheckNames.RoundTrip).AmberThreshold / 2;

    [Fact]
    public void The_round_trip_baseline_is_expected_at_first_and_then_the_median_of_the_first_ten_minutes()
    {
        var connected = Now;
        _inputs = Healthy() with { ConnectedSinceUtc = connected, Window = Window(p95: 8) };
        After();
        // The transport's expected round trip until ten minutes are up.
        Baseline().ShouldBe(50);
        for (var minute = 1; minute < 10; minute++)
        {
            _inputs = _inputs with { Window = Window(p95: minute < 7 ? 8 : 30) };
            After(60);
        }
        Baseline().ShouldBe(50);

        _inputs = _inputs with { Window = Window(p95: 100) };
        After(60);
        Baseline().ShouldBe(8);
        After(600);
        Baseline().ShouldBe(8);

        _inputs = _inputs with { ConnectedSinceUtc = _time.GetUtcNow().UtcDateTime };
        After();
        Baseline().ShouldBe(50);
    }

    [Fact]
    public void A_link_slow_from_the_start_does_not_become_its_own_usual()
    {
        _inputs = Healthy() with { ConnectedSinceUtc = Now, Window = Window(p95: 180) };
        After();
        for (var minute = 1; minute <= 11; minute++) After(60);

        // The usual is never learned as slower than the transport leads one to expect.
        Baseline().ShouldBe(50);
        _health.Current.Checks.Single(c => c.Name == HealthCheckNames.RoundTrip).Status.ShouldBe(HealthStatus.Warning);
    }

    private sealed class Broken : IHealthCheckProvider
    {
        public IEnumerable<HealthCheckResult> Evaluate(SlotContext slot) => throw new InvalidOperationException("x");
    }

    [Fact]
    public void A_driver_check_that_throws_leaves_the_rest()
    {
        _inputs = Healthy() with { Providers = [new Broken()] };

        var health = After();

        health.Overall.ShouldBe(OverallHealth.Green);
        health.Checks.Count.ShouldBe(HealthCheckNames.All.Count + 1);
    }

    [Fact]
    public void A_driver_check_can_turn_the_mount_red_and_is_listed_first()
    {
        var voltage = new HealthCheckResult("voltage", HealthStatus.Error, 9, "V", 11, 10, "low voltage", Now);
        _inputs = Healthy() with { Providers = [new Fixed(voltage)] };

        var health = After();

        (health.Overall, health.Reason).ShouldBe((OverallHealth.Red, "HealthReasonRed|low voltage"));
        health.Checks[0].Name.ShouldBe("voltage");
    }

    private sealed class Fixed(HealthCheckResult result) : IHealthCheckProvider
    {
        public IEnumerable<HealthCheckResult> Evaluate(SlotContext slot) => [result];
    }

    [Fact]
    public void A_change_is_told_once_and_a_listener_that_fails_is_no_matter()
    {
        var told = new List<OverallHealth>();
        _health.Changed += (_, _) => throw new InvalidOperationException("listener");
        _health.Changed += (_, health) => told.Add(health.Overall);

        After();
        After(1);
        _inputs = Amber();
        After(1);

        told.ShouldBe([OverallHealth.Green, OverallHealth.Amber]);
    }

    [Fact]
    public void Once_started_it_evaluates_each_second()
    {
        _health.Start();
        _time.Advance(TimeSpan.FromSeconds(1));
        _inputs = Red();

        _time.Advance(TimeSpan.FromSeconds(1));

        _health.History[^1].Overall.ShouldBe(OverallHealth.Red);
    }

    [Fact]
    public void A_reading_that_fails_throws_nothing_and_an_old_colour_does_not_stay()
    {
        var fail = true;
        using var health = new MountHealthService(
            1, () => fail ? throw new InvalidOperationException("broken") : Healthy(), _time, new Words());
        health.Current.Reason.ShouldBe("HealthNotRead");
        health.Current.Overall.ShouldBe(OverallHealth.Grey);
        fail = false;
        health.Evaluate().Overall.ShouldBe(OverallHealth.Green);

        fail = true;
        _time.Advance(TimeSpan.FromSeconds(5));
        health.Evaluate().Overall.ShouldBe(OverallHealth.Green);
        _time.Advance(TimeSpan.FromSeconds(6));

        health.Evaluate().Reason.ShouldBe("HealthNotRead");
    }

    [Fact]
    public void Health_has_no_way_to_raise_an_alert() =>
        typeof(MountHealthService).GetConstructors().SelectMany(c => c.GetParameters())
            .ShouldNotContain(p => p.ParameterType.Name.Contains("Alert"));
}
