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

/// <summary>Julian dates.</summary>
public static class JulianDate
{
    /// <summary>Julian date of a UTC instant. UT1 is taken to equal UTC (they differ by under 0.9 s).</summary>
    public static double FromUtc(DateTime utc)
    {
        if (utc.Kind != DateTimeKind.Utc) throw new ArgumentException("A UTC time is required", nameof(utc));
        return J2000 + (utc.Ticks - J2000Utc.Ticks) / (double)TimeSpan.TicksPerDay;
    }


    /// <summary>Julian date of the J2000.0 epoch.</summary>
    public const double J2000 = 2451545.0;

    private static readonly DateTime J2000Utc = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Julian centuries from J2000.0 to the date.</summary>
    internal static double CenturiesSinceJ2000(double julianDate) => (julianDate - J2000) / 36525;
}
