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
/// How refraction moves a star in declination as the sky turns (docs/specs/pointing-model.md, section 6.5). A drift run is nulled on the
/// refracted sky, so the rate it sees is the polar error's plus this one.
/// </summary>
public static class DriftRefraction
{
    private const double SiderealRateRadPerSecond = 7.2921159e-5;

    /// <summary>The apparent declination of a star less its true declination, arcseconds: refraction lifts the star towards the zenith.</summary>
    public static double DeclinationShiftArcseconds(
        double latitudeDegrees, double hourAngleRadians, double declinationDegrees, double pressureHPa = 1010, double temperatureC = 10)
    {
        var phi = Angles.ToRadians(latitudeDegrees);
        var dec = Angles.ToRadians(declinationDegrees);
        var sinAlt = Math.Sin(phi) * Math.Sin(dec) + Math.Cos(phi) * Math.Cos(dec) * Math.Cos(hourAngleRadians);
        var altitude = Math.Asin(Math.Clamp(sinAlt, -1, 1));
        // Azimuth from north: the pair of cos(alt) cos(az) and cos(alt) sin(az).
        var north = Math.Sin(dec) * Math.Cos(phi) - Math.Cos(dec) * Math.Sin(phi) * Math.Cos(hourAngleRadians);
        var east = -Math.Cos(dec) * Math.Sin(hourAngleRadians);
        var azimuth = Math.Atan2(east, north);
        var lifted = altitude + Angles.ToRadians(Refraction.FromTrueAltitude(Angles.ToDegrees(altitude), pressureHPa, temperatureC));
        var sinDec = Math.Sin(phi) * Math.Sin(lifted) + Math.Cos(phi) * Math.Cos(lifted) * Math.Cos(azimuth);
        return (Math.Asin(Math.Clamp(sinDec, -1, 1)) - dec) * 180 / Math.PI * 3600;
    }

    /// <summary>The rate at which that shift changes, arcseconds a minute, positive when the star's apparent declination is rising.</summary>
    public static double DeclinationRateArcsecondsPerMinute(
        double latitudeDegrees, double hourAngleRadians, double declinationDegrees, double pressureHPa = 1010, double temperatureC = 10)
    {
        var step = SiderealRateRadPerSecond * 60; // a minute of hour angle
        return (DeclinationShiftArcseconds(latitudeDegrees, hourAngleRadians + step, declinationDegrees, pressureHPa, temperatureC)
                - DeclinationShiftArcseconds(latitudeDegrees, hourAngleRadians - step, declinationDegrees, pressureHPa, temperatureC)) / 2;
    }
}
