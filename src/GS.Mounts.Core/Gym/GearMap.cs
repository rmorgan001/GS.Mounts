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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Gym;

/// <summary>A spot the user marked.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Degrees">Its mount angle.</param>
/// <param name="Width">How wide the spot is, in degrees: the way the axis goes while the user reacts.</param>
/// <param name="Positive">Its angle was growing.</param>
/// <param name="Speed">How fast, in degrees a second.</param>
/// <param name="Loop">The loop of the run.</param>
/// <param name="Utc">When.</param>
/// <param name="Pass">When the axis began to turn this way: marks of one pass have the same.</param>
public sealed record GymMark(
    Axis Axis, double Degrees, double Width, bool Positive, double Speed, int Loop, DateTime Utc,
    DateTime Pass = default)
{
    /// <summary>The middle of what the axis passed in the time it takes to react, which is behind where it was.</summary>
    public double Middle => Degrees - (Positive ? Width : -Width) / 2;
}

/// <summary>A place that the user marked, once or more.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Degrees">How far it is from where a run starts.</param>
/// <param name="Times">How many marks there are of it.</param>
/// <param name="Utc">When the newest was made. No two places of an axis have the same.</param>
/// <param name="Section">The section around it, for the tests of one section; null if the limits and the range leave none.</param>
public sealed record GymSpot(Axis Axis, double Degrees, int Times, DateTime Utc, GymValues? Section);

/// <summary>How much of a main gear has been used.</summary>
/// <param name="DegreesUsed">The degrees in reach that have been used at least once.</param>
/// <param name="DegreesInReach">The degrees that the limits and the range leave, of 360.</param>
public sealed record GearFigures(int DegreesUsed, int DegreesInReach);

/// <summary>
/// How often each degree of the two main gears has been used. Each gear is a ring of 360 parts, a degree each; part 0
/// lies between 0 and 1 degrees of the axis.
/// </summary>
public sealed class GearMap
{
    /// <summary>The parts of a ring.</summary>
    public const int Parts = 360;

    private readonly int[][] _times;
    private readonly List<GymMark> _marks;

    /// <summary>Nothing has been used yet.</summary>
    public GearMap() : this([new int[Parts], new int[Parts]], [])
    {
    }

    private GearMap(int[][] times, List<GymMark> marks) => (_times, _marks) = (times, marks);

    /// <summary>The map of counts and marks kept from an earlier one.</summary>
    /// <param name="axis1">The times each part of axis 1's gear was used.</param>
    /// <param name="axis2">The same of axis 2's.</param>
    /// <param name="marks">The spots marked.</param>
    /// <param name="doubt">Why it may no longer line up.</param>
    /// <exception cref="FormatException">They are not those of a map.</exception>
    public static GearMap From(IReadOnlyList<int> axis1, IReadOnlyList<int> axis2, IReadOnlyList<GymMark> marks,
        GymMapDoubt doubt = GymMapDoubt.None)
    {
        foreach (var times in (IReadOnlyList<int>[])[axis1, axis2])
        {
            if (times.Count != Parts || times.Any(t => t < 0)) throw new FormatException("A gear has 360 counts of 0 or more");
        }
        if (marks.Any(m => m is null || !double.IsFinite(m.Degrees) || !double.IsFinite(m.Width) || !double.IsFinite(m.Speed)))
            throw new FormatException("A mark has an angle, a width and a speed");
        return new([[.. axis1], [.. axis2]], [.. marks]) { Doubt = doubt };
    }

    /// <summary>The times each part of an axis's gear was used, from part 0.</summary>
    public IReadOnlyList<int> AllTimes(Axis axis) => [.. _times[(int)axis]];

    /// <summary>Why it may no longer line up with the gears. What it has is kept all the same.</summary>
    public GymMapDoubt Doubt { get; private set; }

    /// <summary>It may no longer line up. Nothing for a map with nothing on it. Says whether that is news.</summary>
    public bool MayBeOff(GymMapDoubt why)
    {
        if (why == GymMapDoubt.None || why == Doubt || (_marks.Count == 0 && _times.All(t => t.All(n => n == 0)))) return false;
        Doubt = why;
        return true;
    }

    /// <summary>The spots marked, oldest first.</summary>
    public IReadOnlyList<GymMark> Marks => _marks;

    /// <summary>
    /// An axis has turned from one mount angle to another. A part counts as its middle is passed, so that a pass made in
    /// hops counts each part once.
    /// </summary>
    public void Turned(Axis axis, double from, double to)
    {
        foreach (var part in Passed(from, to)) _times[(int)axis][Index(part)]++;
    }

    /// <summary>The parts whose middles lie between two angles, as whole degrees that may be under 0 or over 359.</summary>
    internal static IEnumerable<int> Passed(double from, double to)
    {
        // A middle counts for the hop that ends above it or on it, so that no two hops both have it.
        var last = (int)Math.Floor(Math.Max(from, to) - 0.5);
        for (var part = (int)Math.Floor(Math.Min(from, to) - 0.5) + 1; part <= last; part++) yield return part;
    }

    private static int Index(int degree) => ((degree % Parts) + Parts) % Parts;

    /// <summary>How many times a part has been used. Any degree will do, 360 and more as well.</summary>
    public int Times(Axis axis, int degree) => _times[(int)axis][Index(degree)];

    /// <summary>Notes a spot.</summary>
    public void Mark(GymMark mark) => _marks.Add(mark);

    /// <summary>Takes marks away.</summary>
    public void Unmark(IReadOnlyCollection<GymMark> marks) => _marks.RemoveAll(marks.Contains);

    /// <summary>
    /// How much of a gear has been used, of what the limits and the range leave to a full sweep: see
    /// <see cref="GymPlanner.Lines"/>.
    /// </summary>
    public GearFigures Figures(Axis axis, GymWorld world)
    {
        var inReach = InReach(axis, world);
        return new(Enumerable.Range(0, Parts).Count(part => inReach[part] && Times(axis, part) > 0), inReach.Count(r => r));
    }

    /// <summary>Which parts of a gear the limits and the range leave to a full sweep, from part 0.</summary>
    public static IReadOnlyList<bool> InReach(Axis axis, GymWorld world)
    {
        var inReach = new bool[Parts];
        foreach (var line in GymPlanner.Lines(world, axis, null))
            foreach (var part in Passed(line.Low, line.High)) inReach[Index(part)] = true;
        return inReach;
    }

    /// <summary>A copy that goes its own way.</summary>
    public GearMap Copy() => new([[.. _times[0]], [.. _times[1]]], [.. _marks]) { Doubt = Doubt };
}
