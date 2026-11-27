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

namespace GS.Mounts.Core.Astronomy;

/// <summary>Horizon and meridian limit tests (spec section 9.2).</summary>
public static class Limits
{
    /// <summary>True when the position is below the limit.</summary>
    public static bool IsBelowHorizonLimit(HorizontalCoordinates position, double minimumAltitudeDegrees) =>
        position.AltitudeDegrees < minimumAltitudeDegrees;

    /// <summary>
    /// True when a German equatorial mount is further across the meridian than allowed: on the west side of
    /// the pier, past the west limit; on the east side of the pier, east of the meridian past the east limit.
    /// </summary>
    public static bool IsPastMeridianLimit(
        PierSide side, double hourAngleHours, double eastLimitDegrees, double westLimitDegrees)
    {
        var west = Angles.Normalize12(hourAngleHours) * 15;
        return side switch
        {
            PierSide.West => west > westLimitDegrees,
            PierSide.East => -west > eastLimitDegrees,
            _ => false
        };
    }
}
