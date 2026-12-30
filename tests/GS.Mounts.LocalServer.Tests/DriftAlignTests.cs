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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The drift alignment's stages, against a stand-in for PHD2 and for the mount.</summary>
public sealed partial class DriftAlignTests : IDisposable
{
    // What PHD2 holds, shared by every connection to it.
    private sealed class World
    {
        public string DecMode = "Auto", AppState = "Looping";
        public bool Connected = true, Calibrated = true;
        public double Scale = 2;
        public PhdException? NoScale;
        public readonly List<string> Calls = [];
        public readonly List<FakeGuide> Guides = [];
        public int ConnectAttempts, ConnectsOver;
        public bool Refuse;
        // As the real connection does: one that is held gives up at once when its caller is cancelled.
        public bool ConnectHeedsCancel;
        // As the real call does: a search for a star that is held gives up at once when its caller is cancelled.
        public bool FindHeedsCancel;
        public bool RefuseRestore, SlowStop;
        public int FailFinds;
        public PhdException NoStar = new("no star", failure: PhdFailure.NoStar),
            Refusal = new("PHD2 at localhost:4400 did not answer: refused");
        public double Exposure = 2000;
        // What these two reads end with, when they are to fail.
        public PhdException? NoExposure, NoCalibration;
        // As HoldFind, and told on the thread that asks.
        public TaskCompletionSource? HoldCalibrated;
        public Action? CalibrationAsked;
        // As the real call does: a read of the calibration that is held gives up when its caller is cancelled.
        public bool CalibratedHeedsCancel;
        // The service is told of the end of the next connection taken up by this, and not by the end itself: a word of
        // it that comes late.
        public TaskCompletionSource? LateLoss;
        // What settling ends with, when it is to fail.
        public PhdException? Unsettled;
        // Told on the thread that asks PHD2 to guide, with which time it is, before anything comes of it.
        public Action<int>? GuideAsked;
        // As the real call does: a wait to settle that is held gives up at once when its caller is cancelled.
        public bool GuideHeedsCancel;
        // PHD2's state once it has not settled: it guides on, unless it was stopped there.
        public string UnsettledState = "Guiding";
        // What a read of its state is held by, giving up when its caller is cancelled, or ends with.
        public TaskCompletionSource? HoldState;
        public Exception? NoState;
        // What looping is refused with, when it is to be.
        public PhdException? NoLoop;
        // PHD2 takes no picture of itself after it is asked to loop: the test does, by Take.
        public bool HoldPictures;
        // Told on the thread that asks PHD2 to loop, before PHD2 answers.
        public Action<FakeGuide>? LoopAsked;
        // A connection to use in place of the stand-in's.
        public Func<CancellationToken, Task<IPhdGuide>>? ConnectInstead;
        public (double X, double Y) Star = (100, 100);
        // Held here until released, whatever the token says: a call already on its way when the stage is ended.
        public TaskCompletionSource? HoldGuide, HoldFind, HoldConnect;
        // What the caller of the last call to guide can give it up by.
        public CancellationToken GuideCaller;
        // The next stop, and only that one, is held until released.
        public TaskCompletionSource? HoldStop;
        // A connection that has dropped answers nothing more.
        public bool DeadWhenDropped;

        public void Call(string what)
        {
            lock (Calls) Calls.Add(what);
        }

        public string[] Made()
        {
            lock (Calls) return [.. Calls];
        }
    }

    private sealed class FakeGuide : IPhdGuide
    {
        private readonly World _world;
        private readonly TaskCompletionSource _closed = new();

        public FakeGuide(World world)
        {
            _world = world;
            lock (world.Guides) world.Guides.Add(this);
        }

        public bool Disposed { get; private set; }
        public string? Version => "2.6.13dev4";
        public event Action<PhdSample>? Sample;
        public event Action<PhdEvent>? Notice;
        public event Action<PhdReport>? Report;
        private Action<PhdPicture>? _picture;

        private bool Loops => _world.AppState is "Looping" or "Selected";

        // More pictures come while PHD2 loops: soon after someone begins to listen, unless the test holds it back.
        public event Action<PhdPicture>? Picture
        {
            add
            {
                _picture += value;
                if (_world.HoldPictures || !Loops || _closed.Task.IsCompleted) return;
                for (var frame = 3; frame <= 4; frame++) value?.Invoke(new PhdPicture(frame, _loop));
            }
            remove => _picture -= value;
        }
        private int _closedRead;

        // The first to read it is the log, as the connection is made, and the second the service, to hear of its end.
        public Task Closed => _world.LateLoss is { } late && Interlocked.Increment(ref _closedRead) == 2
            ? late.Task
            : _closed.Task;

        public void Emit(PhdSample sample) => Sample?.Invoke(sample);
        public void Say(PhdEvent notice) => Notice?.Invoke(notice);
        public void Tell(string name, string details = "", string status = "") =>
            Report?.Invoke(new PhdReport(name, details, status));
        private int _loop;

        // A picture that the test has PHD2 report, written down among the calls.
        public void Take(int frame)
        {
            _world.Call($"picture:{frame}");
            _picture?.Invoke(new PhdPicture(frame, _loop));
        }

        public void Drop() => _closed.TrySetResult();

        private void Alive()
        {
            if (_world.DeadWhenDropped && _closed.Task.IsCompleted) throw new PhdException("The connection to PHD2 closed");
        }

        public Task<double> GetPixelScaleAsync(CancellationToken cancellationToken = default) =>
            _world.NoScale is { } none ? Task.FromException<double>(none) : Task.FromResult(_world.Scale);

        public async Task<string> GetAppStateAsync(CancellationToken cancellationToken = default)
        {
            Alive();
            if (_world.HoldState is { } hold)
            {
                _world.Call("get_app_state");
                await hold.Task.WaitAsync(cancellationToken);
            }
            return _world.NoState is { } none ? throw none : _world.AppState;
        }

        public Task<bool> GetConnectedAsync(CancellationToken cancellationToken = default) => Task.FromResult(_world.Connected);

        public Task<double> GetExposureAsync(CancellationToken cancellationToken = default) =>
            _world.NoExposure is { } none ? Task.FromException<double>(none) : Task.FromResult(_world.Exposure);

        public async Task<bool> GetCalibratedAsync(CancellationToken cancellationToken = default)
        {
            _world.CalibrationAsked?.Invoke();
            if (_world.HoldCalibrated is { } hold)
                await (_world.CalibratedHeedsCancel ? hold.Task.WaitAsync(cancellationToken) : hold.Task);
            return _world.NoCalibration is { } none ? throw none : _world.Calibrated;
        }

        public Task<string> GetDecGuideModeAsync(CancellationToken cancellationToken = default)
        {
            _world.Call("get_dec");
            return Task.FromResult(_world.DecMode);
        }

        public Task SetDecGuideModeAsync(string mode, CancellationToken cancellationToken = default)
        {
            Alive();
            _world.Call($"set_dec:{mode}");
            if (_world.RefuseRestore && mode != "Off") throw new PhdException("refused");
            _world.DecMode = mode;
            return Task.CompletedTask;
        }

        public Task<int> LoopAsync(CancellationToken cancellationToken = default)
        {
            Alive();
            _world.Call("loop");
            if (_world.NoLoop is { } refused) throw refused;
            // As PHD2 may.
            if (Loops) throw new PhdException("PHD2: could not start looping", 1);
            _world.LoopAsked?.Invoke(this);
            _world.AppState = "Looping";
            _loop++;
            if (!_world.HoldPictures)
                for (var frame = 1; frame <= 2; frame++) _picture?.Invoke(new PhdPicture(frame, _loop));
            return Task.FromResult(_loop);
        }

        public async Task<(double X, double Y)> FindStarAsync(CancellationToken cancellationToken = default)
        {
            Alive();
            _world.Call("find_star");
            if (_world.FailFinds-- > 0) throw _world.NoStar;
            if (_world.HoldFind is { } hold)
                await (_world.FindHeedsCancel ? hold.Task.WaitAsync(cancellationToken) : hold.Task);
            return _world.Star;
        }

        public async Task GuideAsync(double settlePixels, double settleSeconds, double timeoutSeconds, CancellationToken cancellationToken = default)
        {
            Alive();
            _world.GuideCaller = cancellationToken;
            _world.Call($"guide:{settlePixels}:{settleSeconds}:{timeoutSeconds}");
            _world.GuideAsked?.Invoke(_world.Made().Count(c => c.StartsWith("guide:")));
            if (_world.HoldGuide is { } hold)
                await (_world.GuideHeedsCancel ? hold.Task.WaitAsync(cancellationToken) : hold.Task);
            if (_world.Unsettled is { } unsettled)
            {
                if (unsettled.Failure == PhdFailure.NotSettled) _world.AppState = _world.UnsettledState;
                throw unsettled;
            }
            _world.AppState = "Guiding";
        }

        public async Task StopCaptureAsync(CancellationToken cancellationToken = default)
        {
            Alive();
            _world.Call("stop_capture");
            if (Interlocked.Exchange(ref _world.HoldStop, null) is { } hold) await hold.Task;
            // Never by itself: it ends when its caller gives it up, and so is no wait of a length.
            if (_world.SlowStop) await Task.Delay(Timeout.Infinite, cancellationToken);
            _world.AppState = "Stopped";
            Tell("GuidingStopped");
            Notice?.Invoke(new PhdEvent(PhdEventKind.GuidingStopped, ""));
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeMount : IDriftMount
    {
        public DriftMountInfo? Mount { get; set; } = new(true, 51.5, 6.5, true);
        public string? Refusal { get; set; }
        public double Horizon { get; set; }
        // From any star to the meridian limit; null for a mount that nothing stops there.
        public double? Minutes { get; set; }
        public Func<double, double>? HorizonAt { get; set; }
        public TaskCompletionSource? Slew { get; set; }
        public List<EquatorialCoordinates> Slews { get; } = [];
        public int Aborts;

        // Called at each look at the mount, on the thread that looks.
        public Action? Looked { get; set; }

        public DriftMountInfo? Info()
        {
            Looked?.Invoke();
            return Mount;
        }

        public string? Problem(EquatorialCoordinates target) => Refusal;

        public double? MinutesAhead(EquatorialCoordinates target) => Minutes;

        public Task SlewTo(EquatorialCoordinates target)
        {
            lock (Slews) Slews.Add(target);
            return Slew?.Task ?? Task.CompletedTask;
        }

        public void AbortSlew()
        {
            Interlocked.Increment(ref Aborts);
            Slew?.TrySetCanceled();
        }

        public double HorizonAltitude(double azimuthDegrees) => HorizonAt?.Invoke(azimuthDegrees) ?? Horizon;
    }

    private sealed class Recorder : IMonitor
    {
        public List<(MonitorCategory Category, string Message)> Lines { get; } = [];
        // Told on the thread that logs, as it does.
        public Action<string>? Logged { get; set; }

        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method)
        {
            lock (Lines) Lines.Add((category, message));
            Logged?.Invoke(message);
        }
        public void Pulse(PulseEntry pulse) { }
    }

    private sealed class Owed : IDecModeNote
    {
        public string? Mode;
        public string? Read() => Mode;
        public void Write(string? mode) => Mode = mode;
    }

    private readonly Owed _owed = new();
    private readonly World _world = new();
    private readonly FakeMount _mount = new();
    private readonly Recorder _log = new();
    private DriftSettings _settings = new();
    private double _clock = 1_000_000;

    private DriftOptions _fast = new()
    {
        StarLostLimit = TimeSpan.FromMilliseconds(250), FindStarAttempts = 3,
        ReconnectDelay = TimeSpan.FromMilliseconds(20), ReconnectLongest = TimeSpan.FromMilliseconds(80),
        CalibrationCheck = TimeSpan.FromMilliseconds(20),
        RestoreTimeout = TimeSpan.FromSeconds(3), MountCheck = TimeSpan.FromMilliseconds(20)
    };

    private DriftAlignService? _service;

    // A clock the test moves, for a test of a limit short enough that a slow computer would run into it where it is not
    // meant. Null leaves the service on the computer's own clock. Read when the service is made, at its first use.
    private FakeTimeProvider? _time;

    // The test's clock, which can have something happen as the service next reads it. The service reads it with its
    // lock held as it takes a frame in, so what is done here is done, on that thread, with no other thread of the
    // service able to get in between.
    private sealed class WatchedTime : FakeTimeProvider
    {
        public Action? AtNextReading;

        public override long GetTimestamp()
        {
            Interlocked.Exchange(ref AtNextReading, null)?.Invoke();
            return base.GetTimestamp();
        }
    }

    // Tells when a thread of the service has gone as far as it can by itself, for a test that must see what the
    // service has not done. Such a test cannot wait for what does not happen, and a look taken at once says nothing:
    // the thread may simply not have got there yet. What the service runs carries the test's mark with it, from the
    // thread that started the stage. A thread of the pool that lets go of that work, because it has come to a wait,
    // goes back to carrying none, and the runtime says so there and then, on that thread. So once the thread that was
    // watched has let go, whatever it was going to do without waiting it has done.
    private sealed class Rest
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _thread;

        // The thread it is called on is the one watched, from now until it lets go.
        public void Watch() => Volatile.Write(ref _thread, Environment.CurrentManagedThreadId);

        private int _inside, _entered;

        // Threads that carry the service's work now, and how often one has taken it up.
        public int Inside => Volatile.Read(ref _inside);
        public int Entered => Volatile.Read(ref _entered);

        public void Taken()
        {
            Interlocked.Increment(ref _inside);
            Interlocked.Increment(ref _entered);
        }

        // The thread watched has let go of the service's work.
        public bool Reached => _reached.Task.IsCompleted;

        public void Left()
        {
            Interlocked.Decrement(ref _inside);
            var here = Environment.CurrentManagedThreadId;
            if (Interlocked.CompareExchange(ref _thread, 0, here) == here) _reached.TrySetResult();
        }
    }

    private static readonly AsyncLocal<Rest?> Mark = new(change =>
    {
        if (!change.ThreadContextChanged) return;
        if (change is { CurrentValue: null, PreviousValue: { } left }) left.Left();
        if (change is { CurrentValue: { } taken, PreviousValue: null }) taken.Taken();
    });

    // Set before the stage is started, so that the stage's threads carry it.
    private static Rest Resting() => Mark.Value = new Rest();

    private DriftAlignService Service => _service ??= new DriftAlignService(
        1, () => _settings, _mount, Connect, _log, _time, _fast, _owed);

    public void Dispose()
    {
        Mark.Value = null;
        _service?.Dispose();
        // After the service, which would try to connect again to a port that another test may have by then.
        _phd?.Dispose();
    }

    private async Task<IPhdGuide> Connect(DriftSettings settings, CancellationToken token)
    {
        Interlocked.Increment(ref _world.ConnectAttempts);
        try
        {
            if (_world.Refuse) throw _world.Refusal;
            if (_world.HoldConnect is { } hold)
                await (_world.ConnectHeedsCancel ? hold.Task.WaitAsync(token) : hold.Task);
            if (_world.ConnectInstead is { } instead) return await instead(token);
            return new FakeGuide(_world);
        }
        finally
        {
            Interlocked.Increment(ref _world.ConnectsOver);
        }
    }

    // No connection is being made, and every one that was made is closed: nothing is left that could talk to PHD2.
    private void AllClosed() => Until(() =>
    {
        lock (_world.Guides)
            return Volatile.Read(ref _world.ConnectsOver) == Volatile.Read(ref _world.ConnectAttempts)
                   && _world.Guides.All(g => g.Disposed);
    }, "every connection to PHD2 to be closed");

    private FakeGuide Guide
    {
        get { lock (_world.Guides) return _world.Guides.Last(); }
    }

    // Long limits: they are met only by a test that fails, and a loaded computer can be seconds late.
    private void Until(Func<bool> condition, string what)
    {
        if (_time is null)
        {
            SessionHarness.Until(condition, what, 30);
            return;
        }

        // The test's own clock goes on in small steps for as long as the wait lasts, and stops with it: once what is
        // waited for is seen, at most one step more has passed.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException($"Waited for {what}");
            _time.Advance(TimeSpan.FromMilliseconds(10));
            Thread.Sleep(1);
        }
    }

    // The stage has ended and put PHD2 back.
    private void Ended() => SpinWait.SpinUntil(() => Service.Finished.IsCompleted, TimeSpan.FromSeconds(30)).ShouldBeTrue();

    private void WaitFor(DriftPhase phase) => Until(() => Service.Read().Phase == phase, $"phase {phase}");

    private void Measuring()
    {
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
    }

    // PHD2's frames: declination offset in pixels that makes the given drift, at the world's scale.
    private void Feed(double arcsecPerMinute, double minutes = 3, double offset = 0, double noise = 0)
    {
        var seconds = minutes * 60;
        for (var t = 0.0; t <= seconds; t += 10)
        {
            var jitter = noise * ((int)(t / 10) % 2 == 0 ? 1 : -1);
            Guide.Emit(new PhdSample(_clock + t, 0.1, (offset + arcsecPerMinute * t / 60 + jitter) / _world.Scale));
        }
        _clock += seconds + 10;
    }

    [Fact]
    public void A_stage_asks_before_it_slews_and_nothing_has_moved()
    {
        Service.Start(DriftStage.Azimuth).ShouldBeTrue();
        WaitFor(DriftPhase.AwaitingConfirm);

        var state = Service.Read();
        state.Target!.Target.DeclinationDegrees.ShouldBe(10);
        state.Target.Target.RightAscensionHours.ShouldBe(6.5);
        state.Target.Side.ShouldBeNull();
        _mount.Slews.ShouldBeEmpty();
        _world.Made().ShouldNotContain(c => c.StartsWith("set_dec") || c == "loop");
        state.Azimuth.Status.ShouldBe(DriftStatus.Measuring);
        state.Altitude.Status.ShouldBe(DriftStatus.NotStarted);
    }

    [Fact]
    public void Confirmed_it_slews_then_has_PHD2_guide_with_declination_off()
    {
        _settings = _settings with { SettlePixels = 1.2, SettleSeconds = 8, SettleTimeoutSeconds = 40 };

        Measuring();

        _mount.Slews.ShouldBe([new EquatorialCoordinates(6.5, 10)]);
        _world.Made().ShouldBe(["get_dec", "stop_capture", "set_dec:Off", "loop", "find_star", "guide:1.2:8:40"]);
        _world.DecMode.ShouldBe("Off");
        Service.Read().Phd.ShouldBe(DriftPhdLink.Guiding);
    }

    [Fact]
    public void A_stage_with_no_confirmation_asked_for_goes_straight_to_the_slew()
    {
        _settings = _settings with { ConfirmEachSlew = false };

        Service.Start(DriftStage.Azimuth);

        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(1);
    }

    [Fact]
    public void A_measurement_gives_the_error_and_the_stage_waits_for_the_knob()
    {
        Measuring();

        Feed(arcsecPerMinute: 1);
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.Fit!.SlopeArcsecondsPerMinute.ShouldBe(1, 1e-6);
        state.ErrorArcminutes!.Value.ShouldBe(PolarError.FromDrift(1, PolarError.Shows(false, -1.5 / 60)), 1e-6);
        state.Note.ShouldBe(DriftNote.None);
        state.Azimuth.Status.ShouldBe(DriftStatus.Adjusting);
        state.Azimuth.ErrorArcminutes.ShouldNotBeNull().ShouldBe(state.ErrorArcminutes!.Value, 1e-9);
        state.Samples.Count.ShouldBe(19);
    }

    [Fact]
    public void The_offsets_are_in_arc_seconds_by_the_pixel_scale()
    {
        _world.Scale = 2.5;
        Measuring();

        Guide.Emit(new PhdSample(_clock, 0, 1.5));
        Guide.Emit(new PhdSample(_clock + 10, 0, 2));

        Until(() => Service.Read().Samples.Count == 2, "the samples");
        Service.Read().Samples.ShouldBe([new(0, 3.75), new(10, 5)]);
    }

    [Fact]
    public void An_error_under_the_target_ends_the_stage_and_puts_PHD2_back()
    {
        _world.DecMode = "Auto";
        Measuring();

        Feed(0.3);
        WaitFor(DriftPhase.Done);
        Ended();

        var state = Service.Read();
        state.Azimuth.Status.ShouldBe(DriftStatus.Done);
        _world.DecMode.ShouldBe("Auto");
        _world.Made().ShouldContain("stop_capture");
        _world.Made().TakeLast(2).ShouldBe(["set_dec:Auto", "stop_capture"], "the mode is put back first");
        Guide.Disposed.ShouldBeTrue();
        state.Phd.ShouldBe(DriftPhdLink.Off);
        _mount.Aborts.ShouldBe(0, "tracking is left where it is and nothing is parked");
    }

    [Fact]
    public void A_large_error_says_to_use_the_clock_first()
    {
        Measuring();

        Feed(4);
        WaitFor(DriftPhase.Adjusting);

        Service.Read().Note.ShouldBe(DriftNote.LargeError);
    }

    [Fact]
    public void A_noisy_fit_says_to_measure_longer_and_is_not_taken_as_done()
    {
        Measuring();

        Feed(0, noise: 6);
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.Fit!.Noisy.ShouldBeTrue();
        state.Note.ShouldBe(DriftNote.Noisy);
    }

    [Fact]
    public void An_aligned_mount_has_no_trend_and_is_done_when_the_noise_is_small()
    {
        Measuring();

        Feed(0, noise: 0.05);
        WaitFor(DriftPhase.Done);

        Service.Read().Fit!.Noisy.ShouldBeTrue("a flat line explains little");
    }

    [Fact]
    public void Measuring_again_after_a_knob_says_which_way_to_turn()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().Advice.ShouldBeNull("nothing to compare with yet");

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Service.Read().Samples.ShouldBeEmpty();
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the second report");
        Service.Read().Advice.ShouldBe(NudgeAdvice.KeepTurning);

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(3);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.TurnOtherWay }, "the third report");
    }

    // From the review of 2026-12-24: the knob is at the place, but the seeing keeps the stage from being done.
    [Fact]
    public void An_error_the_noise_hides_after_a_knob_is_not_told_to_keep_turning()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(-0.02, noise: 1.5);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the second report");

        Service.Read().Note.ShouldBe(DriftNote.Noisy, "not done: the noise could hide more than the target");
        Service.Read().Advice.ShouldBe(NudgeAdvice.AsNearAsMeasured);
    }

    // From the review of 2026-12-24: the knob has been turned, so the figure and the advice are of a pole that is no longer there.
    [Fact]
    public void While_it_measures_again_the_last_error_is_said_as_the_last_one_and_no_way_to_turn_is_given()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning }, "the second report");
        var error = Service.Read().ErrorArcminutes!.Value;
        Service.Read().LastErrorArcminutes.ShouldBeNull("the error shown is the present one");

        Service.MeasureAgain();

        // At once, not when PHD2 has found its star again.
        var state = Service.Read();
        (state.ErrorArcminutes, state.Advice, state.BaseTurnArcminutes).ShouldBe((null, null, null));
        state.LastErrorArcminutes.ShouldBe(error);
        WaitFor(DriftPhase.Measuring);
        state = Service.Read();
        (state.ErrorArcminutes, state.Advice, state.LastErrorArcminutes).ShouldBe((null, null, error));

        // It is still what the next one is compared with.
        Feed(3);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.TurnOtherWay }, "the third report");
        Service.Read().LastErrorArcminutes.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stage_that_fails_leaves_no_error_or_advice_standing_as_the_present_one(bool measuringAgain)
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning }, "the second report");
        var error = Service.Read().ErrorArcminutes!.Value;
        if (measuringAgain)
        {
            Service.MeasureAgain();
            WaitFor(DriftPhase.Measuring);
        }

        _mount.Mount = _mount.Mount! with { Tracking = false };

        WaitFor(DriftPhase.Failed);
        var state = Service.Read();
        state.Note.ShouldBe(DriftNote.MountChanged);
        (state.ErrorArcminutes, state.Advice, state.BaseTurnArcminutes).ShouldBe((null, null, null));
        state.LastErrorArcminutes.ShouldBe(error);
        Ended();

        // The mount has moved: the next stage starts with nothing to compare with.
        _mount.Mount = _mount.Mount! with { Tracking = true };
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Read().LastErrorArcminutes.ShouldBeNull();
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        Feed(3);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().Advice.ShouldBeNull();
    }

    [Fact]
    public void A_stage_stopped_while_the_knob_is_turned_leaves_no_advice_standing()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning }, "the second report");
        var error = Service.Read().ErrorArcminutes!.Value;

        Service.Stop();
        Ended();

        var state = Service.Read();
        (state.Phase, state.ErrorArcminutes, state.Advice, state.LastErrorArcminutes).ShouldBe((DriftPhase.Idle, null, null, error));
    }

    [Fact]
    public void A_stage_that_is_done_keeps_its_error_as_the_present_one()
    {
        Measuring();
        Feed(0.1);
        WaitFor(DriftPhase.Done);
        Ended();

        Service.Read().ErrorArcminutes.ShouldNotBeNull();
        Service.Read().LastErrorArcminutes.ShouldBeNull();
    }

    [Fact]
    public void Measure_again_does_nothing_unless_the_stage_is_waiting_for_it()
    {
        Measuring();

        Service.MeasureAgain();

        Service.Read().Phase.ShouldBe(DriftPhase.Measuring);
    }

    [Fact]
    public void A_second_start_while_one_runs_is_refused()
    {
        Service.Start(DriftStage.Azimuth).ShouldBeTrue();

        Service.Start(DriftStage.Altitude).ShouldBeFalse();
    }

    [Fact]
    public void The_altitude_star_is_taken_at_the_height_on_the_chosen_side()
    {
        _settings = _settings with { Side = AltitudeSide.West, AltitudeTargetDegrees = 20 };
        _mount.Horizon = 6;

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        var target = Service.Read().Target!;
        var expected = DriftTargets.Altitude(51.5, 6.5, HorizonSide.West, 6, 20)!.Value;
        target.Target.ShouldBe(expected);
        (target.Side, target.HorizonDegrees).ShouldBe((HorizonSide.West, 6.0));
        target.Target.AltitudeDegrees.ShouldBe(26);
    }

    [Fact]
    public void The_height_is_taken_above_the_horizon_where_the_star_really_stands()
    {
        // 5 degrees up due east, but 8 where the star is, a little south of it.
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        _mount.HorizonAt = az => Math.Abs(az - 90) < 1e-9 ? 5 : 8;

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        var target = Service.Read().Target!;
        target.HorizonDegrees.ShouldBe(8);
        target.Target.AltitudeDegrees.ShouldBe(28, 1e-6);
    }

    [Fact]
    public void With_the_side_left_to_the_horizon_the_side_with_the_lower_horizon_is_chosen()
    {
        _mount.HorizonAt = az => az < 180 ? 25 : 5;

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Read().Target!.Side.ShouldBe(HorizonSide.West);
    }

    [Fact]
    public void With_the_side_left_to_the_horizon_the_lower_side_would_be_chosen_and_a_tie_goes_east()
    {
        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Read().Target!.Side.ShouldBe(HorizonSide.East);
    }

    [Fact]
    public void An_altitude_the_equator_does_not_reach_has_no_target()
    {
        _mount.Mount = new DriftMountInfo(true, 60, 6.5, true);
        _settings = _settings with { AltitudeTargetDegrees = 40 };

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(DriftNote.NoTarget);
        _world.ConnectAttempts.ShouldBe(0);
    }

    [Fact]
    public void A_target_the_mount_would_refuse_is_rejected_with_the_reason_before_PHD2_or_the_question()
    {
        _mount.Refusal = "The target is outside the limits of the mount";

        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);

        var state = Service.Read();
        (state.Note, state.Detail).ShouldBe((DriftNote.TargetRefused, "The target is outside the limits of the mount"));
        _world.ConnectAttempts.ShouldBe(0);
        _mount.Slews.ShouldBeEmpty();
        state.Azimuth.Status.ShouldBe(DriftStatus.NotStarted);
    }

    [Fact]
    public void A_drift_stage_that_would_not_fit_before_the_limit_says_so_and_does_not_slew()
    {
        // Six minutes: two for PHD2 to settle, and four of measurement.
        _settings = _settings with { SettleTimeoutSeconds = 120, MeasurementMinutes = 4, ConfirmEachSlew = false };
        _mount.Minutes = 5.9;
        _world.AppState = "Guiding";

        Service.Start(DriftStage.Azimuth);
        Until(() => Service.Read().Phase is DriftPhase.Measuring or DriftPhase.Failed, "the stage to measure or fail");

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Failed, DriftNote.NoRoomBeforeLimit));
        Ended();
        state.Azimuth.Status.ShouldBe(DriftStatus.NotStarted);
        _mount.Slews.ShouldBeEmpty();
        // PHD2 was not so much as connected to, and guides on.
        _world.ConnectAttempts.ShouldBe(0);
        _world.Made().ShouldBeEmpty();
        _world.AppState.ShouldBe("Guiding");
        using var words = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var text = words.GetRequiredService<IStringLocalizer<Strings>>();
        DriftBarText.Note(text, state).ShouldNotBeNull().ShouldStartWith(
            "The star reaches the meridian limit in 5 min, before the measurement would end: the stage can take 6 min.");
    }

    [Fact]
    public void A_drift_stage_with_room_goes_on_as_before()
    {
        _settings = _settings with { SettleTimeoutSeconds = 120, MeasurementMinutes = 4, ConfirmEachSlew = false };
        _mount.Minutes = 6;

        Service.Start(DriftStage.Azimuth);
        Until(() => Service.Read().Phase is DriftPhase.Measuring or DriftPhase.Failed, "the stage to measure or fail");

        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Measuring, DriftNote.None));
        _mount.Slews.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(0, DriftNote.NoMount)]
    [InlineData(1, DriftNote.AltAzMount)]
    [InlineData(2, DriftNote.TrackingOff)]
    public void A_mount_that_cannot_do_it_says_so_before_PHD2_is_asked(int which, DriftNote note)
    {
        _mount.Mount = which switch
        {
            0 => null,
            1 => new DriftMountInfo(false, 51.5, 6.5, true),
            _ => new DriftMountInfo(true, 51.5, 6.5, false)
        };

        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(note);
        _world.ConnectAttempts.ShouldBe(0);
    }

    [Fact]
    public void PHD2_not_running_says_so_and_changes_nothing()
    {
        _world.Refuse = true;

        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);

        var state = Service.Read();
        state.Note.ShouldBe(DriftNote.PhdNotRunning);
        state.Detail!.ShouldContain("did not answer");
        _mount.Slews.ShouldBeEmpty();
        _world.Made().ShouldBeEmpty();
    }

    [Fact]
    public void PHD2_without_its_camera_or_without_a_calibration_stops_the_stage_and_is_never_asked_to_calibrate()
    {
        _world.Connected = false;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);
        Service.Read().Note.ShouldBe(DriftNote.PhdNotConnected);
        Ended();

        _world.Connected = true;
        _world.Calibrated = false;
        Service.Start(DriftStage.Azimuth);
        Until(() => Service.Read().Note == DriftNote.PhdNotCalibrated, "the note");

        _world.Made().ShouldNotContain(c => c.StartsWith("set_dec") || c.StartsWith("guide") || c.Contains("calib"));
        _mount.Slews.ShouldBeEmpty();
    }

    [Fact]
    public void A_slew_that_fails_says_why_and_PHD2_is_left_as_it_was()
    {
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Slewing);

        _mount.Slew.SetException(new InvalidOperationException("The mount did not reach the target"));
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(DriftNote.SlewFailed);
        Service.Read().Detail.ShouldBe("The mount did not reach the target");
        Ended();
        _world.DecMode.ShouldBe("Auto");
        _world.Made().ShouldNotContain("set_dec:Off");
    }

    [Fact]
    public void Stop_while_slewing_aborts_the_slew_and_leaves_PHD2_alone()
    {
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Slewing);

        Service.Stop();
        Ended();

        _mount.Aborts.ShouldBeGreaterThan(0);
        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        _world.Made().ShouldNotContain("set_dec:Off");
        _world.DecMode.ShouldBe("Auto");
    }

    // As a Park, a GoTo or the watchdog's park does: the slew ends cancelled, and not by the stage.
    [Fact]
    public void A_slew_that_another_command_takes_over_ends_the_stage_which_does_not_abort_that_command()
    {
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Slewing);

        _mount.Slew.SetCanceled();
        Ended();

        _mount.Aborts.ShouldBe(0, "what the mount does now is the other command's");
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.MountChanged));
    }

    [Fact]
    public void Stop_while_asked_to_confirm_ends_the_stage_without_a_slew()
    {
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Stop();
        Ended();

        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        _mount.Slews.ShouldBeEmpty();
        Service.Read().Azimuth.Status.ShouldBe(DriftStatus.NotStarted);
    }

    [Fact]
    public void Stop_while_measuring_restores_the_guide_mode_and_stops_guiding()
    {
        _world.DecMode = "North";
        Measuring();
        _world.DecMode.ShouldBe("Off");

        Service.Stop();
        Ended();

        _world.DecMode.ShouldBe("North");
        _world.Made().ShouldContain("stop_capture");
        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        Service.Read().Note.ShouldBe(DriftNote.None, "stopping guiding is not the person stopping it by hand");
        _mount.Aborts.ShouldBe(0, "it is not a slew");
    }

    [Fact]
    public void Closing_the_server_mid_measurement_restores_the_guide_mode()
    {
        // Closing waits no longer than this for PHD2 to be put back, and what it put back is looked at straight after:
        // long enough that a slow computer is not left part way through it.
        _fast = _fast with { RestoreTimeout = TimeSpan.FromSeconds(30) };
        _world.DecMode = "Auto";
        Measuring();
        Feed(1, minutes: 1);

        Service.Dispose();

        _world.DecMode.ShouldBe("Auto");
        Guide.Disposed.ShouldBeTrue();
    }

    [Fact]
    public void A_stage_can_be_started_again_after_it_was_stopped_or_failed()
    {
        _mount.Refusal = "no";
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);
        Ended();
        _mount.Refusal = null;

        Service.Start(DriftStage.Azimuth).ShouldBeTrue();

        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Read().Note.ShouldBe(DriftNote.None);
    }

    [Fact]
    public void Losing_the_star_for_longer_than_the_limit_pauses_and_nothing_is_slewed()
    {
        Measuring();
        Feed(1, minutes: 1);
        var slews = _mount.Slews.Count;

        Guide.Say(new PhdEvent(PhdEventKind.StarLost, "lost"));
        WaitFor(DriftPhase.Paused);

        Service.Read().Note.ShouldBe(DriftNote.StarLost);
        Service.Read().Phd.ShouldBe(DriftPhdLink.StarLost);
        _mount.Slews.Count.ShouldBe(slews);
    }

    [Fact]
    public void The_star_coming_back_resumes_with_the_measurement_started_again()
    {
        Measuring();
        Feed(1, minutes: 1);
        Guide.Say(new PhdEvent(PhdEventKind.StarLost, ""));
        WaitFor(DriftPhase.Paused);

        Guide.Emit(new PhdSample(_clock, 0, 0));
        Until(() => Service.Read().Phase == DriftPhase.Measuring, "the resume");

        Service.Read().Note.ShouldBe(DriftNote.None);
        Service.Read().Samples.Count.ShouldBe(1, "the gap would have bent the line, so it started again");
    }

    [Fact]
    public void A_star_lost_only_briefly_does_not_pause()
    {
        // The clock is the test's own, so that the star is back just inside the limit however slow the computer.
        _time = new FakeTimeProvider();
        Measuring();
        Feed(1, minutes: 1);
        var count = Service.Read().Samples.Count;

        Guide.Say(new PhdEvent(PhdEventKind.StarLost, ""));
        _time.Advance(_fast.StarLostLimit - TimeSpan.FromMilliseconds(1));
        Service.Read().Phd.ShouldBe(DriftPhdLink.StarLost);
        Guide.Emit(new PhdSample(_clock, 0, 1));
        _time.Advance(_fast.StarLostLimit);

        Service.Read().Phase.ShouldBe(DriftPhase.Measuring);
        // A pause, even one since ended, would have started the measurement again.
        Service.Read().Samples.Count.ShouldBe(count + 1);
    }

    [Fact]
    public void The_person_stopping_guiding_in_PHD2_pauses_at_once_and_starting_it_again_resumes()
    {
        Measuring();
        Feed(1, minutes: 1);

        Guide.Say(new PhdEvent(PhdEventKind.GuidingStopped, ""));
        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(DriftNote.GuidingStopped);

        Guide.Emit(new PhdSample(_clock, 0, 0));
        Until(() => Service.Read().Phase == DriftPhase.Measuring, "the resume");
    }

    [Fact]
    public void A_lost_connection_pauses_reconnects_and_guides_on()
    {
        Measuring();
        Feed(1, minutes: 1);
        var first = Guide;
        _world.AppState = "Stopped";
        // The reconnection is held until the pause has been seen: left to itself it comes within a few hundredths of
        // a second, and a computer busy for that long would never see the pause at all.
        var hold = _world.HoldConnect = new TaskCompletionSource();

        first.Drop();
        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
        _world.HoldConnect = null;
        hold.SetResult();

        Until(() => Service.Read().Phase == DriftPhase.Measuring, "the reconnect");
        _world.Guides.Count.ShouldBe(2);
        first.Disposed.ShouldBeTrue();
        _world.Made().Skip(6).ShouldBe(["set_dec:Off", "loop", "find_star", "guide:1.5:10:60"]);
    }

    // From the review of 2026-12-24: PHD2 closed by its owner says it has stopped guiding first, and then its socket goes.
    [Theory]
    [InlineData("stopped")]
    [InlineData("star")]
    [InlineData("frames")]
    public void PHD2_closed_while_the_measurement_is_paused_is_reconnected_to_and_the_measurement_goes_on(string paused)
    {
        // The limit on frames is short, so the clock is the test's own: on the computer's, one busy for that long
        // after the reconnection would have the measurement paused again before it was seen to go on.
        if (paused == "frames")
        {
            _fast = _fast with { NoFramesLimit = TimeSpan.FromMilliseconds(150) };
            _time = new FakeTimeProvider();
        }
        Measuring();
        Feed(1, minutes: 1);
        var first = Guide;
        if (paused != "frames")
            first.Say(new PhdEvent(paused == "stopped" ? PhdEventKind.GuidingStopped : PhdEventKind.StarLost, ""));
        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(paused switch
        {
            "stopped" => DriftNote.GuidingStopped, "star" => DriftNote.StarLost, _ => DriftNote.NoFrames
        });
        _world.AppState = "Stopped";
        _world.Refuse = true;
        var attempts = _world.ConnectAttempts;

        first.Drop();

        Until(() => Service.Read() is { Note: DriftNote.ConnectionLost, Phd: DriftPhdLink.Off }, "PHD2 said to be gone");
        Service.Read().Phase.ShouldBe(DriftPhase.Paused);
        Until(() => _world.ConnectAttempts > attempts + 1, "tries at reconnecting");

        _world.Refuse = false;
        Until(() => Service.Read() is { Phase: DriftPhase.Measuring, Phd: DriftPhdLink.Guiding }, "the reconnect");
        first.Disposed.ShouldBeTrue();
        Service.Read().Samples.ShouldBeEmpty("the gap would bend the line");
        _world.Made().TakeLast(4).ShouldBe(["set_dec:Off", "loop", "find_star", "guide:1.5:10:60"]);

        Feed(0.1);
        WaitFor(DriftPhase.Done);
        Ended();
        _world.DecMode.ShouldBe("Auto");
        _owed.Mode.ShouldBeNull();
    }

    [Fact]
    public void A_stop_after_PHD2_was_closed_while_paused_puts_the_guide_mode_back_when_it_is_there_again()
    {
        Measuring();
        Guide.Say(new PhdEvent(PhdEventKind.GuidingStopped, ""));
        WaitFor(DriftPhase.Paused);
        _world.Refuse = true;
        Guide.Drop();
        Until(() => Service.Read().Note == DriftNote.ConnectionLost, "PHD2 said to be gone");
        _owed.Mode.ShouldBe("Auto", "still owed while PHD2 is away");

        _world.Refuse = false;
        Service.Stop();
        Ended();

        _world.DecMode.ShouldBe("Auto");
        _owed.Mode.ShouldBeNull();
    }

    [Fact]
    public void A_stop_with_the_connection_gone_still_puts_the_guide_mode_back()
    {
        _world.DecMode = "Auto";
        Measuring();
        _world.Refuse = true;

        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        _world.Refuse = false;
        Service.Stop();
        Ended();

        _world.DecMode.ShouldBe("Auto");
    }

    [Fact]
    public void PHD2s_own_message_is_kept_for_the_card()
    {
        Measuring();

        Guide.Say(new PhdEvent(PhdEventKind.Alert, "Camera disconnected"));

        Until(() => Service.Read().PhdMessage == "Camera disconnected", "the alert");
    }

    [Fact]
    public void Each_stage_keeps_its_own_standing()
    {
        Measuring();
        Feed(0.3);
        WaitFor(DriftPhase.Done);
        Ended();

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        var state = Service.Read();
        (state.Azimuth.Status, state.Altitude.Status).ShouldBe((DriftStatus.Done, DriftStatus.Measuring));
        state.Stage.ShouldBe(DriftStage.Altitude);
        state.Samples.ShouldBeEmpty();
    }

    [Fact]
    public void Each_stage_is_logged_with_its_target_and_its_figures()
    {
        Measuring();
        Feed(1);
        WaitFor(DriftPhase.Adjusting);

        string[] Lines()
        {
            lock (_log.Lines) return [.. _log.Lines.Where(l => l.Category == MonitorCategory.Alignment).Select(l => l.Message)];
        }

        // The phase changes a moment before the report is written.
        Until(() => Lines().Any(l => l.Contains("samples")), "the report");
        var lines = Lines();

        lines.ShouldContain(l => l.StartsWith("Drift Azimuth: target RA 6.5000 h, Dec 10.0"));
        lines.ShouldContain(l => l.Contains("19 samples") && l.Contains("slope 1.000 arcsec/min") && l.Contains("error 3.8 arcmin"));
    }

    // ---- What the pointing model is given (spec section 6.5) ----------------------------------------------

    [Fact]
    public void A_finished_stage_with_a_good_drift_is_offered_to_the_pointing_model_with_its_hour_angle_and_refraction()
    {
        _settings = _settings with { MeasurementMinutes = 4 };
        var readings = new List<DriftReading>();
        Service.ReferenceMeasured += readings.Add;
        Measuring();

        Feed(0.3, minutes: 4);
        WaitFor(DriftPhase.Done);
        Ended();

        var reading = readings.ShouldHaveSingleItem();
        reading.Stage.ShouldBe(DriftStage.Azimuth);
        reading.SlopeArcsecondsPerMinute.ShouldBe(0.3, 1e-6);
        // The star stands at the sidereal time, and the middle of a four minute run was two minutes ago.
        reading.HourAngleRadians.ShouldBe(-2.0 / 60 * 1.0027379 * Math.PI / 12, 1e-6);
        reading.Declination.ShouldBe(10);
        reading.RefractionRateArcsecondsPerMinute.ShouldBe(
            DriftRefraction.DeclinationRateArcsecondsPerMinute(51.5, reading.HourAngleRadians, 10), 1e-9);
    }

    [Fact]
    public void A_stage_with_under_twenty_guide_steps_is_not_offered()
    {
        var readings = new List<DriftReading>();
        Service.ReferenceMeasured += readings.Add;
        Measuring();

        Feed(0.3); // three minutes at one step in ten seconds is 19 steps
        WaitFor(DriftPhase.Done);
        Ended();

        readings.ShouldBeEmpty();
    }

    [Fact]
    public void A_stage_that_still_needs_adjusting_is_not_offered()
    {
        _settings = _settings with { MeasurementMinutes = 4 };
        var readings = new List<DriftReading>();
        Service.ReferenceMeasured += readings.Add;
        Measuring();

        Feed(1, minutes: 4);
        WaitFor(DriftPhase.Adjusting);

        readings.ShouldBeEmpty();
    }

    [Fact]
    public void Measuring_again_after_the_knob_says_the_pole_has_moved_once_and_only_while_adjusting()
    {
        var moved = 0;
        Service.PoleAdjusted += () => moved++;
        Service.MeasureAgain(); // nothing is running
        Measuring();
        Service.MeasureAgain(); // still measuring
        Feed(1);
        WaitFor(DriftPhase.Adjusting);

        Service.MeasureAgain();
        Service.MeasureAgain(); // the second finds it already measuring again

        moved.ShouldBe(1);
    }

    // ---- From the review of 2026-12-23 --------------------------------------------------------------------

    private void MeasuringAltitude()
    {
        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
    }

    // The star's hour angle in the middle of a run of these minutes, hours.
    private double Middle(double minutes) => Service.Read().Target!.Target.HourAngleHours - minutes / 2 / 60 * 1.0027379;

    [Fact]
    public void The_altitude_error_is_worked_out_by_how_much_of_it_the_star_shows()
    {
        MeasuringAltitude();

        Feed(2);
        WaitFor(DriftPhase.Adjusting);

        Service.Read().ErrorArcminutes!.Value.ShouldBe(PolarError.FromDrift(2, PolarError.Shows(true, Middle(3))), 1e-6);
    }

    [Fact]
    public void A_star_too_near_the_meridian_to_show_the_altitude_error_is_refused()
    {
        _mount.Mount = new DriftMountInfo(true, 55, 6.5, true);
        _mount.Horizon = 10;
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(DriftNote.TooNearMeridian);
        _world.ConnectAttempts.ShouldBe(0);
    }

    [Fact]
    public void An_azimuth_star_behind_the_horizon_profile_is_refused()
    {
        _mount.Horizon = 50; // it stands at 48.5

        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(DriftNote.TargetRefused);
        Service.Read().Detail!.ShouldContain("horizon");
    }

    // Refraction moves the star in declination too, and which way cannot be told until the camera's sense is known.
    [Fact]
    public void Refraction_is_said_beside_the_altitude_figure_and_keeps_the_stage_from_being_done()
    {
        _settings = _settings with { MeasurementMinutes = 4 };
        var readings = new List<DriftReading>();
        Service.ReferenceMeasured += readings.Add;
        MeasuringAltitude();

        Feed(0.1, minutes: 4);
        WaitFor(DriftPhase.Adjusting);
        Until(() => readings.Count == 1, "the reading for the pointing model: it is as near as can be measured");

        var h = Middle(4);
        var expected = PolarError.FromDrift(
            DriftRefraction.DeclinationRateArcsecondsPerMinute(51.5, h * Math.PI / 12, 0), PolarError.Shows(true, h));
        expected.ShouldBeGreaterThan(2);
        Service.Read().RefractionArcminutes!.Value.ShouldBe(expected, 1e-3);
        Service.Read().Altitude.Status.ShouldBe(DriftStatus.Adjusting);
    }

    [Fact]
    public void The_altitude_stage_is_done_when_refraction_against_it_still_leaves_it_under_the_target()
    {
        _settings = _settings with { TargetAccuracyArcminutes = 6 };
        MeasuringAltitude();

        Feed(0.1);
        WaitFor(DriftPhase.Done);

        Service.Read().Altitude.Status.ShouldBe(DriftStatus.Done);
    }

    [Fact]
    public void The_azimuth_figure_is_given_as_the_turn_at_the_base_too()
    {
        Measuring();

        Feed(1);
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.BaseTurnArcminutes!.Value.ShouldBe(state.ErrorArcminutes!.Value / Math.Cos(51.5 * Math.PI / 180), 1e-9);
        state.RefractionArcminutes.ShouldBeNull();
    }

    [Fact]
    public void Losing_the_star_while_a_knob_is_turned_does_not_pause_and_measure_again_finds_a_new_one()
    {
        // The clock is the test's own: a pause for the star would be made as it is moved past the limit, and not later.
        _time = new FakeTimeProvider();
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        var made = _world.Made().Length;

        Guide.Say(new PhdEvent(PhdEventKind.StarLost, ""));
        _time.Advance(_fast.StarLostLimit * 2);
        Guide.Say(new PhdEvent(PhdEventKind.GuidingStopped, ""));
        Service.Read().Phase.ShouldBe(DriftPhase.Adjusting);

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        _world.Made().Skip(made).ShouldBe(["set_dec:Off", "loop", "find_star", "guide:1.5:10:60"]);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning }, "the second report");
    }

    [Fact]
    public void The_guide_mode_is_noted_before_it_is_turned_off_and_the_note_goes_when_it_is_back()
    {
        Measuring();
        _owed.Mode.ShouldBe("Auto");
        Service.Read().DecModeOwed.ShouldBeNull("the stage is still running");

        Service.Stop();
        Ended();

        (_owed.Mode, _world.DecMode, Service.Read().DecModeOwed).ShouldBe((null, "Auto", null));
    }

    [Theory]
    [InlineData("Off", "North")]  // left Off by a run that ended without putting it back
    [InlineData("Auto", "Auto")]  // the owner has since set it themselves
    public void A_note_from_an_earlier_run_is_used_only_while_the_mode_is_still_off(string now, string restored)
    {
        _owed.Mode = "North";
        _world.DecMode = now;
        Measuring();

        Service.Stop();
        Ended();

        _world.DecMode.ShouldBe(restored);
        _owed.Mode.ShouldBeNull();
    }

    [Fact]
    public async Task A_guide_mode_that_could_not_be_put_back_is_said_and_can_be_tried_again()
    {
        Measuring();
        _world.RefuseRestore = true;
        Service.Stop();
        Ended();
        Service.Read().DecModeOwed.ShouldBe("Auto");
        _world.DecMode.ShouldBe("Off");

        _world.RefuseRestore = false;
        await Service.RestoreDecGuiding();

        (_world.DecMode, _owed.Mode, Service.Read().DecModeOwed).ShouldBe(("Auto", null, null));
    }

    [Fact]
    public void A_stop_that_PHD2_dawdles_over_does_not_keep_the_guide_mode_off()
    {
        Measuring();
        _world.SlowStop = true;

        Service.Stop();
        Ended();

        _world.DecMode.ShouldBe("Auto");
    }

    private static readonly DriftMountInfo Pointing =
        new(true, 51.5, 6.5, true, false, PierSide.East, new EquatorialCoordinates(6.5, 10));

    [Theory]
    [InlineData("gone", DriftNote.NoMount)]
    [InlineData("tracking", DriftNote.MountChanged)]
    [InlineData("slewing", DriftNote.MountChanged)]
    [InlineData("flipped", DriftNote.MountChanged)]
    [InlineData("moved", DriftNote.MountChanged)]
    public void A_mount_that_is_moved_or_stops_ends_the_stage(string what, DriftNote note)
    {
        _mount.Mount = Pointing;
        Measuring();

        _mount.Mount = what switch
        {
            "gone" => null,
            "tracking" => Pointing with { Tracking = false },
            "slewing" => Pointing with { Slewing = true },
            "flipped" => Pointing with { Side = PierSide.West },
            _ => Pointing with { Pointing = new EquatorialCoordinates(6.5, 12) }
        };

        WaitFor(DriftPhase.Failed);
        Service.Read().Note.ShouldBe(note);
        Ended();
        _world.DecMode.ShouldBe("Auto");
    }

    [Fact]
    public void A_question_left_waiting_asks_again_with_a_fresh_target()
    {
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        _mount.Mount = _mount.Mount! with { SiderealHours = 7.5 };

        Service.Confirm();
        Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved }, "the second question");
        Service.Read().Target!.Target.RightAscensionHours.ShouldBe(7.5);
        _mount.Slews.ShouldBeEmpty();

        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.ShouldBe([new EquatorialCoordinates(7.5, 10)]);
    }

    [Fact]
    public void Measuring_again_long_after_slews_to_a_fresh_star_first()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        _mount.Mount = _mount.Mount! with { SiderealHours = 7.5 };

        Service.MeasureAgain();
        Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved }, "the question");
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(2);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning }, "the second report");
    }

    [Fact]
    public void PHD2_is_stopped_before_the_mount_slews()
    {
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Confirm();
        WaitFor(DriftPhase.Slewing);

        _world.Made().ShouldContain("stop_capture");
    }

    [Fact]
    public void PHD2_sending_no_frames_pauses_the_stage_until_they_come()
    {
        // Read when the service is made, which is at its first use. The clock is the test's own, so that the limit is
        // passed when the test waits for it and at no other time, however slow the computer.
        _fast = _fast with { NoFramesLimit = TimeSpan.FromMilliseconds(400) };
        _time = new FakeTimeProvider();
        Measuring();
        Guide.Emit(new PhdSample(_clock, 0, 5));
        Service.Read().Samples.Count.ShouldBe(1);

        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(DriftNote.NoFrames);
        Service.Read().Samples.Count.ShouldBe(1, "nothing is thrown away until frames come again");
        _clock += 600;

        // The frames come again, all at once and so well inside the limit: the measurement goes on, from a new start.
        Feed(1);
        WaitFor(DriftPhase.Adjusting);

        var state = Service.Read();
        state.Note.ShouldBe(DriftNote.None);
        state.Samples.Count.ShouldBe(19, "the sample from before the pause is not in the line");
        state.Fit!.SlopeArcsecondsPerMinute.ShouldBe(1, 1e-6);
        lock (_log.Lines) _log.Lines.Select(l => l.Message).ShouldContain("Drift Azimuth: resumed");
    }

    [Fact]
    public void A_reconnection_that_fails_half_way_leaves_nothing_listening()
    {
        Measuring();
        Feed(1, minutes: 1);
        _world.AppState = "Stopped";
        _world.FailFinds = 3; // every try of the first reconnection
        // Held until the pause has been seen, which is otherwise over in a tenth of a second.
        var hold = _world.HoldConnect = new TaskCompletionSource();

        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        _world.HoldConnect = null;
        hold.SetResult();
        Until(() => Service.Read().Phase == DriftPhase.Measuring, "the second reconnection");

        _world.Guides.Count.ShouldBeGreaterThanOrEqualTo(3);
        _world.Guides.SkipLast(1).ShouldAllBe(g => g.Disposed);
    }

    // ---- From the review of 2026-12-24: the advice is drawn from the errors, not from the slopes ------------

    // The drift an altitude error of these arc minutes gives the star in the middle of a run that ends now.
    private double DriftOf(double errorArcminutes, double minutes = 3)
    {
        var hours = _mount.Mount!.SiderealHours - minutes / 2 / 60 * 1.0027379 - Service.Read().Target!.Target.RightAscensionHours;
        hours = ((hours + 12) % 24 + 24) % 24 - 12;
        return errorArcminutes * PolarError.Shows(true, hours) / PolarError.ArcminutesPerDrift;
    }

    private void Carry(double hours) => _mount.Mount = _mount.Mount! with { SiderealHours = _mount.Mount!.SiderealHours + hours };

    // One measurement of the altitude star carried nine degrees, then another of a fresh one, with these errors; a negative one drifts the other way.
    private void AcrossAFreshStar(double latitude, AltitudeSide side, double before, double after, double sign = 1)
    {
        _mount.Mount = _mount.Mount! with { LatitudeDegrees = latitude };
        _settings = _settings with { Side = side, AltitudeTargetDegrees = 20 };
        MeasuringAltitude();
        Carry(0.6);
        Feed(sign * DriftOf(before), noise: 0.2);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().ErrorArcminutes!.Value.ShouldBe(before, 0.05);

        Carry(0.1);
        Service.MeasureAgain();
        Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved }, "the question");
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(2);
        Feed(sign * DriftOf(after), noise: 0.2);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the second report");
        Service.Read().ErrorArcminutes!.Value.ShouldBe(Math.Abs(after), 0.05);
    }

    // The star carried west shows less or more of the same error than the fresh one does: its slope differs, the error does not.
    [Theory]
    [InlineData(51.5, AltitudeSide.East, 1)]
    [InlineData(51.5, AltitudeSide.East, -1)]
    [InlineData(51.5, AltitudeSide.West, 1)]
    [InlineData(-51.5, AltitudeSide.East, 1)]
    [InlineData(-51.5, AltitudeSide.West, -1)]
    public void An_error_that_has_not_changed_gives_no_advice_to_turn_though_the_fresh_star_drifts_at_another_rate(
        double latitude, AltitudeSide side, double sign)
    {
        AcrossAFreshStar(latitude, side, 8, 8, sign);

        Service.Read().Advice.ShouldBe(NudgeAdvice.Unclear);
    }

    // In the east the fresh star shows more of the error, so a turn that cut it by a tenth leaves the slope as it was.
    [Fact]
    public void A_turn_that_cut_the_error_by_a_tenth_says_keep_turning_across_a_fresh_star()
    {
        AcrossAFreshStar(51.5, AltitudeSide.East, 8, 7.2);

        Service.Read().Advice.ShouldBe(NudgeAdvice.KeepTurning);
    }

    // In the west the fresh star shows less of it, which would hide a turn the wrong way.
    [Theory]
    [InlineData(51.5)]
    [InlineData(-51.5)]
    public void A_wrong_turn_on_a_west_star_is_not_hidden_by_the_fresh_star(double latitude)
    {
        AcrossAFreshStar(latitude, AltitudeSide.West, 8, 8.8);

        Service.Read().Advice.ShouldBe(NudgeAdvice.TurnOtherWay);
    }

    [Fact]
    public void A_drift_the_other_way_on_the_fresh_star_still_says_the_knob_has_gone_past()
    {
        AcrossAFreshStar(51.5, AltitudeSide.East, 8, -3);

        Service.Read().Advice.ShouldBe(NudgeAdvice.Overshot);
    }

    // The same star, kept, shows less of the error as it climbs: that is not a turn of the knob either.
    [Fact]
    public void An_unchanged_error_on_one_star_carried_for_a_while_gives_no_clear_change()
    {
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        MeasuringAltitude();
        Feed(DriftOf(8), noise: 0.1);
        WaitFor(DriftPhase.Adjusting);

        Carry(0.5);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(1, "the star is kept");
        Feed(DriftOf(8), noise: 0.1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the second report");

        Service.Read().Advice.ShouldBe(NudgeAdvice.Unclear);
        Service.Read().ErrorArcminutes!.Value.ShouldBe(8, 0.05);
    }

    // ---- From the review of 2026-12-24: the low findings ---------------------------------------------------

    // D1. Taken where it shows 0.55 of the altitude error, the star is carried nine degrees towards the meridian while
    // a knob is turned, and then shows 0.42 of it: what is left of the azimuth error is magnified 2.2 times into the
    // figure.
    // (Until the review of 2026-12-25 a star that showed 0.51 was taken, and these tests used one.)
    private void AnAltitudeStarCarriedTooNearTheMeridian(double arcsecPerMinute)
    {
        _mount.Horizon = 11.3;
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20, TargetAccuracyArcminutes = 6 };
        MeasuringAltitude();
        PolarError.Shows(true, Service.Read().Target!.Target.HourAngleHours).ShouldBe(0.55, 0.005);
        Carry(0.6);
        Feed(arcsecPerMinute);
        Until(() => Service.Read().Phase is DriftPhase.Adjusting or DriftPhase.Done, "the report");
    }

    [Fact]
    public void A_star_carried_to_where_it_shows_too_little_of_the_error_is_said_and_is_no_reference()
    {
        var readings = new List<DriftReading>();
        Service.ReferenceMeasured += readings.Add;

        AnAltitudeStarCarriedTooNearTheMeridian(0.1);

        var state = Service.Read();
        PolarError.Shows(true, Middle(3) + 0.6).ShouldBeLessThan(PolarError.LeastShown);
        // When a stage is done is as it was: the figure is under the target, and that ends it.
        state.Phase.ShouldBe(DriftPhase.Done);
        state.Note.ShouldBe(DriftNote.StarShowsTooLittle);
        state.Advice.ShouldBeNull();
        readings.ShouldBeEmpty("it is not a reference for the pointing model");
    }

    [Fact]
    public void After_a_star_that_showed_too_little_measure_again_takes_a_fresh_one_and_no_advice_is_drawn_from_it()
    {
        _mount.Horizon = 11.3;
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        MeasuringAltitude();
        Feed(DriftOf(8), noise: 0.1);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().ErrorArcminutes!.Value.ShouldBe(8, 0.05);

        // Nine degrees on, the same star: under the limit of ten that brings a fresh one by itself.
        Carry(0.6);
        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(1, "the star is kept");
        Feed(DriftOf(4), noise: 0.1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Note: DriftNote.StarShowsTooLittle }, "the report");
        Service.Read().Advice.ShouldBeNull("half the error it may be, or the azimuth error magnified: no way to turn is given");

        Service.MeasureAgain();
        Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved }, "the question of a fresh star");
        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        _mount.Slews.Count.ShouldBe(2);
        PolarError.Shows(true, Service.Read().Target!.Target.HourAngleHours).ShouldBeGreaterThanOrEqualTo(PolarError.LeastShown);
        // Compared with the last figure that could be trusted, the 8 arc minutes, and not with the one that could not.
        Feed(DriftOf(7), noise: 0.1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the report of the fresh star");
        Service.Read().Advice.ShouldBe(NudgeAdvice.KeepTurning);
        Service.Read().Note.ShouldBe(DriftNote.None);
    }

    // D2. A stage that ends before it has had PHD2 do anything leaves PHD2 as it found it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Stop_or_cancel_at_the_slew_question_leaves_a_guiding_PHD2_guiding(bool confirmAgain)
    {
        _world.AppState = "Guiding";
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        if (confirmAgain)
        {
            // The question asked a second time, with a fresh target.
            _mount.Mount = _mount.Mount! with { SiderealHours = 7.5 };
            Service.Confirm();
            Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved }, "the second question");
        }

        Service.Stop();
        Ended();

        _world.Made().ShouldBe(["get_dec"], "PHD2 was asked its guide mode and nothing else");
        _world.AppState.ShouldBe("Guiding");
        Guide.Disposed.ShouldBeTrue();
    }

    [Fact]
    public void A_PHD2_that_is_guiding_without_a_calibration_to_show_is_not_stopped_by_the_stage_that_refuses_it()
    {
        _world.AppState = "Guiding";
        _world.Calibrated = false;

        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.PhdNotCalibrated);
        _world.Made().ShouldBeEmpty();
        _world.AppState.ShouldBe("Guiding");
        Guide.Disposed.ShouldBeTrue();
    }

    [Fact]
    public void A_mode_owed_from_an_earlier_run_is_still_put_back_by_a_stage_stopped_at_the_question()
    {
        _owed.Mode = "North";
        _world.DecMode = "Off";
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Stop();
        Ended();

        (_world.DecMode, _owed.Mode).ShouldBe(("North", null));
        _world.Made().ShouldNotContain("stop_capture");
    }

    [Fact]
    public void A_note_of_a_mode_owed_goes_when_PHD2_has_been_given_a_mode_since_though_the_stage_ends_at_the_question()
    {
        _owed.Mode = "North";
        _world.DecMode = "Auto";
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);

        Service.Stop();
        Ended();

        (_world.DecMode, _owed.Mode, Service.Read().DecModeOwed).ShouldBe(("Auto", null, null));
    }

    // D3, D7. The watch on the mount while the star is found and while PHD2 settles; and what it finds is not written
    // over by the step that was on its way.
    [Theory]
    [InlineData(DriftPhase.Acquiring, "tracking")]
    [InlineData(DriftPhase.Settling, "tracking")]
    [InlineData(DriftPhase.Settling, "slewing")]
    [InlineData(DriftPhase.Acquiring, "moved")]
    [InlineData(DriftPhase.Settling, "moved")]
    public void A_mount_that_changes_while_the_star_is_found_or_settles_ends_the_stage_and_it_stays_failed(
        DriftPhase during, string what)
    {
        _mount.Mount = Pointing;
        var hold = new TaskCompletionSource();
        if (during == DriftPhase.Acquiring) _world.HoldFind = hold;
        else _world.HoldGuide = hold;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(during);

        _mount.Mount = what switch
        {
            "tracking" => Pointing with { Tracking = false },
            "slewing" => Pointing with { Slewing = true },
            // A short move, over before the next look: the mount tracks again, somewhere else.
            _ => Pointing with { Pointing = new EquatorialCoordinates(6.5, 12) }
        };

        WaitFor(DriftPhase.Failed);
        // PHD2 answers the call that was waiting only now.
        hold.SetResult();
        Ended();
        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Failed, DriftNote.MountChanged));
        state.Azimuth.Status.ShouldBe(DriftStatus.NotStarted);
        _world.DecMode.ShouldBe("Auto");
    }

    // The measurement is over and its report on the way when the watch finds the mount not tracking: no report is made.
    [Fact]
    public void A_mount_that_stops_tracking_as_the_last_sample_comes_ends_the_stage_as_failed_with_no_error_given()
    {
        // The clock is the test's own: the watch looks at the mount when the test has it look, and at no other time.
        var time = new WatchedTime();
        _time = time;
        _mount.Mount = Pointing;
        Measuring();
        for (var t = 0; t < 180; t += 10) Guide.Emit(new PhdSample(_clock + t, 0.1, t / 60.0 / _world.Scale));
        Service.Read().Samples.Count.ShouldBe(18, "all but the last");
        // The order is forced, not left to which thread is the quicker. A frame after the last is taken in, and as the
        // service reads the clock for it, its lock held, the last sample comes and the watch looks at the mount: both
        // on this thread, which may take the lock again. The measurement has then ended and its report is on the way,
        // on a thread of its own, but cannot begin until the lock is let go, by when the stage has failed.
        (int Samples, DriftPhase Phase)? within = null;
        time.AtNextReading = () =>
        {
            Guide.Emit(new PhdSample(_clock + 180, 0.1, 3 / _world.Scale));
            _mount.Mount = Pointing with { Tracking = false };
            time.Advance(_fast.MountCheck);
            var seen = Service.Read();
            within = (seen.Samples.Count, seen.Phase);
        };

        Guide.Emit(new PhdSample(_clock + 190, 0.1, 3 / _world.Scale));
        Ended();

        within.ShouldBe((19, DriftPhase.Failed), "the measurement was whole, and the stage failed, in one step");
        var state = Service.Read();
        state.Samples.Count.ShouldBe(19, "the frame that came after the stage had failed is not counted");
        (state.Phase, state.Note).ShouldBe((DriftPhase.Failed, DriftNote.MountChanged));
        (state.ErrorArcminutes, state.Advice).ShouldBe((null, null));
        state.Azimuth.Status.ShouldBe(DriftStatus.NotStarted);
    }

    // The same, found while the report is being worked out: what was worked out is not published.
    [Fact]
    public void A_mount_that_stops_tracking_while_the_error_is_worked_out_ends_the_stage_as_failed_with_no_error_given()
    {
        // The clock is the test's own, so that nothing looks at the mount but the stage, which is held as it does.
        _time = new FakeTimeProvider();
        _mount.Mount = Pointing;
        Measuring();
        var (held, go) = (new TaskCompletionSource(), new TaskCompletionSource());
        _mount.Looked = () =>
        {
            if (held.TrySetResult()) go.Task.Wait();
        };
        Feed(1);
        // Waited for with the clock left alone: moved on, it would have the watch look at the mount, and be held.
        SessionHarness.Until(() => held.Task.IsCompleted, "the stage to look at the mount for its report");
        Service.Read().Phase.ShouldBe(DriftPhase.Reporting);

        _mount.Mount = Pointing with { Tracking = false };
        WaitFor(DriftPhase.Failed);
        go.SetResult();
        Ended();

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Failed, DriftNote.MountChanged));
        (state.ErrorArcminutes, state.Advice).ShouldBe((null, null));
        state.Fit.ShouldBeNull("nothing of the report is published");
        state.Azimuth.ShouldBe(new DriftStageState(DriftStatus.NotStarted, null));
    }

    // D4. A reconnection that ends after the stage has failed is closed, not taken up.
    [Fact]
    public void A_reconnection_that_ends_after_the_stage_has_failed_is_closed_and_does_not_listen_on()
    {
        // The stage's end waits this long for a reconnection that does not let go, as this one, held, does not: here no
        // time at all, so there is no limit that a slow computer could meet on one run and not on another. The limit is
        // over before the wait begins and before each call that puts PHD2 back, on every run, and the stand-in for
        // PHD2 answers those calls whatever their limit.
        _fast = _fast with { RestoreTimeout = TimeSpan.Zero };
        _mount.Mount = Pointing;
        Measuring();
        Feed(1, minutes: 1);
        _world.AppState = "Stopped";
        _world.HoldGuide = new TaskCompletionSource();
        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        Until(() => _world.Made().Count(c => c.StartsWith("guide")) == 2, "the reconnection to wait for PHD2 to settle");

        _mount.Mount = Pointing with { Tracking = false };
        WaitFor(DriftPhase.Failed);
        Ended();
        _world.HoldGuide.SetResult();

        Until(() =>
        {
            lock (_world.Guides) return _world.Guides.All(g => g.Disposed);
        }, "every connection to PHD2 to be closed");
        Service.Read().Phase.ShouldBe(DriftPhase.Failed);
        Service.Read().Phd.ShouldBe(DriftPhdLink.Off);
    }

    // D5. The mode owed is not put back under a stage that started while PHD2 was being reached.
    [Fact]
    public async Task A_stage_does_not_start_while_a_mode_owed_is_being_put_back()
    {
        _owed.Mode = "Auto";
        _world.DecMode = "Off";
        _world.HoldConnect = new TaskCompletionSource();
        var restoring = Service.RestoreDecGuiding();
        Until(() => _world.ConnectAttempts == 1, "PHD2 to be reached for");

        Service.Start(DriftStage.Azimuth).ShouldBeFalse("its declination guiding would be turned back on under it");
        Service.Read().Phase.ShouldBe(DriftPhase.Idle);

        _world.HoldConnect.SetResult();
        _world.HoldConnect = null;
        await restoring;
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
        Service.Start(DriftStage.Azimuth).ShouldBeTrue();
        WaitFor(DriftPhase.AwaitingConfirm);
        _world.Made().Count(c => c.StartsWith("set_dec")).ShouldBe(1, "put back once, and not by the stage");
    }

    // D6. With a horizon that climbs towards the meridian, the star stands the set height above it where it really is.
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.1)]
    public void The_altitude_star_stands_the_set_height_above_a_sloping_horizon(double slope)
    {
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        _mount.HorizonAt = az => 5 + slope * Math.Clamp(az - 90, 0, 90);

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        var target = Service.Read().Target!;
        var horizon = _mount.HorizonAt(target.Target.AzimuthDegrees);
        (target.Target.AltitudeDegrees - horizon).ShouldBeGreaterThan(19.9);
        target.HorizonDegrees!.Value.ShouldBe(horizon, 0.06);
    }

    // A tree: the horizon goes up and down as the star is moved, and placing the star never settles.
    [Fact]
    public void Where_the_horizon_goes_up_and_down_the_altitude_star_is_taken_above_the_highest_met()
    {
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 10 };
        // The horizon is at 5 degrees all round but for a tree, 15 degrees high from azimuth 105 to 115. Ten degrees
        // above the 5 the star stands behind the tree, at azimuth 110; ten above the tree it stands clear of it, at
        // 126, where the horizon is at 5 again; and so on, for ever.
        _mount.HorizonAt = az => az is >= 105 and <= 115 ? 15 : 5;

        Service.Start(DriftStage.Altitude);
        Until(() => Service.Read().Phase is DriftPhase.AwaitingConfirm or DriftPhase.Failed, "the star to be chosen");

        Service.Read().Phase.ShouldBe(DriftPhase.AwaitingConfirm, Service.Read().Note.ToString());
        var target = Service.Read().Target!;
        target.HorizonDegrees.ShouldBe(15);
        target.Target.AltitudeDegrees.ShouldBe(25, 1e-6);
        target.Target.AzimuthDegrees.ShouldBe(126, 0.5);
        // Behind the tree.
        DriftTargets.Altitude(51.5, 6.5, HorizonSide.East, 5, 10)!.Value.AzimuthDegrees.ShouldBe(110, 0.5);
    }

    [Fact]
    public void A_horizon_that_climbs_faster_than_the_star_can_has_no_target_on_that_side()
    {
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        _mount.HorizonAt = az => az < 180 ? 5 + 0.2 * Math.Clamp(az - 90, 0, 90) : 10;

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.Failed);

        Service.Read().Note.ShouldBe(DriftNote.NoTarget);
        _world.ConnectAttempts.ShouldBe(0);
    }

    [Fact]
    public void With_the_side_left_to_the_horizon_the_other_side_is_taken_when_the_lower_one_has_no_star()
    {
        _settings = _settings with { Side = AltitudeSide.Auto, AltitudeTargetDegrees = 20 };
        // Lower due east than due west, but climbing fast towards the south-east, where the star would stand.
        _mount.HorizonAt = az => az < 180 ? 5 + 0.2 * Math.Clamp(az - 90, 0, 90) : 10;

        Service.Start(DriftStage.Altitude);
        WaitFor(DriftPhase.AwaitingConfirm);

        var target = Service.Read().Target!;
        (target.Side, target.HorizonDegrees).ShouldBe((HorizonSide.West, 10.0));
        target.Target.AltitudeDegrees.ShouldBe(30, 1e-6);
    }

    // D7. The sign of the error changes on one star, kept.
    [Fact]
    public void A_drift_the_other_way_on_the_same_star_says_the_knob_has_gone_past()
    {
        Measuring();
        Feed(2, noise: 0.1);
        WaitFor(DriftPhase.Adjusting);

        Service.MeasureAgain();
        WaitFor(DriftPhase.Measuring);
        Feed(-1, noise: 0.1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: not null }, "the second report");

        Service.Read().Advice.ShouldBe(NudgeAdvice.Overshot);
        _mount.Slews.Count.ShouldBe(1);
    }

    // D9. PHD2's connection lost before the stage has it measuring.
    [Fact]
    public void PHD2_lost_while_the_slew_question_waits_is_connected_to_again_before_the_mount_moves()
    {
        _world.DeadWhenDropped = true;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        var first = Guide;
        first.Drop();

        Service.Confirm();
        WaitFor(DriftPhase.Measuring);

        _world.Guides.Count.ShouldBe(2);
        first.Disposed.ShouldBeTrue();
        _mount.Slews.Count.ShouldBe(1);
        Feed(1);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().Samples.Count.ShouldBe(19, "the connection that went is not listened to");
    }

    [Fact]
    public void PHD2_gone_for_good_while_the_slew_question_waits_ends_the_stage_and_the_mount_is_not_slewed()
    {
        _world.DeadWhenDropped = true;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Guide.Drop();
        _world.Refuse = true;

        Service.Confirm();
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.PhdNotRunning);
        _mount.Slews.ShouldBeEmpty();
    }

    // As it is, and is left: lost while PHD2 settles, the stage ends saying PHD2 failed, and the guide mode is put back
    // through a fresh connection.
    [Fact]
    public void PHD2_lost_while_it_settles_ends_the_stage_and_the_guide_mode_is_put_back_when_it_can_be_reached()
    {
        _world.DeadWhenDropped = true;
        _world.HoldGuide = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        WaitFor(DriftPhase.Settling);
        _world.DecMode.ShouldBe("Off");

        Guide.Drop();
        var hold = _world.HoldGuide;
        _world.HoldGuide = null;
        hold.SetException(new PhdException("The connection to PHD2 closed"));
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.PhdFailed);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
        _world.Guides.Count.ShouldBe(2);
    }

    // As it is, and is left: the plot and the line of the last measurement stay, under a figure said as the last measured.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_plot_of_the_last_measurement_stays_after_a_stop_or_a_failure_with_its_figure_said_as_the_last(bool stopped)
    {
        _mount.Mount = Pointing;
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);

        if (stopped) Service.Stop();
        else _mount.Mount = Pointing with { Tracking = false };
        Ended();

        var state = Service.Read();
        state.Phase.ShouldBe(stopped ? DriftPhase.Idle : DriftPhase.Failed);
        state.Samples.Count.ShouldBe(19);
        state.Fit.ShouldNotBeNull().SlopeArcsecondsPerMinute.ShouldBe(2, 1e-6);
        state.ErrorArcminutes.ShouldBeNull();
        state.LastErrorArcminutes.ShouldNotBeNull();
        // The next stage starts with an empty plot.
        _mount.Mount = Pointing;
        Service.Start(DriftStage.Azimuth).ShouldBeTrue();
        Service.Read().Samples.ShouldBeEmpty();
        Service.Read().Fit.ShouldBeNull();
    }

    // ---- From the review of 2026-12-25 ---------------------------------------------------------------------

    // A stage that is done or has failed says so at once, while PHD2 is still being put back. One started then was
    // wiped by the end of the last: shown as idle with its question gone or its slew going on, and never ended.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stage_does_not_start_while_the_last_one_is_still_putting_PHD2_back(bool done)
    {
        Measuring();
        var stops = _world.Made().Count(c => c == "stop_capture");
        var hold = _world.HoldStop = new TaskCompletionSource();
        if (done) Feed(0.3);
        else _mount.Mount = _mount.Mount! with { Tracking = false };
        var ended = done ? DriftPhase.Done : DriftPhase.Failed;
        WaitFor(ended);
        Until(() => _world.Made().Count(c => c == "stop_capture") > stops, "the stage to be stopping PHD2");
        _mount.Mount = _mount.Mount! with { Tracking = true };

        Service.Start(DriftStage.Altitude).ShouldBeFalse("PHD2 is not yet as it was");

        Service.PuttingBack.ShouldBeTrue();
        var state = Service.Read();
        (state.Phase, state.Stage, state.Ending).ShouldBe((ended, DriftStage.Azimuth, true));
        WebUI.ViewModels.DriftCardView.CanStart(state).ShouldBeFalse("the card offers no start that would do nothing");
        hold.SetResult();
        Ended();
        state = Service.Read();
        (state.Phase, state.Ending, Service.PuttingBack).ShouldBe((ended, false, false));
        WebUI.ViewModels.DriftCardView.CanStart(state).ShouldBeTrue();
        Service.Start(DriftStage.Altitude).ShouldBeTrue();
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Read().Altitude.Status.ShouldBe(DriftStatus.Measuring);
    }

    // The phase stays as it was until PHD2 has been put back, so the card would still offer Measure again.
    [Fact]
    public void A_stage_stopped_while_it_waits_for_the_knob_says_that_it_is_ending()
    {
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Service.Read().Ending.ShouldBeFalse();
        var stops = _world.Made().Count(c => c == "stop_capture");
        var hold = _world.HoldStop = new TaskCompletionSource();

        Service.Stop();
        Until(() => _world.Made().Count(c => c == "stop_capture") > stops, "the stage to be stopping PHD2");

        var state = Service.Read();
        (state.Phase, state.Ending, Service.PuttingBack).ShouldBe((DriftPhase.Adjusting, true, true));
        WebUI.ViewModels.DriftCardView.CanMeasureAgain(state).ShouldBeFalse();
        WebUI.ViewModels.DriftCardView.NextButton(state).ShouldBeNull();
        hold.SetResult();
        Ended();
        state = Service.Read();
        (state.Phase, state.Ending, Service.PuttingBack).ShouldBe((DriftPhase.Idle, false, false));
    }

    // PHD2's socket dropped in the instant before the stage ended by itself. The reconnection went on after the stage
    // had put the guide mode back, turned it off again and set PHD2 guiding, with nothing left noted as owed.
    [Fact]
    public void A_reconnection_under_way_when_the_stage_ends_by_itself_does_not_turn_the_guide_mode_off_again()
    {
        // The clock is the test's own, so that nothing looks at the mount but the stage, which is held as it does.
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        _world.ConnectHeedsCancel = true;
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Carry(1);
        // The knob is turned, and the stage is held on its way to a fresh star: it still shows as waiting. The limit
        // is for a test that has failed, so that it leaves no thread held for ever.
        var (held, go) = (new TaskCompletionSource(), new TaskCompletionSource());
        _mount.Looked = () =>
        {
            if (held.TrySetResult()) go.Task.Wait(TimeSpan.FromSeconds(120));
        };
        Service.MeasureAgain();
        // Waited for with the clock left alone: moved on, it would have the watch look at the mount, and be held.
        SessionHarness.Until(() => held.Task.IsCompleted, "the stage to look at the mount");
        // PHD2 goes, and the reconnection is held as it reaches for it.
        var connect = _world.HoldConnect = new TaskCompletionSource();
        var attempts = _world.ConnectAttempts;
        Guide.Drop();
        Until(() => _world.ConnectAttempts > attempts, "the reconnection to reach for PHD2");
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
        _world.HoldConnect = null;

        // The stage goes on, is refused its fresh star by the mount and ends by itself: nobody stopped it. (It ended
        // here by asking the connection that had gone, until a stage measuring again on the same star waited for
        // the reconnection.)
        _mount.Refusal = "Below the horizon limit";
        go.SetResult();
        WaitFor(DriftPhase.Failed);
        Ended();
        Service.Read().Note.ShouldBe(DriftNote.TargetRefused);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
        // PHD2 answers the reconnection only now.
        connect.TrySetResult();
        AllClosed();

        (_world.DecMode, _owed.Mode, _world.AppState).ShouldBe(("Auto", null, "Stopped"));
        _world.Made().Last(c => c.StartsWith("set_dec")).ShouldBe("set_dec:Auto");
    }

    // The stage waits for the knob, the sky has carried its star far enough for a fresh one, and PHD2's socket drops in
    // the instant after Measure again is pressed: the reconnection is begun for a stage that is already on its way to
    // the slew question. It is left here held as it reaches for PHD2 ("connect"), as PHD2 looks for its star ("find"),
    // or with PHD2 told to guide in a call that is not given up ("guide"), and with the question asked.
    private TaskCompletionSource AtTheQuestionWithAReconnectionHeld(string at)
    {
        // The clock is the test's own, so that nothing looks at the mount but the stage, which is held as it does.
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        (_world.ConnectHeedsCancel, _world.FindHeedsCancel) = (true, true);
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        Carry(1);
        // The knob is turned, and the stage is held on its way to the fresh star: it still shows as waiting. The limit
        // is for a test that has failed, so that it leaves no thread held for ever: one that passes lets go long
        // before.
        var (held, go) = (new TaskCompletionSource(), new TaskCompletionSource());
        _mount.Looked = () =>
        {
            if (held.TrySetResult()) go.Task.Wait(TimeSpan.FromSeconds(120));
        };
        Service.MeasureAgain();
        // Waited for with the clock left alone: moved on, it would have the watch look at the mount, and be held.
        SessionHarness.Until(() => held.Task.IsCompleted, "the stage to look at the mount");
        // PHD2 is closed and started again, and the reconnection is held on its way.
        var hold = new TaskCompletionSource();
        if (at == "connect") _world.HoldConnect = hold;
        else if (at == "find") _world.HoldFind = hold;
        else _world.HoldGuide = hold;
        var (attempts, asked) = (_world.ConnectAttempts, _world.Made().Length);
        _world.AppState = "Stopped";
        Guide.Drop();
        Until(() => at == "connect"
                ? _world.ConnectAttempts > attempts
                : _world.Made().Skip(asked).Any(c => c.StartsWith(at)),
            "the reconnection to be on its way");
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
        // Only that call is held: the stage's own are not.
        (_world.HoldConnect, _world.HoldFind, _world.HoldGuide) = (null, null, null);

        go.SetResult();
        Until(() => Service.Read() is { Phase: DriftPhase.AwaitingConfirm, Note: DriftNote.TargetMoved },
            "the question");
        return hold;
    }

    // Connections to PHD2 that are open, with none on its way.
    private int Open()
    {
        lock (_world.Guides)
            return Volatile.Read(ref _world.ConnectsOver) == Volatile.Read(ref _world.ConnectAttempts)
                ? _world.Guides.Count(g => !g.Disposed)
                : -1;
    }

    // The stage went on to its slew with a connection of its own while the reconnection was still on its way. When
    // that got through it set PHD2 looping and guiding, after PHD2 had been stopped for the slew, and PHD2 guided
    // through it.
    [Theory]
    [InlineData("connect")]
    [InlineData("find")]
    public void A_reconnection_under_way_when_the_stage_goes_on_to_a_slew_is_ended_and_PHD2_does_not_guide_through_it(
        string at)
    {
        var hold = AtTheQuestionWithAReconnectionHeld(at);
        _mount.Slew = new TaskCompletionSource();

        Service.Confirm();
        WaitFor(DriftPhase.Slewing);
        // PHD2 answers the reconnection only now, with the mount on its way.
        hold.TrySetResult();
        // The reconnection is over: no connection is being made and none is open but the stage's own, which is held at
        // the slew. So whatever was to be asked of PHD2 has been asked.
        Until(() => Open() == 1, "the reconnection to be over");

        Service.Read().Phase.ShouldBe(DriftPhase.Slewing);
        _world.AppState.ShouldBe("Stopped", "PHD2 would guide through the slew");
        _world.Made().Last().ShouldBe("stop_capture", "nothing is asked of PHD2 once it is stopped for the slew");

        // The slew over, the stage has PHD2 guide on the fresh star through its own connection, and measures.
        _mount.Slew.SetResult();
        WaitFor(DriftPhase.Measuring);
        Service.Read().Phd.ShouldBe(DriftPhdLink.Guiding);
        _mount.Slews.Count.ShouldBe(2);
        _world.Made().Count(c => c.StartsWith("guide")).ShouldBe(2, "once for each star, and not by the reconnection");
        Open().ShouldBe(1);
    }

    // A call already on its way to PHD2 when the reconnection is ended gets there all the same, and may be acted on
    // late. So the stage waits for the reconnection to be over before it stops PHD2 for the slew: the stop comes last.
    // The order is forced, not left to which thread is the quicker. The reconnection's call is held, and the thread
    // of the stage that ends the reconnection is watched from the moment it does: that is the thread that would go
    // straight on to connect again, stop PHD2 and start the slew, with no wait on the way, if the stage did not wait
    // for the reconnection. Once it has let go of the stage's work, either the stage is waiting or all of that is
    // done, and the call is let go only after the look that tells which.
    [Fact]
    public void A_reconnection_ended_for_a_slew_is_waited_for_so_that_PHD2_is_stopped_after_all_it_was_asked()
    {
        var rest = Resting();
        // PHD2 has been told to guide, and guides only when the call is let go: the call is not given up.
        var hold = AtTheQuestionWithAReconnectionHeld("guide");
        // What ends the reconnection tells the call's caller so, on the thread that ends it.
        using var ended = _world.GuideCaller.UnsafeRegister(_ => rest.Watch(), null);
        _mount.Slew = new TaskCompletionSource();
        var (asked, attempts) = (_world.Made().Length, _world.ConnectAttempts);

        Service.Confirm();
        Until(() => rest.Reached, "the stage to have ended the reconnection and gone as far as it can");

        // The reconnection is still in its call, and the stage has done nothing since it ended it.
        _world.GuideCaller.IsCancellationRequested.ShouldBeTrue();
        (Service.Read().Phase, _mount.Slews.Count).ShouldBe((DriftPhase.AwaitingConfirm, 1),
            "the mount is not slewed while the reconnection may still set PHD2 guiding");
        (_world.Made().Length, _world.ConnectAttempts).ShouldBe((asked, attempts),
            "PHD2 is not stopped for the slew before the reconnection is over");
        hold.SetResult();
        WaitFor(DriftPhase.Slewing);
        Until(() => Open() == 1, "the reconnection to be over");

        _world.AppState.ShouldBe("Stopped", "PHD2 would guide through the slew");
        _world.Made().Last().ShouldBe("stop_capture");
        _world.Guides.Count.ShouldBe(3, "the reconnection's own connection is not the one the stage goes on with");
    }

    // One that gets through while the question waits is still wanted: nothing has moved. It is taken up, and PHD2, set
    // guiding by it, is stopped for the slew like any other.
    [Fact]
    public void A_reconnection_that_ends_while_the_slew_question_waits_is_taken_up_and_PHD2_is_stopped_for_the_slew()
    {
        var hold = AtTheQuestionWithAReconnectionHeld("connect");
        var made = _world.Made().Length;

        hold.SetResult();
        Until(() => Service.Read().Phd == DriftPhdLink.Guiding, "the reconnection to be taken up");

        Service.Read().Phase.ShouldBe(DriftPhase.AwaitingConfirm);
        _world.Made().Skip(made).Select(c => c.Split(':')[0]).ShouldBe(["set_dec", "loop", "find_star", "guide"]);
        Open().ShouldBe(1);
        _mount.Slew = new TaskCompletionSource();
        Service.Confirm();
        WaitFor(DriftPhase.Slewing);
        (_world.AppState, _world.Made().Last()).ShouldBe(("Stopped", "stop_capture"));
        _world.Guides.Count.ShouldBe(2, "the stage goes on with the connection the reconnection made");
        _mount.Slews.Count.ShouldBe(2);
    }

    // ---- Measure again on the same star, with the connection to PHD2 gone -----------------------------------

    // The stage's thread is held at one of its looks at the mount, counted from when this is called, until it is let
    // go. The clock is left alone from the call until the stage is held: moved on, it would have the watch look at the
    // mount too. The limit is for a test that has failed, so that it leaves no thread held for ever.
    private (Task Held, TaskCompletionSource Go) HeldAtItsLook(int which, Rest? rest = null)
    {
        var (held, go) = (new TaskCompletionSource(), new TaskCompletionSource());
        var looks = 0;
        _mount.Looked = () =>
        {
            if (Interlocked.Increment(ref looks) != which) return;
            rest?.Watch();
            held.SetResult();
            go.Task.Wait(TimeSpan.FromSeconds(120));
        };
        return (held.Task, go);
    }

    // The stage waits for the knob, and PHD2's socket drops in the instant after Measure again is pressed, on a star
    // the sky has not carried far. The press was taken with the stage still waiting, and the loss is found before the
    // stage has begun to find its star again: so a reconnection is begun, as for any loss while the knob is turned,
    // for a stage that is already on its way to PHD2. The stage is held here at its second look at the mount (the
    // first is to see how far the sky has carried the star), which is its last step before it reaches for PHD2, and
    // the reconnection as it reaches for PHD2.
    private (TaskCompletionSource Go, TaskCompletionSource Connect, int Asked) MeasureAgainPressedAsTheConnectionDrops(
        Rest? rest = null)
    {
        // The clock is the test's own, so that nothing looks at the mount but the stage, which is held as it does.
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        _world.ConnectHeedsCancel = true;
        Measuring();
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        var (held, go) = HeldAtItsLook(2, rest);
        Service.MeasureAgain();
        SessionHarness.Until(() => held.IsCompleted, "the stage to be about to find its star again");
        var connect = _world.HoldConnect = new TaskCompletionSource();
        var (attempts, asked) = (_world.ConnectAttempts, _world.Made().Length);
        _world.AppState = "Stopped";
        Guide.Drop();
        Until(() => _world.ConnectAttempts > attempts, "the reconnection to reach for PHD2");
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Paused, DriftNote.ConnectionLost));
        // Only that try is held.
        _world.HoldConnect = null;
        return (go, connect, asked);
    }

    // The stage has gone on from there as far as it can, and waits for PHD2: paused for the lost connection, with
    // nothing asked of the connection that has gone, and not ended.
    private (TaskCompletionSource Connect, int Asked) WaitingForPhd2ToMeasureAgain()
    {
        var rest = Resting();
        var (go, connect, asked) = MeasureAgainPressedAsTheConnectionDrops(rest);
        go.SetResult();
        Until(() => rest.Reached, "the stage to have gone as far as it can with PHD2 away");
        var state = Service.Read();
        (state.Phase, state.Note, state.Detail, state.Ending).ShouldBe(
            (DriftPhase.Paused, DriftNote.ConnectionLost, null, false));
        _world.Made().Length.ShouldBe(asked, "nothing is asked of a connection that has gone");
        return (connect, asked);
    }

    // PHD2 is back: the reconnection has set it guiding, the stage has had it find the star again where the knob left
    // it, and the measurement is made through the new connection, on the same star.
    private void MeasuresAgainOnTheSameStar(int asked)
    {
        Until(() => Service.Read().Phase is DriftPhase.Measuring or DriftPhase.Failed,
            "the stage to measure or to end");
        var state = Service.Read();
        (state.Phase, state.Note, state.Detail, state.Phd).ShouldBe(
            (DriftPhase.Measuring, DriftNote.None, null, DriftPhdLink.Guiding));
        _world.Made().Skip(asked).Select(c => c.Split(':')[0]).ShouldBe(
            ["set_dec", "loop", "find_star", "guide", "set_dec", "loop", "find_star", "guide"],
            "once by the reconnection, and once by the stage for the star the knob has moved");
        lock (_world.Guides) (_world.Guides.Count, _world.Guides[0].Disposed).ShouldBe((2, true));
        _mount.Slews.Count.ShouldBe(1);
        Feed(1);
        Until(() => Service.Read() is { Phase: DriftPhase.Adjusting, Advice: NudgeAdvice.KeepTurning },
            "the second report");
        Service.Read().Samples.Count.ShouldBe(19, "the connection that went is not listened to");
    }

    // Found beside the fault of the slew. With the star where it was nothing is slewed, and the stage went straight on
    // to ask the connection that had gone: it ended with "PHD2 refused a request", where a loss a moment earlier,
    // with the knob still being turned, is waited out. It waits here too, shown as paused for the lost connection, and
    // finds its star when PHD2 is back.
    [Fact]
    public void Measure_again_pressed_as_the_connection_to_PHD2_drops_waits_for_the_reconnection_and_then_measures()
    {
        var (connect, asked) = WaitingForPhd2ToMeasureAgain();

        connect.SetResult();

        MeasuresAgainOnTheSameStar(asked);
    }

    // The reconnection may also get through in that instant, before the stage has reached for PHD2. The stage then
    // goes on with the new connection: it went on with the one it had taken hold of before, which had gone.
    [Fact]
    public void Measure_again_pressed_as_the_connection_drops_goes_on_with_a_reconnection_that_got_through_first()
    {
        var (go, connect, asked) = MeasureAgainPressedAsTheConnectionDrops();

        connect.SetResult();
        Until(() => Service.Read() is { Phd: DriftPhdLink.Guiding, Phase: DriftPhase.Adjusting },
            "the reconnection to be taken up");
        go.SetResult();

        MeasuresAgainOnTheSameStar(asked);
    }

    // The wait has no end of its own, as a pause for a lost connection has none. Stop ends it, and the guide mode is
    // put back through a fresh connection.
    [Fact]
    public void Stop_while_Measure_again_waits_for_PHD2_ends_the_stage_and_puts_the_guide_mode_back()
    {
        WaitingForPhd2ToMeasureAgain();

        Service.Stop();
        Ended();

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe((DriftPhase.Idle, DriftNote.None));
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
        _mount.Slews.Count.ShouldBe(1);
        AllClosed();
    }

    // A reconnection that has ended with PHD2 still away is not waited for: the stage ends, and says what ended it.
    [Fact]
    public void A_reconnection_that_dies_while_Measure_again_waits_for_it_ends_the_stage()
    {
        var (connect, _) = WaitingForPhd2ToMeasureAgain();

        connect.SetException(new InvalidOperationException("No such host is known"));
        WaitFor(DriftPhase.Failed);
        Ended();

        var state = Service.Read();
        (state.Note, state.Detail).ShouldBe((DriftNote.Unexpected, "No such host is known"));
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    // The other way to the same end. The connection drops as a measurement ends: after the last sample has been taken
    // in and before the report is begun, or while the report is worked out. Either way the stage goes on to show its
    // figure and wait for the knob with the connection gone: in the first with a reconnection under way that the
    // stage is not paused for, in the second with none begun, since a loss is taken up only while the stage measures
    // or waits for the knob. Measure again then asked the connection that had gone.
    // Dropped with the last sample, which of the two it is rests with the threads: nothing of the service's lies
    // between the last sample and the report for a test to hold it at. The stage is held in its report until the loss
    // has been seen, so it is the one or the other, and the end is to be the same for both.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_connection_that_dropped_as_the_measurement_ended_is_waited_for_when_Measure_again_is_pressed(
        bool withTheLastSample)
    {
        // The clock is the test's own, so that nothing looks at the mount but the stage, which is held as it does.
        var time = new WatchedTime();
        _time = time;
        _world.DeadWhenDropped = true;
        _world.ConnectHeedsCancel = true;
        Measuring();
        var first = Guide;
        var connect = _world.HoldConnect = new TaskCompletionSource();
        _world.AppState = "Stopped";
        var (held, go) = HeldAtItsLook(1);
        for (var t = 0; t < 180; t += 10) first.Emit(new PhdSample(_clock + t, 0.1, 2 * t / 60.0 / _world.Scale));
        // As the service reads the clock for the last sample, its lock held: the measurement ends in the same step.
        if (withTheLastSample) time.AtNextReading = first.Drop;
        first.Emit(new PhdSample(_clock + 180, 0.1, 6 / _world.Scale));
        _clock += 190;
        SessionHarness.Until(() => held.IsCompleted, "the stage to look at the mount for its report");
        if (!withTheLastSample) first.Drop();
        SessionHarness.Until(() => Service.Read().Phd == DriftPhdLink.Off, "the loss to be seen");
        bool begun;
        lock (_log.Lines) begun = _log.Lines.Any(l => l.Message.EndsWith("paused, ConnectionLost"));
        if (!withTheLastSample) begun.ShouldBeFalse("a loss while the report is worked out begins no reconnection");
        go.SetResult();
        WaitFor(DriftPhase.Adjusting);
        Service.Read().ErrorArcminutes.ShouldNotBeNull("the report is made all the same");
        var asked = _world.Made().Length;

        Service.MeasureAgain();

        Until(() => Service.Read().Phase is DriftPhase.Paused or DriftPhase.Failed,
            "the stage to wait for PHD2 or to end");
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Paused, DriftNote.ConnectionLost));
        Until(() => _world.ConnectAttempts > 1, "the reconnection to reach for PHD2");
        _world.Made().Length.ShouldBe(asked, "nothing is asked of a connection that has gone");
        _world.HoldConnect = null;
        connect.SetResult();
        MeasuresAgainOnTheSameStar(asked);
    }

    // PHD2 says its star is lost, the socket drops before the limit is up, and the measurement goes on through a new
    // connection. The count begun at the first loss went on behind it, ended only by a frame: a star lost again before
    // the first frame after the reconnection paused the measurement when the old count ran out, here at half the time
    // allowed.
    [Fact]
    public void A_star_lost_before_a_reconnection_is_not_counted_against_a_star_lost_after_it()
    {
        // The clock is the test's own, and the limit is an hour of it: a wait here moves the clock on by a few minutes
        // at the very most, so only the test's own steps come near the limit. The watch on the mount and on the frames
        // is kept out of those steps.
        _time = new FakeTimeProvider();
        var limit = TimeSpan.FromHours(1);
        _fast = _fast with { StarLostLimit = limit, NoFramesLimit = limit * 10, MountCheck = limit * 10 };
        Measuring();
        Feed(1, minutes: 1);
        Guide.Say(new PhdEvent(PhdEventKind.StarLost, ""));
        _time.Advance(limit / 2);
        Service.Read().Phase.ShouldBe(DriftPhase.Measuring);
        // The socket drops, and the reconnection is held until the pause has been seen.
        var hold = _world.HoldConnect = new TaskCompletionSource();
        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        _world.HoldConnect = null;
        hold.SetResult();
        Until(() => Service.Read() is { Phase: DriftPhase.Measuring, Phd: DriftPhdLink.Guiding }, "the reconnection");

        // The star is lost again before a frame has come, and half the limit passes: the first loss is now older than
        // the limit, and this one is not. The clock's step makes whatever is due, on this thread, before it returns.
        Guide.Say(new PhdEvent(PhdEventKind.StarLost, ""));
        _time.Advance(limit / 2);

        (Service.Read().Phase, Service.Read().Phd).ShouldBe((DriftPhase.Measuring, DriftPhdLink.StarLost));
        // The other half, and the star has been lost for the time allowed.
        _time.Advance(limit / 2);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Paused, DriftNote.StarLost));
    }

    // An east star shows less of the altitude error as it climbs. One taken just over the limit as it stood when chosen
    // was under it by the middle of its measurement, and so was every fresh star, which is placed at the same hour
    // angle: each round ended with the note that it showed too little, and no advice. A west star shows more as it
    // sets.
    [Theory]
    [InlineData(12.3, AltitudeSide.East, false)] // shows 0.51 as it is chosen, and under 0.5 six minutes later
    [InlineData(11.7, AltitudeSide.East, false)] // 0.536, and just under 0.5 after the longest wait
    [InlineData(11.5, AltitudeSide.East, true)]  // 0.544, and just over 0.5 after it
    [InlineData(12.3, AltitudeSide.West, true)]
    public void An_altitude_star_is_taken_only_if_it_will_still_show_half_of_the_error_in_the_middle_of_its_measurement(
        double horizon, AltitudeSide side, bool taken)
    {
        _mount.Horizon = horizon;
        _settings = _settings with { Side = side, AltitudeTargetDegrees = 20 };

        Service.Start(DriftStage.Altitude);
        Until(() => Service.Read().Phase is DriftPhase.AwaitingConfirm or DriftPhase.Failed, "the star to be chosen");

        var state = Service.Read();
        (state.Phase, state.Note).ShouldBe(taken
            ? (DriftPhase.AwaitingConfirm, DriftNote.None)
            : (DriftPhase.Failed, DriftNote.TooNearMeridian));
        if (!taken) _world.ConnectAttempts.ShouldBe(0);
    }

    [Fact]
    public void A_star_that_was_taken_still_shows_enough_after_the_longest_wait_before_its_measurement()
    {
        _mount.Horizon = 11.5;
        _settings = _settings with { Side = AltitudeSide.East, AltitudeTargetDegrees = 20 };
        MeasuringAltitude();
        // The sky a question may let by before it is asked again, the longest PHD2 may settle for, and the measurement.
        var wait = 2.0 / 15 + (_settings.SettleTimeoutSeconds + _settings.MeasurementMinutes * 60) / 3600;
        Carry(wait);

        Feed(DriftOf(8), noise: 0.1);
        WaitFor(DriftPhase.Adjusting);

        PolarError.Shows(true, Middle(3) + wait).ShouldBe(0.5, 0.01, "the star is at the edge of what is taken");
        Service.Read().Note.ShouldBe(DriftNote.None);
        Service.Read().ErrorArcminutes!.Value.ShouldBe(8, 0.05);
    }

    // PHD2 closed and started again while the slew question waits may come back with no camera, or with another
    // profile: what the first connection was asked is asked again of the one made in its place.
    [Theory]
    [InlineData(false, DriftNote.PhdNotConnected)]
    [InlineData(true, DriftNote.PhdNotCalibrated)]
    public void PHD2_started_again_while_the_slew_question_waits_is_checked_again_before_the_mount_moves(
        bool connected, DriftNote note)
    {
        _world.DeadWhenDropped = true;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Guide.Drop();
        (_world.Connected, _world.Calibrated) = (connected, false);

        Service.Confirm();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");

        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, note));
        Ended();
        _mount.Slews.ShouldBeEmpty();
        _world.Made().ShouldBe(["get_dec"], "PHD2 was asked its guide mode by the first connection, and nothing since");
        AllClosed();
    }

    [Fact]
    public void PHD2_started_again_with_another_pixel_scale_while_the_question_waits_has_its_drift_read_by_the_new()
    {
        _world.DeadWhenDropped = true;
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Guide.Drop();
        _world.Scale = 2.5;

        Service.Confirm();
        WaitFor(DriftPhase.Measuring);
        Guide.Emit(new PhdSample(_clock, 0, 1.5));
        Guide.Emit(new PhdSample(_clock + 10, 0, 2));

        Service.Read().Samples.ShouldBe([new(0, 3.75), new(10, 5)]);
    }

    [Fact]
    public void PHD2_started_again_with_another_pixel_scale_during_a_measurement_has_its_drift_read_by_the_new_scale()
    {
        Measuring();
        Feed(1, minutes: 1);
        _world.AppState = "Stopped";
        // Held until the pause has been seen, and the scale changed while PHD2 is away.
        var hold = _world.HoldConnect = new TaskCompletionSource();
        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        _world.Scale = 2.5;
        _world.HoldConnect = null;
        hold.SetResult();
        Until(() => Service.Read() is { Phase: DriftPhase.Measuring, Phd: DriftPhdLink.Guiding }, "the reconnection");

        Guide.Emit(new PhdSample(_clock, 0, 1.5));
        Guide.Emit(new PhdSample(_clock + 10, 0, 2));

        Service.Read().Samples.ShouldBe([new(0, 3.75), new(10, 5)]);
    }

    // ---- The slew of a stage, on a slot's own mount ------------------------------------------------------------

    [Theory]
    // Counterweight up three degrees past the meridian, and a star a little further on: the side would be kept.
    [InlineData(GotoSide.KeepCurrent, true)]
    // From a park on the west side of the pier, and a star short of the meridian: counterweight up is the shorter move.
    [InlineData(GotoSide.Shortest, false)]
    public async Task A_drift_stage_slews_to_the_normal_side_whatever_the_option(GotoSide option, bool keeping)
    {
        using var h = new SessionHarness();
        h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
            Limits = s.Limits! with { GotoSideNearMeridian = option }
        });
        var session = h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var layer = session.Mount.Layer;
        var geometry = new AxisGeometry(layer.Options.Geometry);
        layer.ReSyncToPark(keeping
            ? geometry.Alternate(geometry.PrimaryFromHourAngle(0.2, 40))
            : new AxisPosition(5.75, 130));
        var target = new EquatorialCoordinates(
            Angles.Normalize24(layer.SiderealTimeHours - (keeping ? 0.5 : -0.5)), 40);
        layer.DestinationSideOfPier(target).ShouldNotBe(
            layer.DestinationSideOfPier(target, GotoSide.Normal), "a GoTo by the setting ends counterweight up");

        var drift = new SessionDriftMount(session, _ => 0);
        // Of the normal side too: past the meridian its limit is some thirteen hours off, where the other side has
        // under one; short of the meridian it is under two, where the other side has some fourteen.
        var ahead = drift.MinutesAhead(target).ShouldNotBeNull();
        (ahead > 300).ShouldBe(keeping, $"{ahead} min");
        await drift.SlewTo(target).WaitAsync(TimeSpan.FromSeconds(60));

        var panel = new SlotDirectory(h.Slots, h.Settings).Panel(1);
        MountSnapshot? at = null;
        SessionHarness.Until(() =>
        {
            at = panel.Read().Snapshot;
            return at is not null
                   && Math.Abs(Angles.Normalize12(at.RaDec.RightAscensionHours - target.RightAscensionHours)) < 0.01
                   && Math.Abs(at.RaDec.DeclinationDegrees - 40) < 0.1;
        }, "the star");
        // A German mount's counterweight is down, or level, from axis 1 at 0 to 180 (in the north).
        (Angles.Normalize360(at!.Axis1.Degrees + 90) - 90).ShouldBeInRange(0, 180);
    }
}
