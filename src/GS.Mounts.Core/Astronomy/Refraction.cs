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

/// <summary>Atmospheric refraction (Meeus, chapter 16).</summary>
public static class Refraction
{
    /// <summary>Degrees to subtract from an apparent altitude to get the true altitude (Bennett).</summary>
    public static double FromApparentAltitude(double apparentAltitudeDegrees, double pressureHPa = 1010, double temperatureC = 10)
    {
        if (apparentAltitudeDegrees < LowestAltitude) return 0;
        var angle = apparentAltitudeDegrees + 7.31 / (apparentAltitudeDegrees + 4.4);
        return Degrees(1.0 / Math.Tan(Angles.ToRadians(angle)), pressureHPa, temperatureC);
    }

    /// <summary>Degrees to add to a true altitude to get the apparent altitude (Saemundsson).</summary>
    public static double FromTrueAltitude(double trueAltitudeDegrees, double pressureHPa = 1010, double temperatureC = 10)
    {
        if (trueAltitudeDegrees < LowestAltitude) return 0;
        var angle = trueAltitudeDegrees + 10.3 / (trueAltitudeDegrees + 5.11);
        return Degrees(1.02 / Math.Tan(Angles.ToRadians(angle)), pressureHPa, temperatureC);
    }


    // Both formulae diverge a few degrees below the horizon, where refraction is of no use.
    private const double LowestAltitude = -1;

    private static double Degrees(double arcminutes, double pressureHPa, double temperatureC) =>
        Math.Max(0, arcminutes) * (pressureHPa / 1010) * (283 / (273 + temperatureC)) / 60;
}
