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

namespace GS.Mounts.Core.Actuators;

/// <summary>Motion of a mount that is driven in axis steps and rates.</summary>
public interface IAxisActuator : IMountActuator
{
    /// <summary>Motor steps for one turn of the axis.</summary>
    long StepsPerRevolution(Axis axis);

    /// <summary>Moves the axis continuously at a signed rate.</summary>
    void SetAxisRate(Axis axis, double degreesPerSecond);

    /// <summary>Moves the axis by a signed number of steps.</summary>
    void MoveSteps(Axis axis, long steps);

    /// <summary>Slews the axis to a step position.</summary>
    void GoToSteps(Axis axis, long target);

    /// <summary>Redefines the current step position without moving.</summary>
    void SetAxisPosition(Axis axis, long steps);

    /// <summary>Reads the motion status of the axis from the mount.</summary>
    AxisStatus GetAxisStatus(Axis axis);
}
