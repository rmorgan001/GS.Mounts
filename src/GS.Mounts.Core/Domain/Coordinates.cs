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

/// <summary>Right ascension and declination in the equinox named by the caller.</summary>
/// <param name="RightAscensionHours">Right ascension in hours, 0 to 24.</param>
/// <param name="DeclinationDegrees">Declination in degrees, -90 to +90.</param>
public readonly record struct EquatorialCoordinates(double RightAscensionHours, double DeclinationDegrees);

/// <summary>Position relative to the local horizon.</summary>
/// <param name="AzimuthDegrees">Azimuth in degrees from north through east, 0 to 360.</param>
/// <param name="AltitudeDegrees">Altitude above the horizon in degrees.</param>
public readonly record struct HorizontalCoordinates(double AzimuthDegrees, double AltitudeDegrees);

/// <summary>The observer's location.</summary>
/// <param name="LatitudeDegrees">Geodetic latitude, north positive.</param>
/// <param name="LongitudeDegrees">Longitude, east positive.</param>
/// <param name="ElevationMetres">Height above sea level.</param>
/// <param name="TemperatureC">The air's temperature in degrees Celsius, for refraction.</param>
public readonly record struct ObservingSite(
    double LatitudeDegrees, double LongitudeDegrees, double ElevationMetres,
    double TemperatureC = ObservingSite.UsualTemperatureC)
{
    /// <summary>The temperature of a site whose user has given none, as in GSServer.</summary>
    public const double UsualTemperatureC = 20;
}
