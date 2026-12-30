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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>The two stages of a drift alignment.</summary>
public enum DriftStage
{
    /// <summary>A star near the meridian, which shows the azimuth error.</summary>
    Azimuth,
    /// <summary>A star low in the east or west, which shows the altitude error.</summary>
    Altitude
}

/// <summary>Where the running stage has got to.</summary>
public enum DriftPhase
{
    /// <summary>Nothing is running.</summary>
    Idle,
    /// <summary>PHD2 is being asked whether it is ready, and the target worked out.</summary>
    Preparing,
    /// <summary>The target is chosen and the slew waits to be confirmed.</summary>
    AwaitingConfirm,
    /// <summary>The mount is slewing to the target.</summary>
    Slewing,
    /// <summary>PHD2 is looping and choosing a star.</summary>
    Acquiring,
    /// <summary>PHD2 is guiding and settling, with declination guiding off.</summary>
    Settling,
    /// <summary>Declination offsets are being recorded.</summary>
    Measuring,
    /// <summary>The measurement is being turned into an error.</summary>
    Reporting,
    /// <summary>The error is shown and the person is turning a knob; Measure again goes on.</summary>
    Adjusting,
    /// <summary>The error is under the target accuracy.</summary>
    Done,
    /// <summary>PHD2 or its star is gone; nothing is slewed until it is back.</summary>
    Paused,
    /// <summary>The stage could not go on; the note says why.</summary>
    Failed
}

/// <summary>What the person should be told besides the phase. The page puts it in words.</summary>
public enum DriftNote
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>PHD2 did not answer.</summary>
    PhdNotRunning,
    /// <summary>PHD2 is not connected to its camera and mount.</summary>
    PhdNotConnected,
    /// <summary>PHD2 has no calibration, or is making one; it is never asked for one.</summary>
    PhdNotCalibrated,
    /// <summary>PHD2 refused or failed a call, and it is none of those below; the detail is its message.</summary>
    PhdFailed,
    /// <summary>Guiding was stopped in PHD2 while it settled, which ends the stage.</summary>
    PhdGuidingStopped,
    /// <summary>PHD2 settled on no star in all the tries it was given; the detail is its reason for the last.</summary>
    PhdNotSettled,
    /// <summary>PHD2 took no new picture to find a star in.</summary>
    PhdNoPicture,
    /// <summary>PHD2 found no star.</summary>
    PhdNoStar,
    /// <summary>No mount is connected.</summary>
    NoMount,
    /// <summary>An altazimuth mount: drift alignment is for equatorial mounts.</summary>
    AltAzMount,
    /// <summary>Tracking is off, so the mount cannot slew to coordinates.</summary>
    TrackingOff,
    /// <summary>The mount would refuse the slew; the detail is why.</summary>
    TargetRefused,
    /// <summary>No target at this latitude: the altitude is above what the equator reaches or the highest allowed.</summary>
    NoTarget,
    /// <summary>The slew failed or was refused on the way; the detail is why.</summary>
    SlewFailed,
    /// <summary>PHD2 lost the star for longer than the limit.</summary>
    StarLost,
    /// <summary>PHD2 was stopped from guiding by hand while it measured, which pauses the stage.</summary>
    GuidingStopped,
    /// <summary>The connection to PHD2 dropped.</summary>
    ConnectionLost,
    /// <summary>
    /// PHD2 came back from a lost connection without a calibration, or is being calibrated: the stage goes on by itself
    /// when it has one.
    /// </summary>
    NoCalibration,
    /// <summary>Another stage is running.</summary>
    Busy,
    /// <summary>Something unexpected stopped the stage; the detail is its message.</summary>
    Unexpected,
    /// <summary>Not enough samples to fit a line.</summary>
    TooFewSamples,
    /// <summary>The error is above 10 arc minutes: use the pole-star clock first.</summary>
    LargeError,
    /// <summary>The fit is poor: measure longer.</summary>
    Noisy,
    /// <summary>A star that high is too near the meridian at this latitude to show the altitude error.</summary>
    TooNearMeridian,
    /// <summary>The mount would reach its meridian limit before the stage could end, so it has not slewed.</summary>
    NoRoomBeforeLimit,
    /// <summary>The mount slewed, flipped, moved or stopped tracking while the stage ran.</summary>
    MountChanged,
    /// <summary>PHD2 has sent no frames for a while.</summary>
    NoFrames,
    /// <summary>The target has moved on with the sky since it was worked out, so there is a fresh one.</summary>
    TargetMoved,
    /// <summary>
    /// The sky has carried the star to where it shows less than half of the error measured: the figure is not to be
    /// acted on, and measuring again takes a fresh star.
    /// </summary>
    StarShowsTooLittle
}

/// <summary>A stage's standing, as the two panels show it.</summary>
public enum DriftStatus
{
    /// <summary>Not started, or stopped or failed before it was done or as near as can be measured.</summary>
    NotStarted,
    /// <summary>Slewing, acquiring or measuring.</summary>
    Measuring,
    /// <summary>An error is known, and not shown to be under the target accuracy.</summary>
    Adjusting,
    /// <summary>Under the target accuracy.</summary>
    Done,
    /// <summary>
    /// Ended while it waited for the knob with a figure that this way of measuring can get no nearer: finished, though
    /// not shown to be under the target accuracy.
    /// </summary>
    AsNear
}

/// <summary>One stage's panel.</summary>
/// <param name="Status">Its standing.</param>
/// <param name="ErrorArcminutes">The last error it measured, if any.</param>
public sealed record DriftStageState(DriftStatus Status, double? ErrorArcminutes)
{
    /// <summary>A stage that has not been run.</summary>
    public static DriftStageState None { get; } = new(DriftStatus.NotStarted, null);

    /// <summary>There is nothing more to do in the stage: it is done, or as near as can be measured.</summary>
    public bool Finished => Status is DriftStatus.Done or DriftStatus.AsNear;
}

/// <summary>Where a stage points.</summary>
/// <param name="Target">The place in the sky.</param>
/// <param name="Side">East or west for the altitude star; null for the azimuth star.</param>
/// <param name="HorizonDegrees">The horizon altitude used for the altitude star; null for the azimuth star.</param>
public sealed record DriftTargetState(DriftTarget Target, HorizonSide? Side, double? HorizonDegrees);

/// <summary>PHD2 as the card's header shows it.</summary>
public enum DriftPhdLink
{
    /// <summary>Not connected.</summary>
    Off,
    /// <summary>Connected.</summary>
    Connected,
    /// <summary>Guiding.</summary>
    Guiding,
    /// <summary>The star is lost.</summary>
    StarLost
}

/// <summary>Everything the drift alignment card shows.</summary>
public sealed record DriftState
{
    /// <summary>Nothing running.</summary>
    public static DriftState None { get; } = new();

    /// <summary>The stage running or last run; null before the first.</summary>
    public DriftStage? Stage { get; init; }

    /// <summary>Where it has got to.</summary>
    public DriftPhase Phase { get; init; }

    /// <summary>What to tell the person, besides the phase.</summary>
    public DriftNote Note { get; init; }

    /// <summary>The words that go with the note: a refusal's reason or PHD2's message. English, from where it came.</summary>
    public string? Detail { get; init; }

    /// <summary>
    /// With <see cref="DriftNote.NoRoomBeforeLimit"/>, the minutes from the star to the meridian limit.
    /// </summary>
    public double LimitMinutes { get; init; }

    /// <summary>With the same note, the minutes the stage may take: for PHD2 to settle, and the measurement.</summary>
    public double StageMinutes { get; init; }

    /// <summary>
    /// Which try at having PHD2 settle on a star is being made, from 1; 0 when none is. Above 1, a star is being found
    /// again because the last try failed.
    /// </summary>
    public int SettleTry { get; init; }

    /// <summary>How many such tries a stage has before it ends.</summary>
    public int SettleTries { get; init; }

    /// <summary>PHD2's own last message, for the card to show; null if it has said none.</summary>
    public string? PhdMessage { get; init; }

    /// <summary>Where the stage points, once known.</summary>
    public DriftTargetState? Target { get; init; }

    /// <summary>The declination offsets of this measurement.</summary>
    public IReadOnlyList<DriftSample> Samples { get; init; } = [];

    /// <summary>The line through them, once there are enough.</summary>
    public DriftFit? Fit { get; init; }

    /// <summary>
    /// Arc minutes of error, from the measurement that stands now: null while another is being made, and once the
    /// stage has been stopped or has failed.
    /// </summary>
    public double? ErrorArcminutes { get; init; }

    /// <summary>
    /// What the last measurement gave, in arc minutes, when it no longer stands as the present error: a knob has been
    /// turned since, or the stage ended without being done. Never given with advice to turn.
    /// </summary>
    public double? LastErrorArcminutes { get; init; }

    /// <summary>Which way to turn, after a knob was turned and the stage measured again.</summary>
    public NudgeAdvice? Advice { get; init; }

    /// <summary>Seconds of this measurement so far.</summary>
    public double MeasuredSeconds { get; init; }

    /// <summary>Seconds a measurement lasts.</summary>
    public double MeasureSeconds { get; init; }

    /// <summary>
    /// For the altitude stage, the altitude error that refraction alone reads as at this star, arc minutes. Which way it
    /// acts depends on the camera, so the figure can be out by this much. Null for the azimuth stage.
    /// </summary>
    public double? RefractionArcminutes { get; init; }

    /// <summary>For the azimuth stage, how far the mount's base is to be turned for the error, arc minutes.</summary>
    public double? BaseTurnArcminutes { get; init; }

    /// <summary>The declination guide mode PHD2 is still to be put back to, or null when nothing is owed.</summary>
    public string? DecModeOwed { get; init; }

    /// <summary>PHD2 as the header shows it.</summary>
    public DriftPhdLink Phd { get; init; }

    /// <summary>The azimuth stage's panel.</summary>
    public DriftStageState Azimuth { get; init; } = DriftStageState.None;

    /// <summary>The altitude stage's panel.</summary>
    public DriftStageState Altitude { get; init; } = DriftStageState.None;

    /// <summary>
    /// The stage is done, has failed or was stopped, and PHD2 is still being put back as it was: no stage starts until
    /// that is over, which takes a moment, or some seconds when PHD2 does not answer. One that was stopped keeps its
    /// phase until then.
    /// </summary>
    public bool Ending { get; init; }

    /// <summary>A stage is running (not idle, done or failed): the card cannot be turned over, and Start waits.</summary>
    public bool Running => Phase is not (DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed);

    /// <summary>The error is no larger than what refraction alone can read as.</summary>
    public bool LostInRefraction => ErrorArcminutes <= RefractionArcminutes;

    /// <summary>
    /// The figure is as near as this can measure, so there is nothing to turn: the advice says so, or it is lost in
    /// refraction, when no advice is shown. Not so by a star that showed too little, whose figure is not to be trusted.
    /// The card says by this to press Stop, and the service gives a stage that is then stopped its status by it.
    /// </summary>
    public bool AsNearAsCanBeMeasured =>
        Note != DriftNote.StarShowsTooLittle && (Advice == NudgeAdvice.AsNearAsMeasured || LostInRefraction);
}
