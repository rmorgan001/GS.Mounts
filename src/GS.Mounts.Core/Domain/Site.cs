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
namespace GS.Mounts.Core.Domain;

/// <summary>A saved observing site, shared by any number of slots.</summary>
/// <param name="Id">Assigned by the site manager and never used again.</param>
/// <param name="Name">Common name, unique without regard to case.</param>
/// <param name="LatitudeDeg">Latitude in degrees, north positive.</param>
/// <param name="LongitudeDeg">Longitude in degrees, east positive, from -180 to below 180.</param>
/// <param name="ElevationM">Elevation in metres.</param>
/// <param name="CreatedUtc">When it was created.</param>
/// <param name="ModifiedUtc">When it was last changed.</param>
/// <param name="TemperatureC">Usual temperature in degrees Celsius.</param>
/// <param name="Horizon">What stands above the horizon in each direction, or null for a flat one.</param>
public sealed record Site(
    int Id, string Name, double LatitudeDeg, double LongitudeDeg, double ElevationM, DateTime CreatedUtc,
    DateTime ModifiedUtc, double TemperatureC = ObservingSite.UsualTemperatureC,
    IReadOnlyList<HorizonPoint>? Horizon = null)
{
    /// <summary>The site as the sky calculations use it.</summary>
    public ObservingSite ToObservingSite() => new(LatitudeDeg, LongitudeDeg, ElevationM, TemperatureC);
}
