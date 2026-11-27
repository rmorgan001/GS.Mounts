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

namespace GS.Mounts.Core.Actuators;

/// <summary>What a home sensor has seen since it was last reset.</summary>
public enum HomeSensorState
{
    /// <summary>Not passed; the sensor lies in the positive direction.</summary>
    AheadOfAxis,
    /// <summary>Not passed; the sensor lies in the negative direction.</summary>
    BehindAxis,
    /// <summary>The axis passed the sensor.</summary>
    Tripped
}

/// <summary>One reading of a home sensor.</summary>
/// <param name="State">What the sensor has seen.</param>
/// <param name="Steps">The position counter where the sensor was passed; zero unless tripped.</param>
public readonly record struct HomeSensorReading(HomeSensorState State, long Steps = 0);

/// <summary>Home sensors on the axes of a mount.</summary>
public interface IHomeSensor
{
    /// <summary>The mount has home sensors.</summary>
    bool HasHomeSensor { get; }

    /// <summary>Reads the sensor of an axis.</summary>
    HomeSensorReading ReadHomeSensor(Axis axis);

    /// <summary>Forgets a trip, so that the sensor reports which way it lies.</summary>
    void ResetHomeSensor(Axis axis);
}
