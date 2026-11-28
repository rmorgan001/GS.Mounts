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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>What the mount is asked to track.</summary>
/// <param name="Enabled">Tracking is on.</param>
/// <param name="Rate">Base rate.</param>
/// <param name="RaRateOffset">
/// ASCOM RightAscensionRate: seconds of right ascension per sidereal second. Used only at sidereal rate.
/// </param>
/// <param name="DecRateOffset">ASCOM DeclinationRate: arcseconds per second, north positive. Sidereal only.</param>
/// <param name="BaseArcsecondsPerSecond">The speed of the rate, if the mount's own; otherwise the usual one.</param>
public readonly record struct TrackingState(
    bool Enabled, TrackingRate Rate, double RaRateOffset = 0, double DecRateOffset = 0,
    double? BaseArcsecondsPerSecond = null)
{
    /// <summary>The speed of the rate, in arcseconds of hour angle a second.</summary>
    public double Speed => BaseArcsecondsPerSecond ?? TrackingRates.ArcsecondsPerSecond(Rate);
}

/// <summary>Speeds of both axes.</summary>
/// <param name="Axis1DegreesPerSecond">Signed rate of axis 1.</param>
/// <param name="Axis2DegreesPerSecond">Signed rate of axis 2.</param>
public readonly record struct AxisRates(double Axis1DegreesPerSecond, double Axis2DegreesPerSecond);

/// <summary>Tracking calculations (ported from GSServer SetTracking and its rate direction rules).</summary>
public static class Tracking
{
    // One second of right ascension per sidereal second, in arcseconds per SI second: 15 arcseconds for each
    // of the sidereal seconds in an SI second, which is the sidereal tracking rate. One constant for both
    // keeps offsets and tracking consistent.
    private static double ArcsecondsPerRaRateUnit => TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal);

    /// <summary>Axis rates for a German or fork equatorial mount at a position.</summary>
    /// <exception cref="InvalidOperationException">The mount is altazimuth; use <see cref="AltAzTracker"/>.</exception>
    public static AxisRates EquatorialRates(AxisGeometry geometry, AxisPosition mount, TrackingState state)
    {
        if (geometry.Options.Mode == AlignmentMode.AltAz)
            throw new InvalidOperationException("An altazimuth mount has no fixed tracking rates");
        if (!state.Enabled) return default;

        var (raOffset, decOffset) = Offsets(state);
        // Right ascension increasing means the hour angle grows more slowly.
        var hourAngleRate = (state.Speed - raOffset) / 3600;
        var south = geometry.Options.LatitudeDegrees < 0;
        var eastSide = geometry.SideOfPier(geometry.MountToApp(mount)) == PierSide.East;
        // Which way axis 2 turns for north depends on the pointing state and the hemisphere.
        var north = eastSide != south ? 1 : -1;
        return new AxisRates(south ? -hourAngleRate : hourAngleRate, north * decOffset / 3600);
    }

    /// <summary>
    /// True when a German equatorial mount at this position has gone further across the meridian than its
    /// east or west hour angle limit allows.
    /// </summary>
    public static bool IsPastHourAngleLimit(AxisGeometry geometry, AxisPosition mount, double localSiderealHours)
    {
        var options = geometry.Options;
        if (options.Mode != AlignmentMode.GermanPolar) return false;
        var app = geometry.MountToApp(mount);
        var pointing = geometry.ToEquatorial(app, localSiderealHours);
        return Limits.IsPastMeridianLimit(
            geometry.SideOfPier(app),
            SiderealTime.HourAngleHours(localSiderealHours, pointing.RightAscensionHours),
            options.HourAngleLimitEastDegrees, options.HourAngleLimitWestDegrees);
    }

    /// <summary>The offsets in arcseconds per SI second; zero away from the sidereal rate.</summary>
    internal static (double Ra, double Dec) Offsets(TrackingState state) => state.Rate == TrackingRate.Sidereal
        ? (state.RaRateOffset * ArcsecondsPerRaRateUnit, state.DecRateOffset)
        : (0, 0);
}
