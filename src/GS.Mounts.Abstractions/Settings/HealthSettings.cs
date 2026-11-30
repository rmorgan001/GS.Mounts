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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>Where a slot's health checks turn amber and red (docs/specs/mount-health.md).</summary>
public sealed record HealthSettings
{
    /// <summary>The position is old past this many poll intervals.</summary>
    public double FreshnessAmberIntervals { get; init; } = 2;

    /// <summary>And too old past this age; null is the age at which the position is no longer used.</summary>
    public double? FreshnessRedSeconds { get; init; }

    /// <summary>Amber below this share of the poll rate asked for.</summary>
    public double PollRateAmberPercent { get; init; } = 80;

    /// <summary>Red below this share.</summary>
    public double PollRateRedPercent { get; init; } = 50;

    /// <summary>Amber past this many times the usual round trip.</summary>
    public double RoundTripAmberFactor { get; init; } = 2;

    /// <summary>Red past this many.</summary>
    public double RoundTripRedFactor { get; init; } = 5;

    /// <summary>Amber from this many link errors in 100 requests.</summary>
    public double LinkErrorsAmber { get; init; } = 1;

    /// <summary>Red from this many.</summary>
    public double LinkErrorsRed { get; init; } = 5;

    /// <summary>Amber when a pulse waited longer than this many exchanges.</summary>
    public double PulseLatencyAmberExchanges { get; init; } = 1;

    /// <summary>Red past this many.</summary>
    public double PulseLatencyRedExchanges { get; init; } = 3;

    /// <summary>Amber when pulse lengths are out by more than this.</summary>
    public double PulseAccuracyAmberMs { get; init; } = 2;

    /// <summary>Red past this.</summary>
    public double PulseAccuracyRedMs { get; init; } = 10;

    /// <summary>Amber within this many degrees of a limit.</summary>
    public double LimitAmberDegrees { get; init; } = 5;
}
