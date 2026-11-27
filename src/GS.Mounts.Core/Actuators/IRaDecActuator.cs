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

/// <summary>Motion of a mount that accepts equatorial coordinates and tracks by itself.</summary>
public interface IRaDecActuator : IMountActuator
{
    /// <summary>Slews to equatorial coordinates.</summary>
    void GoToRaDec(EquatorialCoordinates target);

    /// <summary>Declares that the mount is pointing at these coordinates.</summary>
    void SyncRaDec(EquatorialCoordinates position);

    /// <summary>Selects the tracking mode.</summary>
    void SetTracking(TrackingMode mode);

    /// <summary>Moves an axis at one of the mount's fixed rates; the sign gives the direction.</summary>
    void SlewAxisFixedRate(Axis axis, int rate);
}
