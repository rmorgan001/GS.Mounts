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

namespace GS.Mounts.Core.Gym;

/// <summary>
/// The pairs of angles the cable check has shown to be clear, in squares of one degree, as offsets from the origin.
/// </summary>
public sealed class GymArea
{
    /// <summary>The furthest apart two sweeps of axis 2 may be for the space between them to count, in degrees.</summary>
    public const int SweepSpacing = 15;

    private const int Size = 2 * GymRange.Widest + 1;

    private readonly bool[,] _swept;

    /// <summary>Nothing is clear yet.</summary>
    public GymArea() : this(new bool[Size, Size])
    {
    }

    private GymArea(bool[,] swept) => _swept = swept;

    /// <summary>Axis 2 has been from one offset to another with axis 1 standing at one.</summary>
    public void Swept(int axis1, int axis2From, int axis2To)
    {
        foreach (var offset in (int[])[axis1, axis2From, axis2To])
        {
            if (!Holds(offset))
                throw new ArgumentOutOfRangeException(nameof(axis1), offset, "A sweep is within 180 degrees of the origin");
        }
        for (var axis2 = Math.Min(axis2From, axis2To); axis2 <= Math.Max(axis2From, axis2To); axis2++)
            _swept[axis1 + GymRange.Widest, axis2 + GymRange.Widest] = true;
    }

    /// <summary>
    /// A move of the cable check has ended. One of axis 2 alone has passed every whole degree on its way; any other
    /// counts for the place where it ended, if that is a whole degree.
    /// </summary>
    /// <param name="from">Where it began, as an offset from the origin.</param>
    /// <param name="to">Where it ended, likewise.</param>
    public void Visited(AxisPosition from, AxisPosition to)
    {
        const double near = 0.05;
        static bool Whole(double offset) =>
            Math.Abs(offset - Math.Round(offset)) <= near && Math.Abs(offset) <= GymRange.Widest + near;
        if (!Whole(to.Axis1Degrees)) return;
        var axis1 = (int)Math.Round(to.Axis1Degrees);
        var (low, high) = Math.Abs(to.Axis1Degrees - from.Axis1Degrees) <= near
            ? (Math.Min(from.Axis2Degrees, to.Axis2Degrees), Math.Max(from.Axis2Degrees, to.Axis2Degrees))
            : (to.Axis2Degrees, to.Axis2Degrees);
        var (first, last) = ((int)Math.Ceiling(low - near), (int)Math.Floor(high + near));
        if (first <= last && Holds(first) && Holds(last)) Swept(axis1, first, last);
    }

    /// <summary>
    /// The cable check has got to its end, so that all of its range counts. Where a limit is in the way no test goes,
    /// whatever this says.
    /// </summary>
    public void Finished(GymRange range)
    {
        for (var axis1 = -Math.Min(range.Axis1Minus, GymRange.Widest); axis1 <= Math.Min(range.Axis1Plus, GymRange.Widest); axis1++)
            Swept(axis1, -Math.Min(range.Axis2Minus, GymRange.Widest), Math.Min(range.Axis2Plus, GymRange.Widest));
    }

    /// <summary>
    /// The offset is on a sweep, or between two that are near enough together and both passed its axis 2 degree.
    /// </summary>
    public bool IsClear(AxisPosition offset)
    {
        // Halves all go the same way, so that steps of a degree miss no square.
        var (x, y) = (Math.Floor(offset.Axis1Degrees + 0.5), Math.Floor(offset.Axis2Degrees + 0.5));
        if (!(Math.Abs(x) <= GymRange.Widest && Math.Abs(y) <= GymRange.Widest)) return false;
        var (axis1, axis2) = ((int)x, (int)y);
        if (Passed(axis1, axis2)) return true;
        for (var below = 1; below < SweepSpacing; below++)
        {
            if (!Passed(axis1 - below, axis2)) continue;
            for (var above = 1; above <= SweepSpacing - below; above++)
            {
                if (Passed(axis1 + above, axis2)) return true;
            }
            return false;
        }
        return false;
    }

    /// <summary>
    /// The sweeps as text, each "axis 1, first and last degree of axis 2", for <see cref="From"/>.
    /// </summary>
    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        for (var axis1 = -GymRange.Widest; axis1 <= GymRange.Widest; axis1++)
        {
            for (var first = -GymRange.Widest; first <= GymRange.Widest; first++)
            {
                if (!Passed(axis1, first)) continue;
                var last = first;
                while (Passed(axis1, last + 1)) last++;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{axis1} {first} {last}"));
                first = last;
            }
        }
        return lines;
    }

    /// <summary>The area that <see cref="Lines"/> was taken from. Throws if any line is not one of its.</summary>
    /// <exception cref="FormatException">A line is not a sweep.</exception>
    public static GymArea From(IEnumerable<string> lines)
    {
        var area = new GymArea();
        foreach (var line in lines)
        {
            var parts = line.Split(' ').Select(part =>
                int.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var degrees)
                && Holds(degrees) ? degrees : (int?)null).ToArray();
            if (parts is not [{ } axis1, { } first, { } last] || first > last)
                throw new FormatException($"'{line}' is not a sweep");
            area.Swept(axis1, first, last);
        }
        return area;
    }

    /// <summary>
    /// The same places counted from another origin, by whole degrees. What is then over 180 degrees away is left out.
    /// </summary>
    /// <param name="axis1">How far the new origin is from this one's, on axis 1.</param>
    /// <param name="axis2">The same on axis 2.</param>
    public GymArea CountedFrom(int axis1, int axis2)
    {
        var moved = new bool[Size, Size];
        for (var x = -GymRange.Widest; x <= GymRange.Widest; x++)
        {
            for (var y = -GymRange.Widest; y <= GymRange.Widest; y++)
                moved[x + GymRange.Widest, y + GymRange.Widest] = Passed(x + axis1, y + axis2);
        }
        return new(moved);
    }

    /// <summary>A copy that goes its own way.</summary>
    public GymArea Copy() => new((bool[,])_swept.Clone());

    private bool Passed(int axis1, int axis2) =>
        Holds(axis1) && Holds(axis2) && _swept[axis1 + GymRange.Widest, axis2 + GymRange.Widest];

    private static bool Holds(int offset) => offset is >= -GymRange.Widest and <= GymRange.Widest;
}
