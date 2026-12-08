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
/// <param name="PecArcsecondsPerSecond">
/// Periodic error correction, arcseconds of hour angle a second, west positive. Kept apart from the ASCOM offset so
/// that neither the clients nor the correction overwrite the other.
/// </param>
public readonly record struct TrackingState(
    bool Enabled, TrackingRate Rate, double RaRateOffset = 0, double DecRateOffset = 0,
    double? BaseArcsecondsPerSecond = null, double PecArcsecondsPerSecond = 0)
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

    /// <summary>
    /// Speeds up right ascension tracking as GSServer's CalcRaRate does: the extra rate a custom gearing gives is added
    /// in the direction the axis turns, then the offset takes its hundred-thousandths of the sum. A stopped axis stays
    /// stopped.
    /// </summary>
    /// <param name="rates">The tracking rates.</param>
    /// <param name="raTrackingOffset">Hundred-thousandths of the rate to add.</param>
    /// <param name="extraDegreesPerSecond">A rate the mount's gearing adds.</param>
    public static AxisRates Offset(AxisRates rates, int raTrackingOffset, double extraDegreesPerSecond)
    {
        if (rates.Axis1DegreesPerSecond == 0) return rates;
        var axis1 = rates.Axis1DegreesPerSecond + Math.Sign(rates.Axis1DegreesPerSecond) * extraDegreesPerSecond;
        if (raTrackingOffset > 0) axis1 *= 1 + raTrackingOffset / 100_000.0;
        return rates with { Axis1DegreesPerSecond = axis1 };
    }

    /// <summary>Axis rates for a German or fork equatorial mount at a position.</summary>
    /// <exception cref="InvalidOperationException">The mount is altazimuth; use <see cref="AltAzTracker"/>.</exception>
    public static AxisRates EquatorialRates(AxisGeometry geometry, AxisPosition mount, TrackingState state)
    {
        if (geometry.Options.Mode == AlignmentMode.AltAz)
            throw new InvalidOperationException("An altazimuth mount has no fixed tracking rates");
        if (!state.Enabled) return default;

        var (raOffset, decOffset) = Offsets(state);
        // Right ascension increasing means the hour angle grows more slowly.
        var hourAngleRate = (state.Speed - raOffset + state.PecArcsecondsPerSecond) / 3600;
        var south = geometry.Options.LatitudeDegrees < 0;
        var eastSide = geometry.SideOfPier(geometry.MountToApp(mount)) == PierSide.East;
        // Which way axis 2 turns for north depends on the pointing state and the hemisphere.
        var north = eastSide != south != geometry.DeclinationMirrored ? 1 : -1;
        return new AxisRates(south ? -hourAngleRate : hourAngleRate, north * decOffset / 3600);
    }

    /// <summary>The offsets in arcseconds per SI second; zero away from the sidereal rate.</summary>
    internal static (double Ra, double Dec) Offsets(TrackingState state) => state.Rate == TrackingRate.Sidereal
        ? (state.RaRateOffset * ArcsecondsPerRaRateUnit, state.DecRateOffset)
        : (0, 0);
}
