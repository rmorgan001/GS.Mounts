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
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>Syncs not in the fit because of where they were taken or how many there are.</summary>
public readonly record struct NotUsedCounts(int BelowAltitude, int NearPole, int OverLimit);

/// <summary>A setup started by a button: newSetup, poleAdjusted or reset, and when.</summary>
public sealed record AskedSetup(string Reason, DateTimeOffset Utc);

/// <summary>Why the current sync series began, and when.</summary>
public sealed record SeriesStart(string Reason, DateTimeOffset Utc);

/// <summary>A series being copied forward, waiting for new syncs that agree with it (spec section 11.5).</summary>
/// <param name="Source">The series being copied.</param>
/// <param name="FirstUtc">When its first sync was taken.</param>
/// <param name="Syncs">The syncs it will bring.</param>
/// <param name="Have">New syncs in use in the series they will join.</param>
/// <param name="Needed">New syncs asked for before the old ones are brought in.</param>
/// <param name="Disagrees">There are enough, and they do not agree with the old ones.</param>
public sealed record CopyState(Guid Source, DateTimeOffset FirstUtc, int Syncs, int Have, int Needed, bool Disagrees);

/// <summary>What one mount's pointing model says now: an immutable snapshot, swapped in whole (spec section 9).</summary>
/// <param name="FrameId">The live frame.</param>
/// <param name="Integrity">Whether its reference is known to be continuous.</param>
/// <param name="Included">Measurements in the fit.</param>
/// <param name="Provisional">Measurements waiting for the frame's reference to be resolved.</param>
/// <param name="Fit">The latest fit of the included measurements, or null when there are none.</param>
/// <param name="UpdatedUtc">When this snapshot was made.</param>
/// <param name="Polar">Whether the polar terms may be quoted as a measurement, and what is missing if not (spec section 6.5).</param>
/// <param name="Sky">Every measurement of the frame that is not superseded, with where it was on the sky and what the fit leaves over (spec section 13).</param>
/// <param name="Checks">The measurements that had a prediction, oldest first: what the fit before each one predicted, what was found and how far off it was (spec section 13).</param>
/// <param name="PredictionLimit">The limit on the prediction RMS that Polar Trusted asks for, arcseconds.</param>
/// <param name="PreFitRms">What is left over with only IH and ID, arcseconds RMS per axis: the baseline for the fit's RMS (spec section 13), or null with fewer than two measurements.</param>
/// <param name="Frames">Each frame of the model with its fit, oldest first (spec section 12.2).</param>
/// <param name="Steps">The terms of the current frame as its measurements came in (spec section 12.2).</param>
/// <param name="Next">The next useful place for a sync, or null with none in the fit (spec section 13).</param>
/// <param name="Pattern">A leftover that trends with hour angle or declination, the same way early and late: what the six terms do not model (spec section 7.4), or null.</param>
/// <param name="Move">Whether move detection can run, and whether it is asking the person whether the mount moved (spec section 7.4).</param>
/// <param name="Outliers">The measurements of the frame that are set aside or were kept against a flag, with the error each makes against the fit (spec section 12.1).</param>
/// <param name="Suspect">Why the model is Suspect (spec section 6.5), or None. Only a fitted model is.</param>
/// <param name="ModelId">The active model (spec section 11.2).</param>
/// <param name="Models">Every model of the mount, oldest first.</param>
/// <param name="DeletedModels">The deleted ones that can still be brought back.</param>
/// <param name="Measurements">Every sync in the active model's log, of every frame.</param>
/// <param name="Carried">CH and NP taken from earlier setups as the fit's priors (spec section 11.2), or null.</param>
/// <param name="Summaries">What each model is compared by, by its id.</param>
/// <param name="Measurement">Whether the whole model may be quoted as a measurement, and what is missing if not (spec section 6.5).</param>
public sealed record PointingModelResult(
    Guid FrameId, FrameIntegrity Integrity, int Included, int Provisional, PointingFitResult? Fit, DateTimeOffset UpdatedUtc,
    PolarTrustResult Polar, MeasurementTrustResult Measurement, SuspectReason Suspect, IReadOnlyList<SuspectedOutlier> Outliers, MoveDetectionState Move, IReadOnlyList<SkyMeasurement> Sky,
    IReadOnlyList<PredictionCheck> Checks, double PredictionLimit, double? PreFitRms,
    IReadOnlyList<FrameSummary> Frames, IReadOnlyList<TermStep> Steps, NextSync? Next, PatternFinding? Pattern,
    Guid ModelId, IReadOnlyList<PointingModelInfo> Models, IReadOnlyList<DeletedPointingModel> DeletedModels, int Measurements, CarriedChNp? Carried, IReadOnlyDictionary<Guid, ModelSummary> Summaries)
{
    /// <summary>How many syncs of the frame the selection leaves out for reasons nothing on the card can overrule.</summary>
    public NotUsedCounts NotUsed { get; init; }

    /// <summary>How the mount differs from the one the active model was made on; while it does, syncs are not added.</summary>
    public IReadOnlyList<string> MountDiffers { get; init; } = [];

    /// <summary>The telescope was said to have changed: offer the other models.</summary>
    public bool OfferSwitch { get; init; }

    /// <summary>The current setup was started automatically and can be merged back into the one before.</summary>
    public bool CanUndoSetup { get; init; }

    /// <summary>Syncs in use for which refraction could not be worked out, and which were used without it.</summary>
    public int RefractionMissing { get; init; }

    /// <summary>The series being copied forward into the current one, or null.</summary>
    public CopyState? Copying { get; init; }

    /// <summary>The active model has a change that is in use and could not be saved to its file yet.</summary>
    public bool Unsaved { get; init; }

    /// <summary>The setup the person asked for, while it has no sync yet; so that the press is seen to have done something.</summary>
    public AskedSetup? Asked { get; init; }

    public SeriesStart Series { get; init; } = new("", default);

    /// <summary>The model's syncs from earlier series, which are kept and not fitted with this one's.</summary>
    public int EarlierSyncs { get; init; }
}

/// <summary>What one model is compared by.</summary>
/// <param name="Syncs">Every sync in its log.</param>
/// <param name="Included">Those in the fit of its latest setup.</param>
/// <param name="Fit">That fit, or null with no sync in use.</param>
/// <param name="FirstUtc">When that setup's first sync was taken.</param>
/// <param name="DeclinationSpanDegrees">The span of declination on the sky its syncs cover.</param>
public sealed record ModelSummary(int Syncs, int Included, PointingFitResult? Fit, DateTimeOffset? FirstUtc, double DeclinationSpanDegrees)
{
    /// <summary>Its score, for comparing models.</summary>
    public ModelScore Score { get; init; } = ModelScore.None;

    /// <summary>The series the score was worked out from.</summary>
    public Guid ScoredSeries { get; init; }

    /// <summary>For the model in use: its score is of a series before the one it is taking syncs in.</summary>
    public bool FromEarlierSeries { get; init; }

    /// <summary>For the model in use: it is not to be relied on until syncs confirm the mount's position.</summary>
    public bool Unconfirmed { get; init; }
}

/// <summary>What the model predicted for a sync before it was added, and what it found.</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Inclusion">Included, or why it is not.</param>
/// <param name="Predicted">The size of the on-sky error the model predicted, arcseconds.</param>
/// <param name="Actual">The size of the error that was measured, arcseconds.</param>
/// <param name="Miss">How far apart they were, arcseconds.</param>
public sealed record PredictionCheck(Guid Id, Inclusion Inclusion, double Predicted, double Actual, double Miss);

/// <summary>A measurement on the sky plot.</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Inclusion">Included, or why it is not.</param>
/// <param name="Pinned">The person chose to keep it.</param>
/// <param name="HourAngle">Its hour angle on the sky, radians.</param>
/// <param name="Declination">Its declination on the sky, radians.</param>
/// <param name="Residual">The on-sky error the fit leaves over, data minus model (eₓ, eᵧ), arcseconds, as the sky has it (the model's own are turned half way round for a sync taken on the far pier side), or null before there is a fit.</param>
public sealed record SkyMeasurement(Guid Id, Inclusion Inclusion, bool Pinned, double HourAngle, double Declination, double[]? Residual);

/// <summary>Move detection as the card shows it.</summary>
/// <param name="On">It can run: the model is Fitted and the reference is valid. Before that a miss cannot be told from an unfinished fit.</param>
/// <param name="Prompt">Two syncs missed in one direction: the person is asked whether the mount moved or the telescope changed.</param>
public sealed record MoveDetectionState(bool On, bool Prompt);

/// <summary>A measurement that is set aside, or that the person kept against a flag.</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Inclusion">Why it is set aside: Gross, Outlier or User; Included when it was kept.</param>
/// <param name="Pinned">The person chose to keep it.</param>
/// <param name="HourAngle">Its hour angle on the sky, radians.</param>
/// <param name="Declination">Its declination on the sky, radians.</param>
/// <param name="ErrorArcsec">How far the fit says it is off on the sky, arcseconds, or null before there is a fit.</param>
public sealed record SuspectedOutlier(Guid Id, Inclusion Inclusion, bool Pinned, double HourAngle, double Declination, double? ErrorArcsec);
