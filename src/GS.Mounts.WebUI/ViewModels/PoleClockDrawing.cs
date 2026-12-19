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

/// <summary>The polar scope's reticle as SVG, in a box from -100 to 100 either way, the pole at the middle.</summary>
public static class PoleClockDrawing
{
    /// <summary>The box's half width.</summary>
    public const double Half = 100;

    /// <summary>The radius of the dial's rim.</summary>
    public const double Rim = 92;

    /// <summary>Degrees from the pole the rim stands for: both stars' circles are within it.</summary>
    public const double RimDegrees = 1.5;

    /// <summary>The radius of the circle the star goes round, for its distance from the pole.</summary>
    public static double StarRadius(double polarDistanceDegrees) =>
        Math.Clamp(Rim * polarDistanceDegrees / RimDegrees, 0, Rim);

    /// <summary>A place at an angle clockwise from the top and a radius.</summary>
    public static (double X, double Y) Point(double angleDegrees, double radius)
    {
        var angle = angleDegrees * Math.PI / 180;
        return (radius * Math.Sin(angle), -radius * Math.Cos(angle));
    }

    /// <summary>The twelve hour marks, each from an inner to an outer radius; the quarters are longer.</summary>
    public static IEnumerable<(double X1, double Y1, double X2, double Y2, bool Quarter)> Marks()
    {
        for (var hour = 0; hour < 12; hour++)
        {
            var quarter = hour % 3 == 0;
            var (x1, y1) = Point(hour * 30, quarter ? Rim - 12 : Rim - 6);
            var (x2, y2) = Point(hour * 30, Rim);
            yield return (x1, y1, x2, y2, quarter);
        }
    }

    /// <summary>The numerals 12, 3, 6 and 9, in the middle of where they are written.</summary>
    public static IEnumerable<(string Text, double X, double Y)> Numerals()
    {
        foreach (var (text, angle) in new[] { ("12", 0.0), ("3", 90), ("6", 180), ("9", 270) })
        {
            var (x, y) = Point(angle, Rim - 24);
            yield return (text, x, y);
        }
    }

    /// <summary>A figure for an SVG attribute.</summary>
    public static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
