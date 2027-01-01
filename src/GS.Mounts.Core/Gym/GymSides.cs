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
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Core.Gym;

/// <summary>The word for a way that an axis turns.</summary>
public enum GymSide
{
    /// <summary>To the east.</summary>
    East,
    /// <summary>To the west.</summary>
    West,
    /// <summary>To the north.</summary>
    North,
    /// <summary>To the south.</summary>
    South,
    /// <summary>Up.</summary>
    Up,
    /// <summary>Down.</summary>
    Down,
    /// <summary>To the right, seen from above.</summary>
    Clockwise,
    /// <summary>To the left, seen from above.</summary>
    Anticlockwise
}

/// <summary>
/// Turns mount angles into words, which differ with the type of mount, the hemisphere and the way it counts. Everything
/// else in Gym works in mount angles.
/// </summary>
public static class GymSides
{
    /// <summary>
    /// The way the telescope goes as an axis turns. Right ascension goes the way the sky does, or against it.
    /// Declination of a German mount is told from home, where it points at the pole and can only leave it to the east or
    /// the west.
    /// </summary>
    /// <param name="options">The mount.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="plus">Its mount angle grows.</param>
    public static GymSide Of(GeometryOptions options, Axis axis, bool plus)
    {
        if (options.Mode == AlignmentMode.AltAz)
        {
            return axis == Axis.Axis1
                ? plus ? GymSide.Clockwise : GymSide.Anticlockwise
                : plus ? GymSide.Up : GymSide.Down;
        }
        var south = options.LatitudeDegrees < 0;
        if (axis == Axis.Axis1) return plus != south ? GymSide.West : GymSide.East;
        if (options.Mode == AlignmentMode.Polar) return plus != south ? GymSide.North : GymSide.South;
        return plus != new AxisGeometry(options).DeclinationMirrored ? GymSide.East : GymSide.West;
    }
}
