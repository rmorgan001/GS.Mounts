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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A temperature kept in Celsius and shown in either unit.</summary>
internal static class Temperature
{
    public static string Show(double celsius, bool fahrenheit) =>
        (fahrenheit ? celsius * 9 / 5 + 32 : celsius).ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>The temperature typed, in Celsius, or null if it is not a number.</summary>
    public static double? Read(string text, bool fahrenheit) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && double.IsFinite(value)
            ? fahrenheit ? (value - 32) * 5 / 9 : value
            : null;
}
