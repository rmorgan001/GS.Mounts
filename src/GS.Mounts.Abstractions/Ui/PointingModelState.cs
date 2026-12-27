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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>Whether the pointing model's position reference is known to be continuous (docs/specs/pointing-model.md, section 3.2).</summary>
public enum PointingIntegrity
{
    /// <summary>Known to be continuous.</summary>
    Valid,
    /// <summary>May have changed; new syncs wait until the model confirms it.</summary>
    Uncertain,
    /// <summary>Lost.</summary>
    Invalid
}

/// <summary>One term of the pointing model as the card shows it.</summary>
/// <param name="Name">IH, ID, CH, NP, MA or ME.</param>
/// <param name="ValueArcsec">The fitted value.</param>
/// <param name="ErrorArcsec">Its standard error, or null when the data cannot give one.</param>
/// <param name="Determined">The data determine it (spec section 6.3), so it may be quoted as a measurement.</param>
public sealed record PointingTermState(string Name, double ValueArcsec, double? ErrorArcsec, bool Determined);

/// <summary>A measurement the model has set aside, or that the person kept against a flag (spec section 12.1).</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Reason">Gross, Outlier or User when set aside; Kept when the person included it against a flag.</param>
/// <param name="HourAngleHours">Where it was on the sky, hour angle in hours.</param>
/// <param name="DeclinationDegrees">Where it was on the sky, declination.</param>
/// <param name="ErrorArcsec">How far the fit says it is off, or null before there is a fit.</param>
/// <param name="Excluded">It is not in the fit.</param>
public sealed record OutlierState(Guid Id, string Reason, double HourAngleHours, double DeclinationDegrees, double? ErrorArcsec, bool Excluded);

/// <summary>A leftover that trends with where the telescope points (spec section 7.4).</summary>
/// <param name="Direction">West or North: which leftover.</param>
/// <param name="Against">HourAngle or Declination: what it trends with.</param>
/// <param name="Correlation">Pearson's r.</param>
public sealed record PatternState(string Direction, string Against, double Correlation);

/// <summary>The next useful place for a sync (spec section 13).</summary>
/// <param name="HourAngleHours">Hour angle, hours.</param>
/// <param name="DeclinationDegrees">Declination, degrees.</param>
/// <param name="Reason">Span, Equator, Declination or Gap.</param>
public sealed record NextSyncState(double HourAngleHours, double DeclinationDegrees, string Reason);

/// <summary>A sync on the sky plot (spec section 13).</summary>
/// <param name="Id">The measurement.</param>
/// <param name="Kind">Included, Kept (included against a flag), Gross, Outlier, User (set aside) or Provisional (waiting).</param>
/// <param name="HourAngleHours">Where it was on the sky: hour angle, hours.</param>
/// <param name="DeclinationDegrees">Where it was on the sky: declination.</param>
/// <param name="ResidualRaArcsec">What the model leaves over towards the west, arcseconds, or null before there is a fit.</param>
/// <param name="ResidualDecArcsec">What the model leaves over towards the north, arcseconds, or null before there is a fit.</param>
public sealed record SkyPointState(Guid Id, string Kind, double HourAngleHours, double DeclinationDegrees, double? ResidualRaArcsec, double? ResidualDecArcsec);

/// <summary>The mount's polar error: where its pole is against the true pole (spec section 2).</summary>
/// <param name="EastArcsec">How far east of the true pole (negative: west), arcseconds.</param>
/// <param name="HighArcsec">How far above it (negative: below), arcseconds.</param>
public sealed record PolarErrorState(double EastArcsec, double HighArcsec)
{
    /// <summary>The angle between the two poles, arcseconds.</summary>
    public double TotalArcsec => Math.Sqrt(EastArcsec * EastArcsec + HighArcsec * HighArcsec);
}

/// <summary>One frame of the model for the history and compare views (spec section 12.2).</summary>
/// <param name="Number">1 for the oldest.</param>
/// <param name="Current">The frame the mount is in now.</param>
/// <param name="FirstUtc">When its first measurement was taken.</param>
/// <param name="Included">Measurements in its fit.</param>
/// <param name="RmsArcsec">What its fit leaves over, or null with no fit.</param>
/// <param name="Terms">Its six terms, empty with no fit.</param>
public sealed record FrameState(int Number, bool Current, DateTimeOffset FirstUtc, int Included, double? RmsArcsec, IReadOnlyList<PointingTermState> Terms)
{
    /// <summary>The frame, to delete it by.</summary>
    public Guid Id { get; init; }

    /// <summary>The series can be copied forward into a new one.</summary>
    public bool CanCopy { get; init; }

    /// <summary>On the current series: the number of the one it can be undone into, or null when it cannot.</summary>
    public int? UndoTo { get; init; }

    /// <summary>The syncs that undoing it moves into that series.</summary>
    public int UndoSyncs { get; init; }

    /// <summary>The series rated on its own, 0 to 100, or null while there is nothing to rate it by.</summary>
    public int? Score { get; init; }

    /// <summary>The series began before the last reset of the model or change of tube assembly.</summary>
    public bool BeforeReset { get; init; }

    /// <summary>Every sync it holds, in its fit or not.</summary>
    public int Syncs { get; init; }
}

/// <summary>The six terms after the first <paramref name="Count"/> syncs of the current frame (spec section 12.2).</summary>
/// <param name="Count">How many syncs.</param>
/// <param name="Values">The six values, arcseconds, in the order IH, ID, CH, NP, MA, ME.</param>
/// <param name="Errors">Their standard errors, or null when the data cannot give one.</param>
public sealed record TermStepState(int Count, IReadOnlyList<double> Values, IReadOnlyList<double?> Errors);

/// <summary>A sync on the prediction chart (spec section 13).</summary>
/// <param name="Id">The measurement.</param>
/// <param name="PredictedArcsec">The size of the error the model predicted before the sync was added.</param>
/// <param name="ActualArcsec">The size of the error that was measured.</param>
/// <param name="MissArcsec">How far apart they were.</param>
/// <param name="Used">The sync is in the fit.</param>
public sealed record PredictionPointState(Guid Id, double PredictedArcsec, double ActualArcsec, double MissArcsec, bool Used);

/// <summary>A saved site, to choose as a model's default.</summary>
public sealed record PointingSiteChoice(int Id, string Name);

/// <summary>A model's score, for comparing models (spec section 12.6).</summary>
/// <param name="Score">1 to 100, the higher the better; 0 for a model that should not be used.</param>
/// <param name="Reason">Rated, or why it is 0: TooFewSyncs, Unchecked, Suspect, Coordinates, Reference, Inaccurate or Coverage.</param>
/// <param name="RmsArcsec">How close the latest syncs landed to what was predicted, or null when none were judged.</param>
/// <param name="Coverage">What the score was scaled by for the sky the syncs cover, up to 1.</param>
/// <param name="FromEarlierSeries">For the model in use: the score is of a series before the one it is taking syncs in.</param>
/// <param name="Places">The places on the sky the judged syncs are in.</param>
/// <param name="SetAside">The syncs the model had to set aside.</param>
/// <param name="Unconfirmed">For the model in use: not to be relied on until syncs confirm the mount's position.</param>
public sealed record ModelScoreState(
    int Score, string Reason, double? RmsArcsec, double Coverage, bool FromEarlierSeries = false, int Places = 0, int SetAside = 0,
    bool Unconfirmed = false);

/// <summary>An earlier series being copied forward, waiting for new syncs that agree with it.</summary>
/// <param name="FirstUtc">When the series copied from began.</param>
/// <param name="Syncs">The syncs it will bring.</param>
/// <param name="Have">New syncs in use so far.</param>
/// <param name="Needed">New syncs asked for before the old ones are brought in.</param>
/// <param name="Disagrees">There are enough, and they do not agree with the old ones.</param>
public sealed record PointingCopyState(DateTimeOffset FirstUtc, int Syncs, int Have, int Needed, bool Disagrees)
{
    /// <summary>The series being brought forward.</summary>
    public Guid Source { get; init; }
}

/// <summary>A model of the mount (spec section 11.2): a telescope on it.</summary>
public sealed record PointingModelEntry(Guid Id, string Name, string Telescope, string Note, bool PermanentPier = false)
{
    /// <summary>The saved site it is meant for, or null.</summary>
    public int? DefaultSiteId { get; init; }

    /// <summary>Its score, by its latest series that can be judged.</summary>
    public ModelScoreState Score { get; init; } = new(0, "TooFewSyncs", null, 0);

    /// <summary>Every sync in the model, or null while another program holds its points log.</summary>
    public int? Syncs { get; init; }

    /// <summary>Its latest setup's fit, as a frame is compared; null with no sync in use.</summary>
    public FrameState? Latest { get; init; }

    /// <summary>The span of hour angle that setup covers, hours.</summary>
    public double HourAngleSpanHours { get; init; }

    /// <summary>The span of declination that setup covers, degrees.</summary>
    public double DeclinationSpanDegrees { get; init; }
}

/// <summary>
/// A deleted model that can still be brought back. Its measurements are null while another program holds its points
/// log.
/// </summary>
public sealed record DeletedModelState(Guid Id, string Name, DateTimeOffset DeletedUtc, int? Measurements);

/// <summary>The pointing model of one mount as its card shows it: nothing while the server's switch is off or the mount is not connected.</summary>
public sealed record PointingModelState
{
    /// <summary>The earlier series being copied forward into the current one, or null.</summary>
    public PointingCopyState? Copying { get; init; }

    /// <summary>The model is running, so the card is drawn.</summary>
    public bool Enabled { get; init; }

    /// <summary>The errors of a sync that more syncs do not average out, arcseconds, as the model's settings have it.</summary>
    public double SystematicFloorArcsec { get; init; } = 15;

    /// <summary>The syncs Measurement Trusted asks for, as the model's settings have it.</summary>
    public int SyncsWanted { get; init; } = 12;

    /// <summary>The active model.</summary>
    public Guid ModelId { get; init; }

    /// <summary>The active model's name.</summary>
    public string ModelName { get; init; } = "";

    /// <summary>The active model has a change that is in use and could not be saved to its file yet.</summary>
    public bool ModelUnsaved { get; init; }

    /// <summary>Every sync in the active model, of every setup.</summary>
    public int ModelMeasurements { get; init; }

    /// <summary>Every model of the mount, oldest first.</summary>
    public IReadOnlyList<PointingModelEntry> Models { get; init; } = [];

    /// <summary>The score of the active model.</summary>
    public ModelScoreState? Score => Models.FirstOrDefault(m => m.Id == ModelId)?.Score;

    /// <summary>The deleted models that can still be brought back.</summary>
    public IReadOnlyList<DeletedModelState> DeletedModels { get; init; } = [];

    /// <summary>The terms, of CH and NP, that the fit takes from earlier setups as a starting point.</summary>
    public IReadOnlyList<string> CarriedTerms { get; init; } = [];

    /// <summary>How many earlier setups they come from; 0 with nothing carried.</summary>
    public int CarriedSetups { get; init; }

    /// <summary>The earlier setups did not agree, so only the latest is carried.</summary>
    public bool CarriedDisagree { get; init; }

    /// <summary>The data support a model of at least the four terms IH, ID, MA and ME (spec section 6.5); false is Collecting.</summary>
    public bool Fitted { get; init; }

    /// <summary>Whether the reference is known to be continuous.</summary>
    public PointingIntegrity Integrity { get; init; }

    /// <summary>Syncs in the fit.</summary>
    public int Included { get; init; }

    /// <summary>Syncs waiting for the reference to be confirmed.</summary>
    public int Provisional { get; init; }

    /// <summary>The residual of the fit on the sky, arcseconds, or null before there is a fit.</summary>
    public double? RmsArcsec { get; init; }

    /// <summary>The span of hour angle the syncs cover, hours, or null before there is a fit.</summary>
    public double? HourAngleSpanHours { get; init; }

    /// <summary>MA and ME may be quoted as a measurement (spec section 6.5).</summary>
    public bool PolarTrusted { get; init; }

    /// <summary>What Polar Trusted still needs, by name: Integrity, PolarTerms, Span, Measurements, Predictions, Drift or Suspect.</summary>
    public IReadOnlyList<string> PolarMissing { get; init; } = [];

    /// <summary>The model is flagged Suspect (spec section 6.5): it missed predictions, its residual grew, or its reference is unconfirmed.</summary>
    public bool Suspect { get; init; }

    /// <summary>Why: Predictions, Residual, Integrity or Coordinates; empty when it is not.</summary>
    public string SuspectReason { get; init; } = "";

    /// <summary>The coordinates the mount is set to read a sync as, "Topocentric" or "J2000".</summary>
    public string Coordinates { get; init; } = "";

    /// <summary>The whole model may be reported as a measurement (spec section 6.5).</summary>
    public bool MeasurementTrusted { get; init; }

    /// <summary>What Measurement Trusted still needs, by name: Integrity, Measurements, PierSides, Span, Declination, Terms, Conditioning, Residual, Predictions, Drift, Suspect or Sessions.</summary>
    public IReadOnlyList<string> MeasurementMissing { get; init; } = [];

    /// <summary>Move detection can run (spec section 7.4). Until the model is fitted a miss cannot be told from an unfinished fit.</summary>
    public bool MoveDetectionOn { get; init; }

    /// <summary>Two syncs missed in one direction: the person is asked whether the mount moved or the telescope changed.</summary>
    public bool MovePrompt { get; init; }

    /// <summary>The syncs that had a prediction, oldest first, for the prediction check.</summary>
    public IReadOnlyList<PredictionPointState> Predictions { get; init; } = [];

    /// <summary>The unmodelled pattern, or null when the leftovers show none.</summary>
    public PatternState? Pattern { get; init; }

    /// <summary>The next useful place for a sync, or null with none in the fit.</summary>
    public NextSyncState? NextSync { get; init; }

    /// <summary>Each frame of the model, oldest first, for the history and compare views.</summary>
    public IReadOnlyList<FrameState> Frames { get; init; } = [];

    /// <summary>The terms of the current frame as its syncs came in, oldest first.</summary>
    public IReadOnlyList<TermStepState> History { get; init; } = [];

    /// <summary>The RMS that IH and ID alone leave, arcseconds: what single syncs leave, before the model.</summary>
    public double? PreFitRmsArcsec { get; init; }

    /// <summary>The fit's residual weighted as the fit weighted the syncs, to set beside <see cref="PreFitRmsArcsec"/>.</summary>
    public double? PostFitRmsArcsec { get; init; }

    /// <summary>Whether MA and ME agree with the drift runs of this setup; null with no drift run to compare.</summary>
    public bool? DriftAgrees { get; init; }

    /// <summary>The limit on the prediction RMS that Polar Trusted asks for, arcseconds.</summary>
    public double PredictionLimitArcsec { get; init; } = 60;

    /// <summary>Every sync of the frame for the sky plot, oldest first.</summary>
    public IReadOnlyList<SkyPointState> Sky { get; init; } = [];

    /// <summary>The measurements set aside or kept against a flag, oldest first.</summary>
    public IReadOnlyList<OutlierState> Outliers { get; init; } = [];

    /// <summary>Syncs left out for being under the lowest altitude, on the pole, or over the limit.</summary>
    public int BelowAltitude { get; init; }

    /// <summary>Left out for being on the pole.</summary>
    public int NearPole { get; init; }

    /// <summary>Left out, the oldest, to keep to the limit.</summary>
    public int OverLimit { get; init; }

    /// <summary>How the mount differs from the one the model was made on (Driver, Steps, Alignment, Hemisphere); empty when it does not.</summary>
    public IReadOnlyList<string> MountDiffers { get; init; } = [];

    /// <summary>The telescope was said to have changed, and which model goes with it has not been said.</summary>
    public bool OfferSwitch { get; init; }

    /// <summary>The current setup was started automatically and can be merged back.</summary>
    public bool CanUndoSetup { get; init; }

    /// <summary>Syncs in use for which refraction could not be worked out.</summary>
    public int RefractionMissing { get; init; }

    /// <summary>Why the current sync series began, or empty.</summary>
    public string SeriesReason { get; init; } = "";

    /// <summary>When the current sync series began.</summary>
    public DateTimeOffset? SeriesUtc { get; init; }

    /// <summary>The model's syncs from earlier series, which are kept.</summary>
    public int EarlierSyncs { get; init; }

    /// <summary>When a setup the person asked for began, while it has no sync yet.</summary>
    public DateTimeOffset? NewSetupUtc { get; init; }

    /// <summary>That setup was asked for with Pole adjusted.</summary>
    public bool NewSetupForPole { get; init; }

    /// <summary>The saved sites a model can be given as its default.</summary>
    public IReadOnlyList<PointingSiteChoice> Sites { get; init; } = [];

    /// <summary>The active model's default site when the mount is set somewhere else, or empty.</summary>
    public string OtherSite { get; init; } = "";

    /// <summary>The six terms, or empty before there is a fit.</summary>
    public IReadOnlyList<PointingTermState> Terms { get; init; } = [];

    /// <summary>What the card shows when there is no model.</summary>
    public static PointingModelState Off { get; } = new();
}
