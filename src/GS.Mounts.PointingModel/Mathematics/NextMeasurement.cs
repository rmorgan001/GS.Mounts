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
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.PointingModel.Mathematics;

/// <summary>Where a sync was on the sky.</summary>
/// <param name="HourAngleHours">Hour angle, hours.</param>
/// <param name="DeclinationDegrees">Declination, degrees.</param>
public sealed record SyncPlace(double HourAngleHours, double DeclinationDegrees);

/// <summary>Why a place is the next useful one.</summary>
public enum NextReason
{
    /// <summary>The syncs cover too little hour angle.</summary>
    Span,
    /// <summary>None is near the equator, where CH and NP separate.</summary>
    Equator,
    /// <summary>The syncs cover too little declination.</summary>
    Declination,
    /// <summary>The widest gap in what is covered.</summary>
    Gap
}

/// <summary>The next useful place for a sync.</summary>
/// <param name="HourAngleHours">Hour angle, hours.</param>
/// <param name="DeclinationDegrees">Declination, degrees.</param>
/// <param name="Reason">What it is for.</param>
public sealed record NextSync(double HourAngleHours, double DeclinationDegrees, NextReason Reason);

/// <summary>
/// The next useful measurement (spec section 13, part 8): where one more sync would do the most for what Measurement Trusted asks of the
/// coverage, else where the largest gap is. It suggests a place near what is already covered, since where the sky is clear is not known here.
/// </summary>
public static class NextMeasurement
{
    /// <summary>The farthest hour angle from the meridian that is suggested, hours.</summary>
    public const double MaxHourAngle = 5;

    private const double HourScale = 2, DeclinationScale = 20, DeclinationLimit = 85;

    /// <summary>One suggestion, or null with no syncs to go on.</summary>
    /// <param name="used">Where the syncs in the fit are.</param>
    /// <param name="settings">What Measurement Trusted asks.</param>
    public static NextSync? Suggest(IReadOnlyList<SyncPlace> used, MeasurementTrustSettings settings)
    {
        if (used.Count == 0) return null;
        double minHa = used.Min(p => p.HourAngleHours), maxHa = used.Max(p => p.HourAngleHours);
        double minDec = used.Min(p => p.DeclinationDegrees), maxDec = used.Max(p => p.DeclinationDegrees);
        var median = used.Select(p => p.DeclinationDegrees).Order().ElementAt(used.Count / 2);

        var spanNeeded = settings.MinHourAngleSpan * 12 / Math.PI - (maxHa - minHa);
        if (spanNeeded > 0)
        {
            var east = minHa + MaxHourAngle;
            var west = MaxHourAngle - maxHa;
            var step = Math.Clamp(spanNeeded, 1, 2.5);
            var ha = east >= west ? Math.Max(-MaxHourAngle, minHa - step) : Math.Min(MaxHourAngle, maxHa + step);
            return new NextSync(ha, median, NextReason.Span);
        }

        if (used.Min(p => Math.Abs(p.DeclinationDegrees)) > settings.EquatorBand)
        {
            var dec = (median >= 0 ? 1 : -1) * settings.EquatorBand / 2;
            return new NextSync(WidestHourAngle(used, dec), dec, NextReason.Equator);
        }

        var decNeeded = settings.MinDeclinationSpan - (maxDec - minDec);
        if (decNeeded > 0)
        {
            var step = Math.Clamp(decNeeded, 10, 30);
            var above = DeclinationLimit - maxDec;
            var below = minDec + DeclinationLimit;
            var dec = above >= below ? Math.Min(DeclinationLimit, maxDec + step) : Math.Max(-DeclinationLimit, minDec - step);
            return new NextSync(WidestHourAngle(used, dec), dec, NextReason.Declination);
        }

        // Everything asked of the spread is there: the place farthest from every sync, in the region they cover and a little beyond.
        NextSync? best = null;
        var bestDistance = -1.0;
        for (var ha = -MaxHourAngle; ha <= MaxHourAngle; ha += 0.5)
        {
            for (var dec = Math.Max(-DeclinationLimit, minDec - 20); dec <= Math.Min(DeclinationLimit, maxDec + 20); dec += 5)
            {
                var distance = Nearest(used, ha, dec);
                if (distance > bestDistance) (bestDistance, best) = (distance, new NextSync(ha, dec, NextReason.Gap));
            }
        }

        return best;
    }

    // The hour angle, at a declination, that is farthest from every sync.
    private static double WidestHourAngle(IReadOnlyList<SyncPlace> used, double declination)
    {
        var best = 0.0;
        var bestDistance = -1.0;
        for (var ha = -MaxHourAngle; ha <= MaxHourAngle; ha += 0.5)
        {
            var distance = Nearest(used, ha, declination);
            if (distance > bestDistance) (bestDistance, best) = (distance, ha);
        }

        return best;
    }

    // The distance to the nearest sync, in units of 2 h and 20 degrees.
    private static double Nearest(IReadOnlyList<SyncPlace> used, double hourAngle, double declination) =>
        used.Min(p => Math.Sqrt(Math.Pow((p.HourAngleHours - hourAngle) / HourScale, 2) + Math.Pow((p.DeclinationDegrees - declination) / DeclinationScale, 2)));
}
