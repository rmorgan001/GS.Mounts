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

namespace GS.Mounts.Core.Astronomy;

/// <summary>
/// Full-accuracy conversion between J2000 and topocentric coordinates, including precession, nutation and
/// aberration. Implemented outside Core, which depends on no library.
/// </summary>
public interface ICelestialTransform
{
    /// <summary>The topocentric place of a J2000 position, as seen through the air if refraction is asked for.</summary>
    EquatorialCoordinates J2000ToTopocentric(
        EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false);

    /// <summary>The J2000 position of a topocentric place, which refraction has raised if it is asked for.</summary>
    EquatorialCoordinates TopocentricToJ2000(
        EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false);
}
