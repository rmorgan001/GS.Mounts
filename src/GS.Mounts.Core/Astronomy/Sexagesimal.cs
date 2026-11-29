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
using System.Globalization;

namespace GS.Mounts.Core.Astronomy;

/// <summary>Angles and hours as the ASCOM utilities write them, which is how GSServer logs them.</summary>
public static class Sexagesimal
{
    /// <summary>Hours as <c>00h 01:14.78</c> with the defaults GSServer passes.</summary>
    public static string Hours(double hours, string unit = "h ", int decimals = 2) => Text(hours, unit, decimals);

    /// <summary>Degrees as <c>62° 39:50.89</c>; GSServer's server entries pass a space for the sign.</summary>
    public static string Degrees(double degrees, string unit = "° ", int decimals = 2) =>
        Text(degrees, unit, decimals);

    private static string Text(double value, string unit, int decimals)
    {
        if (!double.IsFinite(value)) return value.ToString(CultureInfo.InvariantCulture);
        // Rounded as a whole, so that seconds never read 60.
        var seconds = Math.Round(Math.Abs(value) * 3600, decimals, MidpointRounding.AwayFromZero);
        var whole = (long)(seconds / 3600);
        var minutes = (long)((seconds - whole * 3600) / 60);
        var rest = seconds - whole * 3600 - minutes * 60;
        var format = decimals > 0 ? "00." + new string('0', decimals) : "00";
        var sign = value < 0 && seconds > 0 ? "-" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"{sign}{whole:00}{unit}{minutes:00}:{rest.ToString(format, CultureInfo.InvariantCulture)}");
    }
}
