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
using GS.Mounts.PointingModel.Mathematics;

namespace GS.Mounts.PointingModel.Models;

/// <summary>The thresholds of Polar Trusted (spec section 6.5). Like every threshold they are settings.</summary>
public sealed class PolarTrustSettings
{
    /// <summary>At least this many included measurements, so that the predictions exist.</summary>
    public int MinMeasurements { get; init; } = 10;

    /// <summary>The span of hour angle needed, radians (3 h).</summary>
    public double MinHourAngleSpan { get; init; } = 3 * Math.PI / 12;

    /// <summary>How many of the latest predictions are judged.</summary>
    public int PredictionCount { get; init; } = 5;

    /// <summary>Their RMS must be under this, arcseconds.</summary>
    public double MaxPredictionRmsArcsec { get; init; } = 60;

    /// <summary>The level of the one combined F test of the drift comparison.</summary>
    public double DriftConfidence { get; init; } = 0.99;
}

/// <summary>Decides Polar Trusted (spec section 6.5).</summary>
public static class PolarTrust
{
    private const double SiderealRateRadPerSecond = 7.2921159e-5;
    private const int Ma = 4;
    private const int Me = 5;

    /// <summary>The largest CH, NP, MA or ME, or MA and ME together, for which the figures are more than approximate, arcseconds.</summary>
    public const double LargestSmallAngleArcsec = 30 * 60;

    // IH and ID are offsets of the raw angles, exact rather than small, and are not counted.
    private static bool TooLarge(PointingFitResult fit)
    {
        double Size(int term) => fit.Determined[term] ? Math.Abs(fit.Terms[term]) : 0;
        return Size(2) > LargestSmallAngleArcsec || Size(3) > LargestSmallAngleArcsec
            || double.Hypot(Size(Ma), Size(Me)) > LargestSmallAngleArcsec;
    }

    /// <summary>The declination drift rate the fit predicts for a star, arcseconds a minute, with its variance: ω (ME sin h + MA cos h) plus refraction.</summary>
    public static (double Rate, double Variance) PredictedRate(PointingFitResult fit, DriftReference star)
    {
        var scale = SiderealRateRadPerSecond * 60;
        var (c, s) = (Math.Cos(star.HourAngle), Math.Sin(star.HourAngle));
        var rate = scale * (fit.Terms[Me] * s + fit.Terms[Ma] * c) + star.RefractionRateArcsecPerMinute;
        var variance = 0.0;
        if (fit.Covariance is { } v)
            variance = scale * scale * (c * c * v[Ma, Ma] + s * s * v[Me, Me] + 2 * s * c * v[Ma, Me]);
        return (rate, variance);
    }

    /// <summary>The RMS over both axes of the last <paramref name="count"/> prediction errors, or null when there are fewer.</summary>
    public static double? PredictionRms(IReadOnlyList<double[]> predictionErrors, int count)
    {
        if (predictionErrors.Count < count || count <= 0) return null;
        var last = predictionErrors.Skip(predictionErrors.Count - count).ToList();
        return Math.Sqrt(last.Sum(e => e[0] * e[0] + e[1] * e[1]) / (2 * last.Count));
    }

    /// <summary>
    /// Whether the polar terms may be quoted.
    /// </summary>
    /// <param name="fit">The latest fit, or null.</param>
    /// <param name="integrityValid">The frame's reference is known to be continuous.</param>
    /// <param name="predictionErrors">The on-sky prediction errors (eₓ, eᵧ) of the included measurements in the order taken; the last few are judged.</param>
    /// <param name="drift">The frame's drift references, or none.</param>
    /// <param name="settings">The thresholds.</param>
    /// <param name="suspect">The model is flagged Suspect, which withholds the level.</param>
    public static PolarTrustResult Evaluate(
        PointingFitResult? fit, bool integrityValid, IReadOnlyList<double[]> predictionErrors, IReadOnlyList<DriftReference> drift,
        PolarTrustSettings? settings = null, bool suspect = false)
    {
        settings ??= new PolarTrustSettings();
        var missing = new List<PolarCondition>();
        if (!integrityValid) missing.Add(PolarCondition.Integrity);
        var fitted = fit is { Status: FitStatus.Fitted };
        if (!fitted || !fit!.Determined[Ma] || !fit.Determined[Me]) missing.Add(PolarCondition.PolarTerms);
        if (fitted && TooLarge(fit!)) missing.Add(PolarCondition.SmallAngles);
        if (fit is null || fit.HourAngleSpan < settings.MinHourAngleSpan) missing.Add(PolarCondition.Span);
        if (fit is null || fit.MeasurementCount < settings.MinMeasurements) missing.Add(PolarCondition.Measurements);

        var rms = PredictionRms(predictionErrors, settings.PredictionCount);
        if (rms is not { } r || r >= settings.MaxPredictionRmsArcsec) missing.Add(PolarCondition.Predictions);

        double? statistic = null, limit = null;
        if (!fitted || drift.Count == 0 || fit!.DegreesOfFreedom <= 0)
        {
            missing.Add(PolarCondition.Drift);
        }
        else
        {
            // One combined F test over the verified stars, the drift run's slope error taken as known.
            double t = 0;
            foreach (var star in drift)
            {
                var (rate, variance) = PredictedRate(fit, star);
                var difference = Math.Abs(rate) - Math.Abs(star.MeasuredSlopeArcsecPerMinute);
                var total = variance + star.SlopeStandardError * star.SlopeStandardError;
                t += total > 0 ? difference * difference / total : double.PositiveInfinity;
            }

            statistic = t / drift.Count;
            limit = FDistribution.Quantile(settings.DriftConfidence, drift.Count, fit.DegreesOfFreedom);
            if (!(statistic <= limit)) missing.Add(PolarCondition.Drift);
        }

        if (suspect) missing.Add(PolarCondition.Suspect);

        // The list is in the order of PolarCondition, which the code above already follows.
        return new PolarTrustResult(missing.Count == 0, missing, rms, statistic, limit);
    }
}
