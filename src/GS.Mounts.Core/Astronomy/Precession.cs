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

/// <summary>IAU 1976 precession (Meeus, chapter 21).</summary>
public static class Precession
{
    /// <summary>Mean coordinates of the given date from J2000 coordinates.</summary>
    public static EquatorialCoordinates FromJ2000(EquatorialCoordinates j2000, double julianDate)
    {
        var (zeta, z, theta) = Angles1976(julianDate);
        var dec = Angles.ToRadians(j2000.DeclinationDegrees);
        var ra = Angles.ToRadians(j2000.RightAscensionHours * 15) + zeta;
        var a = Math.Cos(dec) * Math.Sin(ra);
        var b = Math.Cos(theta) * Math.Cos(dec) * Math.Cos(ra) - Math.Sin(theta) * Math.Sin(dec);
        var c = Math.Sin(theta) * Math.Cos(dec) * Math.Cos(ra) + Math.Cos(theta) * Math.Sin(dec);
        return Result(Math.Atan2(a, b) + z, a, b, c);
    }

    /// <summary>J2000 coordinates from mean coordinates of the given date.</summary>
    public static EquatorialCoordinates ToJ2000(EquatorialCoordinates ofDate, double julianDate)
    {
        var (zeta, z, theta) = Angles1976(julianDate);
        var dec = Angles.ToRadians(ofDate.DeclinationDegrees);
        var ra = Angles.ToRadians(ofDate.RightAscensionHours * 15) - z;
        var a = Math.Cos(dec) * Math.Sin(ra);
        var b = Math.Cos(theta) * Math.Cos(dec) * Math.Cos(ra) + Math.Sin(theta) * Math.Sin(dec);
        var c = -Math.Sin(theta) * Math.Cos(dec) * Math.Cos(ra) + Math.Cos(theta) * Math.Sin(dec);
        return Result(Math.Atan2(a, b) - zeta, a, b, c);
    }


    /// <summary>The three precession angles from J2000.0 to the date, in radians.</summary>
    private static (double Zeta, double Z, double Theta) Angles1976(double julianDate)
    {
        var t = JulianDate.CenturiesSinceJ2000(julianDate);
        static double Radians(double arcseconds) => Angles.ToRadians(arcseconds / 3600);
        return (Radians(t * (2306.2181 + t * (0.30188 + t * 0.017998))),
                Radians(t * (2306.2181 + t * (1.09468 + t * 0.018203))),
                Radians(t * (2004.3109 - t * (0.42665 + t * 0.041833))));
    }

    // atan2 for the declination stays accurate near the poles, where asin(c) does not.
    private static EquatorialCoordinates Result(double ra, double a, double b, double c) =>
        new(Angles.Normalize24(Angles.ToDegrees(ra) / 15),
            Angles.ToDegrees(Math.Atan2(c, Math.Sqrt(a * a + b * b))));
}
