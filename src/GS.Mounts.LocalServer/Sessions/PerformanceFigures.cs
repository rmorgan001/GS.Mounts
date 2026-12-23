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
using System.Text.Json;
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Infrastructure.Diagnostics;
using GS.Mounts.Infrastructure.Pulse;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// The figures of one slot that the <c>gs.*</c> actions give, as JSON in the shapes of the performance spec (field
/// names in camelCase, times in milliseconds). It reads figures already kept in memory: no serial traffic, and no lock
/// that motion shares.
/// </summary>
/// <param name="session">The slot.</param>
/// <param name="process">The server's process sampler; null gives figures of nothing.</param>
public sealed class PerformanceFigures(MountSession session, ProcessSampler? process)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>The names of the actions, in the order they are listed.</summary>
    public static IReadOnlyList<string> ActionNames { get; } =
        ["gs.linkstatistics", "gs.pulsetimings", "gs.health", "gs.process", "gs.metrics.reset"];

    /// <summary>The name of the pointing model's action, which exists only while the server's switch is on.</summary>
    public const string PointingModelAction = "gs.pointingmodel";

    /// <summary>The actions listed now: the five, and the pointing model's while its switch is on. With it off the list is exactly <see cref="ActionNames"/>.</summary>
    public static IReadOnlyList<string> ActionNamesFor(bool pointingModel) =>
        pointingModel ? [.. ActionNames, PointingModelAction] : ActionNames;

    /// <summary>Whether this is one of the actions (case does not matter).</summary>
    public static bool IsAction(string name, bool pointingModel = false) =>
        ActionNamesFor(pointingModel).Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Does an action for a connected mount.</summary>
    /// <param name="name">One of <see cref="ActionNames"/>, in any case.</param>
    /// <param name="mount">The connected mount.</param>
    /// <returns>The JSON, or <c>"ok"</c> for the reset.</returns>
    public string Run(string name, ActiveMount mount) => name.ToLowerInvariant() switch
    {
        "gs.linkstatistics" => LinkStatistics(mount),
        "gs.pulsetimings" => PulseTimings(mount),
        "gs.health" => Health(),
        "gs.process" => Process(),
        "gs.metrics.reset" => Reset(mount),
        PointingModelAction => PointingModel(mount),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a performance action")
    };

    /// <summary>
    /// The pointing model of the mount: its frame, how many syncs it holds, and the six terms with their standard errors
    /// (spec 12.5). Stage 1 measures only, so <c>correctionEligible</c> is always false.
    /// </summary>
    public string PointingModel(ActiveMount mount)
    {
        var result = mount.PointingModel?.Result;
        if (result is null)
            return JsonSerializer.Serialize(new { status = "unavailable", correctionEligible = false }, Options);
        var fit = result.Fit;
        string[] names = ["IH", "ID", "CH", "NP", "MA", "ME"];
        var told = fit is null ? [] : GS.Mounts.Infrastructure.PointingModel.RaisedPole.Terms(fit.Terms, mount.Options.Geometry.LatitudeDegrees < 0);
        return JsonSerializer.Serialize(new
        {
            status = fit?.Status.ToString().ToLowerInvariant() ?? "collecting",
            frameId = result.FrameId,
            integrity = result.Integrity.ToString().ToLowerInvariant(),
            included = result.Included,
            provisional = result.Provisional,
            rank = fit?.DataRank,
            conditionNumber = fit is null || !double.IsFinite(fit.ConditionNumber) ? (double?)null : Math.Round(fit.ConditionNumber, 1),
            rmsArcsec = fit is null ? (double?)null : Math.Round(fit.RmsArcsec, 2),
            terms = fit is null ? [] : names.Select((name, i) => new
            {
                name,
                valueArcsec = Math.Round(told[i], 2),
                standardErrorArcsec = double.IsFinite(fit.StandardErrors[i]) ? Math.Round(fit.StandardErrors[i], 2) : (double?)null,
                determined = fit.Determined[i]
            }).ToArray(),
            moveDetection = result.Move.On,
            movePrompt = result.Move.Prompt,
            suspect = result.Suspect != GS.Mounts.PointingModel.Models.SuspectReason.None,
            suspectReason = result.Suspect == GS.Mounts.PointingModel.Models.SuspectReason.None ? null : result.Suspect.ToString(),
            polarTrusted = result.Polar.Reached,
            polarMissing = result.Polar.Missing.Select(m => m.ToString()).ToArray(),
            measurementTrusted = result.Measurement.Reached,
            measurementMissing = result.Measurement.Missing.Select(m => m.ToString()).ToArray(),
            correctionEligible = false
        }, Options);
    }

    /// <summary>Both lanes of the link, and how well the polling keeps to its interval.</summary>
    public string LinkStatistics(ActiveMount mount)
    {
        var statistics = mount.Link.Statistics;
        var timing = mount.State.Timing;
        return JsonSerializer.Serialize(new
        {
            express = Lane(statistics.Express),
            normal = Lane(statistics.Normal),
            pollTargetMs = timing?.TargetMs,
            pollAchievedMs = timing?.AchievedMs
        }, Options);
    }

    /// <summary>How long guide pulses took to reach the mount, for each axis.</summary>
    public string PulseTimings(ActiveMount mount)
    {
        var timings = mount.PulseTimings.Snapshot();
        return JsonSerializer.Serialize(new { ra = timings.Ra, dec = timings.Dec }, Options);
    }

    /// <summary>The latest of each health check, with the seconds it has spent amber and red.</summary>
    public string Health()
    {
        var health = session.Health;
        var seconds = health.StatusSeconds;
        return JsonSerializer.Serialize(health.Current.Checks.Select(c =>
        {
            var spent = seconds.GetValueOrDefault(c.Name);
            return new
            {
                name = c.Name,
                status = c.Status.ToString().ToLowerInvariant(),
                value = c.Value,
                unit = c.Unit,
                amber = c.AmberThreshold,
                red = c.RedThreshold,
                sinceUtc = c.SinceUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                amberSeconds = Math.Round(spent.Amber, 2),
                redSeconds = Math.Round(spent.Red, 2)
            };
        }), Options);
    }

    /// <summary>The server process.</summary>
    public string Process() => JsonSerializer.Serialize(
        process?.Snapshot() ?? new ProcessFigures(0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Options);

    /// <summary>
    /// Clears this slot's pulse timings, link counters and amber and red seconds, and the process maxima, which are the
    /// server's.
    /// </summary>
    public string Reset(ActiveMount mount)
    {
        mount.PulseTimings.Reset();
        mount.Link.ResetStatistics();
        session.Health.ResetStatusSeconds();
        process?.Reset();
        return "ok";
    }

    private static object Lane(LaneStatistics lane) => new
    {
        averageQueueWaitMs = lane.AverageQueueWait.TotalMilliseconds,
        maximumQueueWaitMs = lane.MaximumQueueWait.TotalMilliseconds,
        averageRoundTripMs = lane.AverageRoundTrip.TotalMilliseconds,
        percentile95RoundTripMs = lane.Percentile95RoundTrip.TotalMilliseconds,
        maximumRoundTripMs = lane.MaximumRoundTrip.TotalMilliseconds,
        timeouts = lane.Timeouts,
        resyncs = lane.Resyncs,
        retries = lane.Retries,
        lateReplies = lane.LateReplies
    };
}
