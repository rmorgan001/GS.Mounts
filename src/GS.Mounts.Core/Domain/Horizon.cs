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
using System.Text;

namespace GS.Mounts.Core.Domain;

/// <summary>One point of a horizon profile: how high the obstruction is in a direction.</summary>
/// <param name="AzimuthDegrees">Compass direction, 0 north, 90 east, from 0 to below 360.</param>
/// <param name="AltitudeDegrees">Degrees above the true horizon, from 0 to 90.</param>
public sealed record HorizonPoint(double AzimuthDegrees, double AltitudeDegrees);

/// <summary>A site's horizon profile: the points, and what they say between and beyond them.</summary>
public static class HorizonProfile
{
    /// <summary>The most points a profile may have.</summary>
    public const int MostPoints = 360;

    /// <summary>
    /// The altitude of the horizon at an azimuth. Between two points it is a straight line in azimuth, and the
    /// profile is a circle: past the last point it runs back to the first. No points is a flat horizon, and one
    /// point holds all the way round.
    /// </summary>
    public static double AltitudeAt(IReadOnlyList<HorizonPoint>? points, double azimuthDegrees)
    {
        if (points is not { Count: > 0 }) return 0;
        if (points.Count == 1) return points[0].AltitudeDegrees;
        var az = ((azimuthDegrees % 360) + 360) % 360;
        // The last point at or before az; before the first one, the last of the circle.
        var before = points.Count - 1;
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].AzimuthDegrees > az) break;
            before = i;
        }
        var after = (before + 1) % points.Count;
        var (a, b) = (points[before], points[after]);
        var span = ((b.AzimuthDegrees - a.AzimuthDegrees) % 360 + 360) % 360;
        if (span == 0) return a.AltitudeDegrees;
        var along = ((az - a.AzimuthDegrees) % 360 + 360) % 360;
        return a.AltitudeDegrees + (b.AltitudeDegrees - a.AltitudeDegrees) * (along / span);
    }

    /// <summary>
    /// The points as a profile is kept: azimuths in 0 to below 360 (360 is 0), sorted, one to an azimuth.
    /// </summary>
    /// <exception cref="ArgumentException">A point is not a number, is below 0 or above 90 in altitude, or two
    /// points share an azimuth, or there are too many.</exception>
    public static IReadOnlyList<HorizonPoint> Tidy(IEnumerable<HorizonPoint> points)
    {
        var list = new List<HorizonPoint>();
        foreach (var p in points)
        {
            if (!double.IsFinite(p.AzimuthDegrees) || p.AzimuthDegrees is < 0 or > 360)
                throw new ArgumentException($"An azimuth must be from 0 to 360 degrees, not {Show(p.AzimuthDegrees)}");
            if (!double.IsFinite(p.AltitudeDegrees) || p.AltitudeDegrees is < 0 or > 90)
                throw new ArgumentException($"An altitude must be from 0 to 90 degrees, not {Show(p.AltitudeDegrees)}");
            list.Add(p with { AzimuthDegrees = p.AzimuthDegrees == 360 ? 0 : p.AzimuthDegrees });
        }
        if (list.Count > MostPoints) throw new ArgumentException($"A horizon has at most {MostPoints} points");
        list.Sort((a, b) => a.AzimuthDegrees.CompareTo(b.AzimuthDegrees));
        for (var i = 1; i < list.Count; i++)
            if (list[i].AzimuthDegrees == list[i - 1].AzimuthDegrees)
                throw new ArgumentException($"Two points have the azimuth {Show(list[i].AzimuthDegrees)}");
        return list;
    }

    private static string Show(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads the plain text horizon files other programs keep, one point to a line as azimuth and altitude in
    /// degrees, parted by spaces, tabs, commas or semicolons. Lines that are empty or start with # or // are
    /// notes, and so is a first line of headings.
    /// </summary>
    /// <exception cref="FormatException">A line is not two numbers; the message names the line.</exception>
    public static IReadOnlyList<HorizonPoint> Parse(string text)
    {
        var points = new List<HorizonPoint>();
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
            var parts = line.Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var az)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var alt))
            {
                points.Add(new HorizonPoint(az, alt));
                continue;
            }
            // Headings such as "azimuth altitude" before any point are skipped.
            if (points.Count == 0 && parts.Length >= 2 && !char.IsDigit(parts[0][0]) && parts[0][0] is not ('-' or '+' or '.'))
                continue;
            throw new FormatException($"Line {number} is not an azimuth and an altitude: {line}");
        }
        try
        {
            return Tidy(points);
        }
        catch (ArgumentException e)
        {
            throw new FormatException(e.Message, e);
        }
    }

    /// <summary>The profile as the plain text other programs read, with a note of what the columns are.</summary>
    public static string Format(IReadOnlyList<HorizonPoint> points)
    {
        var text = new StringBuilder("# azimuth altitude (degrees)\n");
        foreach (var p in points)
            text.Append(CultureInfo.InvariantCulture, $"{p.AzimuthDegrees:0.###} {p.AltitudeDegrees:0.###}\n");
        return text.ToString();
    }
}
