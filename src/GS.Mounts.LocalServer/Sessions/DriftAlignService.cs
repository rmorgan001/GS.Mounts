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
using System.Globalization;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Phd;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What the drift alignment needs to know of the mount now.</summary>
/// <param name="Equatorial">The mount is equatorial.</param>
/// <param name="LatitudeDegrees">The site's latitude.</param>
/// <param name="SiderealHours">Local sidereal time.</param>
/// <param name="Tracking">Tracking is on.</param>
/// <param name="Slewing">The mount is moving by command.</param>
/// <param name="Side">The pier side, when known.</param>
/// <param name="Pointing">Where it says it points, when known.</param>
/// <param name="SlewingToClients">What an ASCOM client, such as PHD2, reads as slewing, when known.</param>
public sealed record DriftMountInfo(
    bool Equatorial, double LatitudeDegrees, double SiderealHours, bool Tracking, bool Slewing = false,
    PierSide Side = PierSide.Unknown, EquatorialCoordinates? Pointing = null,
    bool? SlewingToClients = null);

/// <summary>
/// Where the guide mode PHD2 is to be put back to is written down before it is turned off, so that a run that ends
/// without putting it back does not lose it.
/// </summary>
public interface IDecModeNote
{
    /// <summary>The mode owed, or null.</summary>
    string? Read();

    /// <summary>Notes the mode owed; null when nothing is.</summary>
    void Write(string? mode);
}

/// <summary>What the drift alignment asks of the mount: the session's, or a stand-in for it.</summary>
public interface IDriftMount
{
    /// <summary>The mount now, or null when none is connected.</summary>
    DriftMountInfo? Info();

    /// <summary>Why a slew there would be refused now, or null.</summary>
    string? Problem(EquatorialCoordinates target);

    /// <summary>
    /// The minutes it could track from there, once slewed to by <see cref="SlewTo"/>, before the meridian limit; null
    /// when nothing is done at one, or a slew there would be refused.
    /// </summary>
    double? MinutesAhead(EquatorialCoordinates target);

    /// <summary>Slews there, as any slew goes through the mount's queue, and ends on arrival or when aborted.</summary>
    Task SlewTo(EquatorialCoordinates target);

    /// <summary>Ends a slew in progress.</summary>
    void AbortSlew();

    /// <summary>The altitude of the horizon at an azimuth: 0 where nothing is known.</summary>
    double HorizonAltitude(double azimuthDegrees);
}

/// <summary>
/// A finished stage's drift, for the pointing model to compare MA and ME with (docs/specs/pointing-model.md, section 6.5).
/// </summary>
/// <param name="Stage">The stage, which is also the star: one reading of each is kept.</param>
/// <param name="HourAngleRadians">The star's hour angle in the middle of the run.</param>
/// <param name="Declination">The star's declination, degrees.</param>
/// <param name="SlopeArcsecondsPerMinute">The drift rate. Its sign depends on the camera.</param>
/// <param name="SlopeStandardError">Its standard error, arcseconds a minute.</param>
/// <param name="RefractionRateArcsecondsPerMinute">The rate at which refraction moves the star in declination there.</param>
public sealed record DriftReading(
    DriftStage Stage, double HourAngleRadians, double Declination, double SlopeArcsecondsPerMinute, double SlopeStandardError,
    double RefractionRateArcsecondsPerMinute);

/// <summary>The times the drift alignment waits for. Tests make them short.</summary>
public sealed record DriftOptions
{
    /// <summary>How long PHD2 may be without its star before the stage pauses.</summary>
    public TimeSpan StarLostLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Tries at choosing a star, each in a newer picture than the last.</summary>
    public int FindStarAttempts { get; init; } = 5;

    /// <summary>
    /// How many of PHD2's exposures a picture is waited for. After PHD2 is asked to loop these are the one under way,
    /// the one after it, which is fresh, and one to spare.
    /// </summary>
    public int PictureExposures { get; init; } = 3;

    /// <summary>And this much longer, for reading the camera and what PHD2 does between exposures.</summary>
    public TimeSpan PictureMargin { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The exposure reckoned with when PHD2 did not say how long it exposes: a long one.</summary>
    public TimeSpan UnknownExposure { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Tries at having PHD2 settle on a star, each on a star found afresh, before the stage gives up. One at least.
    /// </summary>
    public int SettleAttempts { get; init => field = Math.Max(1, value); } = 3;

    /// <summary>The first wait before reconnecting to PHD2; it doubles, up to <see cref="ReconnectLongest"/>.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between tries at reconnecting.</summary>
    public TimeSpan ReconnectLongest { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How often a PHD2 that came back without a calibration is asked whether it has one.</summary>
    public TimeSpan CalibrationCheck { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long PHD2 has as a stage ends to tell of its calibration, before it is stopped
    /// without having told.</summary>
    public TimeSpan CalibrationAnswer { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long putting PHD2 back as it was may take when the server closes.</summary>
    public TimeSpan RestoreTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>A finished stage is a reference for the pointing model only with at least this many guide steps (spec section 6.5).</summary>
    public int MinReferenceSamples { get; init; } = 20;

    /// <summary>And only with a slope standard error no larger than this, arcseconds a minute (about 1 arcminute of polar error).</summary>
    public double MaxReferenceSlopeError { get; init; } = 0.26;

    /// <summary>How often the mount is looked at while a stage runs.</summary>
    public TimeSpan MountCheck { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A measurement pauses when PHD2 has sent nothing for this long.</summary>
    public TimeSpan NoFramesLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The mount has moved when it says it points this far from where the measurement began, degrees.</summary>
    public double MovedDegrees { get; init; } = 1;

    /// <summary>A target the sky has carried this far while the question waited is worked out again, degrees.</summary>
    public double StaleQuestionDegrees { get; init; } = 2;

    /// <summary>A star this far from where it was taken is left for a fresh one before measuring again, degrees.</summary>
    public double StaleStarDegrees { get; init; } = 10;
}

/// <summary>
/// A slot's two-stage drift alignment. It slews, has PHD2 guide in right ascension only, and fits the drift in
/// declination. It runs on the server, so a measurement goes on when the page is closed. PHD2's settings are never
/// changed but the guide mode of declination, which is put back as it was when the stage ends however it ends.
/// </summary>
public sealed class DriftAlignService : IDisposable
{
    // How often the frames of a measurement are logged.
    private static readonly TimeSpan BetweenFrameLines = TimeSpan.FromSeconds(10);

    private readonly int _slot;
    private readonly Func<DriftSettings> _settings;
    private readonly IDriftMount _mount;
    private readonly Func<DriftSettings, CancellationToken, Task<IPhdGuide>> _connect;
    private readonly IMonitor? _monitor;
    private readonly TimeProvider _time;
    private readonly DriftOptions _options;
    private readonly Lock _gate = new();

    // Everything below is guarded by _gate.
    private DriftStage? _stage;
    private DriftPhase Phase
    {
        get;
        set
        {
            if (field == value) return;
            if (field == DriftPhase.Measuring) LogFrames("measurement ended");
            field = value;
            if (value is not (DriftPhase.Acquiring or DriftPhase.Settling)) _try = 0;
            Log($"Drift {_stage}: phase {value}");
            if (value == DriftPhase.Measuring) (_unsaid, _saidAt) = (0, _time.GetTimestamp());
        }
    }
    // Which try at settling on a star is being made, from 1, and 0 when none is.
    private int _try;
    // PHD2's last reason for losing the star during those tries, or null when it has given none.
    private string? _lostWhy;
    private DriftNote _note;
    private string? _detail, _alert;
    private DriftTargetState? _target;
    private readonly List<DriftSample> _samples = [];
    private DriftFit? _fit;
    // The measurement before this one, as the error it stood for at the hour angle its own star had.
    private PolarReading? _previous;
    // The error and the advice that stand now: of the pole as it is, not as it was before a knob was turned.
    private double? _error;
    private NudgeAdvice? _advice;
    // What the last measurement gave, once it no longer stands.
    private double? _last;
    private DriftPhdLink _link;
    private DriftStageState _azimuth = DriftStageState.None, _altitude = DriftStageState.None;
    private DriftPhase _resumeTo;
    // The note that goes with it: what the last report said, for a stage that was waiting for the knob.
    private DriftNote _resumeNote;
    private double? _start;
    private double _scale = 1;
    // How long PHD2 exposes each picture, when it has said: the last time it was asked and did.
    private TimeSpan? _exposure;
    private double _goalSeconds;
    private DriftSettings _running = new();
    private string? _saved;
    private IPhdGuide? _client;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _confirm;
    private TaskCompletionSource? _measured, _again;
    private ITimer? _lostTimer, _watch;
    private DriftMountInfo? _baseline;
    private long _lastFrame;
    // The last frame measured, the frames since the last line about them, and when that line was written.
    private PhdSample _latest;
    private int _unsaid;
    private long _saidAt;
    private double? _refraction, _baseTurn;
    // Where the meridian limit came too soon for the stage: the minutes to it, and those the stage may take.
    private (double Limit, double Stage) _room;
    private readonly IDecModeNote? _noted;
    private string? _owed;
    private Task? _run;
    // The reconnection to PHD2 that is under way, or the last that was, and what ends it alone. The stage's end ends
    // it too.
    private Task? _recovering;
    private CancellationTokenSource? _recoveryEnd;
    // PHD2 is back and that reconnection waits for it to be calibrated.
    private bool _uncalibrated;
    private bool _stopping, _disposed;
    // What the stage has done to PHD2, so that its end undoes that and nothing else: the guide mode turned off (or one
    // owed from an earlier run found still off), and looping or guiding started.
    private bool _modeOff, _started;
    // The stage is putting PHD2 back: no new connection is taken up from then on.
    private bool _finishing;
    // A guide mode owed is being put back outside a stage: none starts until that is over.
    private bool _restoring;
    // The star no longer shows enough of the error: the next measurement is of a fresh one.
    private bool _fresh;

    /// <summary>Creates the service for a slot.</summary>
    /// <param name="slot">The slot, for the log.</param>
    /// <param name="settings">The slot's drift settings as they are now.</param>
    /// <param name="mount">The mount.</param>
    /// <param name="connect">Connects to PHD2.</param>
    /// <param name="monitor">The log, or null.</param>
    /// <param name="time">The clock.</param>
    /// <param name="options">The waits.</param>
    /// <param name="note">Where an owed guide mode is written down, or null to keep it in memory only.</param>
    public DriftAlignService(
        int slot, Func<DriftSettings> settings, IDriftMount mount,
        Func<DriftSettings, CancellationToken, Task<IPhdGuide>> connect, IMonitor? monitor = null,
        TimeProvider? time = null, DriftOptions? options = null, IDecModeNote? note = null)
    {
        _slot = slot;
        _settings = settings;
        _mount = mount;
        _connect = connect;
        _monitor = monitor;
        _time = time ?? TimeProvider.System;
        _options = options ?? new DriftOptions();
        _noted = note;
        _owed = ReadNote();
    }

    /// <summary>Ends when the running stage has, and puts PHD2 back as it was.</summary>
    public Task Finished
    {
        get { lock (_gate) return _run ?? Task.CompletedTask; }
    }

    /// <summary>A stage finished with a drift good enough to be a reference. Raised on the stage's own thread.</summary>
    public event Action<DriftReading>? ReferenceMeasured;

    /// <summary>The person turned a knob and asked to measure again, so the pole has moved. Raised on the caller's thread.</summary>
    public event Action? PoleAdjusted;

    /// <summary>
    /// A stage has ended, however it ended, and PHD2 has been put back. Raised on the stage's own thread, before
    /// another stage can start.
    /// </summary>
    public event Action? Ended;

    /// <summary>What the card shows.</summary>
    public DriftState Read()
    {
        lock (_gate)
            return new DriftState
            {
                Stage = _stage, Phase = Phase, Note = _note, Detail = _detail, PhdMessage = _alert, Target = _target,
                SettleTry = _try, SettleTries = _options.SettleAttempts,
                Samples = [.. _samples], Fit = _fit, ErrorArcminutes = _error, LastErrorArcminutes = _last, Advice = _advice,
                MeasuredSeconds = _samples.Count == 0 ? 0 : _samples[^1].Seconds, MeasureSeconds = _goalSeconds,
                Phd = _link, Azimuth = _azimuth, Altitude = _altitude,
                RefractionArcminutes = _refraction, BaseTurnArcminutes = _baseTurn,
                LimitMinutes = _room.Limit, StageMinutes = _room.Stage,
                DecModeOwed = Running ? null : _owed, Ending = Ending
            };
    }

    // Called with _gate held.
    private bool Running => Phase is not (DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed)
                            || _run is { IsCompleted: false };

    // Called with _gate held. A stage that is done or has failed says so at once, before it has put PHD2 back. One that
    // was stopped keeps its phase until it has.
    private bool Ending => (_stopping || Phase is DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed)
                           && _run is { IsCompleted: false };

    /// <summary>
    /// Tries again to put PHD2's declination guide mode back where an earlier run could not. A mode the owner has set
    /// since is left alone.
    /// </summary>
    public async Task RestoreDecGuiding()
    {
        string? owed;
        lock (_gate)
        {
            if (_disposed || Running || _restoring) return;
            owed = _owed;
            if (owed is null) return;
            // Until it is over no stage starts: one begun while PHD2 was being reached would have its declination
            // guiding turned back on under it, and would measure no drift.
            _restoring = true;
        }
        using var limit = new CancellationTokenSource(_options.RestoreTimeout);
        IPhdGuide? client = null;
        try
        {
            client = await Connect(_settings(), "Drift", limit.Token).ConfigureAwait(false);
            if (await client.GetDecGuideModeAsync(limit.Token).ConfigureAwait(false) == "Off")
                await client.SetDecGuideModeAsync(owed, limit.Token).ConfigureAwait(false);
            Owe(null);
            Log($"Drift: PHD2's declination guide mode put back to {owed}");
        }
        catch (Exception e) when (e is PhdException or OperationCanceledException)
        {
            Log($"Drift: PHD2's declination guide mode could not be put back to {owed}: "
                + (e is PhdException phd ? phd.Unnamed : e.Message));
        }
        finally
        {
            client?.Dispose();
            lock (_gate) _restoring = false;
        }
    }

    /// <summary>
    /// PHD2 is being put back as it was, by the card's button or by a stage that is done, has failed or was stopped: a
    /// stage cannot start until that is over.
    /// </summary>
    public bool PuttingBack
    {
        get { lock (_gate) return _restoring || Ending; }
    }

    /// <summary>Starts a stage: it checks PHD2 and the mount, works out the target, and asks to slew. False if one is running.</summary>
    public bool Start(DriftStage stage)
    {
        lock (_gate)
        {
            // Not while the last stage is still putting PHD2 back either, though it shows as done or failed: its end
            // would clear this one's connection and phase, and leave it slewing or waiting with nothing to stop it.
            if (_disposed || _restoring || Running) return false;
            _cts = new CancellationTokenSource();
            (_recovering, _recoveryEnd, _uncalibrated) = (null, null, false);
            _stopping = false;
            (_modeOff, _started, _finishing, _fresh, _exposure) = (false, false, false, false, null);
            _stage = stage;
            (Phase, _note, _detail, _alert) = (DriftPhase.Preparing, DriftNote.None, null, null);
            (_target, _fit, _previous, _error, _last, _advice, _start) = (null, null, null, null, null, null, null);
            (_refraction, _baseTurn, _baseline, _room) = (null, null, null, default);
            _samples.Clear();
            _running = _settings();
            _goalSeconds = _running.MeasurementMinutes * 60;
            Set(stage, new DriftStageState(DriftStatus.Measuring, StageState(stage).ErrorArcminutes));
            var token = _cts.Token;
            _run = Task.Run(() => Run(stage, token), CancellationToken.None);
        }
        return true;
    }

    /// <summary>The person agrees to the slew.</summary>
    public void Confirm()
    {
        lock (_gate)
            if (Phase == DriftPhase.AwaitingConfirm) _confirm?.TrySetResult(true);
    }

    /// <summary>The person has turned a knob and wants the stage measured again.</summary>
    public void MeasureAgain()
    {
        bool adjusted;
        lock (_gate)
        {
            adjusted = Phase == DriftPhase.Adjusting && _again is { Task.IsCompleted: false };
            if (!adjusted) return;
            // The knob has been turned: the figure and the way to turn are of the pole as it was. The reading itself is
            // kept, for the next one to be compared with.
            Retire();
            _again!.TrySetResult();
        }
        // Outside the lock: the listener may take its own.
        PoleAdjusted?.Invoke();
    }

    /// <summary>
    /// Ends the stage: guiding it began in PHD2 is stopped, PHD2's declination guide mode is put back, and a slew it
    /// began is aborted. A calibration under way in PHD2 is left alone.
    /// The mount is not parked and tracking is left on.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        bool slewing;
        lock (_gate)
        {
            if (_cts is null || Phase is DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed) return;
            (_stopping, cts, slewing) = (true, _cts, Phase == DriftPhase.Slewing);
            Log($"Drift {_stage}: asked to stop");
        }
        if (slewing) _mount.AbortSlew();
        cts.Cancel();
    }

    /// <summary>Stops what is running and waits a little for PHD2 to be put back as it was: the server is closing.</summary>
    public void Dispose()
    {
        Task? run;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            run = _run;
        }
        Stop();
        try
        {
            run?.Wait(_options.RestoreTimeout);
        }
        catch (AggregateException)
        {
            // It ended with its own failure, which it has said.
        }
        lock (_gate) _lostTimer?.Dispose();
    }

    // ---- The stage ---------------------------------------------------------------------------------------

    private async Task Run(DriftStage stage, CancellationToken token)
    {
        try
        {
            var settings = _running;
            LogSettings(stage, settings);
            if (Prepare(stage, settings) is not { } plan) return;
            var client = await ConnectAsync(settings, token).ConfigureAwait(false);
            if (!await CheckPhd(client, token).ConfigureAwait(false)) return;
            var mode = await client.GetDecGuideModeAsync(token).ConfigureAwait(false);
            // Off, with a mode still owed, is what an earlier run left behind: not the owner's own choice. It is put
            // back when this stage ends, however early that is.
            bool stale;
            lock (_gate)
            {
                _saved = mode == "Off" && _owed is { } owed ? owed : mode;
                _modeOff = mode == "Off" && _owed is not null;
                stale = mode != "Off" && _owed is not null;
            }
            // The owner has set a mode since: nothing is owed any more.
            if (stale) Owe(null);
            var scale = await client.GetPixelScaleAsync(token).ConfigureAwait(false);
            lock (_gate) _scale = scale;
            Log(FormattableString.Invariant(
                $"Drift {stage}: target RA {plan.Target.Target.RightAscensionHours:0.0000} h, Dec {plan.Target.Target.DeclinationDegrees:0.0}, altitude {plan.Target.Target.AltitudeDegrees:0.0}")
                + (plan.Target.Side is { } side ? FormattableString.Invariant($", {side} side, horizon {plan.Target.HorizonDegrees:0.#}") : ""));
            if (await PointAt(stage, settings, plan, DriftNote.None, token).ConfigureAwait(false) is not { } there) return;
            await Acquire(settings, token).ConfigureAwait(false);
            await MeasureUntilDone(stage, settings, there, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (PhdException e)
        {
            if (e.Failure is { } kind) Log($"Drift {stage}: what failed in PHD2: {kind}");
            Fail(NoteOf(e.Failure), e.Message);
        }
        catch (DriftStopException e)
        {
            Fail(e.Note, e.Message, e.Unnamed);
        }
        catch (Exception e)
        {
            DriftPhase phase;
            lock (_gate) phase = Phase;
            Unexpected(e, $"in phase {phase}");
        }
        finally
        {
            await Finish().ConfigureAwait(false);
        }
    }

    // What the person is told of a failure of PHD2's.
    private static DriftNote NoteOf(PhdFailure? failure) => failure switch
    {
        PhdFailure.GuidingStopped => DriftNote.PhdGuidingStopped,
        PhdFailure.NotSettled => DriftNote.PhdNotSettled,
        PhdFailure.NoPicture => DriftNote.PhdNoPicture,
        PhdFailure.NoStar => DriftNote.PhdNoStar,
        _ => DriftNote.PhdFailed
    };

    private sealed record Plan(DriftTargetState Target, EquatorialCoordinates Coordinates);

    // The target, or null after the stage has failed for want of one.
    private Plan? Prepare(DriftStage stage, DriftSettings settings)
    {
        var info = _mount.Info();
        if (info is null) return Failed<Plan>(DriftNote.NoMount);
        if (!info.Equatorial) return Failed<Plan>(DriftNote.AltAzMount);
        if (!info.Tracking) return Failed<Plan>(DriftNote.TrackingOff);
        DriftTargetState state;
        if (stage == DriftStage.Azimuth)
        {
            var star = DriftTargets.Azimuth(info.LatitudeDegrees, info.SiderealHours, settings.AzimuthDecToleranceDegrees);
            if (_mount.HorizonAltitude(star.AzimuthDegrees) >= star.AltitudeDegrees)
                return Failed<Plan>(DriftNote.TargetRefused, "The site's horizon profile hides the star there");
            state = new DriftTargetState(star, null, null);
        }
        else
        {
            var east = _mount.HorizonAltitude(90);
            var west = _mount.HorizonAltitude(270);
            // Left to the horizon, the side whose horizon is lower comes first, and the other is fallen back on when
            // no star will do where the first one's really stands.
            HorizonSide[] sides = settings.Side switch
            {
                AltitudeSide.East => [HorizonSide.East],
                AltitudeSide.West => [HorizonSide.West],
                _ => DriftTargets.ChooseSide(info.LatitudeDegrees, east, west, settings.AltitudeTargetDegrees).Side switch
                {
                    HorizonSide.East => [HorizonSide.East, HorizonSide.West],
                    HorizonSide.West => [HorizonSide.West, HorizonSide.East],
                    _ => []
                }
            };
            DriftTargetState? found = null;
            var near = false;
            // The limit is to hold in the middle of the star's measurement, as the report asks, and not only as the
            // star is chosen: one in the east shows less of the error as it climbs, and every fresh star is placed at
            // the same hour angle, so one taken just over the limit would be under it at each report, for ever.
            var later = Lead(settings);
            foreach (var side in sides)
            {
                if (Place(info, side, settings.AltitudeTargetDegrees) is not { } placed) continue;
                var hours = placed.Target.HourAngleHours;
                var shows = Math.Min(PolarError.Shows(true, hours), PolarError.Shows(true, hours + later));
                if (shows < PolarError.LeastShown)
                {
                    near = true;
                    continue;
                }
                found = new DriftTargetState(placed.Target, side, placed.Horizon);
                break;
            }
            if (found is null) return Failed<Plan>(near ? DriftNote.TooNearMeridian : DriftNote.NoTarget);
            state = found;
        }
        var coordinates = new EquatorialCoordinates(state.Target.RightAscensionHours, state.Target.DeclinationDegrees);
        // Before the person is asked: a target the mount would refuse is not offered.
        if (_mount.Problem(coordinates) is { } problem) return Failed<Plan>(DriftNote.TargetRefused, problem);
        // A measurement that the limit stops part way is lost, so it is not begun.
        var needed = settings.SettleTimeoutSeconds / 60.0 + settings.MeasurementMinutes;
        if (_mount.MinutesAhead(coordinates) is { } ahead && ahead < needed)
        {
            lock (_gate) _room = (ahead, needed);
            Fail(DriftNote.NoRoomBeforeLimit, null, FormattableString.Invariant(
                $"the star is {ahead:0.0} min from the meridian limit, and the stage may take {needed:0.0} min"));
            return null;
        }
        lock (_gate) _target = state;
        return new Plan(state, coordinates);
    }

    // How long after a star is chosen the middle of its first measurement may come, in hours: the sky that a question
    // may let by before it is asked again, which is allowed for the slew too and so also when no question is asked, the
    // longest PHD2 may take to settle, and half the measurement.
    private double Lead(DriftSettings settings) =>
        _options.StaleQuestionDegrees / 15
        + (settings.SettleTimeoutSeconds / 60.0 + settings.MeasurementMinutes / 2) / 60;

    // How near the horizon where the star stands must be to the one its height was taken above, degrees.
    private const double HorizonSettled = 0.05;

    // The altitude star on a side, at the wanted height above the horizon where it really stands, and that horizon.
    // The side's horizon is first read due east or west; the star stands in its own direction, where the horizon may be
    // another, and moved up to clear that it stands somewhere else again. So it is placed until the two agree. Null when
    // there is no such star: the equator does not reach that high, or the horizon climbs towards the meridian faster
    // than the star can.
    private (DriftTarget Target, double Horizon)? Place(DriftMountInfo info, HorizonSide side, double height)
    {
        var horizon = _mount.HorizonAltitude(side == HorizonSide.East ? 90 : 270);
        var highest = horizon;
        for (var round = 0; round < 8; round++)
        {
            if (DriftTargets.Altitude(info.LatitudeDegrees, info.SiderealHours, side, horizon, height) is not { } target)
                return null;
            var there = _mount.HorizonAltitude(target.AzimuthDegrees);
            if (Math.Abs(there - horizon) <= HorizonSettled) return (target, horizon);
            horizon = there;
            highest = Math.Max(highest, there);
        }
        // A horizon that goes up and down as the star is moved: it is taken above the highest met, if that clears.
        if (DriftTargets.Altitude(info.LatitudeDegrees, info.SiderealHours, side, highest, height) is not { } above
            || _mount.HorizonAltitude(above.AzimuthDegrees) > highest + HorizonSettled)
            return null;
        return (above, highest);
    }

    private async Task<IPhdGuide> ConnectAsync(DriftSettings settings, CancellationToken token)
    {
        IPhdGuide client;
        try
        {
            client = await Connect(settings, $"Drift {_stage}", token).ConfigureAwait(false);
        }
        catch (PhdException e)
        {
            throw new DriftStopException(DriftNote.PhdNotRunning, e.Message, e.Unnamed);
        }
        Attach(client);
        return client;
    }

    // Every connection to PHD2 is made here, so that all that is asked of PHD2 is logged.
    private Task<LoggedPhdGuide> Connect(DriftSettings settings, string who, CancellationToken token) =>
        LoggedPhdGuide.Connect(_connect, settings, _time, line => Log($"{who}: {line}"), token);

    private void Attach(IPhdGuide client)
    {
        lock (_gate)
        {
            _client = client;
            _link = DriftPhdLink.Connected;
        }
        client.Sample += Sampled;
        client.Notice += Noticed;
        _ = client.Closed.ContinueWith(_ => Lost(client), TaskScheduler.Default);
    }

    private async Task<bool> CheckPhd(IPhdGuide client, CancellationToken token)
    {
        var seen = await Look(client, token).ConfigureAwait(false);
        lock (_gate)
        {
            if (seen.Ready) _link = seen.State == "Guiding" ? DriftPhdLink.Guiding : DriftPhdLink.Connected;
            // Known now not to be the stage's any more: it is not stopped as the stage ends, even if it says no more.
            else _started = false;
        }
        return seen.Ready || Failed(seen.Connected ? DriftNote.PhdNotCalibrated : DriftNote.PhdNotConnected);
    }

    // The one look at PHD2, on every road: before the first thing sent to it after a wait for the user, on a new
    // connection, and as the stage ends. Without its camera and mount connected PHD2 may say that it has no
    // calibration, though it has one to load, and so it is not asked.
    private static async Task<Seen> Look(IPhdGuide client, CancellationToken token)
    {
        if (!await client.GetConnectedAsync(token).ConfigureAwait(false)) return new Seen(false, false, "");
        var calibrated = await client.GetCalibratedAsync(token).ConfigureAwait(false);
        return new Seen(true, calibrated, await client.GetAppStateAsync(token).ConfigureAwait(false));
    }

    // Ready is a PHD2 that may be looped and told to guide. GS.Mounts never has PHD2 calibrate, which guiding
    // without a calibration would, and does not break off a calibration that PHD2 is making.
    private readonly record struct Seen(bool Connected, bool Calibrated, string State)
    {
        public bool Ready => Connected && !BeforeCalibration(Calibrated, State);
    }

    // Before the stage measures again with no slew: whether PHD2 may be looped and guide, or the stage has failed. A
    // connection that has gone, or goes meanwhile, is waited for, and PHD2 looked at then by the reconnection.
    private async Task<bool> CheckHeld(CancellationToken token)
    {
        var client = Client;
        try
        {
            return await CheckPhd(client, token).ConfigureAwait(false);
        }
        catch (PhdException) when (client.Closed.IsCompleted)
        {
            return true;
        }
    }

    // How far the sky has carried the target since it was worked out, degrees.
    private double Carried(DriftTarget star)
    {
        if (_mount.Info() is not { } info) return 0;
        var hours = Between(info.SiderealHours - star.RightAscensionHours - star.HourAngleHours);
        return Math.Abs(hours) * 15;
    }

    // Hours brought between -12 and 12.
    private static double Between(double hours)
    {
        hours %= 24;
        return hours > 12 ? hours - 24 : hours < -12 ? hours + 24 : hours;
    }

    // Asks, stops PHD2 and slews. A question left waiting long asks again with a fresh target. Null when the stage ends.
    private async Task<DriftTarget?> PointAt(
        DriftStage stage, DriftSettings settings, Plan plan, DriftNote why, CancellationToken token)
    {
        while (settings.ConfirmEachSlew)
        {
            if (!await Confirmed(why, token).ConfigureAwait(false)) return null;
            if (Carried(plan.Target.Target) <= _options.StaleQuestionDegrees) break;
            Enter(DriftPhase.Preparing);
            if (Prepare(stage, settings) is not { } fresh) return null;
            (plan, why) = (fresh, DriftNote.TargetMoved);
        }
        // A reconnection begun while the stage measured or waited for the knob is ended, and waited for, before
        // anything moves. Left to go on, it would set PHD2 looping and guiding when it got through, after PHD2 had been
        // stopped here, and PHD2 would guide through the slew. One that got through first has been taken up, and PHD2
        // is stopped below like any other.
        await EndRecovery(token).ConfigureAwait(false);
        // A connection that went while the question waited, or before it, is made again before anything moves: the
        // mount is not slewed for a measurement that PHD2 cannot make, nor with PHD2 perhaps still guiding unasked.
        var client = Client;
        if (client.Closed.IsCompleted)
        {
            if (!await Again(client, settings, token).ConfigureAwait(false)) return null;
        }
        // On a connection that held, PHD2 may have been set calibrating while the question waited. One that does not
        // say ends the stage: nothing is stopped or slewed on a guess.
        else if (!await CheckPhd(client, token).ConfigureAwait(false)) return null;
        // PHD2 left guiding would send pulses through the slew.
        try
        {
            await Client.StopCaptureAsync(token).ConfigureAwait(false);
        }
        catch (PhdException)
        {
            // It was not capturing.
        }
        lock (_gate) _baseline = null;
        await Slew(plan.Coordinates, token).ConfigureAwait(false);
        return plan.Target.Target;
    }

    // A fresh connection in place of one that closed before the stage had PHD2 doing anything. False after the stage
    // has failed, for want of what the first connection was asked for.
    private async Task<bool> Again(IPhdGuide gone, DriftSettings settings, CancellationToken token)
    {
        Log($"Drift {_stage}: the connection to PHD2 was lost before the slew; connecting again");
        var client = await ConnectAsync(settings, token).ConfigureAwait(false);
        gone.Notice -= Noticed;
        gone.Sample -= Sampled;
        gone.Dispose();
        // It may be a PHD2 closed and started again: with no camera connected, or with another profile, whose pixels
        // are another size.
        // It may have been started again since the stage had it guide, and be being calibrated by its owner. Until it
        // has been looked at it is not the stage's, and is not stopped if the stage ends.
        bool started;
        lock (_gate) (started, _started) = (_started, false);
        if (!await CheckPhd(client, token).ConfigureAwait(false)) return false;
        lock (_gate) _started = started;
        var scale = await client.GetPixelScaleAsync(token).ConfigureAwait(false);
        lock (_gate) _scale = scale;
        return true;
    }

    // The stage goes on to a phase, unless it has failed meanwhile: what the watch on the mount found is not written
    // over by a step that was already on its way.
    private void Enter(DriftPhase phase, DriftNote? note = null)
    {
        lock (_gate)
        {
            if (Phase == DriftPhase.Failed) throw new OperationCanceledException();
            Phase = phase;
            if (note is { } said) _note = said;
        }
    }

    // The connection in use now: a reconnection replaces it.
    private IPhdGuide Client
    {
        get { lock (_gate) return _client ?? throw new PhdException("PHD2 is not connected"); }
    }

    private async Task<bool> Confirmed(DriftNote why, CancellationToken token)
    {
        TaskCompletionSource<bool> confirm;
        lock (_gate)
        {
            confirm = _confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Enter(DriftPhase.AwaitingConfirm, why);
        }
        await using (token.Register(() => confirm.TrySetCanceled(token)))
            return await confirm.Task.ConfigureAwait(false);
    }

    private async Task Slew(EquatorialCoordinates target, CancellationToken token)
    {
        Enter(DriftPhase.Slewing, DriftNote.None);
        token.ThrowIfCancellationRequested();
        Log(string.Create(CultureInfo.InvariantCulture,
            $"Drift {_stage}: slewing to RA {target.RightAscensionHours:0.0000} h, "
            + $"Dec {target.DeclinationDegrees:0.00}; the mount is at {MountNow()}"));
        var asked = _time.GetTimestamp();
        // The position is the last one polled, as an ASCOM client reads it.
        void Over(string how) => Log(
            $"Drift {_stage}: the slew {how} after {LoggedPhdGuide.Seconds(_time.GetElapsedTime(asked))}; "
            + $"the mount is at {MountNow()}");
        try
        {
            await _mount.SlewTo(target).WaitAsync(token).ConfigureAwait(false);
            Over("returned");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _mount.AbortSlew();
            Over("was ended");
            throw;
        }
        catch (OperationCanceledException)
        {
            bool stopping;
            lock (_gate) stopping = _stopping;
            // Stop aborts the slew before it ends the stage.
            Over(stopping ? "was ended" : "was ended by another command");
            if (stopping) throw;
            // A park or another slew, the watchdog's park too, has taken the mount: it is not to be stopped from here.
            throw new DriftStopException(DriftNote.MountChanged, "");
        }
        catch (Exception e)
        {
            Over("failed");
            throw new DriftStopException(DriftNote.SlewFailed, e.Message);
        }
    }

    // Has PHD2 find the star and guide on it, with declination off. To regain is to wait first for a connection that
    // has gone, where the stage measures again on the star it has: the pause for a lost connection, taken by a stage
    // that is on its way. It is for a stage that has had PHD2 guiding before, whose guide mode is already noted as
    // owed, since the reconnection turns it off.
    private async Task Acquire(DriftSettings settings, CancellationToken token, bool regain = false)
    {
        IPhdGuide client;
        string? saved;
        var here = _mount.Info();
        while (true)
        {
            Task? reconnecting;
            lock (_gate)
            {
                // Looked at in one step with the phase: a loss is taken up with a reconnection only while the stage
                // measures or waits for the knob, so none is begun behind a stage that has gone on from here, and
                // one that got through before this is the connection gone on with.
                client = _client ?? throw new PhdException("PHD2 is not connected");
                reconnecting = regain && client.Closed.IsCompleted ? Reconnecting(client) : null;
                if (reconnecting is null)
                {
                    Enter(DriftPhase.Acquiring);
                    saved = _saved;
                    // Where the mount stands now, the slew over, is where the whole stage is to be measured: a move
                    // while the star is found or PHD2 settles counts as one during the measurement does.
                    _baseline ??= here;
                    // From here on PHD2 is as the stage has made it, and is put back when the stage ends.
                    (_modeOff, _started) = (true, true);
                    break;
                }
            }
            // Over when PHD2 is back and guiding, which is looked at again above. It has no end of its own while PHD2
            // is away: Stop ends it, or the watch on the mount. One that has died says why, and that ends the stage.
            await reconnecting.WaitAsync(token).ConfigureAwait(false);
        }
        Watch();
        // Written down before it is changed.
        if (saved is not null) Owe(saved);
        // Declination is not guided, so its drift builds up; right ascension still is.
        await client.SetDecGuideModeAsync("Off", token).ConfigureAwait(false);
        await Settle(client, settings, token).ConfigureAwait(false);
        lock (_gate) _link = DriftPhdLink.Guiding;
    }

    // Has PHD2 find a star, guide on it and settle. PHD2 may pick a star so faint that it keeps losing it, so when one
    // does not settle a star is found again, a few times over. Guiding stopped in PHD2 is not that: whoever stopped it
    // is not to have it started again. Nor is a request PHD2 refuses, or a connection that has gone.
    private async Task Settle(IPhdGuide client, DriftSettings settings, CancellationToken token)
    {
        lock (_gate) _lostWhy = null;
        for (var attempt = 1; ; attempt++)
        {
            lock (_gate)
            {
                // The first try has it already.
                Enter(DriftPhase.Acquiring);
                _try = attempt;
            }
            if (!await LoopAfresh(client, token).ConfigureAwait(false))
            {
                // Not the stage's any more, as in CheckPhd: it is not stopped as the stage ends.
                lock (_gate) _started = false;
                throw new DriftStopException(DriftNote.PhdNotCalibrated, "");
            }
            PhdException why;
            var finding = true;
            try
            {
                await FindStar(client, token).ConfigureAwait(false);
                finding = false;
                Enter(DriftPhase.Settling);
                await client.GuideAsync(
                    settings.SettlePixels, settings.SettleSeconds, settings.SettleTimeoutSeconds, token)
                    .ConfigureAwait(false);
                return;
            }
            // With no star at all on the first try the stage ends. Once PHD2 has had one, none found is a try failed.
            catch (PhdException e) when (e.Failure is PhdFailure.NotSettled or PhdFailure.GuidingStopped
                                         || (finding && attempt > 1
                                             && e.Failure is null or PhdFailure.NoStar
                                             && !client.Closed.IsCompleted))
            {
                why = e;
            }
            var state = "";
            // PHD2 that had begun to guide guides on when it has not settled. One that does not was stopped there,
            // whether or not it has said so, and in whatever language: the order it says things in is not relied on.
            // One that had not begun may be in any state without a stop, as when it lost the star first.
            if (why is { Failure: PhdFailure.NotSettled, GuidingBegan: true }
                && await StateOrNull(client, token).ConfigureAwait(false) is
                    ("Stopped" or "Looping" or "Selected" or "Paused") and var ended)
            {
                why = new PhdException(why.Message, why.Code, why.Unnamed, PhdFailure.GuidingStopped)
                {
                    GuidingBegan = true
                };
                state = $": PHD2's state is {ended}";
            }
            // Stopped here, or ended by the watch on the mount, as the try failed: that is what ends the stage.
            token.ThrowIfCancellationRequested();
            var which = $"try {attempt} of {_options.SettleAttempts}";
            if (why.Failure == PhdFailure.GuidingStopped)
            {
                Log($"Drift {_stage}: guiding was stopped in PHD2 on {which}{state}");
                throw why;
            }
            var more = attempt < _options.SettleAttempts;
            Log($"Drift {_stage}: settling on a star, {which} failed: {why.Unnamed}; "
                + (more ? "finding a star again" : "no more tries"));
            if (!more) throw WithReason(why);
        }
    }

    // A settle that failed, with why PHD2 last lost the star after it: the settle's own error says only that the time
    // ran out.
    private PhdException WithReason(PhdException why)
    {
        string? lost;
        lock (_gate) lost = _lostWhy;
        return why.Failure == PhdFailure.NotSettled && lost is not null
            ? new PhdException($"{why.Message}; {lost}", why.Code, $"{why.Unnamed}; {lost}", why.Failure)
            {
                GuidingBegan = why.GuidingBegan
            }
            : why;
    }

    // PHD2's state, or null when it cannot be read. After a settle that failed, the failure then stands as it is.
    private static async Task<string?> StateOrNull(IPhdGuide client, CancellationToken token)
    {
        try
        {
            return await client.GetAppStateAsync(token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Logged.
            return null;
        }
    }

    // Has PHD2 loop, and waits for a picture it began after it was asked. PHD2 finds a star in the last picture it
    // took, so nothing asks it for one without this first: the picture may be from before the slew.
    // Fresh is the second picture reported after PHD2 answered. The first may have been under way when it was asked,
    // and any reported before the answer were. A PHD2 known to be stopped would give a fresh one first, but none is
    // known to be: it answers a stop before its last picture has ended, and it may have been set looping by hand
    // during the slew. The cost of never guessing is one exposure.
    // PHD2 may refuse to loop when it loops already. A refusal by one that said just before that it was looping, or had
    // a star selected, is taken for that, and fresh is the second picture reported after the refusal. It may have been
    // ending a stop instead, and then takes no second one: it is asked once more, and what fails then ends the stage.
    // The state is the one from before the request: read after a refusal, it could be that of a stop just ended.
    // False, with nothing asked of it, when PHD2 is calibrating, which looping would break off.
    private async Task<bool> LoopAfresh(IPhdGuide client, CancellationToken token)
    {
        for (var again = false; ; again = true)
        {
            await ReadExposure(client, token).ConfigureAwait(false);
            var state = await StateOrNull(client, token).ConfigureAwait(false);
            if (state == "Calibrating") return false;
            // Listened for from before PHD2 is asked: a picture may be reported before its answer has been taken in.
            using var pictures = new Pictures(client);
            int loop;
            try
            {
                loop = await client.LoopAsync(token).ConfigureAwait(false);
            }
            // With a code it is PHD2's own answer, and not a connection that closed or an answer that never came.
            catch (PhdException e) when (!again && e.Code is not null && state is "Looping" or "Selected")
            {
                Log($"Drift {_stage}: PHD2 refused to loop, its state was {state}: it is taken to be looping already");
                if (await LoopsAlready(client, token).ConfigureAwait(false)) return true;
                Log($"Drift {_stage}: PHD2 was not looping after all: it is asked to loop once more");
                continue;
            }
            await Take(client, pictures.Of(loop, 2), "a picture begun after PHD2 was asked to loop",
                "after it was asked to loop", token).ConfigureAwait(false);
            return true;
        }
    }

    // Waits for a fresh picture of a PHD2 that refused to loop. False when none comes.
    private async Task<bool> LoopsAlready(IPhdGuide client, CancellationToken token)
    {
        using var pictures = new Pictures(client);
        try
        {
            await Take(client, pictures.Of(null, 2), "a picture begun after PHD2 was found looping",
                "after it was found looping", token).ConfigureAwait(false);
            return true;
        }
        catch (PhdException e) when (e.Failure == PhdFailure.NoPicture)
        {
            // Logged.
            return false;
        }
    }

    // Waits for the next picture of a PHD2 that is looping. One is enough: it was begun while PHD2 looped.
    private async Task NextPicture(IPhdGuide client, CancellationToken token)
    {
        using var pictures = new Pictures(client);
        await ReadExposure(client, token).ConfigureAwait(false);
        await Take(client, pictures.Of(null, 1), "the next picture to find a star in", "while a star was looked for",
            token).ConfigureAwait(false);
    }

    // The pictures PHD2 reports, from when this is made until it is let go of.
    private sealed class Pictures : IDisposable
    {
        private readonly IPhdGuide _guide;
        private readonly Lock _taking = new();
        private readonly List<PhdPicture> _taken = [];
        private readonly TaskCompletionSource<PhdPicture> _wanted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Which picture is wanted, once that is known: the first, the second and so on, of one loop or of any.
        private (int? Loop, int Count)? _which;

        public Pictures(IPhdGuide guide)
        {
            _guide = guide;
            guide.Picture += Took;
        }

        // Ends with the picture of that number, from 1, among those of a loop or of any. It may have come already.
        // Asked once.
        public Task<PhdPicture> Of(int? loop, int count)
        {
            lock (_taking)
            {
                _which = (loop, count);
                Look();
            }
            return _wanted.Task;
        }

        public void Dispose() => _guide.Picture -= Took;

        private void Took(PhdPicture picture)
        {
            lock (_taking)
            {
                _taken.Add(picture);
                Look();
            }
        }

        // Called with _taking held.
        private void Look()
        {
            if (_which is not { } which) return;
            var picture = _taken.Where(p => which.Loop is not { } loop || p.Loop == loop)
                .ElementAtOrDefault(which.Count - 1);
            if (picture is not null) _wanted.TrySetResult(picture);
        }
    }

    // Waits for a picture, for as long as PHD2's exposure makes reasonable. Stop ends the wait, and so does the
    // connection closing.
    private async Task Take(
        IPhdGuide client, Task<PhdPicture> wanted, string what, string when, CancellationToken token)
    {
        // The exposure was asked for last, and that is not what fails if this does.
        (client as LoggedPhdGuide)?.WaitsFor("a picture");
        TimeSpan exposure;
        lock (_gate) exposure = _exposure ?? _options.UnknownExposure;
        var limit = exposure * _options.PictureExposures + _options.PictureMargin;
        var begun = _time.GetTimestamp();
        var wait = Task.WhenAny(wanted, client.Closed).WaitAsync(limit, _time, token);
        // Said once the limit runs.
        Log($"Drift {_stage}: waiting for {what}, {LoggedPhdGuide.Seconds(limit)} at most");
        try
        {
            await wait.ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            var none = $"PHD2 took no new picture in {LoggedPhdGuide.Seconds(limit)} {when}";
            Log($"Drift {_stage}: {none}");
            throw new PhdException(none, failure: PhdFailure.NoPicture);
        }
        if (!wanted.IsCompletedSuccessfully) throw new PhdException("The connection to PHD2 has closed");
        var picture = await wanted.ConfigureAwait(false);
        Log($"Drift {_stage}: the picture came after {LoggedPhdGuide.Seconds(_time.GetElapsedTime(begun))}, "
            + (picture.Frame is { } frame ? $"frame {frame}" : "with no frame number"));
    }

    // After LoopAfresh, so that the first look is in a new picture.
    private async Task FindStar(IPhdGuide client, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _ = await client.FindStarAsync(token).ConfigureAwait(false);
                return;
            }
            catch (PhdException) when (attempt < _options.FindStarAttempts)
            {
                // None may show in one picture, through a cloud say, and one in the next. To look in the same one
                // again would find no more.
            }
            await NextPicture(client, token).ConfigureAwait(false);
        }
    }

    // Measures, reports, and goes round again for as long as the stage is not done.
    private async Task MeasureUntilDone(DriftStage stage, DriftSettings settings, DriftTarget star, CancellationToken token)
    {
        while (true)
        {
            TaskCompletionSource measured;
            var here = _mount.Info();
            lock (_gate)
            {
                measured = _measured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Enter(DriftPhase.Measuring, DriftNote.None);
                _samples.Clear();
                _baseline ??= here;
                _lastFrame = _time.GetTimestamp();
                (_start, _fit) = (null, null);
            }
            await using (token.Register(() => measured.TrySetCanceled(token)))
                await measured.Task.ConfigureAwait(false);
            var (done, reference) = Report(stage, settings, star);
            if (reference) Offer(stage, star);
            if (done) return;
            // Made with the phase in Report, so that a press the moment it shows Adjusting is not lost.
            TaskCompletionSource again;
            lock (_gate) again = _again!;
            await using (token.Register(() => again.TrySetCanceled(token)))
                await again.Task.ConfigureAwait(false);
            Log($"Drift {stage}: measuring again after the knob was turned");
            bool fresh;
            lock (_gate) (fresh, _fresh) = (_fresh, false);
            // The sky has moved on: from far enough, or to where the star shows too little, a fresh star is slewed to first.
            var slew = fresh || Carried(star) > _options.StaleStarDegrees;
            if (slew)
            {
                Enter(DriftPhase.Preparing);
                if (Prepare(stage, settings) is not { } plan) return;
                if (await PointAt(stage, settings, plan, DriftNote.TargetMoved, token).ConfigureAwait(false) is not { } there) return;
                star = there;
            }
            // PHD2 may have been set calibrating while the knob was turned.
            else if (!await CheckHeld(token).ConfigureAwait(false)) return;
            // Turning a knob throws the star out of PHD2's box, so it is found afresh. With no slew before it, which
            // would have seen to the connection, one that has gone is waited for first.
            await Acquire(settings, token, regain: !slew).ConfigureAwait(false);
        }
    }

    // The star's hour angle in the middle of the run, hours.
    private static double Middle(DriftMountInfo info, DriftTarget star, DriftFit fit) =>
        Between(info.SiderealHours - fit.SpanMinutes / 2 / 60 * 1.0027379 - star.RightAscensionHours);

    // A stage's drift goes to whoever keeps the pointing model, when it is good enough to compare with (spec section 6.5):
    // taken after the last adjustment, because each adjustment has started a new frame.
    private void Offer(DriftStage stage, DriftTarget star)
    {
        DriftFit? fit;
        lock (_gate) fit = _fit;
        if (fit is null || fit.Count < _options.MinReferenceSamples || fit.SlopeStandardError > _options.MaxReferenceSlopeError) return;
        if (_mount.Info() is not { } info) return;
        var h = Middle(info, star, fit) * Math.PI / 12;
        ReferenceMeasured?.Invoke(new DriftReading(
            stage, h, star.DeclinationDegrees, fit.SlopeArcsecondsPerMinute, fit.SlopeStandardError,
            DriftRefraction.DeclinationRateArcsecondsPerMinute(info.LatitudeDegrees, h, star.DeclinationDegrees)));
    }

    // Whether the stage is done, and whether its drift is as near as this way of measuring gets, for the pointing model.
    private (bool Done, bool Reference) Report(DriftStage stage, DriftSettings settings, DriftTarget star)
    {
        DriftFit? fit;
        lock (_gate)
        {
            Enter(DriftPhase.Reporting);
            fit = DriftFit.Of(_samples);
        }
        if (fit is null) throw new DriftStopException(DriftNote.TooFewSamples, "");
        if (_mount.Info() is not { } info) throw new DriftStopException(DriftNote.NoMount, "");
        var altitude = stage == DriftStage.Altitude;
        var hours = Middle(info, star, fit);
        var shows = PolarError.Shows(altitude, hours);
        // The error with its sign, at this measurement's own hour angle: the figure shown is its size, and the advice
        // compares it with the last one's. Slopes are not compared, for a star further round the sky drifts at another
        // rate under the same error.
        var reading = PolarError.Signed(fit, altitude, hours);
        var error = Math.Abs(reading.Arcminutes);
        // A line through scatter with no trend says little, but a mount that is aligned has none: it counts as under a
        // limit when even a slope as steep as the noise allows would be.
        var upper = PolarError.FromDrift(Math.Abs(fit.SlopeArcsecondsPerMinute) + 2 * fit.SlopeStandardError, shows);
        // Refraction drifts the altitude star too, and which way depends on the camera.
        var refraction = altitude
            ? PolarError.FromDrift(
                DriftRefraction.DeclinationRateArcsecondsPerMinute(
                    info.LatitudeDegrees, hours * Math.PI / 12, star.DeclinationDegrees), shows)
            : 0;
        bool Under(double limit, double against) =>
            error + against < limit && (!fit.Noisy || upper + against < limit);
        // The star is taken where it shows at least half of the error, but the sky carries it on while knobs are turned:
        // once it shows less, what is left of the other error is magnified into this figure. It is then no ground for
        // turning a knob, nor a reference for the pointing model, and the next measurement is of a fresh star. When the
        // stage is done is not changed by it: a figure under the target ends the stage as it did.
        var hidden = shows < PolarError.LeastShown;
        var done = Under(settings.TargetAccuracyArcminutes, refraction);
        var reference = !hidden && Under(Math.Max(settings.TargetAccuracyArcminutes, refraction), 0);
        // Under the target by itself, refraction counted, but not by what the noise could hide: it is the noise that
        // keeps the stage from being done, and the card, which has it measured again, says so.
        var held = !done && error + refraction < settings.TargetAccuracyArcminutes;
        var latitude = Math.Cos(info.LatitudeDegrees * Math.PI / 180);
        NudgeAdvice? advice;
        lock (_gate)
        {
            // Failed while it was worked out: nothing of it is published.
            if (Phase == DriftPhase.Failed) throw new OperationCanceledException();
            advice = hidden ? null : _previous is { } before ? PolarError.Compare(before, reading) : null;
            // A figure not to be trusted is not what the next one is compared with either: the last good one stays.
            (_fit, _error, _last, _advice, _previous) = (fit, error, null, advice, hidden ? _previous : reading);
            _fresh = hidden;
            _refraction = altitude ? refraction : null;
            _baseTurn = !altitude && latitude > 0.05 ? error / latitude : null;
            _note = hidden ? DriftNote.StarShowsTooLittle
                : fit.Noisy && (!reference || held) ? DriftNote.Noisy
                : error > PolarError.LargeArcminutes ? DriftNote.LargeError : DriftNote.None;
            Phase = done ? DriftPhase.Done : DriftPhase.Adjusting;
            if (!done) _again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Set(stage, new DriftStageState(done ? DriftStatus.Done : DriftStatus.Adjusting, error));
        }
        Log(FormattableString.Invariant(
            $"Drift {stage}: {fit.Count} samples over {fit.SpanMinutes:0.0} min, slope {fit.SlopeArcsecondsPerMinute:0.000} arcsec/min, R2 {fit.RSquared:0.00}, hour angle {hours:0.00} h, error {error:0.0} arcmin")
            + (altitude ? FormattableString.Invariant($", refraction up to {refraction:0.0} arcmin") : "")
            + (advice is { } a ? $", {a}" : "") + (done ? ", done" : "")
            + (hidden ? FormattableString.Invariant($", the star shows only {shows:0.00} of the error: not to be acted on") : ""));
        return (done, reference);
    }

    // ---- Watching the mount ------------------------------------------------------------------------------

    private void Watch()
    {
        lock (_gate)
            _watch ??= _time.CreateTimer(_ => Check(), null, _options.MountCheck, _options.MountCheck);
    }

    // The mount may be moved by anything while a stage runs: what is measured would then be of somewhere else.
    private void Check()
    {
        var info = _mount.Info();
        CancellationTokenSource? cts;
        DriftNote? problem = null;
        lock (_gate)
        {
            if (_stopping || _disposed || Phase is not (DriftPhase.Acquiring or DriftPhase.Settling or DriftPhase.Measuring
                    or DriftPhase.Reporting or DriftPhase.Adjusting or DriftPhase.Paused))
                return;
            if (info is null) problem = DriftNote.NoMount;
            else if (!info.Tracking || info.Slewing || (_baseline is { } was && Changed(was, info)))
                problem = DriftNote.MountChanged;
            else if (Phase == DriftPhase.Measuring && _time.GetElapsedTime(_lastFrame) > _options.NoFramesLimit)
                Pause(DriftNote.NoFrames);
            cts = _cts;
            if (problem == DriftNote.MountChanged)
                Log($"Drift {_stage}: the mount changed: it is at {Describe(info)}, and was at {Describe(_baseline)}");
            // Nothing was left to do in the stage, and the mount is wanted elsewhere: that ends it as Stop would.
            if (problem == DriftNote.MountChanged && AsNearAsCanBeMeasured()) _stopping = true;
            else if (problem is { } found) Fail(found, null);
        }
        if (problem is not null) cts?.Cancel();
    }

    private bool Changed(DriftMountInfo was, DriftMountInfo now)
    {
        if (was.Side != PierSide.Unknown && now.Side != PierSide.Unknown && was.Side != now.Side) return true;
        if (was.Pointing is not { } from || now.Pointing is not { } to) return false;
        var east = Between(to.RightAscensionHours - from.RightAscensionHours) * 15
                   * Math.Cos(from.DeclinationDegrees * Math.PI / 180);
        var north = to.DeclinationDegrees - from.DeclinationDegrees;
        return Math.Sqrt(east * east + north * north) > _options.MovedDegrees;
    }

    // ---- The note of what is owed ------------------------------------------------------------------------

    private string? ReadNote()
    {
        try
        {
            return _noted?.Read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Drift: the note of PHD2's guide mode could not be read: {e.Message}");
            return null;
        }
    }

    private void Owe(string? mode)
    {
        lock (_gate) _owed = mode;
        try
        {
            _noted?.Write(mode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Drift: the note of PHD2's guide mode could not be written: {e.Message}");
        }
    }

    // Puts PHD2 back as it was, whatever ended the stage.
    private async Task Finish()
    {
        IPhdGuide? client;
        string? saved;
        bool started;
        CancellationTokenSource? cts;
        Task? recovering;
        lock (_gate)
        {
            // Only what the stage did is undone: a PHD2 it never set looping is not stopped, and a guide mode it never
            // turned off is not set. One stopped at the slew question may have been guiding for its owner.
            (client, saved, started) = (_client, _modeOff ? _saved : null, _started);
            (cts, recovering) = (_cts, _recovering);
            _finishing = true;
            _lostTimer?.Dispose();
            _lostTimer = null;
            _watch?.Dispose();
            _watch = null;
        }
        // A stage that ends by itself, done or failed, has cancelled nothing, and a reconnection under way would go on:
        // it would turn the guide mode off again and set PHD2 guiding after both were put back here, with nothing left
        // noted as owed. So it is ended, and waited for, first. It ends at once; the limit is for one that does not.
        cts?.Cancel();
        if (recovering is not null)
            await Task.WhenAny(recovering, Task.Delay(_options.RestoreTimeout)).ConfigureAwait(false);
        if (client is not null)
        {
            var again = client.Closed.IsCompleted && saved is not null;
            if (again)
            {
                // The one that closed is let go of, whether or not another can be had.
                client.Notice -= Noticed;
                client.Sample -= Sampled;
                client.Dispose();
                using var reconnecting = new CancellationTokenSource(_options.RestoreTimeout);
                client = await Reconnect(reconnecting.Token).ConfigureAwait(false);
            }
            if (client is not null)
            {
                // The mode first: a PHD2 slow to stop must not leave declination unguided.
                if (saved is not null)
                {
                    using var restoring = new CancellationTokenSource(_options.RestoreTimeout);
                    try
                    {
                        await client.SetDecGuideModeAsync(saved, restoring.Token).ConfigureAwait(false);
                        Owe(null);
                        Log($"Drift: PHD2's declination guide mode put back to {saved}");
                    }
                    catch (Exception e) when (e is PhdException or OperationCanceledException)
                    {
                        Log($"Drift: PHD2's declination guide mode could not be put back to {saved}: {e.Message}");
                    }
                }
                try
                {
                    // It may be being calibrated: by hand while the stage waited, or after it was started again.
                    if (started && await MayBeStopped(client).ConfigureAwait(false))
                    {
                        using var stopping = new CancellationTokenSource(_options.RestoreTimeout);
                        await client.StopCaptureAsync(stopping.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception e) when (e is PhdException or OperationCanceledException)
                {
                    // It was not guiding, or has gone.
                }
                client.Notice -= Noticed;
                client.Sample -= Sampled;
                client.Dispose();
            }
        }
        lock (_gate)
        {
            (_client, _saved) = (null, null);
            _link = DriftPhdLink.Off;
            if (Phase is not (DriftPhase.Done or DriftPhase.Failed))
            {
                // Asked while the phase, the note and the figure still stand.
                var near = AsNearAsCanBeMeasured();
                Phase = DriftPhase.Idle;
                _note = DriftNote.None;
                Retire();
                if (_stage is { } stage && !StageState(stage).Finished)
                    Set(stage, new DriftStageState(
                        near ? DriftStatus.AsNear : DriftStatus.NotStarted, StageState(stage).ErrorArcminutes));
                Log($"Drift {_stage}: stopped"
                    + (near
                        ? FormattableString.Invariant($" as near as can be measured, error {_last:0.0} arcmin")
                        : ""));
            }
            else if (Phase == DriftPhase.Failed && _stage is { } failed)
                Set(failed, new DriftStageState(DriftStatus.NotStarted, StageState(failed).ErrorArcminutes));
        }
        // Outside the lock: the listener may take its own.
        Ended?.Invoke();
    }

    // A fresh connection to put PHD2 back through, or null if it cannot be had in time.
    private async Task<IPhdGuide?> Reconnect(CancellationToken token)
    {
        try
        {
            return await Connect(_running, $"Drift {_stage}", token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Logged. Whatever it was, the mode stays owed, and the rest of the stage's end is still to be done.
            return null;
        }
    }

    // PHD2 has no calibration to guide by, or is making one: nothing that starts or stops its exposures or its guiding
    // is asked of it then.
    private static bool BeforeCalibration(bool calibrated, string state) => !calibrated || state == "Calibrating";

    // The look as the stage ends. PHD2 was guiding for the stage, and is stopped unless it is calibrating or has no
    // calibration. One without its camera or mount cannot be calibrating, and may be looping still. One that does not
    // say, or not in time, is stopped too.
    private async Task<bool> MayBeStopped(IPhdGuide client)
    {
        using var limit = new CancellationTokenSource(_options.CalibrationAnswer, _time);
        try
        {
            var seen = await Look(client, limit.Token).ConfigureAwait(false);
            return !seen.Connected || seen.Ready;
        }
        catch (Exception e) when (e is PhdException or OperationCanceledException)
        {
            // Logged.
            return true;
        }
    }

    // ---- What PHD2 says ----------------------------------------------------------------------------------

    private void Sampled(PhdSample sample)
    {
        lock (_gate)
        {
            // Come late, from a connection the stage let go of as it ended: the link stays off.
            if (_client is null) return;
            _lostTimer?.Dispose();
            _lostTimer = null;
            _link = DriftPhdLink.Guiding;
            _lastFrame = _time.GetTimestamp();
            if (Phase == DriftPhase.Paused && _note is DriftNote.StarLost or DriftNote.GuidingStopped or DriftNote.NoFrames)
                Resume();
            if (Phase != DriftPhase.Measuring) return;
            var at = double.IsNaN(sample.Timestamp) ? _time.GetTimestamp() / (double)_time.TimestampFrequency : sample.Timestamp;
            _start ??= at;
            var seconds = at - _start.Value;
            _samples.Add(new DriftSample(seconds, sample.DecPixels * _scale));
            (_latest, _unsaid) = (sample, _unsaid + 1);
            if (_time.GetElapsedTime(_saidAt, _lastFrame) >= BetweenFrameLines)
            {
                LogFrames("measuring");
                (_unsaid, _saidAt) = (0, _lastFrame);
            }
            if (seconds >= _goalSeconds) _measured?.TrySetResult();
        }
    }

    private void Noticed(PhdEvent notice)
    {
        lock (_gate)
        {
            // As in Sampled.
            if (_client is null) return;
            switch (notice.Kind)
            {
                case PhdEventKind.StarLost or PhdEventKind.LockPositionLost:
                    _link = DriftPhdLink.StarLost;
                    // In the first try's search it is still the star of before, lost as the knob was turned.
                    if ((Phase == DriftPhase.Settling || (Phase == DriftPhase.Acquiring && _try > 1))
                        && !string.IsNullOrWhiteSpace(notice.Message))
                        _lostWhy = notice.Message.Trim();
                    if (Phase == DriftPhase.Measuring && _lostTimer is null)
                        _lostTimer = _time.CreateTimer(_ => StarLostFor(), null, _options.StarLostLimit, Timeout.InfiniteTimeSpan);
                    break;
                case PhdEventKind.GuidingStopped:
                    _link = DriftPhdLink.Connected;
                    // Stopped by hand, not by the end of the stage.
                    if (!_stopping && Phase == DriftPhase.Measuring) Pause(DriftNote.GuidingStopped);
                    break;
                case PhdEventKind.AppState:
                    _link = notice.Message switch
                    {
                        "Guiding" => DriftPhdLink.Guiding,
                        "LostLock" => DriftPhdLink.StarLost,
                        _ => DriftPhdLink.Connected
                    };
                    break;
                case PhdEventKind.Alert:
                    _alert = notice.Message;
                    break;
            }
        }
    }

    private void StarLostFor()
    {
        lock (_gate)
        {
            _lostTimer?.Dispose();
            _lostTimer = null;
            if (_link == DriftPhdLink.StarLost && Phase == DriftPhase.Measuring)
                Pause(DriftNote.StarLost);
        }
    }

    // Called with _gate held.
    private void Pause(DriftNote why)
    {
        (_resumeTo, _resumeNote) = (Phase, Phase == DriftPhase.Adjusting ? _note : DriftNote.None);
        (Phase, _note) = (DriftPhase.Paused, why);
        Log($"Drift {_stage}: paused, {why}");
    }

    // Called with _gate held: the star is back, or guiding was started again.
    private void Resume()
    {
        _note = _resumeNote;
        _lastFrame = _time.GetTimestamp();
        if (_resumeTo == DriftPhase.Measuring)
        {
            // The gap would bend the line, so the measurement starts again.
            _samples.Clear();
            (_start, _fit) = (null, null);
        }
        Phase = _resumeTo;
        Log($"Drift {_stage}: resumed");
    }

    // The connection to PHD2 closed. If it is the one in use and the stage was measuring, waiting for the knob, or
    // paused for the star, the guiding or the frames, wait, reconnect, and carry on.
    private void Lost(IPhdGuide gone)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_client, gone) || _stopping || _disposed || _cts is null) return;
            // Told late, PHD2 may be back by now, and waited for on another connection.
            if (!_uncalibrated) _link = DriftPhdLink.Off;
            if (Phase == DriftPhase.Paused)
            {
                // Paused for this one's loss already, by a stage that found it gone on its way to measure again: the
                // reconnection is under way.
                if (_note is DriftNote.ConnectionLost or DriftNote.NoCalibration) return;
                // Paused already, for something PHD2 said before it went: "start it again" can no longer be done there,
                // so the pause becomes one for the connection, and where to go on from is kept.
                Log($"Drift {_stage}: paused, {DriftNote.ConnectionLost}");
                _note = DriftNote.ConnectionLost;
            }
            else if (Phase is DriftPhase.Measuring or DriftPhase.Adjusting) Pause(DriftNote.ConnectionLost);
            else return;
            BeginRecovery(gone);
        }
    }

    // Called with _gate held, while a stage runs: begins the reconnection in place of a connection that has gone.
    private void BeginRecovery(IPhdGuide gone)
    {
        // It belongs to the wait it was begun for: the stage ends it alone when it goes on to a slew.
        _recoveryEnd = CancellationTokenSource.CreateLinkedTokenSource(_cts!.Token);
        var token = _recoveryEnd.Token;
        _recovering = Task.Run(() => Recover(gone, token), CancellationToken.None);
    }

    // Called with _gate held, by a stage about to find its star again where it stands that finds the connection to
    // PHD2 gone: the reconnection it is to wait for, with the stage shown as paused for the lost connection.
    // A loss while the knob is turned pauses the stage there, and Measure again is not taken until PHD2 is back. The
    // stage comes here with the connection gone all the same, by one of three ways. Measure again was taken in the
    // instant before the loss was found: the loss then began a reconnection, and paused a stage that was already on
    // its way. Or the connection dropped after the last sample of a measurement and before its report: the
    // reconnection was begun, and the pause was written over by the report. Or it dropped while the report was worked
    // out, when a loss is not taken up: no reconnection was begun, and one is begun here.
    private Task Reconnecting(IPhdGuide gone)
    {
        // Ended meanwhile, by Stop or by the watch on the mount: nothing more is begun.
        if (_stopping || Phase == DriftPhase.Failed) throw new OperationCanceledException();
        if (!_uncalibrated) _link = DriftPhdLink.Off;
        // In the first of the three ways the loss has paused the stage already. Either way it goes on, when PHD2 is
        // back, as a stage waiting for the knob whose button has been pressed: it comes here again.
        if (Phase != DriftPhase.Paused)
            Pause(_uncalibrated ? DriftNote.NoCalibration : DriftNote.ConnectionLost);
        if (_recovering is not { IsCompleted: false }) BeginRecovery(gone);
        return _recovering!;
    }

    // Ends the reconnection under way, if there is one, and waits until it is over: from then on it asks nothing more
    // of PHD2. It ends at once, in the call it is at or between two; the stage's own end ends the wait for one that
    // does not.
    private async Task EndRecovery(CancellationToken token)
    {
        Task? recovering;
        CancellationTokenSource? end;
        lock (_gate) (recovering, end) = (_recovering, _recoveryEnd);
        if (recovering is null || end is null) return;
        end.Cancel();
        await recovering.WaitAsync(token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        token.ThrowIfCancellationRequested();
    }

    private async Task Recover(IPhdGuide gone, CancellationToken token)
    {
        var wait = _options.ReconnectDelay;
        var lost = _time.GetTimestamp();
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                await Task.Delay(wait, _time, token).ConfigureAwait(false);
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, _options.ReconnectLongest.Ticks));
                LoggedPhdGuide? client = null;
                var waiting = false;
                var begun = _time.GetTimestamp();
                Log($"Drift {_stage}: reconnection try {attempt}");
                try
                {
                    client = await Connect(_running, $"Drift {_stage}", token).ConfigureAwait(false);
                    var seen = await Look(client, token).ConfigureAwait(false);
                    // Still a PHD2 that is not back.
                    if (!seen.Connected) throw new PhdException("PHD2 is not connected to its camera and mount");
                    var state = seen.State;
                    if (!seen.Ready)
                    {
                        waiting = true;
                        state = await Calibrated(client, gone, seen.Calibrated, state, token).ConfigureAwait(false);
                        waiting = false;
                    }
                    // Whoever restarted PHD2 may have left it anywhere, another profile's pixel scale too: ask again
                    // and guide on.
                    var scale = await client.GetPixelScaleAsync(token).ConfigureAwait(false);
                    await client.SetDecGuideModeAsync("Off", token).ConfigureAwait(false);
                    if (state != "Guiding")
                    {
                        // The next try waits for the calibration, as this one would have, had it begun sooner.
                        if (!await LoopAfresh(client, token).ConfigureAwait(false))
                            throw new PhdException("PHD2 has begun to calibrate");
                        await FindStar(client, token).ConfigureAwait(false);
                        await client.GuideAsync(
                            _running.SettlePixels, _running.SettleSeconds, _running.SettleTimeoutSeconds, token)
                            .ConfigureAwait(false);
                    }
                    lock (_gate)
                    {
                        // Taken up only by a stage that still wants it, and in one step with the look: a stage that
                        // has failed or is putting PHD2 back would leave it listening, never closed, and the next run
                        // would count each frame twice.
                        if (!Wanted(gone, token))
                        {
                            Log($"Drift {_stage}: reconnection try {attempt} is no longer wanted");
                            return;
                        }
                        Log($"Drift {_stage}: reconnection try {attempt} got through after "
                            + $"{LoggedPhdGuide.Seconds(_time.GetElapsedTime(begun))}, "
                            + $"{LoggedPhdGuide.Seconds(_time.GetElapsedTime(lost))} after the connection was lost");
                        gone.Dispose();
                        // What was said of the star came through the connection that went. The count of a star lost
                        // then is ended, where only a frame ended it: one lost again before the first frame comes
                        // through this connection has the whole of the time allowed, not what was left of the last.
                        _lostTimer?.Dispose();
                        _lostTimer = null;
                        Attach(client);
                        client = null; // the one in use now
                        _scale = scale;
                        _link = DriftPhdLink.Guiding;
                        if (Phase == DriftPhase.Paused && _note == DriftNote.ConnectionLost) Resume();
                    }
                    return;
                }
                catch (PhdException e)
                {
                    // Still gone, or not yet ready: try again, after longer.
                    Log($"Drift {_stage}: reconnection try {attempt} failed at {client?.LastStep ?? "connect"} after "
                        + $"{LoggedPhdGuide.Seconds(_time.GetElapsedTime(begun))}: {LoggedPhdGuide.Reason(e)}");
                    // PHD2 was back, and has gone again as its calibration was waited for: this is another loss.
                    // One that is there still, and did not answer, is asked again after longer.
                    if (waiting && client is { Closed.IsCompleted: true })
                        (attempt, wait, lost) = (0, _options.ReconnectDelay, _time.GetTimestamp());
                }
                finally
                {
                    // A try that got no further is closed: left open, it would go on being listened to.
                    client?.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (Unwanted(gone, token))
        {
            // Stopped while waiting.
            Log($"Drift {_stage}: the reconnection was given up");
        }
        catch (Exception e)
        {
            Log($"Drift {_stage}: reconnecting has ended, with no more tries: {LoggedPhdGuide.Reason(e)}");
            CancellationTokenSource? cts = null;
            lock (_gate)
            {
                // A stage paused for it would wait for ever. One that has gone on to a slew connects again itself.
                if (Phase == DriftPhase.Paused && Wanted(gone, token))
                {
                    Unexpected(e, "while reconnecting to PHD2");
                    cts = _cts;
                }
            }
            cts?.Cancel();
            throw;
        }
    }

    // Called with _gate held: the stage still waits for a connection in place of the one that has gone.
    private bool Wanted(IPhdGuide gone, CancellationToken token) =>
        !(_stopping || _disposed || _finishing || Phase == DriftPhase.Failed || token.IsCancellationRequested)
        && ReferenceEquals(_client, gone);

    private bool Unwanted(IPhdGuide gone, CancellationToken token)
    {
        lock (_gate) return !Wanted(gone, token);
    }

    // Waits, on the connection it has, for a PHD2 that came back without a calibration to be given one, and gives the
    // state PHD2 is in then. GS.Mounts never has PHD2 calibrate, and guiding would: so PHD2 is asked nothing meanwhile
    // that starts or stops its exposures or its guiding. The stage's end asks after its calibration again
    // before it stops it.
    private async Task<string> Calibrated(
        LoggedPhdGuide client, IPhdGuide gone, bool calibrated, string state, CancellationToken token)
    {
        string? mode;
        lock (_gate)
        {
            if (!Wanted(gone, token)) throw new OperationCanceledException();
            (_uncalibrated, _link) = (true, DriftPhdLink.Connected);
            if (Phase == DriftPhase.Paused) _note = DriftNote.NoCalibration;
            mode = _saved;
        }
        var begun = _time.GetTimestamp();
        Log($"Drift {_stage}: PHD2 is back {(calibrated ? "with a" : "without a")} calibration, its state is {state}: "
            + "it is neither looped nor guided until it is calibrated");
        try
        {
            // With declination guiding off a calibration may leave declination out. The mode stays noted as owed.
            try
            {
                if (mode is not null) await client.SetDecGuideModeAsync(mode, token).ConfigureAwait(false);
            }
            catch (PhdException)
            {
                // Logged. One that refused it can be calibrated all the same. One that has gone fails the first look.
            }
            while (BeforeCalibration(calibrated, state))
            {
                // Asked at once when the connection closes: the call then fails, and with it this try.
                await Task.WhenAny(Task.Delay(_options.CalibrationCheck, _time, token), client.Closed)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var was = (calibrated, state == "Calibrating");
                (calibrated, state) = await client.LookAtCalibration(token).ConfigureAwait(false);
                if (was != (calibrated, state == "Calibrating"))
                    Log($"Drift {_stage}: PHD2 {(calibrated ? "is calibrated" : "has no calibration")}, "
                        + $"its state is {state}");
            }
            Log($"Drift {_stage}: PHD2 was calibrated after "
                + $"{LoggedPhdGuide.Seconds(_time.GetElapsedTime(begun))}: the stage goes on");
            return state;
        }
        finally
        {
            // From here it is a reconnection like any other, under way still or to be begun again.
            lock (_gate)
                if (ReferenceEquals(_client, gone))
                {
                    (_uncalibrated, _link) = (false, DriftPhdLink.Off);
                    if (Phase == DriftPhase.Paused && _note == DriftNote.NoCalibration)
                        _note = DriftNote.ConnectionLost;
                }
        }
    }

    // How long PHD2 exposes, which a picture is waited for by. Asked before each wait, for PHD2's automatic exposure
    // goes up when the star is lost. When PHD2 does not say, its last answer stands, or a long exposure is reckoned
    // with if it has given none, and nothing else comes of it.
    private async Task ReadExposure(IPhdGuide client, CancellationToken token)
    {
        try
        {
            var milliseconds = await client.GetExposureAsync(token).ConfigureAwait(false);
            // An hour is longer than any PHD2 has: not a figure to wait by.
            if (milliseconds is > 0 and < 3_600_000)
                lock (_gate) _exposure = TimeSpan.FromMilliseconds(milliseconds);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Logged.
        }
    }

    // ---- Small things ------------------------------------------------------------------------------------

    private sealed class DriftStopException(DriftNote note, string message, string? unnamed = null) : Exception(message)
    {
        public DriftNote Note { get; } = note;

        // The message for the log, where it is to be another: without the name of the computer PHD2 is on.
        public string Unnamed { get; } = unnamed ?? message;
    }

    private DriftStageState StageState(DriftStage stage) => stage == DriftStage.Azimuth ? _azimuth : _altitude;

    // Called with _gate held, or before the run starts.
    private void Set(DriftStage stage, DriftStageState state)
    {
        if (stage == DriftStage.Azimuth) _azimuth = state;
        else _altitude = state;
    }

    // Called with _gate held: the error shown is no longer the present one. It is kept to be said as the last
    // measured, with no way to turn.
    private void Retire()
    {
        if (_error is { } error) _last = error;
        (_error, _advice, _refraction, _baseTurn) = (null, null, null, null);
    }

    // Called with _gate held: the stage waits for the knob with a figure that this can get no nearer, by the card's own
    // rule. There is a figure, or advice, only while it waits so. While it is paused there for PHD2, the note is of
    // that, and what was said of the figure is kept aside.
    private bool AsNearAsCanBeMeasured() => new DriftState
    {
        Note = Phase == DriftPhase.Paused ? _resumeNote : _note, Advice = _advice, ErrorArcminutes = _error,
        RefractionArcminutes = _refraction
    }.AsNearAsCanBeMeasured;

    private bool Failed(DriftNote note)
    {
        Fail(note, null);
        return false;
    }

    private T? Failed<T>(DriftNote note, string? detail = null) where T : class
    {
        Fail(note, detail);
        return null;
    }

    // An error that is not PHD2's: the card has its message, and the log its type and where it came, for the message
    // may name a computer.
    private void Unexpected(Exception e, string where) =>
        Fail(DriftNote.Unexpected, e.Message, $"{LoggedPhdGuide.Reason(e)}, {where}");

    private void Fail(DriftNote note, string? detail, string? logged = null)
    {
        logged ??= detail;
        lock (_gate)
        {
            if (Phase == DriftPhase.Failed) return;
            (Phase, _note, _detail) = (DriftPhase.Failed, note, string.IsNullOrEmpty(detail) ? null : detail);
            // Whatever ended it, and a mount that moved most of all, the last figure is not the present one, and the
            // next stage, which starts afresh, is not to be advised against it.
            Retire();
            _previous = null;
            // At once, not when PHD2 has been put back: the stage is not measuring.
            if (_stage is { } stage) Set(stage, new DriftStageState(DriftStatus.NotStarted, StageState(stage).ErrorArcminutes));
        }
        Log($"Drift {_stage}: stopped, {note}{(string.IsNullOrEmpty(logged) ? "" : ": " + logged)}");
    }

    // ---- The log -----------------------------------------------------------------------------------------

    private void LogSettings(DriftStage stage, DriftSettings s)
    {
        Log(string.Create(CultureInfo.InvariantCulture,
            $"Drift {stage}: settings: measure {s.MeasurementMinutes} min, target {s.TargetAccuracyArcminutes} arcmin, "
            + $"settle within {s.SettlePixels} px for {s.SettleSeconds} s, at most {s.SettleTimeoutSeconds} s, "
            + $"azimuth star within {s.AzimuthDecToleranceDegrees} deg of Dec 0, "
            + $"altitude star {s.AltitudeTargetDegrees} deg up on side {s.Side}, "
            + $"ask before each slew {(s.ConfirmEachSlew ? "yes" : "no")}, lead {Lead(s):0.000} h"));
        var o = _options;
        Log(string.Create(CultureInfo.InvariantCulture,
            $"Drift {stage}: limits: star lost {o.StarLostLimit.TotalSeconds} s, "
            + $"no frames {o.NoFramesLimit.TotalSeconds} s, "
            + $"{o.FindStarAttempts} tries at a star, a picture apart, "
            + $"{o.SettleAttempts} tries at settling, "
            + $"a picture within {o.PictureExposures} exposures and {o.PictureMargin.TotalSeconds} s, "
            + $"reconnect after {o.ReconnectDelay.TotalSeconds} to {o.ReconnectLongest.TotalSeconds} s, "
            + $"calibration looked for every {o.CalibrationCheck.TotalSeconds} s, "
            + $"told of within {o.CalibrationAnswer.TotalSeconds} s as a stage ends, "
            + $"put back within {o.RestoreTimeout.TotalSeconds} s, "
            + $"mount looked at every {o.MountCheck.TotalSeconds} s and moved at {o.MovedDegrees} deg, "
            + $"question stale at {o.StaleQuestionDegrees} deg, star stale at {o.StaleStarDegrees} deg, "
            + $"reference from {o.MinReferenceSamples} frames with a slope error up to {o.MaxReferenceSlopeError}"));
    }

    // Called with _gate held: the frames of the measurement so far.
    private void LogFrames(string what)
    {
        if (_samples.Count == 0)
        {
            Log($"Drift {_stage}: {what}, no frames");
            return;
        }
        var quality = LoggedPhdGuide.Quality(_latest);
        Log(string.Create(CultureInfo.InvariantCulture,
                $"Drift {_stage}: {what}, frames: {_unsaid} new, {_samples.Count} in all, "
                + $"over {_samples[^1].Seconds:0} s of {_goalSeconds:0} s; last RA {_latest.RaPixels:0.00} px, "
                + $"Dec {_latest.DecPixels:0.00} px ({_samples[^1].Arcseconds:0.00} arcsec)")
            + (DriftFit.Of(_samples) is { } fit
                ? FormattableString.Invariant($", drift so far {fit.SlopeArcsecondsPerMinute:0.000} arcsec/min")
                : "")
            + (quality.Length > 0 ? $", {quality}" : ""));
    }

    // For the log alone: a mount that cannot say ends nothing.
    private string MountNow()
    {
        try
        {
            return Describe(_mount.Info());
        }
        catch (Exception e)
        {
            return $"an unknown place ({e.GetType().Name})";
        }
    }

    private static string Describe(DriftMountInfo? info)
    {
        static string YesNo(bool? yes) => yes switch { true => "yes", false => "no", null => "not known" };
        if (info is null) return "an unknown place (no mount)";
        var at = info.Pointing is { } p
            ? FormattableString.Invariant($"RA {p.RightAscensionHours:0.0000} h, Dec {p.DeclinationDegrees:0.00}")
            : "an unknown place";
        return $"{at}, pier side {info.Side}, tracking {YesNo(info.Tracking)}, slewing {YesNo(info.Slewing)} "
               + $"(to ASCOM clients {YesNo(info.SlewingToClients)})";
    }

    private void Log(string message) => _monitor?.Log(
        MonitorDevice.Telescope, MonitorCategory.Alignment, MonitorType.Information, _slot, message, "DriftAlign");
}
