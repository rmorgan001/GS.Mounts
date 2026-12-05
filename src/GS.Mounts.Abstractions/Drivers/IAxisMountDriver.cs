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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A driver for a mount controlled in axis steps and rates.</summary>
public interface IAxisMountDriver : IMountDriver, IAxisActuator
{
    /// <summary>Mechanical arrangement of the mount.</summary>
    AlignmentMode Alignment { get; }

    /// <summary>
    /// The first two requests of a poll read one axis each, in replies that do not say which: they are sent with
    /// nothing between them, and are one position only if they come close together.
    /// </summary>
    bool PositionsArePaired(IReadOnlyList<MountRequest> poll) => false;

    /// <summary>
    /// Submits the express requests that begin a pulse and returns them without waiting, so that the
    /// caller can time the pulse. The first request is the one whose arrival starts it.
    /// </summary>
    IReadOnlyList<MountRequest> PulseStart(Axis axis, double guideRateDegreesPerSecond);

    /// <summary>
    /// Submits the express requests that end a pulse and restore the desired tracking rate. The first
    /// request is the one whose arrival ends it.
    /// </summary>
    IReadOnlyList<MountRequest> PulseRestore(Axis axis, double trackingRateDegreesPerSecond);
}
