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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Sites;

/// <summary>What looks wrong about a place a program gave a mount.</summary>
public static class SiteCheck
{
    /// <summary>A move of more than this many kilometres is warned of.</summary>
    public const double FarKm = 50;

    private const double EarthRadiusKm = 6371.0088;

    /// <summary>The great circle distance between two places, heights apart, in kilometres.</summary>
    public static double DistanceKm(CustomSite from, CustomSite to)
    {
        var latitude = double.DegreesToRadians(to.LatitudeDeg - from.LatitudeDeg);
        var longitude = double.DegreesToRadians(to.LongitudeDeg - from.LongitudeDeg);
        var haversine = Math.Pow(Math.Sin(latitude / 2), 2)
            + Math.Cos(double.DegreesToRadians(from.LatitudeDeg)) * Math.Cos(double.DegreesToRadians(to.LatitudeDeg))
            * Math.Pow(Math.Sin(longitude / 2), 2);
        // Rounding can take it a hair past 1 for places opposite each other, which has no arc sine.
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(Math.Min(1, haversine)));
    }

    /// <summary>
    /// The longitude meant when its sign disagrees with the computer's time zone by more than three hours, or null.
    /// </summary>
    public static double? SuggestedLongitude(double longitude, TimeSpan utcOffset) =>
        Math.Abs(longitude / 15 - utcOffset.TotalHours) > 3 && Math.Abs(-longitude / 15 - utcOffset.TotalHours) <= 3
            ? -longitude
            : null;

    /// <summary>Everything that looks wrong about a place.</summary>
    /// <param name="before">The place to measure the move from, or null if the mount had no site.</param>
    /// <param name="now">The place to judge.</param>
    /// <param name="utcOffset">The computer's time zone, without summer time.</param>
    public static SiteWarnings Of(CustomSite? before, CustomSite now, TimeSpan utcOffset)
    {
        int? moved = before is not null && DistanceKm(before, now) is > FarKm and var km
            ? (int)Math.Ceiling(km)
            : null;
        return new SiteWarnings(
            moved, now is { LatitudeDeg: 0, LongitudeDeg: 0 }, SuggestedLongitude(now.LongitudeDeg, utcOffset));
    }
}

/// <summary>Null or false where there is nothing to say.</summary>
/// <param name="MovedKm">The distance from the site before, in whole km rounded up, when over 50 km.</param>
/// <param name="Zero">Latitude and longitude are both exactly 0.</param>
/// <param name="SuggestedLongitude">The longitude meant, when the sign of the one given looks reversed.</param>
public sealed record SiteWarnings(int? MovedKm, bool Zero, double? SuggestedLongitude)
{
    /// <summary>Nothing.</summary>
    public static SiteWarnings None { get; } = new(null, false, null);

    /// <summary>Whether anything is said.</summary>
    public bool Any => this != None;
}
