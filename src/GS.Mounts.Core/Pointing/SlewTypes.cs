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
namespace GS.Mounts.Core.Pointing;

/// <summary>How a slew is carried out. Defaults follow GSServer and the simulator.</summary>
public sealed record SlewOptions
{
    /// <summary>Slewing speed assumed when estimating how long a slew should take.</summary>
    public double RateDegreesPerSecond { get; init; } = 4;

    /// <summary>Acceleration assumed for the same estimate.</summary>
    public double AccelerationDegreesPerSecondSquared { get; init; } = 2;

    /// <summary>An axis this close to its target has arrived. Never taken as finer than two motor steps.</summary>
    public double PrecisionDegrees { get; init; } = 0.001;

    /// <summary>Most correcting slews after the first.</summary>
    public int MaximumCorrections { get; init; } = 5;

    /// <summary>How far ahead the first correction aims for a moving target; later ones use the measured time.</summary>
    public TimeSpan InitialLead { get; init; } = TimeSpan.FromMilliseconds(800);

    /// <summary>Longest wait for one correcting slew.</summary>
    public TimeSpan CorrectionTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How often axis status is read while waiting.</summary>
    public TimeSpan StatusInterval { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Wait after arriving.</summary>
    public TimeSpan SettleTime { get; init; }

    /// <summary>Fraction of the remaining error added to a correction on axis 1 (Sky-Watcher uses 0.25).</summary>
    public double Axis1Overshoot { get; init; }

    /// <summary>The same for axis 2 (Sky-Watcher uses 0.1).</summary>
    public double Axis2Overshoot { get; init; }
}

/// <summary>How a slew ended.</summary>
/// <param name="OnTarget">Both axes reached the precision.</param>
/// <param name="Corrections">Correcting slews made.</param>
/// <param name="Axis1ErrorDegrees">Last measured error of axis 1.</param>
/// <param name="Axis2ErrorDegrees">Last measured error of axis 2.</param>
public sealed record SlewResult(bool OnTarget, int Corrections, double Axis1ErrorDegrees, double Axis2ErrorDegrees);

/// <summary>Why a slew could not be done.</summary>
public enum SlewFailure
{
    /// <summary>The target is outside the mount's limits; nothing moved.</summary>
    Unreachable,
    /// <summary>The axes did not arrive in time and were stopped.</summary>
    TimedOut,
    /// <summary>The corrections ran out before the mount reached the precision asked for.</summary>
    Missed
}

/// <summary>A slew that could not be done.</summary>
public sealed class SlewException(SlewFailure reason, string message) : Exception(message)
{
    /// <summary>Why.</summary>
    public SlewFailure Reason { get; } = reason;
}
