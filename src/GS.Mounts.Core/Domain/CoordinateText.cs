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

/// <summary>
/// Latitudes and longitudes as people write them: decimal degrees, or degrees, minutes and seconds, with a sign or
/// a hemisphere letter. North and east are positive. Only the form is checked, not the range.
/// </summary>
public static class CoordinateText
{
    // Between the parts of an angle; the marks of degrees, minutes and seconds count as spaces.
    private static readonly char[] Separators = [':', ' ', '\t', '\u00b0', '\'', '"', '\u2032', '\u2033'];

    /// <summary>Reads decimal degrees or degrees, minutes and seconds.</summary>
    /// <param name="text">What was typed, such as <c>-33.9</c> or <c>33:54:00 S</c>.</param>
    /// <param name="axis">Decides which hemisphere letters may appear.</param>
    /// <param name="culture">Whose decimal mark is read; a point is always read too.</param>
    /// <param name="degrees">The angle in degrees.</param>
    public static bool TryParse(string? text, CoordinateAxis axis, CultureInfo culture, out double degrees)
    {
        degrees = 0;
        // A true minus sign, and the ordinal that some keyboards give for a degree sign.
        var rest = text?.Replace('\u2212', '-').Replace('\u00ba', '\u00b0').Trim() ?? "";
        if (rest.Length == 0) return false;

        var (positive, negative) = axis == CoordinateAxis.Latitude ? ('N', 'S') : ('E', 'W');
        char? letter = null;
        if (char.ToUpperInvariant(rest[0]) is var first && (first == positive || first == negative))
            (letter, rest) = (first, rest[1..].Trim());
        else if (char.ToUpperInvariant(rest[^1]) is var last && (last == positive || last == negative))
            (letter, rest) = (last, rest[..^1].Trim());

        // A hemisphere and a sign together say the same thing twice, perhaps differently.
        if (letter is not null && (rest.StartsWith('-') || rest.StartsWith('+'))) return false;
        if (!TryParseNumber(rest, culture, out var value)) return false;
        degrees = letter == negative ? -value : value;
        return true;
    }

    /// <summary>
    /// Reads a decimal number, or whole units, minutes and seconds, with a sign if any: hours or degrees such as
    /// <c>12.5</c>, <c>12:30:00</c> or <c>-23 30</c>.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="culture">Whose decimal mark is read; a point is always read too.</param>
    /// <param name="number">The hours or degrees.</param>
    public static bool TryParseNumber(string? text, CultureInfo culture, out double number)
    {
        number = 0;
        var rest = text?.Replace('\u2212', '-').Replace('\u00ba', '\u00b0').Trim() ?? "";
        var sign = rest.StartsWith('-') ? -1 : 1;
        if (rest.StartsWith('-') || rest.StartsWith('+')) rest = rest[1..].Trim();

        var parts = rest.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 3) return false;
        var total = 0d;
        for (var i = 0; i < parts.Length; i++)
        {
            // Only the last part may have a fraction.
            var styles = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], styles, culture, out var value)
                && !double.TryParse(parts[i], styles, CultureInfo.InvariantCulture, out value)) return false;
            if (!double.IsFinite(value) || (i > 0 && value >= 60)) return false;
            total += value / (i switch { 0 => 1, 1 => 60, _ => 3600 });
        }
        number = sign * total;
        return true;
    }

    /// <summary>Degrees, minutes and seconds to a tenth, with a hemisphere letter.</summary>
    public static string Dms(double degrees, CoordinateAxis axis, CultureInfo culture)
    {
        // Rounded as a whole, so that seconds never show as 60.
        var tenths = (long)Math.Round(Math.Abs(degrees) * 36000);
        var south = degrees < 0 && tenths > 0;
        var letter = axis == CoordinateAxis.Latitude ? south ? 'S' : 'N' : south ? 'W' : 'E';
        return string.Create(culture,
            $"{tenths / 36000}\u00b0 {tenths / 600 % 60:00}\u2032 {tenths % 600 / 10d:00.0}\u2033 {letter}");
    }
}
