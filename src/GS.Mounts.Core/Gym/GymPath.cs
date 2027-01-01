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

/// <summary>Why a move is not made.</summary>
public enum GymRefusal
{
    /// <summary>It may be made.</summary>
    None,
    /// <summary>It leaves the user's range, or goes further from it.</summary>
    OutsideRange,
    /// <summary>It passes angles that the cable check did not.</summary>
    NotCleared,
    /// <summary>It comes too near a limit, or goes further past one.</summary>
    Limit
}

/// <summary>What the check of a path found.</summary>
/// <param name="Why">Why not, or that it may be made.</param>
/// <param name="Limit">The limit, if that is why.</param>
/// <param name="Where">The pair of angles that is refused, in mount angles.</param>
/// <param name="Reaches">
/// The last good angle, in mount angles, of the axis that turns further; null if there is none.
/// </param>
public sealed record GymPathAnswer(GymRefusal Why, LimitKind? Limit, AxisPosition? Where, double? Reaches)
{
    /// <summary>The move may be made.</summary>
    public static GymPathAnswer Good { get; } = new(GymRefusal.None, null, null, null);
}

/// <summary>Looks at every place a move could pass through.</summary>
public static class GymPath
{
    // The range has a bound at each end of each axis. They are measured as the limits are, after them.
    private const int Bounds = 4;

    /// <summary>
    /// Both axes turn at once and need not finish together, so every pair of angles between the two ends is looked at,
    /// a degree apart. Each must have a degree to spare to every limit, be in the range, and have been cleared. A start
    /// that is nearer to a limit than that, past one or outside the range is allowed if the move takes the mount away
    /// from it, and no place on the way is worse.
    /// </summary>
    /// <param name="limits">The limits.</param>
    /// <param name="range">The user's range, counted from the origin.</param>
    /// <param name="cleared">What the cable check cleared, counted likewise; null for the cable check itself.</param>
    /// <param name="origin">Where the run started, in mount angles.</param>
    /// <param name="from">Where the mount stands, in mount angles.</param>
    /// <param name="to">Where it is to go.</param>
    public static GymPathAnswer Check(GymLimits limits, GymRange range, GymArea? cleared, AxisPosition origin,
        AxisPosition from, AxisPosition to)
    {
        foreach (var angle in (double[])[from.Axis1Degrees, from.Axis2Degrees, to.Axis1Degrees, to.Axis2Degrees])
        {
            if (!double.IsFinite(angle))
                throw new ArgumentOutOfRangeException(nameof(to), angle, "The angle must be a number");
        }

        var count = GymLimits.Kinds.Length + Bounds;
        Span<double> start = stackalloc double[count], end = stackalloc double[count], here = stackalloc double[count];
        Measure(limits, range, origin, from, start);
        Measure(limits, range, origin, to, end);
        // What each needs: as much as it should have or, where the start has less, as much as the start.
        Span<double> needed = stackalloc double[count];
        for (var i = 0; i < count; i++)
        {
            var full = (i < GymLimits.Kinds.Length ? GymLimits.ToSpare : 0) - GymLimits.Tolerance;
            var isShort = start[i] < full;
            if (isShort && !(end[i] > start[i])) return Refused(i, to, null);
            // Rounding must not make the start worse than itself.
            needed[i] = isShort ? start[i] - 1e-9 : full;
        }

        // The axis that turns further leads, so that what is told of is as far along the move as it can be.
        var (turn1, turn2) = (to.Axis1Degrees - from.Axis1Degrees, to.Axis2Degrees - from.Axis2Degrees);
        var firstLeads = Math.Abs(turn1) >= Math.Abs(turn2);
        var (lead, other) = firstLeads ? (turn1, turn2) : (turn2, turn1);
        var begun = firstLeads ? from.Axis1Degrees : from.Axis2Degrees;
        double? reaches = null;
        for (var i = 0; i <= Steps(lead); i++)
        {
            var along = Turned(lead, i);
            for (var j = 0; j <= Steps(other); j++)
            {
                var across = Turned(other, j);
                var at = firstLeads
                    ? new AxisPosition(from.Axis1Degrees + along, from.Axis2Degrees + across)
                    : new AxisPosition(from.Axis1Degrees + across, from.Axis2Degrees + along);
                Measure(limits, range, origin, at, here);
                // The range first: it is what the user can change.
                for (var k = count - 1; k >= 0; k--)
                {
                    if (!(here[k] >= needed[k])) return Refused(k, at, reaches);
                }
                var offset = new AxisPosition(
                    at.Axis1Degrees - origin.Axis1Degrees, at.Axis2Degrees - origin.Axis2Degrees);
                if (cleared is not null && !cleared.IsClear(offset))
                    return new(GymRefusal.NotCleared, null, at, reaches);
            }
            reaches = begun + along;
        }
        return GymPathAnswer.Good;
    }

    private static GymPathAnswer Refused(int which, AxisPosition at, double? reaches) =>
        which < GymLimits.Kinds.Length
            ? new(GymRefusal.Limit, GymLimits.Kinds[which], at, reaches)
            : new(GymRefusal.OutsideRange, null, at, reaches);

    // The steps of a degree in a turn, the last of them shorter if it has to be, so that the end is one.
    private static double Steps(double turn) => Math.Ceiling(Math.Abs(turn));

    private static double Turned(double turn, int step) => step >= Math.Abs(turn) ? turn : Math.Sign(turn) * step;

    private static void Measure(
        GymLimits limits, GymRange range, AxisPosition origin, AxisPosition at, Span<double> into)
    {
        limits.Spares(at, into);
        var bounds = into[GymLimits.Kinds.Length..];
        (bounds[0], bounds[1]) = Left(
            at.Axis1Degrees, origin.Axis1Degrees, limits.Home.Axis1Degrees, range.Axis1Minus, range.Axis1Plus);
        (bounds[2], bounds[3]) = Left(
            at.Axis2Degrees, origin.Axis2Degrees, limits.Home.Axis2Degrees, range.Axis2Minus, range.Axis2Plus);
    }

    // The degrees left to each end of the range, which is never more than the widest from the origin nor from home.
    private static (double Below, double Above) Left(double at, double origin, double home, int minus, int plus) =>
        (at - Math.Max(origin - Math.Min(minus, GymRange.Widest), home - GymRange.Widest),
            Math.Min(origin + Math.Min(plus, GymRange.Widest), home + GymRange.Widest) - at);
}
