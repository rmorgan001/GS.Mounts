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
public sealed record DriftMountInfo(bool Equatorial, double LatitudeDegrees, double SiderealHours, bool Tracking);

/// <summary>What the drift alignment asks of the mount: the session's, or a stand-in for it.</summary>
public interface IDriftMount
{
    /// <summary>The mount now, or null when none is connected.</summary>
    DriftMountInfo? Info();

    /// <summary>Why a slew there would be refused now, or null.</summary>
    string? Problem(EquatorialCoordinates target);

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

    /// <summary>Tries at choosing a star, since PHD2 needs a frame first.</summary>
    public int FindStarAttempts { get; init; } = 5;

    /// <summary>Between those tries.</summary>
    public TimeSpan FindStarRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The first wait before reconnecting to PHD2; it doubles, up to <see cref="ReconnectLongest"/>.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between tries at reconnecting.</summary>
    public TimeSpan ReconnectLongest { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long putting PHD2 back as it was may take when the server closes.</summary>
    public TimeSpan RestoreTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>A finished stage is a reference for the pointing model only with at least this many guide steps (spec section 6.5).</summary>
    public int MinReferenceSamples { get; init; } = 20;

    /// <summary>And only with a slope standard error no larger than this, arcseconds a minute (about 1 arcminute of polar error).</summary>
    public double MaxReferenceSlopeError { get; init; } = 0.26;
}

/// <summary>
/// A slot's two-stage drift alignment. It slews, has PHD2 guide in right ascension only, and fits the drift in
/// declination. It runs on the server, so a measurement goes on when the page is closed. PHD2's settings are never
/// changed but the guide mode of declination, which is put back as it was when the stage ends however it ends.
/// </summary>
public sealed class DriftAlignService : IDisposable
{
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
    private DriftPhase _phase;
    private DriftNote _note;
    private string? _detail, _alert;
    private DriftTargetState? _target;
    private readonly List<DriftSample> _samples = [];
    private DriftFit? _fit, _previous;
    private double? _error;
    private NudgeAdvice? _advice;
    private DriftPhdLink _link;
    private DriftStageState _azimuth = DriftStageState.None, _altitude = DriftStageState.None;
    private DriftPhase _resumeTo;
    private double? _start;
    private double _scale = 1;
    private double _goalSeconds;
    private DriftSettings _running = new();
    private string? _saved;
    private IPhdGuide? _client;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _confirm;
    private TaskCompletionSource? _measured, _again;
    private ITimer? _lostTimer;
    private Task? _run;
    private bool _stopping, _disposed;

    /// <summary>Creates the service for a slot.</summary>
    /// <param name="slot">The slot, for the log.</param>
    /// <param name="settings">The slot's drift settings as they are now.</param>
    /// <param name="mount">The mount.</param>
    /// <param name="connect">Connects to PHD2.</param>
    /// <param name="monitor">The log, or null.</param>
    /// <param name="time">The clock.</param>
    /// <param name="options">The waits.</param>
    public DriftAlignService(
        int slot, Func<DriftSettings> settings, IDriftMount mount,
        Func<DriftSettings, CancellationToken, Task<IPhdGuide>> connect, IMonitor? monitor = null,
        TimeProvider? time = null, DriftOptions? options = null)
    {
        _slot = slot;
        _settings = settings;
        _mount = mount;
        _connect = connect;
        _monitor = monitor;
        _time = time ?? TimeProvider.System;
        _options = options ?? new DriftOptions();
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

    /// <summary>What the card shows.</summary>
    public DriftState Read()
    {
        lock (_gate)
            return new DriftState
            {
                Stage = _stage, Phase = _phase, Note = _note, Detail = _detail, PhdMessage = _alert, Target = _target,
                Samples = [.. _samples], Fit = _fit, ErrorArcminutes = _error, Advice = _advice,
                MeasuredSeconds = _samples.Count == 0 ? 0 : _samples[^1].Seconds, MeasureSeconds = _goalSeconds,
                Phd = _link, Azimuth = _azimuth, Altitude = _altitude
            };
    }

    /// <summary>Starts a stage: it checks PHD2 and the mount, works out the target, and asks to slew. False if one is running.</summary>
    public bool Start(DriftStage stage)
    {
        lock (_gate)
        {
            if (_disposed || _phase is not (DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed)) return false;
            _cts = new CancellationTokenSource();
            _stopping = false;
            _stage = stage;
            (_phase, _note, _detail, _alert) = (DriftPhase.Preparing, DriftNote.None, null, null);
            (_target, _fit, _previous, _error, _advice, _start) = (null, null, null, null, null, null);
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
            if (_phase == DriftPhase.AwaitingConfirm) _confirm?.TrySetResult(true);
    }

    /// <summary>The person has turned a knob and wants the stage measured again.</summary>
    public void MeasureAgain()
    {
        bool adjusted;
        lock (_gate)
        {
            adjusted = _phase == DriftPhase.Adjusting && _again is { Task.IsCompleted: false };
            if (adjusted) _again!.TrySetResult();
        }
        // Outside the lock: the listener may take its own.
        if (adjusted) PoleAdjusted?.Invoke();
    }

    /// <summary>
    /// Ends the stage: PHD2 stops guiding and has its declination guide mode put back, and a slew it began is aborted.
    /// The mount is not parked and tracking is left on.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        bool slewing;
        lock (_gate)
        {
            if (_cts is null || _phase is DriftPhase.Idle or DriftPhase.Done or DriftPhase.Failed) return;
            (_stopping, cts, slewing) = (true, _cts, _phase == DriftPhase.Slewing);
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
            if (Prepare(stage, settings) is not { } plan) return;
            var client = await ConnectAsync(settings, token).ConfigureAwait(false);
            if (!await CheckPhd(client, token).ConfigureAwait(false)) return;
            _saved ??= await client.GetDecGuideModeAsync(token).ConfigureAwait(false);
            var scale = await client.GetPixelScaleAsync(token).ConfigureAwait(false);
            lock (_gate) _scale = scale;
            Log(FormattableString.Invariant(
                $"Drift {stage}: target RA {plan.Target.Target.RightAscensionHours:0.0000} h, Dec {plan.Target.Target.DeclinationDegrees:0.0}, altitude {plan.Target.Target.AltitudeDegrees:0.0}")
                + (plan.Target.Side is { } side ? FormattableString.Invariant($", {side} side, horizon {plan.Target.HorizonDegrees:0.#}") : ""));
            if (settings.ConfirmEachSlew && !await Confirmed(token).ConfigureAwait(false)) return;
            await Slew(plan.Coordinates, token).ConfigureAwait(false);
            await Acquire(client, settings, token).ConfigureAwait(false);
            await MeasureUntilDone(stage, settings, plan.Target.Target, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (PhdException e)
        {
            Fail(DriftNote.PhdFailed, e.Message);
        }
        catch (DriftStopException e)
        {
            Fail(e.Note, e.Message);
        }
        catch (Exception e)
        {
            Fail(DriftNote.Unexpected, e.Message);
        }
        finally
        {
            await Finish().ConfigureAwait(false);
        }
    }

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
            state = new DriftTargetState(
                DriftTargets.Azimuth(info.LatitudeDegrees, info.SiderealHours, settings.AzimuthDecToleranceDegrees), null, null);
        else
        {
            var east = _mount.HorizonAltitude(90);
            var west = _mount.HorizonAltitude(270);
            var side = settings.Side switch
            {
                AltitudeSide.East => HorizonSide.East,
                AltitudeSide.West => HorizonSide.West,
                _ => DriftTargets.ChooseSide(info.LatitudeDegrees, east, west, settings.AltitudeTargetDegrees).Side
            };
            if (side is not { } chosen) return Failed<Plan>(DriftNote.NoTarget);
            var horizon = chosen == HorizonSide.East ? east : west;
            if (DriftTargets.Altitude(
                    info.LatitudeDegrees, info.SiderealHours, chosen, horizon, settings.AltitudeTargetDegrees) is not { } target)
                return Failed<Plan>(DriftNote.NoTarget);
            // The side was chosen with the horizon due east or west; the star stands in its own direction, so the
            // height is taken again where it really is.
            var there = _mount.HorizonAltitude(target.AzimuthDegrees);
            if (Math.Abs(there - horizon) > 1e-9)
            {
                horizon = there;
                if (DriftTargets.Altitude(
                        info.LatitudeDegrees, info.SiderealHours, chosen, horizon, settings.AltitudeTargetDegrees) is not { } nearer)
                    return Failed<Plan>(DriftNote.NoTarget);
                target = nearer;
            }
            state = new DriftTargetState(target, chosen, horizon);
        }
        var coordinates = new EquatorialCoordinates(state.Target.RightAscensionHours, state.Target.DeclinationDegrees);
        // Before the person is asked: a target the mount would refuse is not offered.
        if (_mount.Problem(coordinates) is { } problem) return Failed<Plan>(DriftNote.TargetRefused, problem);
        lock (_gate) _target = state;
        return new Plan(state, coordinates);
    }

    private async Task<IPhdGuide> ConnectAsync(DriftSettings settings, CancellationToken token)
    {
        IPhdGuide client;
        try
        {
            client = await _connect(settings, token).ConfigureAwait(false);
        }
        catch (PhdException e)
        {
            throw new DriftStopException(DriftNote.PhdNotRunning, e.Message);
        }
        Attach(client);
        return client;
    }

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
        if (!await client.GetConnectedAsync(token).ConfigureAwait(false)) return Failed(DriftNote.PhdNotConnected);
        // PHD2 is never asked to calibrate.
        if (!await client.GetCalibratedAsync(token).ConfigureAwait(false)) return Failed(DriftNote.PhdNotCalibrated);
        var state = await client.GetAppStateAsync(token).ConfigureAwait(false);
        lock (_gate) _link = state == "Guiding" ? DriftPhdLink.Guiding : DriftPhdLink.Connected;
        return true;
    }

    private async Task<bool> Confirmed(CancellationToken token)
    {
        TaskCompletionSource<bool> confirm;
        lock (_gate)
        {
            confirm = _confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _phase = DriftPhase.AwaitingConfirm;
        }
        await using (token.Register(() => confirm.TrySetCanceled(token)))
            return await confirm.Task.ConfigureAwait(false);
    }

    private async Task Slew(EquatorialCoordinates target, CancellationToken token)
    {
        lock (_gate) _phase = DriftPhase.Slewing;
        token.ThrowIfCancellationRequested();
        try
        {
            await _mount.SlewTo(target).WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _mount.AbortSlew();
            throw;
        }
        catch (Exception e)
        {
            throw new DriftStopException(DriftNote.SlewFailed, e.Message);
        }
    }

    private async Task Acquire(IPhdGuide client, DriftSettings settings, CancellationToken token)
    {
        lock (_gate) _phase = DriftPhase.Acquiring;
        // Declination is not guided, so its drift builds up; right ascension still is.
        await client.SetDecGuideModeAsync("Off", token).ConfigureAwait(false);
        await client.LoopAsync(token).ConfigureAwait(false);
        await FindStar(client, token).ConfigureAwait(false);
        lock (_gate) _phase = DriftPhase.Settling;
        await client.GuideAsync(settings.SettlePixels, settings.SettleSeconds, settings.SettleTimeoutSeconds, token)
            .ConfigureAwait(false);
        lock (_gate) _link = DriftPhdLink.Guiding;
    }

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
                // PHD2 needs a frame first.
                await Task.Delay(_options.FindStarRetryDelay, _time, token).ConfigureAwait(false);
            }
        }
    }

    // Measures, reports, and goes round again for as long as the error is above the target.
    private async Task MeasureUntilDone(DriftStage stage, DriftSettings settings, DriftTarget star, CancellationToken token)
    {
        while (true)
        {
            TaskCompletionSource measured;
            lock (_gate)
            {
                measured = _measured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _samples.Clear();
                (_start, _fit, _phase) = (null, null, DriftPhase.Measuring);
                _note = DriftNote.None;
            }
            await using (token.Register(() => measured.TrySetCanceled(token)))
                await measured.Task.ConfigureAwait(false);
            if (Report(stage, settings, star.DeclinationDegrees))
            {
                Offer(stage, star);
                return;
            }
            // Made with the phase in Report, so that a press the moment it shows Adjusting is not lost.
            TaskCompletionSource again;
            lock (_gate) again = _again!;
            await using (token.Register(() => again.TrySetCanceled(token)))
                await again.Task.ConfigureAwait(false);
            Log($"Drift {stage}: measuring again after the knob was turned");
        }
    }

    // The finished stage's drift goes to whoever keeps the pointing model, when it is good enough to compare with (spec section 6.5):
    // taken after the last adjustment, because each adjustment has started a new frame.
    private void Offer(DriftStage stage, DriftTarget star)
    {
        DriftFit? fit;
        lock (_gate) fit = _fit;
        if (fit is null || fit.Count < _options.MinReferenceSamples || fit.SlopeStandardError > _options.MaxReferenceSlopeError) return;
        if (_mount.Info() is not { } info) return;
        // The middle of the run, in sidereal time.
        var sidereal = info.SiderealHours - fit.SpanMinutes / 2 / 60 * 1.0027379;
        var hours = (sidereal - star.RightAscensionHours) % 24;
        hours = hours > 12 ? hours - 24 : hours < -12 ? hours + 24 : hours;
        var h = hours * Math.PI / 12;
        ReferenceMeasured?.Invoke(new DriftReading(
            stage, h, star.DeclinationDegrees, fit.SlopeArcsecondsPerMinute, fit.SlopeStandardError,
            DriftRefraction.DeclinationRateArcsecondsPerMinute(info.LatitudeDegrees, h, star.DeclinationDegrees)));
    }

    // True when the stage is done.
    private bool Report(DriftStage stage, DriftSettings settings, double declination)
    {
        DriftFit? fit;
        lock (_gate)
        {
            _phase = DriftPhase.Reporting;
            fit = DriftFit.Of(_samples);
        }
        if (fit is null) throw new DriftStopException(DriftNote.TooFewSamples, "");
        var error = PolarError.Arcminutes(fit.SlopeArcsecondsPerMinute, declination);
        // A line through scatter with no trend says little, but a mount that is aligned has none: it counts as done
        // when even a slope as steep as the noise allows would be under the target.
        var upper = PolarError.Arcminutes(Math.Abs(fit.SlopeArcsecondsPerMinute) + 2 * fit.SlopeStandardError, declination);
        var done = error < settings.TargetAccuracyArcminutes && (!fit.Noisy || upper < settings.TargetAccuracyArcminutes);
        NudgeAdvice? advice;
        lock (_gate)
        {
            advice = _previous is { } before ? PolarError.Compare(before, fit) : null;
            (_fit, _error, _advice, _previous) = (fit, error, advice, fit);
            _note = fit.Noisy && !done ? DriftNote.Noisy
                : error > PolarError.LargeArcminutes ? DriftNote.LargeError : DriftNote.None;
            _phase = done ? DriftPhase.Done : DriftPhase.Adjusting;
            if (!done) _again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Set(stage, new DriftStageState(done ? DriftStatus.Done : DriftStatus.Adjusting, error));
        }
        Log(FormattableString.Invariant(
            $"Drift {stage}: {fit.Count} samples over {fit.SpanMinutes:0.0} min, slope {fit.SlopeArcsecondsPerMinute:0.000} arcsec/min, R2 {fit.RSquared:0.00}, error {error:0.0} arcmin")
            + (advice is { } a ? $", {a}" : "") + (done ? ", done" : ""));
        return done;
    }

    // Puts PHD2 back as it was, whatever ended the stage.
    private async Task Finish()
    {
        IPhdGuide? client;
        string? saved;
        lock (_gate)
        {
            (client, saved) = (_client, _saved);
            _lostTimer?.Dispose();
            _lostTimer = null;
        }
        using var limit = new CancellationTokenSource(_options.RestoreTimeout);
        if (client is not null)
        {
            if (client.Closed.IsCompleted && saved is not null) client = await Reconnect(limit.Token).ConfigureAwait(false);
            if (client is not null)
            {
                try
                {
                    await client.StopCaptureAsync(limit.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is PhdException or OperationCanceledException)
                {
                    // It was not guiding, or has gone; the mode is still put back.
                }
                if (saved is not null)
                {
                    try
                    {
                        await client.SetDecGuideModeAsync(saved, limit.Token).ConfigureAwait(false);
                        lock (_gate) _saved = null;
                        Log($"Drift: PHD2's declination guide mode put back to {saved}");
                    }
                    catch (Exception e) when (e is PhdException or OperationCanceledException)
                    {
                        Log($"Drift: PHD2's declination guide mode could not be put back to {saved}: {e.Message}");
                    }
                }
                client.Notice -= Noticed;
                client.Sample -= Sampled;
                client.Dispose();
            }
        }
        lock (_gate)
        {
            _client = null;
            _link = DriftPhdLink.Off;
            if (_phase is not (DriftPhase.Done or DriftPhase.Failed))
            {
                _phase = DriftPhase.Idle;
                _note = DriftNote.None;
                if (_stage is { } stage && StageState(stage).Status != DriftStatus.Done)
                    Set(stage, new DriftStageState(DriftStatus.NotStarted, StageState(stage).ErrorArcminutes));
                Log($"Drift {_stage}: stopped");
            }
            else if (_phase == DriftPhase.Failed && _stage is { } failed)
                Set(failed, new DriftStageState(DriftStatus.NotStarted, StageState(failed).ErrorArcminutes));
        }
    }

    // A fresh connection to put PHD2 back through, or null if it cannot be had in time.
    private async Task<IPhdGuide?> Reconnect(CancellationToken token)
    {
        try
        {
            return await _connect(_running, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is PhdException or OperationCanceledException)
        {
            return null;
        }
    }

    // ---- What PHD2 says ----------------------------------------------------------------------------------

    private void Sampled(PhdSample sample)
    {
        lock (_gate)
        {
            _lostTimer?.Dispose();
            _lostTimer = null;
            _link = DriftPhdLink.Guiding;
            if (_phase == DriftPhase.Paused && _note is DriftNote.StarLost or DriftNote.GuidingStopped) Resume();
            if (_phase != DriftPhase.Measuring) return;
            var at = double.IsNaN(sample.Timestamp) ? _time.GetTimestamp() / (double)_time.TimestampFrequency : sample.Timestamp;
            _start ??= at;
            var seconds = at - _start.Value;
            _samples.Add(new DriftSample(seconds, sample.DecPixels * _scale));
            if (seconds >= _goalSeconds) _measured?.TrySetResult();
        }
    }

    private void Noticed(PhdEvent notice)
    {
        lock (_gate)
        {
            switch (notice.Kind)
            {
                case PhdEventKind.StarLost or PhdEventKind.LockPositionLost:
                    _link = DriftPhdLink.StarLost;
                    if (_phase is DriftPhase.Measuring or DriftPhase.Adjusting && _lostTimer is null)
                        _lostTimer = _time.CreateTimer(_ => StarLostFor(), null, _options.StarLostLimit, Timeout.InfiniteTimeSpan);
                    break;
                case PhdEventKind.GuidingStopped:
                    _link = DriftPhdLink.Connected;
                    // Stopped by hand, not by the end of the stage.
                    if (!_stopping && _phase is DriftPhase.Measuring or DriftPhase.Adjusting) Pause(DriftNote.GuidingStopped);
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
            if (_link == DriftPhdLink.StarLost && _phase is DriftPhase.Measuring or DriftPhase.Adjusting)
                Pause(DriftNote.StarLost);
        }
    }

    // Called with _gate held.
    private void Pause(DriftNote why)
    {
        _resumeTo = _phase;
        (_phase, _note) = (DriftPhase.Paused, why);
        Log($"Drift {_stage}: paused, {why}");
    }

    // Called with _gate held: the star is back, or guiding was started again.
    private void Resume()
    {
        _note = DriftNote.None;
        if (_resumeTo == DriftPhase.Measuring)
        {
            // The gap would bend the line, so the measurement starts again.
            _samples.Clear();
            (_start, _fit) = (null, null);
        }
        _phase = _resumeTo;
        Log($"Drift {_stage}: resumed");
    }

    // The connection to PHD2 closed. If it is the one in use and the stage was measuring, wait, reconnect, and carry on.
    private void Lost(IPhdGuide gone)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (!ReferenceEquals(_client, gone) || _stopping || _disposed || _cts is null) return;
            _link = DriftPhdLink.Off;
            if (_phase is not (DriftPhase.Measuring or DriftPhase.Adjusting)) return;
            Pause(DriftNote.ConnectionLost);
            token = _cts.Token;
        }
        _ = Task.Run(() => Recover(gone, token), CancellationToken.None);
    }

    private async Task Recover(IPhdGuide gone, CancellationToken token)
    {
        var wait = _options.ReconnectDelay;
        try
        {
            while (true)
            {
                await Task.Delay(wait, _time, token).ConfigureAwait(false);
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, _options.ReconnectLongest.Ticks));
                try
                {
                    var client = await _connect(_running, token).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_stopping || _disposed)
                        {
                            client.Dispose();
                            return;
                        }
                    }
                    gone.Dispose();
                    Attach(client);
                    // Whoever restarted PHD2 may have left it anywhere: ask again and guide on.
                    await client.SetDecGuideModeAsync("Off", token).ConfigureAwait(false);
                    if (await client.GetAppStateAsync(token).ConfigureAwait(false) != "Guiding")
                    {
                        await client.LoopAsync(token).ConfigureAwait(false);
                        await FindStar(client, token).ConfigureAwait(false);
                        await client.GuideAsync(
                            _running.SettlePixels, _running.SettleSeconds, _running.SettleTimeoutSeconds, token)
                            .ConfigureAwait(false);
                    }
                    lock (_gate)
                    {
                        _link = DriftPhdLink.Guiding;
                        if (_phase == DriftPhase.Paused && _note == DriftNote.ConnectionLost) Resume();
                    }
                    return;
                }
                catch (PhdException)
                {
                    // Still gone, or not yet ready: try again, after longer.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped while waiting.
        }
    }

    // ---- Small things ------------------------------------------------------------------------------------

    private sealed class DriftStopException(DriftNote note, string message) : Exception(message)
    {
        public DriftNote Note { get; } = note;
    }

    private DriftStageState StageState(DriftStage stage) => stage == DriftStage.Azimuth ? _azimuth : _altitude;

    // Called with _gate held, or before the run starts.
    private void Set(DriftStage stage, DriftStageState state)
    {
        if (stage == DriftStage.Azimuth) _azimuth = state;
        else _altitude = state;
    }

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

    private void Fail(DriftNote note, string? detail)
    {
        lock (_gate)
        {
            if (_phase == DriftPhase.Failed) return;
            (_phase, _note, _detail) = (DriftPhase.Failed, note, string.IsNullOrEmpty(detail) ? null : detail);
            // At once, not when PHD2 has been put back: the stage is not measuring.
            if (_stage is { } stage) Set(stage, new DriftStageState(DriftStatus.NotStarted, StageState(stage).ErrorArcminutes));
        }
        Log($"Drift {_stage}: stopped, {note}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
    }

    private void Log(string message) => _monitor?.Log(
        MonitorDevice.Telescope, MonitorCategory.Alignment, MonitorType.Information, _slot, message, "DriftAlign");
}
