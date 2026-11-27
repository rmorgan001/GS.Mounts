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

/// <summary>The stop commands every mount supports. They always use the express lane.</summary>
public interface IMountActuator
{
    /// <summary>Stops one axis, decelerating unless <paramref name="instant"/> is set.</summary>
    void Stop(Axis axis, bool instant);

    /// <summary>Stops both axes at once.</summary>
    void EmergencyStopAll();
}
