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

/// <summary>How far the user lets each axis turn, in whole degrees either side of the origin, in mount angles.</summary>
/// <param name="Axis1Minus">Axis 1, the way its angle falls.</param>
/// <param name="Axis1Plus">Axis 1, the way its angle grows.</param>
/// <param name="Axis2Minus">Axis 2, the way its angle falls.</param>
/// <param name="Axis2Plus">Axis 2, the way its angle grows.</param>
public sealed record GymRange(int Axis1Minus, int Axis1Plus, int Axis2Minus, int Axis2Plus)
{
    /// <summary>
    /// The most either way, so that cables do not wind up. Whatever a range says, <see cref="GymPath"/> allows no more
    /// than this from the origin, nor from home.
    /// </summary>
    public const int Widest = 180;

    /// <summary>What a new mount has. Declination turns further than right ascension without the cables winding up.</summary>
    public static GymRange Start { get; } = new(75, 75, 120, 120);

    /// <summary>The most that the gentle workout uses of it.</summary>
    public static GymRange Gentle { get; } = new(45, 45, 90, 90);

    /// <summary>How far an axis turns in all.</summary>
    public int Total(Axis axis) => axis == Axis.Axis1 ? Axis1Minus + Axis1Plus : Axis2Minus + Axis2Plus;

    /// <summary>A mount that stands at one position is inside the range counted from another.</summary>
    /// <param name="origin">Where the range is counted from, in mount angles.</param>
    /// <param name="at">Where the mount stands, in mount angles.</param>
    public bool Holds(AxisPosition origin, AxisPosition at)
    {
        static bool Inside(double offset, int minus, int plus) =>
            offset >= -Math.Min(minus, Widest) - GymLimits.Tolerance
            && offset <= Math.Min(plus, Widest) + GymLimits.Tolerance;
        return Inside(at.Axis1Degrees - origin.Axis1Degrees, Axis1Minus, Axis1Plus)
               && Inside(at.Axis2Degrees - origin.Axis2Degrees, Axis2Minus, Axis2Plus);
    }
}
