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

/// <summary>Mechanical position of both axes.</summary>
/// <param name="Axis1Degrees">RA or azimuth axis angle.</param>
/// <param name="Axis2Degrees">Declination or altitude axis angle.</param>
public readonly record struct AxisPosition(double Axis1Degrees, double Axis2Degrees);

/// <summary>Motion status reported by one axis.</summary>
/// <param name="Slewing">The axis is moving towards a target.</param>
/// <param name="FullStop">The axis is stationary.</param>
/// <param name="Forward">The axis is moving, or last moved, in the positive step direction.</param>
public readonly record struct AxisStatus(bool Slewing, bool FullStop, bool Forward);

/// <summary>One axis as measured by a poll.</summary>
/// <param name="Steps">Position counter in motor steps.</param>
/// <param name="Degrees">Position in degrees.</param>
/// <param name="RateDegreesPerSecond">Current rate.</param>
/// <param name="Status">Motion status.</param>
public readonly record struct AxisSample(long Steps, double Degrees, double RateDegreesPerSecond, AxisStatus Status);
