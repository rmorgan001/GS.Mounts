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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>Timed guide pulses on an equatorial mount, carried out outside Core.</summary>
public interface IPulseControl
{
    /// <summary>A pulse is pending or active on the axis.</summary>
    bool IsPulsing(Axis axis);

    /// <summary>Starts a pulse and returns once the mount has taken it.</summary>
    /// <exception cref="InvalidOperationException">A pulse is already running on the axis.</exception>
    /// <param name="axis">The axis.</param>
    /// <param name="guideRateDegreesPerSecond">Signed rate added to tracking.</param>
    /// <param name="milliseconds">How long the pulse lasts, backlash included.</param>
    /// <param name="backlashMilliseconds">The part of that added to take up backlash, which the log shows apart.</param>
    /// <param name="receivedTicks">When the request reached the server, by the slot's clock; 0 if not known.</param>
    /// <param name="lockedTicks">When the pointing layer had the lock the start needs, by the same clock; 0 if not known.</param>
    void Pulse(
        Axis axis, double guideRateDegreesPerSecond, int milliseconds, int backlashMilliseconds = 0,
        long receivedTicks = 0, long lockedTicks = 0);

    /// <summary>Ends all pulses, stopping their axes, and returns when they have ended.</summary>
    void Cancel();
}

/// <summary>Why a pulse has no full timing.</summary>
public enum UntimedPulseKind
{
    /// <summary>It was refused or left out: tracking was off, it was shorter than the mount can use, or it would pass a limit.</summary>
    Refused,
    /// <summary>An altazimuth mount pulses by moving its target, so only the wait for the lock was timed.</summary>
    Target
}

/// <summary>A guide pulse that did not go through a pulse worker, for the pulse timings.</summary>
/// <param name="Axis">The axis it was for.</param>
/// <param name="Kind">Why it has no full timing.</param>
/// <param name="ReceivedTicks">When the request arrived, by the slot's clock.</param>
/// <param name="LockedTicks">When the lock was held, by the same clock; 0 if it never was.</param>
public readonly record struct UntimedPulse(Axis Axis, UntimedPulseKind Kind, long ReceivedTicks, long LockedTicks);
