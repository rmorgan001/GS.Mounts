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
    void Pulse(Axis axis, double guideRateDegreesPerSecond, int milliseconds, int backlashMilliseconds = 0);

    /// <summary>Ends all pulses, stopping their axes, and returns when they have ended.</summary>
    void Cancel();
}
