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

/// <summary>A position a GPS receiver reported.</summary>
/// <param name="Tag">The sentence it came from, such as <c>$GPGGA</c>.</param>
/// <param name="LatitudeDeg">Degrees, north positive.</param>
/// <param name="LongitudeDeg">Degrees, east positive.</param>
/// <param name="ElevationM">Metres above sea level, or null: only GGA gives it.</param>
/// <param name="Utc">The receiver's time.</param>
/// <param name="PcUtc">This computer's time when it was read.</param>
public sealed record GpsFix(
    string Tag, double LatitudeDeg, double LongitudeDeg, double? ElevationM, DateTime Utc, DateTime PcUtc);

/// <summary>
/// Reads the NMEA 0183 sentences GGA and RMC (ported from GSServer GpsHardware). Unlike it, a sentence that says
/// there is no fix, or whose place is missing, gives nothing, and RMC gives no height rather than zero.
/// </summary>
public static class Nmea
{
    /// <summary>The position in a line, or null if the line does not give one that can be believed.</summary>
    public static GpsFix? Parse(string line, bool gga, bool rmc, DateTime pcUtc)
    {
        var sentence = line.Trim();
        var star = sentence.LastIndexOf('*');
        if (!sentence.StartsWith('$') || star < 0 || star + 3 != sentence.Length) return null;
        if (!int.TryParse(sentence.AsSpan(star + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var sum))
            return null;
        var computed = 0;
        for (var i = 1; i < star; i++) computed ^= sentence[i];
        if (computed != sum) return null;

        var fields = sentence[..star].Split(',');
        if (fields[0].Length != 6) return null;
        return fields[0][3..] switch
        {
            // Fix quality 0 is none.
            "GGA" when gga && fields.Length == 15 && fields[6] is not ("" or "0") =>
                Number(fields[9]) is { } height ? Fix(fields, 2, height, null, pcUtc) : null,
            // Status V is void.
            "RMC" when rmc && fields.Length is >= 12 and <= 14 && fields[2] == "A" =>
                Fix(fields, 3, null, fields[9], pcUtc),
            _ => null
        };
    }

    private static GpsFix? Fix(string[] fields, int place, double? height, string? date, DateTime pcUtc)
    {
        if (Degrees(fields[place], fields[place + 1], "N", "S", 90) is not { } latitude
            || Degrees(fields[place + 2], fields[place + 3], "E", "W", 180) is not { } longitude)
            return null;
        var day = DateTime.TryParseExact(
            date, "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var named)
            ? named
            : pcUtc.Date;
        var time = TimeSpan.TryParseExact(
            fields[1], [@"hhmmss", @"hhmmss\.f", @"hhmmss\.ff", @"hhmmss\.fff", @"hhmmss\.ffff"],
            CultureInfo.InvariantCulture, out var of)
            ? of
            : pcUtc.TimeOfDay;
        var at = DateTime.SpecifyKind(day.Date + time, DateTimeKind.Utc);
        // Without a date, the day is the one that puts the receiver nearest this computer: it matters at midnight.
        if (date is null && at - pcUtc > TimeSpan.FromHours(12)) at = at.AddDays(-1);
        else if (date is null && pcUtc - at > TimeSpan.FromHours(12)) at = at.AddDays(1);
        return new GpsFix(fields[0], latitude, longitude, height, at, pcUtc);
    }

    // NMEA writes dddmm.mmmm: the whole degrees are the hundreds, truncated.
    private static double? Degrees(string value, string direction, string positive, string negative, double most)
    {
        if (Number(value) is not { } number || number < 0 || (direction != positive && direction != negative))
            return null;
        var whole = Math.Floor(number / 100);
        var degrees = whole + (number - whole * 100) / 60;
        if (degrees > most) return null;
        return Math.Round(direction == positive ? degrees : -degrees, 5);
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;
}
