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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.Infrastructure.State;
using Shouldly;
using static GS.Mounts.Infrastructure.Tests.HealthInputsBuilder;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Each check and its thresholds (docs/specs/mount-health.md).</summary>
public sealed class HealthChecksTests
{
    private static IReadOnlyList<HealthCheckResult> All(HealthInputs inputs, double baseline = 10) =>
        HealthChecks.Evaluate(inputs, Ms(baseline), Now, new Words());

    private static HealthCheckResult Check(HealthInputs inputs, string name) =>
        All(inputs).Single(c => c.Name == name);

    [Fact]
    public void A_healthy_mount_passes_every_check_it_can_make()
    {
        var checks = All(Healthy());

        checks.Select(c => c.Name).ShouldBe(HealthCheckNames.All);
        checks.ShouldAllBe(c => c.Status == HealthStatus.Ok || c.Status == HealthStatus.Unknown);
        checks.Where(c => c.Status == HealthStatus.Unknown).Select(c => c.Name)
            .ShouldBe([HealthCheckNames.PulseAccuracy]);
    }

    [Theory]
    [InlineData(LinkState.Connected, HealthStatus.Ok)]
    [InlineData(LinkState.Degraded, HealthStatus.Warning)]
    [InlineData(LinkState.SerialFault, HealthStatus.Error)]
    public void The_link_check_follows_the_link(LinkState link, HealthStatus status) =>
        Check(Healthy() with { Link = link }, HealthCheckNames.Link).Status.ShouldBe(status);

    [Fact]
    public void A_mount_lost_to_a_fault_fails_the_link_check()
    {
        var checks = All(Healthy() with
        {
            Connected = false, LostToFault = true, Configuration = ConfigurationFault.MissingAdapter
        });

        checks.Single(c => c.Name == HealthCheckNames.Link).Status.ShouldBe(HealthStatus.Error);
        checks.Select(c => c.Name).ShouldBe(
            [HealthCheckNames.Link, HealthCheckNames.Alerts, HealthCheckNames.Configuration]);
    }

    [Fact]
    public void A_mount_not_connected_by_choice_has_only_its_link_to_show()
    {
        var check = All(Healthy() with { Connected = false }).ShouldHaveSingleItem();

        (check.Name, check.Status).ShouldBe((HealthCheckNames.Link, HealthStatus.Unknown));
    }

    [Theory]
    [InlineData(100, HealthStatus.Ok)]
    [InlineData(101, HealthStatus.Warning)]
    [InlineData(2000, HealthStatus.Warning)]
    [InlineData(2001, HealthStatus.Error)]
    public void Old_data_warns_past_two_intervals_and_fails_past_the_stale_limit(double age, HealthStatus status) =>
        Check(Healthy() with { SampleAge = Ms(age) }, HealthCheckNames.Freshness).Status.ShouldBe(status);

    [Theory]
    [InlineData(50, HealthStatus.Ok)]
    [InlineData(62.5, HealthStatus.Ok)]
    [InlineData(63, HealthStatus.Warning)]
    [InlineData(100, HealthStatus.Warning)]
    [InlineData(101, HealthStatus.Error)]
    public void The_poll_rate_warns_below_80_percent_and_fails_below_50(double achieved, HealthStatus status) =>
        Check(Healthy() with { Polls = new PollTiming(achieved, 50) }, HealthCheckNames.PollRate).Status
            .ShouldBe(status);

    [Theory]
    [InlineData(20, HealthStatus.Ok)]
    [InlineData(20.1, HealthStatus.Warning)]
    [InlineData(50, HealthStatus.Warning)]
    [InlineData(50.1, HealthStatus.Error)]
    public void A_slow_round_trip_is_judged_against_the_baseline(double p95, HealthStatus status) =>
        Check(Healthy() with { Window = Window(p95: p95) }, HealthCheckNames.RoundTrip).Status.ShouldBe(status);

    [Theory]
    [InlineData(9, HealthStatus.Ok)]
    [InlineData(10, HealthStatus.Warning)]
    [InlineData(49, HealthStatus.Warning)]
    [InlineData(50, HealthStatus.Error)]
    public void Link_errors_warn_at_1_in_100_and_fail_at_5(int timeouts, HealthStatus status) =>
        Check(Healthy() with { Window = Window(timeouts: timeouts) }, HealthCheckNames.LinkErrors).Status
            .ShouldBe(status);

    // One lost reply is recorded as a timeout and a resync, and as another resync and a late reply if it then comes.
    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(1, 2, 1)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 1, 1)]
    public void A_failed_request_counts_once(int timeouts, int resyncs, int late)
    {
        var check = Check(Healthy() with { Window = Window(requests: 200, timeouts: timeouts, resyncs: resyncs, late: late) },
            HealthCheckNames.LinkErrors);

        (check.Value, check.Status).ShouldBe((0.5, HealthStatus.Ok));
    }

    [Fact]
    public void A_single_failure_soon_after_connecting_is_not_red()
    {
        var check = Check(Healthy() with { Window = Window(requests: 12, timeouts: 1, resyncs: 1) }, HealthCheckNames.LinkErrors);

        (check.Value, check.Status).ShouldBe((1, HealthStatus.Warning));
    }

    [Theory]
    [InlineData(10, HealthStatus.Ok)]
    [InlineData(10.1, HealthStatus.Warning)]
    [InlineData(30, HealthStatus.Warning)]
    [InlineData(30.1, HealthStatus.Error)]
    public void A_pulse_waiting_more_than_a_poll_warns_and_more_than_three_fails(
        double wait, HealthStatus status) =>
        // Exchanges are short here: it is the poll that counts.
        Check(Healthy() with { Window = Window(average: 2, expressWait: wait) }, HealthCheckNames.PulseLatency)
            .Status.ShouldBe(status);

    // A driver that polls nothing has only its exchanges to go by.
    [Fact]
    public void Without_polls_a_pulse_wait_is_counted_in_exchanges()
    {
        var check = Check(Healthy() with { Window = Window(average: 4, expressWait: 6, poll: null) },
            HealthCheckNames.PulseLatency);

        (check.Value, check.Unit, check.Status).ShouldBe((1.5, "polls", HealthStatus.Warning));
    }

    private static PulseEntry Pulse(double error, double secondsAgo = 10, bool rejected = false) =>
        new(1, Axis.Axis1, Now.AddSeconds(-secondsAgo), 100, 100 + error, 0.002, rejected);

    [Theory]
    [InlineData(2, HealthStatus.Ok)]
    [InlineData(-2.1, HealthStatus.Warning)]
    [InlineData(10, HealthStatus.Warning)]
    [InlineData(-10.1, HealthStatus.Error)]
    public void Pulse_lengths_out_either_way_count(double error, HealthStatus status) =>
        Check(Healthy() with { Pulses = [Pulse(error)] }, HealthCheckNames.PulseAccuracy).Status.ShouldBe(status);

    [Fact]
    public void Pulse_accuracy_is_told_only_while_guiding_and_of_pulses_that_ran()
    {
        Check(Healthy() with { Pulses = [Pulse(50, secondsAgo: 61)] }, HealthCheckNames.PulseAccuracy).Status
            .ShouldBe(HealthStatus.Unknown);
        Check(Healthy() with { Pulses = [Pulse(50, secondsAgo: 301), Pulse(0), Pulse(80, rejected: true)] },
            HealthCheckNames.PulseAccuracy).Status.ShouldBe(HealthStatus.Ok);
        // An old one counts while later ones show guiding still goes on.
        Check(Healthy() with { Pulses = [Pulse(50, secondsAgo: 200), Pulse(0)] }, HealthCheckNames.PulseAccuracy)
            .Status.ShouldBe(HealthStatus.Error);
    }

    [Theory]
    [InlineData(5.1, HealthStatus.Ok)]
    [InlineData(5, HealthStatus.Warning)]
    [InlineData(0.1, HealthStatus.Warning)]
    [InlineData(0, HealthStatus.Error)]
    [InlineData(-3, HealthStatus.Error)]
    public void A_limit_warns_within_5_degrees_and_fails_once_reached(double margin, HealthStatus status) =>
        Check(Healthy() with { LimitMargin = margin }, HealthCheckNames.Limits).Status.ShouldBe(status);

    [Theory]
    [InlineData(ConfigurationFault.None, HealthStatus.Ok)]
    [InlineData(ConfigurationFault.ResetToDefault, HealthStatus.Warning)]
    [InlineData(ConfigurationFault.MissingSite, HealthStatus.Error)]
    [InlineData(ConfigurationFault.MissingAdapter, HealthStatus.Error)]
    [InlineData(ConfigurationFault.Invalid, HealthStatus.Error)]
    public void Configuration_faults_are_graded(ConfigurationFault fault, HealthStatus status) =>
        Check(Healthy() with { Configuration = fault }, HealthCheckNames.Configuration).Status.ShouldBe(status);

    [Theory]
    [InlineData(true, HealthStatus.Ok)]
    [InlineData(false, HealthStatus.Warning)]
    [InlineData(null, HealthStatus.Unknown)]
    public void An_unknown_clock_source_warns(bool? known, HealthStatus status) =>
        Check(Healthy() with { ClockKnown = known }, HealthCheckNames.Clock).Status.ShouldBe(status);

    [Theory]
    [InlineData(HealthImpact.Amber, HealthStatus.Warning)]
    [InlineData(HealthImpact.Red, HealthStatus.Error)]
    [InlineData(HealthImpact.None, HealthStatus.Ok)]
    public void The_alerts_check_goes_by_impact(HealthImpact impact, HealthStatus status)
    {
        var alert = new Alert(1, "slot1.phd", AlertSeverity.Critical, 1, "PHD2", "Lost", null, Now, Now,
            HealthImpact: impact);

        Check(Healthy() with { Alerts = [alert] }, HealthCheckNames.Alerts).Status.ShouldBe(status);
    }

    // With the action Nothing tracking is not stopped there, and the words say so.
    [Theory]
    [InlineData(0, true, "HealthLimitsReached")]
    [InlineData(0, false, "HealthLimitsReachedNoStop")]
    [InlineData(-2, false, "HealthLimitsReachedNoStop")]
    public void A_limit_reached_says_when_tracking_is_not_stopped_there(double margin, bool stops, string words)
    {
        var check = Check(Healthy() with { LimitMargin = margin, LimitStops = stops }, HealthCheckNames.Limits);

        check.Status.ShouldBe(HealthStatus.Error);
        check.Explanation.ShouldStartWith(words);
        check.Explanation.Split('|')[0].ShouldBe(words);
    }

    [Fact]
    public void Figures_not_to_be_had_are_unknown()
    {
        var checks = All(Healthy() with { SampleAge = null, Polls = null, Window = null, LimitMargin = null });

        checks.Where(c => c.Status == HealthStatus.Unknown).Select(c => c.Name).ShouldBe(
        [
            HealthCheckNames.Freshness, HealthCheckNames.PollRate, HealthCheckNames.RoundTrip,
            HealthCheckNames.LinkErrors, HealthCheckNames.PulseLatency, HealthCheckNames.PulseAccuracy,
            HealthCheckNames.Limits
        ]);
        Check(Healthy() with { Window = Window(requests: 0) }, HealthCheckNames.LinkErrors).Status
            .ShouldBe(HealthStatus.Unknown);
        Check(Healthy() with { Window = Window(expressWait: null) }, HealthCheckNames.PulseLatency).Status
            .ShouldBe(HealthStatus.Unknown);
    }

    [Fact]
    public void A_changed_threshold_is_used_and_shown()
    {
        var settings = Healthy().Settings with
        {
            Health = new HealthSettings { LimitAmberDegrees = 10, FreshnessRedSeconds = 0.5 }
        };
        var inputs = Healthy() with { Settings = settings, LimitMargin = 8, SampleAge = Ms(600) };

        var limits = Check(inputs, HealthCheckNames.Limits);

        (limits.Status, limits.AmberThreshold, limits.Unit).ShouldBe((HealthStatus.Warning, 10, "deg"));
        Check(inputs, HealthCheckNames.Freshness).Status.ShouldBe(HealthStatus.Error);
    }

    private sealed class Driver(params HealthCheckResult[] results) : IHealthCheckProvider
    {
        public IEnumerable<HealthCheckResult> Evaluate(SlotContext slot) => results;
    }

    private sealed class Broken : IHealthCheckProvider
    {
        public IEnumerable<HealthCheckResult> Evaluate(SlotContext slot) =>
            throw new InvalidOperationException("no voltage");
    }

    [Fact]
    public void A_drivers_empty_or_nameless_results_become_one_unknown_check()
    {
        var nameless = new HealthCheckResult("", HealthStatus.Error, null, "", null, null, "x", Now);
        var good = new HealthCheckResult("voltage", HealthStatus.Ok, 12, "V", 11, 10, "12 V", Now);

        var checks = All(Healthy() with { Providers = [new Driver(null!, nameless, good)] });

        checks.Count.ShouldBe(HealthCheckNames.All.Count + 2);
        checks.ShouldContain(good);
        checks.Single(c => c.Name == HealthCheckNames.Driver).Status.ShouldBe(HealthStatus.Unknown);
    }

    [Fact]
    public void A_drivers_checks_follow_the_others_and_one_that_throws_stops_none()
    {
        var voltage = new HealthCheckResult(
            "voltage", HealthStatus.Warning, 10.5, "V", 11, 10, "low voltage", Now);

        var checks = All(Healthy() with { Providers = [new Broken(), new Driver(voltage)] });

        checks.Count.ShouldBe(HealthCheckNames.All.Count + 2);
        checks[^2].Status.ShouldBe(HealthStatus.Unknown);
        checks[^2].Explanation.ShouldContain("no voltage");
        checks[^1].ShouldBe(voltage);
    }
}
