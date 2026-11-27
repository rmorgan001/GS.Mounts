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

namespace GS.Mounts.Core.Pointing;

/// <summary>The facts about a mount that its axis geometry depends on. Defaults are GSServer's.</summary>
/// <param name="Mode">Mechanical arrangement.</param>
/// <param name="LatitudeDegrees">Site latitude; negative selects the southern hemisphere geometry.</param>
public sealed record GeometryOptions(AlignmentMode Mode, double LatitudeDegrees)
{
    /// <summary>
    /// How far a German equatorial mount may be from either meridian position and still choose between its
    /// two solutions.
    /// </summary>
    public double HourAngleLimitDegrees { get; init; }

    /// <summary>Axis 1 travel either side of zero, for fork and altazimuth mounts.</summary>
    public double AxisLimitXDegrees { get; init; } = 210;

    /// <summary>Lowest axis 2 angle of a fork mount.</summary>
    public double LowerLimitYDegrees { get; init; } = -10;

    /// <summary>Highest axis 2 angle of a fork mount.</summary>
    public double UpperLimitYDegrees { get; init; } = 80;
}
