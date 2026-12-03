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

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>
/// A driver that can make a guide pulse on an axis a goto of the steps it covers, which some mounts do more
/// exactly than a change of rate.
/// </summary>
public interface IGoToPulse
{
    /// <summary>Pulses on this axis are made by <see cref="StartPulseGoTo"/>.</summary>
    bool PulsesByGoTo(Axis axis);

    /// <summary>
    /// Starts moving the axis by the steps a pulse of that rate and length covers, and returns once the mount has
    /// taken the command. Blocks, so it is called from the pulse worker's own thread.
    /// </summary>
    /// <returns>
    /// Waits for the axis to arrive and gives the length of pulse its movement is worth at that rate, in
    /// milliseconds. It throws when cancelled, leaving the axis as it is, and stops the axis and throws a
    /// <see cref="MountException"/> when the axis does not arrive in the time its travel needs.
    /// </returns>
    /// <exception cref="MountException">The mount refused the start, or did not answer it.</exception>
    Func<CancellationToken, double> StartPulseGoTo(Axis axis, double guideRateDegreesPerSecond, int milliseconds);
}
