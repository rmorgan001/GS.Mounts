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

/// <summary>Why a model has the score it has.</summary>
public enum ModelScoreReason
{
    /// <summary>It was judged.</summary>
    Rated,

    /// <summary>There is no fit yet.</summary>
    TooFewSyncs,

    /// <summary>Too few syncs have been compared with a prediction.</summary>
    Unchecked,

    /// <summary>The model is flagged Suspect.</summary>
    Suspect,

    /// <summary>The syncs look like the other kind of coordinates.</summary>
    Coordinates,

    /// <summary>The mount's position reference is not known to be continuous.</summary>
    Reference,

    /// <summary>New syncs land too far from the prediction.</summary>
    Inaccurate,

    /// <summary>The syncs cover too little sky to score anything.</summary>
    Coverage,
}

/// <summary>A model's score.</summary>
/// <param name="Score">1 to 100, the higher the better; 0 for a model that should not be used.</param>
/// <param name="Reason">Rated, or why it is 0.</param>
/// <param name="RmsArcsec">How close the judged syncs landed to what was predicted, or null when none were judged.</param>
/// <param name="Checked">How many syncs were judged.</param>
/// <param name="Coverage">What the score was scaled by for the sky the syncs cover, up to 1.</param>
public sealed record ModelScore(int Score, ModelScoreReason Reason, double? RmsArcsec, int Checked, double Coverage)
{
    /// <summary>The places on the sky the syncs in the fit are in.</summary>
    public int Places { get; init; }

    /// <summary>The syncs the model had to set aside.</summary>
    public int SetAside { get; init; }

    /// <summary>Nothing is known yet.</summary>
    public static ModelScore None { get; } = new(0, ModelScoreReason.TooFewSyncs, null, 0, 0);
}

/// <summary>What the model leaves over at a sync it was fitted to.</summary>
/// <param name="HourAngle">Where on the sky, radians.</param>
/// <param name="Declination">Where on the sky, radians.</param>
/// <param name="EastArcsec">The leftover across, arcseconds.</param>
/// <param name="NorthArcsec">The leftover up and down, arcseconds.</param>
public sealed record FitLeftover(double HourAngle, double Declination, double EastArcsec, double NorthArcsec);

/// <summary>What a model's own syncs say of it beside its latest predictions.</summary>
/// <param name="Fitted">The leftover at every sync in the fit.</param>
/// <param name="SetAside">The syncs the model had to set aside as not fitting.</param>
public sealed record ModelEvidence(IReadOnlyList<FitLeftover> Fitted, int SetAside);

/// <summary>
/// Scores a model so that models can be compared (spec section 12.6): how close each new sync landed to what the model predicted before
/// it was added, or how much the fit leaves over at its syncs where that is more; scaled down while the syncs cover less sky than
/// Measurement Trusted asks for, are in few places, or had to be set aside.
/// </summary>
public static class ModelScoring
{
    /// <summary>At least this many predictions before a model is scored.</summary>
    public const int MinChecks = 3;

    /// <summary>The latest predictions judged.</summary>
    public const int JudgedChecks = 10;

    // What a score of this much miss is worth, straight lines between.
    private static readonly (double MissArcsec, double Points)[] Scale = [(15, 100), (60, 75), (180, 40), (600, 0)];

    /// <summary>Syncs in this many places, or more, take nothing off the score.</summary>
    public const int FullPlaces = 12;

    // Syncs closer than this on the sky are one place.
    private const double PlaceRadians = 5 * Math.PI / 180;

    // What is left of the score when every sync is on one side of the pier.
    private const double OneSide = 0.7;

    /// <summary>Scores a model.</summary>
    /// <param name="fit">The model's fit, or null.</param>
    /// <param name="coverage">Pier sides and declinations of the syncs in it.</param>
    /// <param name="predictionErrors">The on-sky misses (eₓ, eᵧ) of the syncs in it that were predicted, in the order taken.</param>
    /// <param name="settings">The coverage asked for, as for Measurement Trusted.</param>
    /// <param name="suspect">Why the model is Suspect, if it is.</param>
    /// <param name="referenceValid">The position reference is known to be continuous.</param>
    /// <param name="evidence">What the fit leaves at its syncs and how many were set aside, or null to judge by the predictions alone.</param>
    public static ModelScore Evaluate(
        PointingFitResult? fit, MeasurementCoverage coverage, IReadOnlyList<double[]> predictionErrors, MeasurementTrustSettings settings,
        SuspectReason suspect = SuspectReason.None, bool referenceValid = true, ModelEvidence? evidence = null)
    {
        var judged = predictionErrors.TakeLast(JudgedChecks).ToList();
        double? rms = judged.Count == 0 ? null : Math.Sqrt(judged.Average(e => e[0] * e[0] + e[1] * e[1]));
        var fitted = fit is { Status: FitStatus.Fitted };
        var covered = fitted ? Covered(fit!, coverage, settings) : 0;
        var places = evidence is null ? [] : Places(evidence.Fitted);
        if (rms is not null && places.Count > 0) rms = Math.Max(rms.Value, Math.Sqrt(places.Average()));
        var enough = evidence is null ? 1 : Math.Min(1, places.Count / (double)FullPlaces);
        var setAside = evidence?.SetAside ?? 0;
        var kept = setAside == 0 ? 1 : Math.Max(0, 1 - 2.0 * setAside / (setAside + evidence!.Fitted.Count));
        ModelScore Result(int score, ModelScoreReason reason) =>
            new(score, reason, rms, judged.Count, covered) { Places = places.Count, SetAside = setAside };

        if (!referenceValid || suspect == SuspectReason.Integrity) return Result(0, ModelScoreReason.Reference);
        if (suspect == SuspectReason.Coordinates) return Result(0, ModelScoreReason.Coordinates);
        if (suspect != SuspectReason.None) return Result(0, ModelScoreReason.Suspect);
        if (!fitted) return Result(0, ModelScoreReason.TooFewSyncs);
        if (judged.Count < MinChecks) return Result(0, ModelScoreReason.Unchecked);

        var points = Points(rms!.Value);
        if (points <= 0 || kept <= 0) return Result(0, ModelScoreReason.Inaccurate);
        var score = (int)Math.Round(points * covered * enough * kept, MidpointRounding.AwayFromZero);
        return Result(score, score > 0 ? ModelScoreReason.Rated : ModelScoreReason.Coverage);
    }

    // The mean square leftover of each place, so that one place synced again and again weighs no more than another.
    private static List<double> Places(IReadOnlyList<FitLeftover> leftovers)
    {
        var places = new List<(FitLeftover First, List<double> Squares)>();
        foreach (var left in leftovers)
        {
            var place = places.FirstOrDefault(p => Apart(p.First, left) <= PlaceRadians);
            if (place.Squares is null) places.Add(place = (left, []));
            place.Squares.Add(left.EastArcsec * left.EastArcsec + left.NorthArcsec * left.NorthArcsec);
        }

        return [.. places.Select(p => p.Squares.Average())];
    }

    private static double Apart(FitLeftover a, FitLeftover b) => Math.Acos(Math.Clamp(
        Math.Sin(a.Declination) * Math.Sin(b.Declination)
        + Math.Cos(a.Declination) * Math.Cos(b.Declination) * Math.Cos(a.HourAngle - b.HourAngle), -1, 1));

    private static double Points(double miss)
    {
        if (miss <= Scale[0].MissArcsec) return Scale[0].Points;
        for (var i = 1; i < Scale.Length; i++)
        {
            var (from, to) = (Scale[i - 1], Scale[i]);
            if (miss <= to.MissArcsec) return from.Points + (to.Points - from.Points) * (miss - from.MissArcsec) / (to.MissArcsec - from.MissArcsec);
        }

        return 0;
    }

    private static double Covered(PointingFitResult fit, MeasurementCoverage coverage, MeasurementTrustSettings settings)
    {
        static double Share(double have, double want) => want <= 0 ? 1 : Math.Clamp(have / want, 0, 1);
        var sides = OneSide + (1 - OneSide) * Share(Math.Min(coverage.EastCount, coverage.WestCount), settings.MinPerPierSide);
        return Share(fit.HourAngleSpan, settings.MinHourAngleSpan)
            * Share(coverage.MaxDeclination - coverage.MinDeclination, settings.MinDeclinationSpan)
            * sides;
    }
}
