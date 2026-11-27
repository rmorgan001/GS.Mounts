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
namespace GS.Mounts.Core.Domain;

/// <summary>The mechanical facts needed to convert between motor steps and axis angles.</summary>
/// <param name="Mode">Mechanical arrangement.</param>
/// <param name="StepsPerRevolutionAxis1">Motor steps for one turn of axis 1.</param>
/// <param name="StepsPerRevolutionAxis2">Motor steps for one turn of axis 2.</param>
public sealed record KinematicsConfig(AlignmentMode Mode, long StepsPerRevolutionAxis1, long StepsPerRevolutionAxis2)
{
    /// <summary>Converts a step count on an axis to degrees.</summary>
    public double StepsToDegrees(Axis axis, long steps) =>
        steps * 360.0 / StepsPerRevolution(axis);

    /// <summary>Converts an angle on an axis to the nearest whole number of steps.</summary>
    public long DegreesToSteps(Axis axis, double degrees) =>
        (long)Math.Round(degrees / 360.0 * StepsPerRevolution(axis));


    private long StepsPerRevolution(Axis axis)
    {
        var steps = axis == Axis.Axis1 ? StepsPerRevolutionAxis1 : StepsPerRevolutionAxis2;
        return steps > 0 ? steps : throw new InvalidOperationException($"Steps per revolution of {axis} is not set");
    }
}
