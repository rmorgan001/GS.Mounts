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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Health;

/// <summary>What one check found.</summary>
public enum HealthStatus
{
    /// <summary>As it should be.</summary>
    Ok,
    /// <summary>In its warning range.</summary>
    Warning,
    /// <summary>Failed.</summary>
    Error,
    /// <summary>Not to be told now; ignored.</summary>
    Unknown
}

/// <summary>A mount's health as one colour.</summary>
public enum OverallHealth
{
    /// <summary>Connected and every check Ok.</summary>
    Green,
    /// <summary>Working, with a warning.</summary>
    Amber,
    /// <summary>Something failed.</summary>
    Red,
    /// <summary>Not connected by choice, or not configured.</summary>
    Grey
}

/// <summary>One check of a mount.</summary>
/// <param name="Name">A name that does not change.</param>
/// <param name="Status">What it found.</param>
/// <param name="Value">The figure judged, if it is a figure.</param>
/// <param name="Unit">Its unit.</param>
/// <param name="AmberThreshold">Where it warns.</param>
/// <param name="RedThreshold">Where it fails.</param>
/// <param name="Explanation">Said to the owner.</param>
/// <param name="SinceUtc">When it came to this status.</param>
public sealed record HealthCheckResult(string Name, HealthStatus Status, double? Value, string Unit,
    double? AmberThreshold, double? RedThreshold, string Explanation, DateTime SinceUtc);

/// <summary>A mount's health.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="Overall">Its colour.</param>
/// <param name="Reason">Why, in words.</param>
/// <param name="Checks">Every check, worst first.</param>
/// <param name="EvaluatedUtc">When this was found.</param>
public sealed record MountHealth(int Slot, OverallHealth Overall, string Reason,
    IReadOnlyList<HealthCheckResult> Checks, DateTime EvaluatedUtc);

/// <summary>One mount's health, kept up to date.</summary>
public interface IMountHealthService
{
    /// <summary>The latest.</summary>
    MountHealth Current { get; }

    /// <summary>The changes of colour in the last hour, oldest first.</summary>
    IReadOnlyList<(DateTime Utc, OverallHealth Overall)> History { get; }

    /// <summary>The colour or the reason changed.</summary>
    event EventHandler<MountHealth> Changed;

    /// <summary>
    /// For each check, the seconds it has spent amber and red since the last <see cref="ResetStatusSeconds"/>.
    /// Empty where nothing is kept.
    /// </summary>
    IReadOnlyDictionary<string, StatusSeconds> StatusSeconds => new Dictionary<string, StatusSeconds>();

    /// <summary>Starts the seconds spent amber and red again from nothing.</summary>
    void ResetStatusSeconds() { }
}

/// <summary>How long a check has been in its warning range and failed.</summary>
/// <param name="Amber">Seconds as <see cref="HealthStatus.Warning"/>.</param>
/// <param name="Red">Seconds as <see cref="HealthStatus.Error"/>.</param>
public readonly record struct StatusSeconds(double Amber, double Red);

/// <summary>What a mount's health did since the owner last cleared it.</summary>
/// <param name="Count">Runs of Amber or Red.</param>
/// <param name="Worst">The worst colour any of them reached.</param>
/// <param name="LastStartUtc">When the latest run began.</param>
/// <param name="AmberTime">Time shown Amber.</param>
/// <param name="RedTime">Time shown Red.</param>
/// <param name="Items">Each run, newest first; the latest few only, though all are counted.</param>
public sealed record HealthEpisodes(int Count, OverallHealth Worst, DateTime LastStartUtc,
    TimeSpan AmberTime, TimeSpan RedTime, IReadOnlyList<HealthEpisode>? Items = null);

/// <summary>One run of Amber or Red.</summary>
/// <param name="StartUtc">When it began.</param>
/// <param name="Worst">The worst colour it reached.</param>
/// <param name="AmberTime">Time shown Amber.</param>
/// <param name="RedTime">Time shown Red.</param>
/// <param name="Ongoing">It has not ended.</param>
public sealed record HealthEpisode(
    DateTime StartUtc, OverallHealth Worst, TimeSpan AmberTime, TimeSpan RedTime, bool Ongoing);

/// <summary>What a driver's checks may look at.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="Settings">Its settings.</param>
/// <param name="Snapshot">The latest state, or null.</param>
/// <param name="Link">Link counters, or null.</param>
public sealed record SlotContext(int Slot, SlotSettings Settings, MountSnapshot? Snapshot, LinkStatistics? Link);

/// <summary>Checks a driver adds. They answer from what the driver already holds, asking the mount nothing.</summary>
public interface IHealthCheckProvider
{
    /// <summary>The driver's checks as things stand.</summary>
    IEnumerable<HealthCheckResult> Evaluate(SlotContext slot);
}

/// <summary>The words of health, in the server's language.</summary>
public interface IHealthText
{
    /// <summary>The text of a key, with its arguments in their places.</summary>
    string Format(string key, params object[] arguments);
}

/// <summary>Whether the computer's clock has a source of time.</summary>
public interface IClockSync
{
    /// <summary>True or false, or null before it is known.</summary>
    bool? SourceKnown { get; }
}
