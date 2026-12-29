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
    /// Hour angle limit east of the meridian, in degrees: how far east of either meridian position a German
    /// equatorial mount may be and still choose between its two solutions.
    /// </summary>
    public double HourAngleLimitEastDegrees { get; init; }

    /// <summary>
    /// North of the equator the mount counts a German declination axis the other way from the simulator.
    /// </summary>
    public bool NorthernDeclinationMirrored { get; init; }

    /// <summary>The same limit west of the meridian.</summary>
    public double HourAngleLimitWestDegrees { get; init; }

    /// <summary>How a German mount chooses its side for a target inside the hour angle limits.</summary>
    public GotoSide GotoSideNearMeridian { get; init; }

    /// <summary>
    /// A move across the sky shorter than this is a small one, for <see cref="GotoSide.NormalKeepSmall"/>.
    /// </summary>
    public double KeepSideMaxMoveDegrees { get; init; } = 5;

    /// <summary>Axis 1 travel either side of zero, for fork and altazimuth mounts.</summary>
    public double AxisLimitXDegrees { get; init; } = 210;

    /// <summary>Lowest axis 2 angle of a fork mount.</summary>
    public double LowerLimitYDegrees { get; init; } = -10;

    /// <summary>Highest axis 2 angle of a fork mount.</summary>
    public double UpperLimitYDegrees { get; init; } = 80;
}
