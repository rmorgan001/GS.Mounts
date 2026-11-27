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

/// <summary>Sidereal time (Meeus, Astronomical Algorithms, chapter 12).</summary>
public static class SiderealTime
{
    /// <summary>Greenwich mean sidereal time in hours.</summary>
    public static double GreenwichMeanHours(double julianDate)
    {
        var t = JulianDate.CenturiesSinceJ2000(julianDate);
        var degrees = 280.46061837 + 360.98564736629 * (julianDate - JulianDate.J2000)
                      + t * t * (0.000387933 - t / 38710000);
        return Angles.Normalize360(degrees) / 15;
    }

    /// <summary>Local mean sidereal time in hours.</summary>
    public static double LocalMeanHours(double julianDate, double longitudeDegreesEast) =>
        Angles.Normalize24(GreenwichMeanHours(julianDate) + longitudeDegreesEast / 15);

    /// <summary>Local apparent sidereal time in hours: mean time plus the nutation in right ascension.</summary>
    public static double LocalApparentHours(double julianDate, double longitudeDegreesEast) =>
        Angles.Normalize24(LocalMeanHours(julianDate, longitudeDegreesEast) + EquationOfEquinoxesHours(julianDate));

    /// <summary>Hour angle in [-12, 12), positive west of the meridian.</summary>
    public static double HourAngleHours(double localSiderealHours, double rightAscensionHours) =>
        Angles.Normalize12(localSiderealHours - rightAscensionHours);


    /// <summary>Nutation in right ascension from the four largest terms (Meeus, chapter 22).</summary>
    private static double EquationOfEquinoxesHours(double julianDate)
    {
        var t = JulianDate.CenturiesSinceJ2000(julianDate);
        var node = Angles.ToRadians(125.04452 - 1934.136261 * t);
        var sun = Angles.ToRadians(280.4665 + 36000.7698 * t);
        var moon = Angles.ToRadians(218.3165 + 481267.8813 * t);
        var nutationArcseconds = -17.20 * Math.Sin(node) - 1.32 * Math.Sin(2 * sun)
                                 - 0.23 * Math.Sin(2 * moon) + 0.21 * Math.Sin(2 * node);
        var obliquity = Angles.ToRadians(23.439291 - 0.0130042 * t);
        return nutationArcseconds * Math.Cos(obliquity) / 3600 / 15;
    }
}
