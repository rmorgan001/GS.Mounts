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
    /// <summary>Pulses on this axis are made by <see cref="PulseGoTo"/>.</summary>
    bool PulsesByGoTo(Axis axis);

    /// <summary>
    /// Moves the axis by the steps a pulse of that rate and length covers, and returns when it has arrived, or
    /// throws when cancelled. Blocks, so it is called from the pulse worker's own thread.
    /// </summary>
    void PulseGoTo(Axis axis, double guideRateDegreesPerSecond, int milliseconds, CancellationToken cancellationToken);
}
