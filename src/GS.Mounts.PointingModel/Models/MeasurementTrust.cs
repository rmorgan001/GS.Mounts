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
namespace GS.Mounts.PointingModel.Models;

/// <summary>The thresholds of Measurement Trusted (spec section 6.5). Like every threshold they are settings.</summary>
public sealed class MeasurementTrustSettings
{
    /// <summary>At least this many included measurements.</summary>
    public int MinMeasurements { get; init; } = 12;

    /// <summary>At least this many on each pier side.</summary>
    public int MinPerPierSide { get; init; } = 3;

    /// <summary>The span of hour angle needed, radians (4 h).</summary>
    public double MinHourAngleSpan { get; init; } = 4 * Math.PI / 12;

    /// <summary>The span of declination needed, degrees.</summary>
    public double MinDeclinationSpan { get; init; } = 40;

    /// <summary>At least one point must lie within this many degrees of the equator, since CH and NP separate poorly without one.</summary>
    public double EquatorBand { get; init; } = 20;

    /// <summary>The condition number of the data must stay under this.</summary>
    public double MaxCondition { get; init; } = 100;

    /// <summary>The post-fit RMS must be under this, arcseconds.</summary>
    public double MaxRmsArcsec { get; init; } = 60;

    /// <summary>How many of the latest predictions are judged (a frame reaches Fitted at 5, so 12 syncs give 7).</summary>
    public int PredictionCount { get; init; } = 6;

    /// <summary>A permanent pier's session ends at a gap between syncs longer than this.</summary>
    public TimeSpan SessionGap { get; init; } = TimeSpan.FromHours(6);

    /// <summary>Their RMS must be under this, arcseconds.</summary>
    public double MaxPredictionRmsArcsec { get; init; } = 60;
}

/// <summary>Where the included measurements lie, which the fit result does not say (pier sides and declination on the sky).</summary>
/// <param name="EastCount">Measurements taken on the east pier side.</param>
/// <param name="WestCount">Measurements taken on the west pier side (through the pole).</param>
/// <param name="MinDeclination">The lowest declination on the sky, degrees.</param>
/// <param name="MaxDeclination">The highest declination on the sky, degrees.</param>
/// <param name="SmallestAbsoluteDeclination">The declination nearest the equator, degrees without sign.</param>
public sealed record MeasurementCoverage(
    int EastCount, int WestCount, double MinDeclination, double MaxDeclination, double SmallestAbsoluteDeclination)
{
    /// <summary>No measurements.</summary>
    public static MeasurementCoverage Empty { get; } = new(0, 0, 0, 0, 90);
}

/// <summary>One condition of Measurement Trusted.</summary>
public enum MeasurementCondition
{
    /// <summary>The frame's reference is known to be continuous.</summary>
    Integrity,

    /// <summary>Enough syncs are included.</summary>
    Measurements,

    /// <summary>Enough syncs on each pier side.</summary>
    PierSides,

    /// <summary>The syncs cover enough hour angle.</summary>
    Span,

    /// <summary>The syncs cover enough declination, with one near the equator.</summary>
    Declination,

    /// <summary>All six terms are determined.</summary>
    Terms,

    /// <summary>The data are well conditioned.</summary>
    Conditioning,

    /// <summary>The fit's residual is small.</summary>
    Residual,

    /// <summary>The model has predicted the latest syncs well.</summary>
    Predictions,

    /// <summary>MA and ME agree with a drift reference of this frame.</summary>
    Drift,

    /// <summary>The model is not flagged Suspect.</summary>
    Suspect,

    /// <summary>A Permanent pier model's terms agree across two sessions.</summary>
    Sessions,
}

/// <summary>Whether the whole model may be reported as a measurement, and what is missing if not.</summary>
/// <param name="Reached">Every condition holds.</param>
/// <param name="Missing">The conditions that do not, in the order of <see cref="MeasurementCondition"/>.</param>
/// <param name="PredictionRmsArcsec">RMS of the last predictions, or null when there are too few.</param>
public sealed record MeasurementTrustResult(bool Reached, IReadOnlyList<MeasurementCondition> Missing, double? PredictionRmsArcsec)
{
    /// <summary>Nothing is known yet.</summary>
    public static MeasurementTrustResult None { get; } = new(false, Enum.GetValues<MeasurementCondition>(), null);
}

/// <summary>Decides Measurement Trusted (spec section 6.5). It implies <see cref="PolarTrust"/>.</summary>
public static class MeasurementTrust
{
    /// <summary>
    /// Whether the whole model may be quoted as a measurement.
    /// </summary>
    /// <param name="fit">The latest fit, or null.</param>
    /// <param name="integrityValid">The frame's reference is known to be continuous.</param>
    /// <param name="coverage">Pier sides and declinations of the included measurements.</param>
    /// <param name="predictionErrors">The on-sky prediction errors (eₓ, eᵧ) of the included measurements in the order taken; the last few are judged.</param>
    /// <param name="polar">The Polar Trusted result for the same data, whose drift comparison is reused.</param>
    /// <param name="permanentPier">The model is a Permanent pier model, which also needs two agreeing sessions.</param>
    /// <param name="settings">The thresholds.</param>
    /// <param name="suspect">The model is flagged Suspect, which withholds the level.</param>
    /// <param name="sessionsAgree">A Permanent pier's sessions were compared and agree (<see cref="Mathematics.SessionAgreement"/>).</param>
    public static MeasurementTrustResult Evaluate(
        PointingFitResult? fit, bool integrityValid, MeasurementCoverage coverage, IReadOnlyList<double[]> predictionErrors,
        PolarTrustResult polar, bool permanentPier, MeasurementTrustSettings? settings = null, bool suspect = false,
        bool sessionsAgree = false)
    {
        settings ??= new MeasurementTrustSettings();
        var missing = new List<MeasurementCondition>();
        var fitted = fit is { Status: FitStatus.Fitted };
        if (!integrityValid) missing.Add(MeasurementCondition.Integrity);
        if (fit is null || fit.MeasurementCount < settings.MinMeasurements) missing.Add(MeasurementCondition.Measurements);
        if (Math.Min(coverage.EastCount, coverage.WestCount) < settings.MinPerPierSide) missing.Add(MeasurementCondition.PierSides);
        if (fit is null || fit.HourAngleSpan < settings.MinHourAngleSpan) missing.Add(MeasurementCondition.Span);
        if (coverage.EastCount + coverage.WestCount == 0
            || coverage.MaxDeclination - coverage.MinDeclination < settings.MinDeclinationSpan
            || coverage.SmallestAbsoluteDeclination > settings.EquatorBand)
            missing.Add(MeasurementCondition.Declination);
        if (!fitted || fit!.Determined.Any(d => !d)) missing.Add(MeasurementCondition.Terms);
        if (!fitted || !(fit!.ConditionNumber < settings.MaxCondition)) missing.Add(MeasurementCondition.Conditioning);
        if (!fitted || !(fit!.RmsArcsec < settings.MaxRmsArcsec)) missing.Add(MeasurementCondition.Residual);

        var rms = PolarTrust.PredictionRms(predictionErrors, settings.PredictionCount);
        if (rms is not { } r || r >= settings.MaxPredictionRmsArcsec || polar.Missing.Contains(PolarCondition.Predictions))
            missing.Add(MeasurementCondition.Predictions);
        if (polar.Missing.Contains(PolarCondition.Drift)) missing.Add(MeasurementCondition.Drift);
        if (suspect) missing.Add(MeasurementCondition.Suspect);
        if (permanentPier && !sessionsAgree) missing.Add(MeasurementCondition.Sessions);

        return new MeasurementTrustResult(missing.Count == 0 && polar.Reached, missing, rms);
    }
}
