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

namespace GS.Mounts.Core.Domain;

/// <summary>Which coordinate a text holds.</summary>
public enum CoordinateAxis
{
    /// <summary>North or south.</summary>
    Latitude,
    /// <summary>East or west.</summary>
    Longitude
}

/// <summary>Stub.</summary>
public static class CoordinateText
{
    /// <summary>Reads decimal degrees or degrees, minutes and seconds.</summary>
    public static bool TryParse(string? text, CoordinateAxis axis, CultureInfo culture, out double degrees) =>
        throw new NotImplementedException();

    /// <summary>Degrees, minutes and seconds with a hemisphere letter.</summary>
    public static string Dms(double degrees, CoordinateAxis axis, CultureInfo culture) =>
        throw new NotImplementedException();
}
