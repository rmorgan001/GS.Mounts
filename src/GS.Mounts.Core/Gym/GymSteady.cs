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

/// <summary>
/// A move at a rate does not end by itself: the computer has to stop it, and one that is held up does so late. So each
/// has room to run on.
/// </summary>
public static class GymSteady
{
    /// <summary>For how long an axis may run on past the end of its move.</summary>
    public static readonly TimeSpan RunOn = TimeSpan.FromSeconds(5);

    // Braking and the last reading take some of it, however slow the axis is. In degrees.
    private const double Least = 1;

    /// <summary>The degrees kept free past the end of a move.</summary>
    /// <param name="degreesPerSecond">How fast it is.</param>
    public static double Room(double degreesPerSecond) => Math.Max(Least, Math.Abs(degreesPerSecond) * RunOn.TotalSeconds);

    /// <summary>The axis that a steady move turns: only one does.</summary>
    /// <param name="from">Where it begins.</param>
    /// <param name="to">Where it ends.</param>
    public static Axis AxisOf(AxisPosition from, AxisPosition to) =>
        Math.Abs(to.Axis1Degrees - from.Axis1Degrees) >= Math.Abs(to.Axis2Degrees - from.Axis2Degrees) ? Axis.Axis1 : Axis.Axis2;

    /// <summary>The furthest place that the axis may run on to.</summary>
    /// <param name="from">Where the move begins.</param>
    /// <param name="to">Where it is to end.</param>
    /// <param name="degreesPerSecond">How fast it is.</param>
    public static AxisPosition Furthest(AxisPosition from, AxisPosition to, double degreesPerSecond) =>
        AxisOf(from, to) == Axis.Axis1
            ? to with { Axis1Degrees = to.Axis1Degrees + Math.Sign(to.Axis1Degrees - from.Axis1Degrees) * Room(degreesPerSecond) }
            : to with { Axis2Degrees = to.Axis2Degrees + Math.Sign(to.Axis2Degrees - from.Axis2Degrees) * Room(degreesPerSecond) };
}
