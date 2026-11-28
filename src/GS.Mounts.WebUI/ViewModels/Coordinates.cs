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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A coordinate box holds decimal degrees; the same angle shows in degrees, minutes and seconds.</summary>
internal static class Coordinates
{
    /// <summary>The text in degrees, minutes and seconds, or empty if it cannot be read.</summary>
    public static string Dms(string text, CoordinateAxis axis) =>
        CoordinateText.TryParse(text, axis, CultureInfo.CurrentCulture, out var degrees)
            ? CoordinateText.Dms(degrees, axis, CultureInfo.CurrentCulture)
            : "";

    /// <summary>
    /// What the box should hold: an angle typed any other way becomes decimal degrees. Decimal degrees, and what
    /// cannot be read, stay as typed.
    /// </summary>
    public static string Tidy(string text, CoordinateAxis axis)
    {
        var culture = CultureInfo.CurrentCulture;
        return !double.TryParse(text, NumberStyles.Float, culture, out _)
               && CoordinateText.TryParse(text, axis, culture, out var degrees)
            ? degrees.ToString("0.######", culture)
            : text;
    }
}
