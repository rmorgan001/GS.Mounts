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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A driver for a mount controlled in axis steps and rates.</summary>
public interface IAxisMountDriver : IMountDriver, IAxisActuator
{
    /// <summary>Applies the guide rate that begins a pulse.</summary>
    void PulseStart(Axis axis, double guideRateDegreesPerSecond);

    /// <summary>Restores the desired tracking rate that ends a pulse.</summary>
    void PulseRestore(Axis axis, double trackingRateDegreesPerSecond);
}
