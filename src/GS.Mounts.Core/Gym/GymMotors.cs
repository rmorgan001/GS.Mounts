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

/// <summary>What the tests of the motors and the small gears need to know of a mount.</summary>
/// <param name="Rates">Its move rates, in degrees a second.</param>
/// <param name="Fastest">The most it may be told to turn at.</param>
/// <param name="Worm1Degrees">How far one turn of the worm turns axis 1; null if that is not known.</param>
/// <param name="Worm2Degrees">The same of axis 2.</param>
public sealed record GymMotors(
    IReadOnlyList<double> Rates, double Fastest, double? Worm1Degrees = null, double? Worm2Degrees = null)
{
    /// <summary>A mount that nobody has changed anything of.</summary>
    public static GymMotors Usual { get; } = new([0.1, 0.25, 0.5, 1, 2, 3, 4], 4);

    /// <summary>How far one turn of the worm turns an axis, or null.</summary>
    /// <param name="axis">Which.</param>
    public double? Worm(Axis axis) => (axis == Axis.Axis1 ? Worm1Degrees : Worm2Degrees) is > 0 and var degrees ? degrees : null;
}
