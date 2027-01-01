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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What a stretch of a main gear is. Each is drawn in a shape of its own.</summary>
public enum GearPart
{
    /// <summary>The limits or the range keep the axis from it: a dotted line.</summary>
    OutOfReach,
    /// <summary>In reach and not used yet: an empty box.</summary>
    Unused,
    /// <summary>Used: a solid band, higher the more often.</summary>
    Used
}

/// <summary>Degrees of a gear that are next to each other and alike.</summary>
/// <param name="From">The first degree.</param>
/// <param name="To">The degree after the last.</param>
/// <param name="Part">What they are.</param>
/// <param name="Times">How often they were used.</param>
public sealed record GearStretch(int From, int To, GearPart Part, int Times);

/// <summary>A place that was marked, once or again and again.</summary>
/// <param name="Degrees">Its middle, from 0 up to 360.</param>
/// <param name="Width">How wide it is, in degrees.</param>
/// <param name="Marks">The marks there.</param>
/// <param name="Repeated">They were made on passes of their own, so it is the gear that makes the noise.</param>
public sealed record GearSpot(double Degrees, double Width, int Marks, bool Repeated);

/// <summary>A main gear as a ring. Its parts differ in shape, so that no colour is needed to tell them apart.</summary>
public static class GearRing
{
    /// <summary>Marks within this many degrees are of one place.</summary>
    public const double SamePlace = 3;

    /// <summary>The inside of the band.</summary>
    public const double Inner = 66;

    /// <summary>The outside of the highest band.</summary>
    public const double Outer = 90;

    /// <summary>The ring, from degree 0 round to 360.</summary>
    public static IReadOnlyList<GearStretch> Stretches(GymGear gear)
    {
        var stretches = new List<GearStretch>();
        for (var degree = 0; degree < GearMap.Parts; degree++)
        {
            var times = gear.Times[degree];
            // What was used is shown as used though a limit has since been moved over it. With no mount nothing is
            // known of the rest.
            var part = times > 0 ? GearPart.Used : gear.InReach?[degree] == true ? GearPart.Unused : GearPart.OutOfReach;
            if (stretches.Count > 0 && stretches[^1] is var last && last.Part == part && last.Times == times)
                stretches[^1] = last with { To = degree + 1 };
            else stretches.Add(new(degree, degree + 1, part, times));
        }
        return stretches;
    }

    /// <summary>How much of a gear has been used; null with no mount connected.</summary>
    public static GearFigures? Figures(GymGear gear) => gear.InReach is not { } reach ? null
        : new(Enumerable.Range(0, GearMap.Parts).Count(d => reach[d] && gear.Times[d] > 0), reach.Count(r => r));

    /// <summary>The places marked on an axis, round the ring.</summary>
    public static IReadOnlyList<GearSpot> Spots(IReadOnlyList<GymMark> marks, Axis axis)
    {
        var all = marks.Where(m => m.Axis == axis).Select(m => (At: Round(m.Middle), Mark: m)).OrderBy(m => m.At).ToList();
        if (all.Count == 0) return [];
        // Begun after a gap, so that a place on both sides of 0 stays one.
        var start = Enumerable.Range(0, all.Count).FirstOrDefault(i => Gap(all[(i + all.Count - 1) % all.Count].At, all[i].At) > SamePlace
                                                                       || all.Count == 1);
        var groups = new List<List<(double At, GymMark Mark)>>();
        for (var i = 0; i < all.Count; i++)
        {
            var next = all[(start + i) % all.Count];
            if (groups.Count > 0 && Gap(groups[^1][^1].At, next.At) <= SamePlace) groups[^1].Add(next);
            else groups.Add([next]);
        }
        return [.. groups.Select(group =>
        {
            var extent = Gap(group[0].At, group[^1].At);
            return new GearSpot(Round(group[0].At + extent / 2), Math.Max(extent, group.Max(m => m.Mark.Width)), group.Count,
                group.Select(m => m.Mark.Pass).Distinct().Count() > 1);
        })];
    }

    private static double Gap(double from, double to) => Round(to - from);

    /// <summary>An angle as it is on a ring: from 0 up to 360.</summary>
    public static double Round(double degrees) => ((degrees % 360) + 360) % 360;

    /// <summary>How far out a band reaches that was used so often.</summary>
    public static double Height(int times) => times switch
    {
        <= 1 => Inner + 8,
        <= 4 => Inner + 16,
        _ => Outer
    };

    /// <summary>A band between two angles, as an SVG path. 0 is at the top, and it goes clockwise.</summary>
    public static string Band(double from, double to, double inner, double outer)
    {
        // An arc that ends where it begins is not drawn.
        if (to - from > 359.9) return Band(from, from + 180, inner, outer) + Band(from + 180, from + 359.99, inner, outer);
        var large = to - from > 180 ? 1 : 0;
        return string.Create(CultureInfo.InvariantCulture,
            $"M{Point(from, outer)}A{outer} {outer} 0 {large} 1 {Point(to, outer)}L{Point(to, inner)}A{inner} {inner} 0 {large} 0 {Point(from, inner)}Z");
    }

    /// <summary>A line along the ring.</summary>
    public static string Arc(double from, double to, double radius)
    {
        if (to - from > 359.9) return Arc(from, from + 180, radius) + Arc(from + 180, from + 359.99, radius);
        return string.Create(CultureInfo.InvariantCulture,
            $"M{Point(from, radius)}A{radius} {radius} 0 {(to - from > 180 ? 1 : 0)} 1 {Point(to, radius)}");
    }

    /// <summary>A place on the ring.</summary>
    public static string Point(double degrees, double radius)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return string.Create(CultureInfo.InvariantCulture, $"{radius * sin:0.##} {-radius * cos:0.##}");
    }
}
