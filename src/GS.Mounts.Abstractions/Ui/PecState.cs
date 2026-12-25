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
using GS.Mounts.Core.Pec;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>Where a capture's right ascension errors come from.</summary>
public enum PecSource
{
    /// <summary>PHD2 watching the star with its guide output off: the error is the drift itself.</summary>
    PhdUnguided,
    /// <summary>PHD2 guiding: the error is what is left plus what the mount's own movement took out.</summary>
    PhdGuided,
    /// <summary>The Simulator's own periodic error, seen as a guide camera would.</summary>
    Simulator
}

/// <summary>Where a capture stands.</summary>
public enum PecCaptureStage
{
    /// <summary>None.</summary>
    Idle,
    /// <summary>Gathering errors.</summary>
    Capturing,
    /// <summary>Finished: the model is saved.</summary>
    Done,
    /// <summary>Ended without a model.</summary>
    Failed
}

/// <summary>A capture as the page draws it.</summary>
/// <param name="Stage">Where it stands.</param>
/// <param name="Source">Where the errors come from.</param>
/// <param name="TargetCycles">Worm turns asked for.</param>
/// <param name="CyclesDone">Worm turns gathered so far.</param>
/// <param name="ElapsedSeconds">Since it began.</param>
/// <param name="Samples">What has been gathered, oldest first.</param>
/// <param name="StartCycles">The worm turn count at the start, so that the page can mark each turn.</param>
/// <param name="Message">Why it failed, or what it is waiting for.</param>
/// <param name="ModelName">The model it made.</param>
public sealed record PecCaptureState(
    PecCaptureStage Stage, PecSource Source, int TargetCycles, double CyclesDone, double ElapsedSeconds,
    IReadOnlyList<PecSample> Samples, double StartCycles, string? Message, string? ModelName)
{
    /// <summary>Worm turns to gather, which a resync may make a half.</summary>
    public double TargetTurns { get; init; }

    /// <summary>The curve being resynced, or null for a capture.</summary>
    public string? ResyncOf { get; init; }

    /// <summary>What the resync found, once it has.</summary>
    public PecResyncResult? Resync { get; init; }

    /// <summary>Nothing captured.</summary>
    public static PecCaptureState None { get; } =
        new(PecCaptureStage.Idle, PecSource.PhdUnguided, 0, 0, 0, [], 0, null, null);
}

/// <summary>PEC at a glance, for the Actions card: cheap to read on every refresh.</summary>
/// <param name="Ready">A curve is chosen and the connected mount can play it.</param>
/// <param name="Playing">Playback is on.</param>
/// <param name="OutOfSync">
/// The chosen curve's step count no longer counts from what the mount's does: its worm phase is probably lost.
/// <see cref="PecStatus.OutOfSyncWhy"/> says why.
/// </param>
/// <param name="Why">Why playback cannot be started, when it cannot.</param>
/// <param name="Unavailable">The words for <see cref="PecWhy.Unavailable"/>.</param>
public readonly record struct PecStatus(
    bool Ready, bool Playing, bool OutOfSync = false, PecWhy Why = PecWhy.None, string? Unavailable = null)
{
    /// <summary>Why the chosen curve is out of step, as far as is known, when it is.</summary>
    public PecOutOfStep OutOfSyncWhy { get; init; }
}

/// <summary>Why a curve is taken as out of step with the worm, as far as the server knows.</summary>
public enum PecOutOfStep
{
    /// <summary>It is in step, or there is no curve.</summary>
    None,
    /// <summary>
    /// The mount was not parked when this connection was made, so its step count may have started afresh.
    /// </summary>
    NotParked,
    /// <summary>The step count jumped during this connection, with no write of it through the server.</summary>
    Jumped,
    /// <summary>A ReSync set the step count afresh during this connection.</summary>
    ReSync,
    /// <summary>An auto home set the step count from the home sensor during this connection.</summary>
    AutoHome,
    /// <summary>The curve was imported: what its step count counted from is not known here.</summary>
    Imported,
    /// <summary>
    /// The step count has started afresh since the curve was made, before this connection: what made it do so was not
    /// kept, as it was not before the reasons were saved with the slot's settings, so no reason is given.
    /// </summary>
    NotKnown,
    /// <summary>The mount was not parked when an earlier connection was made.</summary>
    NotParkedEarlier,
    /// <summary>The step count jumped during an earlier connection, with no write of it through the server.</summary>
    JumpedEarlier,
    /// <summary>A ReSync set the step count afresh during an earlier connection.</summary>
    ReSyncEarlier,
    /// <summary>An auto home set the step count from the home sensor during an earlier connection.</summary>
    AutoHomeEarlier
}

/// <summary>Why playback cannot be started, when it cannot.</summary>
public enum PecWhy
{
    /// <summary>Nothing in particular: it can be started, or the mount is not yet read.</summary>
    None,
    /// <summary>The mount cannot have PEC; <see cref="PecStatus.Unavailable"/> says why.</summary>
    Unavailable,
    /// <summary>A capture or resync is under way.</summary>
    Busy,
    /// <summary>No curve is chosen.</summary>
    NoCurve
}

/// <summary>A saved model, as listed.</summary>
public sealed record PecModelSummary(
    string Name, DateTime CreatedUtc, string Source, int Cycles, double PeakToPeakArcseconds,
    double ResidualRmsArcseconds);

/// <summary>Where the worm's step count came from.</summary>
public enum PecWormSource
{
    /// <summary>Not known.</summary>
    Unknown,
    /// <summary>The mount said.</summary>
    Mount,
    /// <summary>The worm period set for the slot.</summary>
    Setting
}

/// <summary>What PEC reads from the mount, for the back of the card.</summary>
/// <param name="StepsPerRevolution">Steps for one turn of the right ascension axis.</param>
/// <param name="WormSteps">Steps for one turn of the worm, as PEC uses them.</param>
/// <param name="WormSource">Where those came from.</param>
/// <param name="Axis1Steps">The right ascension motor's step count at the last poll.</param>
/// <param name="Tracking">The mount is tracking.</param>
/// <param name="Rate">The tracking rate.</param>
/// <param name="Slewing">The mount is slewing.</param>
/// <param name="Parked">The mount is parked.</param>
/// <param name="Mode">How the mount is built.</param>
/// <param name="LatitudeDegrees">The site's latitude, which decides which way the axis turns.</param>
/// <param name="ConnectedAtPark">The mount was parked when it connected.</param>
/// <param name="AutoHomed">An auto home has set the step count since connecting.</param>
/// <param name="ReSyncs">How many times a ReSync has set the step count since connecting.</param>
/// <param name="CustomRevolution">The steps for a turn are the custom figure set for the mount, not the mount's own.</param>
public sealed record PecMountData(
    double? StepsPerRevolution, double? WormSteps, PecWormSource WormSource, long Axis1Steps, bool Tracking,
    TrackingRate Rate, bool Slewing, bool Parked, AlignmentMode Mode, double LatitudeDegrees, bool ConnectedAtPark,
    bool AutoHomed, int ReSyncs, bool CustomRevolution = false);

/// <summary>A slot's PEC as its tab shows it.</summary>
/// <param name="Available">The connected mount can have PEC.</param>
/// <param name="Unavailable">Why not, when it cannot.</param>
/// <param name="WormPeriodSeconds">Seconds of one worm turn, once known.</param>
/// <param name="StepsPerWormCycle">Motor steps of a worm turn, once known.</param>
/// <param name="Phase">The worm's phase now, in [0, 1), when connected.</param>
/// <param name="Capture">The capture under way or last made.</param>
/// <param name="Models">The saved models, newest first.</param>
/// <param name="Selected">The model chosen for playback.</param>
/// <param name="Playback">Where playback stands.</param>
public sealed record PecPanelState(
    bool Available, string? Unavailable, double? WormPeriodSeconds, double? StepsPerWormCycle, double? Phase,
    PecCaptureState Capture, IReadOnlyList<PecModelSummary> Models, PecModel? Selected, PecPlaybackState Playback)
{
    /// <summary>
    /// The right ascension error lately seen, west positive: from PHD2, or the Simulator's own. Shows playback at work.
    /// </summary>
    public IReadOnlyList<PecSample> Trace { get; init; } = [];

    /// <summary>The error is being drawn at the owner's asking, with or without playback.</summary>
    public bool Watching { get; init; }

    /// <summary>
    /// The chosen curve's step count no longer counts from what the mount's does: the worm's phase is probably not the
    /// curve's any more.
    /// </summary>
    public bool OutOfSync { get; init; }

    /// <summary>Why the chosen curve is out of step, as far as is known, when it is.</summary>
    public PecOutOfStep OutOfSyncWhy { get; init; }

    /// <summary>
    /// The chosen curve was made after an auto home and the mount has a home sensor: an auto home brings it back in step
    /// with no resync.
    /// </summary>
    public bool HomeWouldSync { get; init; }

    /// <summary>The chosen curve is tied to the home sensor, as an auto home left the step count when it was made.</summary>
    public bool SensorTied { get; init; }

    /// <summary>
    /// The error at the last capture or resync of this connection, drift taken out: what the live figure is held
    /// against. Null before one.
    /// </summary>
    public double? BeforeRmsArcseconds { get; init; }

    /// <summary>What PEC reads from the mount, as of now; none without a connection.</summary>
    public PecMountData? MountData { get; init; }

    /// <summary>No PEC here.</summary>
    public static PecPanelState None { get; } =
        new(false, null, null, null, null, PecCaptureState.None, [], null, default);
}
