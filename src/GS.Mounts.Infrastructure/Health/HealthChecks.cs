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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Health;

/// <summary>The names of the checks every mount has.</summary>
public static class HealthCheckNames
{
    /// <summary>The Link check.</summary>
    public const string Link = "link";
    /// <summary>The Freshness check.</summary>
    public const string Freshness = "freshness";
    /// <summary>The PollRate check.</summary>
    public const string PollRate = "pollRate";
    /// <summary>The RoundTrip check.</summary>
    public const string RoundTrip = "roundTrip";
    /// <summary>The LinkErrors check.</summary>
    public const string LinkErrors = "linkErrors";
    /// <summary>The PulseLatency check.</summary>
    public const string PulseLatency = "pulseLatency";
    /// <summary>The PulseAccuracy check.</summary>
    public const string PulseAccuracy = "pulseAccuracy";
    /// <summary>The Alerts check.</summary>
    public const string Alerts = "alerts";
    /// <summary>The Limits check.</summary>
    public const string Limits = "limits";
    /// <summary>The Configuration check.</summary>
    public const string Configuration = "configuration";
    /// <summary>The Clock check.</summary>
    public const string Clock = "clock";

    /// <summary>A driver's checks that could not be made.</summary>
    public const string Driver = "driver";

    /// <summary>Those every mount has, in the order they are listed.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Link, Freshness, PollRate, RoundTrip, LinkErrors, PulseLatency, PulseAccuracy, Alerts, Limits,
        Configuration, Clock
    ];
}

/// <summary>
/// Makes every check of a mount from what is already known of it (docs/specs/mount-health.md). Each result's
/// <see cref="HealthCheckResult.SinceUtc"/> is the time given: whoever keeps the results corrects it.
/// </summary>
public static class HealthChecks
{
    // Pulses stop being judged this long after the last.
    private static readonly TimeSpan Guiding = TimeSpan.FromSeconds(60);

    /// <summary>The length of time pulse lengths are judged over.</summary>
    public static readonly TimeSpan PulsesOver = TimeSpan.FromMinutes(5);

    /// <summary>Every check.</summary>
    /// <param name="inputs">What is known.</param>
    /// <param name="baselineRoundTrip">The round trip usual of this connection.</param>
    /// <param name="utcNow">The time.</param>
    /// <param name="text">The words.</param>
    public static IReadOnlyList<HealthCheckResult> Evaluate(
        HealthInputs inputs, TimeSpan baselineRoundTrip, DateTime utcNow, IHealthText text)
    {
        var make = new Maker(utcNow, text);
        if (!inputs.Connected)
            return inputs.LostToFault
                ?
                [
                    make.Words(HealthCheckNames.Link, HealthStatus.Error, "HealthLinkLost"),
                    Alerts(inputs, utcNow, make), Configuration(inputs, make)
                ]
                : [make.Words(HealthCheckNames.Link, HealthStatus.Unknown, "HealthLinkDisconnected")];

        var health = inputs.Settings.Health;
        var checks = new List<HealthCheckResult>
        {
            inputs.Link switch
            {
                LinkState.Connected => make.Words(HealthCheckNames.Link, HealthStatus.Ok, "HealthLinkConnected"),
                LinkState.Degraded =>
                    make.Words(HealthCheckNames.Link, HealthStatus.Warning, "HealthLinkDegraded"),
                LinkState.SerialFault =>
                    make.Words(HealthCheckNames.Link, HealthStatus.Error, "HealthLinkSerialFault"),
                _ => make.Words(HealthCheckNames.Link, HealthStatus.Error, "HealthLinkLost")
            }
        };

        var interval = inputs.PollInterval.TotalMilliseconds;
        var stale = health.FreshnessRedSeconds * 1000 ?? inputs.StaleLimit.TotalMilliseconds;
        checks.Add(make.Above(HealthCheckNames.Freshness, inputs.SampleAge?.TotalMilliseconds, "ms",
            health.FreshnessAmberIntervals * interval, stale, "HealthFreshness"));

        var rate = inputs.Polls is { AchievedMs: > 0 } polls ? polls.TargetMs / polls.AchievedMs * 100 : (double?)null;
        checks.Add(make.Judged(HealthCheckNames.PollRate, rate, "%", health.PollRateAmberPercent,
            health.PollRateRedPercent, "HealthPollRate",
            value => value < health.PollRateRedPercent ? HealthStatus.Error
                : value < health.PollRateAmberPercent ? HealthStatus.Warning : HealthStatus.Ok));

        var baseline = baselineRoundTrip.TotalMilliseconds;
        var p95 = inputs.Window?.Percentile95RoundTrip?.TotalMilliseconds;
        checks.Add(make.Above(HealthCheckNames.RoundTrip, baseline > 0 ? p95 : null, "ms",
            health.RoundTripAmberFactor * baseline, health.RoundTripRedFactor * baseline, "HealthRoundTrip"));

        // A failed request is counted once: a lost reply is a timeout and a resync, and another resync and a late reply
        // if it then comes. And fewer than 100 requests are read as 100, so that one miss just after connecting is not
        // taken for a failing link.
        double? errors = inputs.Window is { Requests: > 0 } w
            ? Math.Max(Math.Max(w.Timeouts, w.Resyncs - w.LateReplies), w.LateReplies) * 100.0 / Math.Max(w.Requests, 100)
            : null;
        checks.Add(make.Judged(HealthCheckNames.LinkErrors, errors, "per 100", health.LinkErrorsAmber,
            health.LinkErrorsRed, "HealthLinkErrors",
            value => value >= health.LinkErrorsRed ? HealthStatus.Error
                : value >= health.LinkErrorsAmber ? HealthStatus.Warning : HealthStatus.Ok));

        // A pulse waits its turn behind a poll under way, so it is held against the longest of them: against the
        // usual one a healthy mount would often seem slow. With no polls, an exchange is what there is.
        var turn = inputs.Window?.LongestPoll ?? inputs.Window?.AverageRoundTrip;
        double? waits = inputs.Window?.MaximumExpressWait is { } wait && turn is { Ticks: > 0 } one
            ? wait / one
            : null;
        checks.Add(make.Above(HealthCheckNames.PulseLatency, waits, "polls",
            health.PulseLatencyAmberPolls, health.PulseLatencyRedPolls, "HealthPulseLatency"));

        checks.Add(make.Above(HealthCheckNames.PulseAccuracy, PulseError(inputs.Pulses, utcNow), "ms",
            health.PulseAccuracyAmberMs, health.PulseAccuracyRedMs, "HealthPulseAccuracy"));

        checks.Add(Alerts(inputs, utcNow, make));

        checks.Add(make.Judged(HealthCheckNames.Limits, inputs.LimitMargin, "deg", health.LimitAmberDegrees, 0,
            inputs.LimitMargin > 0 ? "HealthLimits" : inputs.LimitStops ? "HealthLimitsReached" : "HealthLimitsReachedNoStop",
            value => value <= 0 ? HealthStatus.Error
                : value <= health.LimitAmberDegrees ? HealthStatus.Warning : HealthStatus.Ok));

        checks.Add(Configuration(inputs, make));
        checks.Add(inputs.ClockKnown switch
        {
            true => make.Words(HealthCheckNames.Clock, HealthStatus.Ok, "HealthClockOk"),
            false => make.Words(HealthCheckNames.Clock, HealthStatus.Warning, "HealthClockNoSource"),
            null => make.Words(HealthCheckNames.Clock, HealthStatus.Unknown, "HealthClockNotRead")
        });

        foreach (var provider in inputs.Providers)
        {
            try
            {
                HealthCheckResult?[] answered = [.. provider.Evaluate(inputs.Context)];
                var usable = answered.OfType<HealthCheckResult>()
                    .Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToArray();
                checks.AddRange(usable);
                if (usable.Length < answered.Length)
                    checks.Add(make.Words(HealthCheckNames.Driver, HealthStatus.Unknown, "HealthDriverFailed",
                        "an empty or nameless result"));
            }
            catch (Exception e)
            {
                checks.Add(make.Words(HealthCheckNames.Driver, HealthStatus.Unknown, "HealthDriverFailed", e.Message));
            }
        }
        return checks;
    }

    // The 95th percentile of how far out the pulses of late have been, while guiding goes on.
    private static double? PulseError(IReadOnlyList<PulseEntry> pulses, DateTime utcNow)
    {
        if (!pulses.Any(p => utcNow - p.Utc <= Guiding)) return null;
        var errors = pulses.Where(p => !p.Rejected && utcNow - p.Utc <= PulsesOver)
            .Select(p => Math.Abs(p.ActualMilliseconds - p.RequestedMilliseconds)).Order().ToList();
        return errors.Count == 0 ? null : errors[(int)Math.Ceiling(errors.Count * 0.95) - 1];
    }

    private static HealthCheckResult Alerts(HealthInputs inputs, DateTime utcNow, Maker make)
    {
        var (impact, worst) = AlertHealth.Of(inputs.Alerts, inputs.Slot, utcNow);
        var status = impact switch
        {
            HealthImpact.Red => HealthStatus.Error,
            HealthImpact.Amber => HealthStatus.Warning,
            _ => HealthStatus.Ok
        };
        var none = make.Words(HealthCheckNames.Alerts, status, "HealthAlertsNone");
        // The alert's own words say it best.
        return worst is null ? none : none with { Explanation = worst.Message };
    }

    private static HealthCheckResult Configuration(HealthInputs inputs, Maker make) =>
        make.Words(HealthCheckNames.Configuration,
            inputs.Configuration switch
            {
                ConfigurationFault.None => HealthStatus.Ok,
                ConfigurationFault.ResetToDefault => HealthStatus.Warning,
                _ => HealthStatus.Error
            },
            $"HealthConfiguration{inputs.Configuration}");

    private sealed class Maker(DateTime now, IHealthText text)
    {
        // A check that is not a figure.
        public HealthCheckResult Words(string name, HealthStatus status, string key, params object[] arguments) =>
            new(name, status, null, "", null, null, text.Format(key, arguments), now);

        // A figure; with none, unknown.
        public HealthCheckResult Judged(
            string name, double? value, string unit, double amber, double red, string key,
            Func<double, HealthStatus> judge) =>
            value is { } figure
                ? new(name, judge(figure), figure, unit, amber, red, text.Format(key, figure), now)
                : new(name, HealthStatus.Unknown, null, unit, amber, red, text.Format($"Health{char.ToUpperInvariant(name[0])}{name[1..]}None"), now);

        // Worse the higher it is.
        public HealthCheckResult Above(
            string name, double? value, string unit, double amber, double red, string key) =>
            Judged(name, value, unit, amber, red, key,
                figure => figure > red ? HealthStatus.Error
                    : figure > amber ? HealthStatus.Warning : HealthStatus.Ok);
    }
}
