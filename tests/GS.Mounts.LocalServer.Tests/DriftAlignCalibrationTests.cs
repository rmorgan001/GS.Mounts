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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>PHD2 comes back from a lost connection without a calibration, or not at all as it should.</summary>
public sealed partial class DriftAlignTests
{
    // As PHD2 does: told to guide with no calibration, it makes one, and settling does not wait for that.
    private void GuidingCalibratesAPHD2WithoutOne() => _world.GuideAsked = _ =>
    {
        if (_world.Calibrated) return;
        _world.UnsettledState = "Calibrating";
        _world.Unsettled = TimedOut(began: false);
    };

    // The stage measures, and PHD2 is closed and started again as it is then.
    private int ComesBack(string state, bool calibrated)
    {
        _time ??= new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        Measuring();
        GuidingCalibratesAPHD2WithoutOne();
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = (state, calibrated);
        Guide.Drop();
        return asked;
    }

    private string[] Since(int asked) =>
        [.. _world.Made().Skip(asked).Select(c => c.Split(':')[0] == "guide" ? "guide" : c)];

    // Fault 1.
    [Fact]
    public void PHD2_that_comes_back_without_a_calibration_is_not_told_to_guide()
    {
        var asked = ComesBack("Stopped", false);

        Until(() => Service.Read().Note == DriftNote.NoCalibration || Since(asked).Contains("guide"),
            "the wait for a calibration, or PHD2 to be told to guide");

        Since(asked).ShouldNotContain("guide");
    }

    // Fault 1, the loop: the next try breaks off the calibration that the last one began.
    [Fact]
    public void A_calibration_is_not_broken_off_by_the_next_try_at_reconnecting()
    {
        var asked = ComesBack("Stopped", false);
        string? state = null;
        _world.LoopAsked = _ => state = _world.AppState == "Calibrating" ? "Calibrating" : state;

        Until(() => Service.Read().Note == DriftNote.NoCalibration || state is not null,
            "the wait for a calibration, or PHD2 to be told to loop as it calibrates");

        state.ShouldBeNull($"asked to loop as it calibrated: {string.Join(", ", Since(asked))}");
    }

    // Fault 2.
    [Fact]
    public void A_reconnection_that_ends_by_an_error_that_is_not_PHD2s_ends_the_stage()
    {
        Measuring();
        var attempts = _world.ConnectAttempts;
        var hold = _world.HoldConnect = new TaskCompletionSource();
        Guide.Drop();
        Until(() => _world.ConnectAttempts > attempts, "the reconnection to reach for PHD2");
        Service.Read().Phase.ShouldBe(DriftPhase.Paused);
        _world.HoldConnect = null;

        hold.SetException(new InvalidOperationException("Something unforeseen"));
        Until(() => Lines("reconnecting has ended").Length == 1, "the end of the tries");
        WaitFor(DriftPhase.Failed);
        Ended();

        (Service.Read().Note, Service.Read().Detail).ShouldBe((DriftNote.Unexpected, "Something unforeseen"));
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    // Fault 3.
    [Theory]
    [InlineData(DriftNote.LargeError)]
    [InlineData(DriftNote.Noisy)]
    [InlineData(DriftNote.StarShowsTooLittle)]
    public void A_stage_that_waits_for_the_knob_comes_back_from_a_pause_with_the_note_of_its_last_report(DriftNote note)
    {
        if (note == DriftNote.StarShowsTooLittle)
        {
            _mount.Horizon = 11.3;
            _settings = _settings with { Side = Abstractions.Settings.AltitudeSide.East, AltitudeTargetDegrees = 20 };
            MeasuringAltitude();
            Carry(0.6);
            Feed(DriftOf(8), noise: 0.1);
        }
        else
        {
            Measuring();
            if (note == DriftNote.LargeError) Feed(4);
            else Feed(0, noise: 6);
        }
        WaitFor(DriftPhase.Adjusting);
        Service.Read().Note.ShouldBe(note);
        var hold = _world.HoldConnect = new TaskCompletionSource();
        Guide.Drop();
        WaitFor(DriftPhase.Paused);
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
        _world.HoldConnect = null;

        hold.SetResult();
        WaitFor(DriftPhase.Adjusting);

        Service.Read().Note.ShouldBe(note);
    }

    // The stage is paused for the calibration, and nothing has been asked of PHD2 but its own guide mode put back.
    private void WaitsForACalibration(int asked)
    {
        Until(() => Service.Read().Note == DriftNote.NoCalibration, "the wait for a calibration");
        // Not by the call: the stand-in writes that down before the mode is changed.
        Until(() => _world.DecMode == "Auto", "the guide mode to be put back");
        (Service.Read().Phase, Service.Read().Phd).ShouldBe((DriftPhase.Paused, DriftPhdLink.Connected));
        Since(asked).ShouldBe(["set_dec:Auto"]);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", "Auto"), "put back, and still owed");
    }

    // Asked again more than so many times since: what is seen after that is not of a look that was under way.
    private void AskedAgain(int times = 2)
    {
        var looks = 0;
        _world.CalibrationAsked = () => Interlocked.Increment(ref looks);
        Until(() => Volatile.Read(ref looks) > times, "PHD2 to be asked again for its calibration");
        _world.CalibrationAsked = null;
    }

    // Both change between two asks, never within one: a line more would be logged for the half of it.
    private void AtTheNextAsk(string state, bool calibrated) => _world.CalibrationAsked = () =>
    {
        _world.CalibrationAsked = null;
        (_world.AppState, _world.Calibrated) = (state, calibrated);
    };

    [Fact]
    public void A_stage_goes_on_by_a_fresh_picture_once_PHD2_that_came_back_without_a_calibration_has_one()
    {
        var asked = ComesBack("Stopped", false);
        WaitsForACalibration(asked);
        AskedAgain();
        Since(asked).ShouldBe(["set_dec:Auto"]);
        // Another profile was chosen for it.
        _world.Scale = 2.5;

        (_world.AppState, _world.Calibrated) = ("Selected", true);
        WaitFor(DriftPhase.Measuring);

        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Off", "find_star", "guide"], "it loops already");
        (_world.DecMode, _owed.Mode, Service.Read().Note).ShouldBe(("Off", "Auto", DriftNote.None));
        _world.Guides.Count.ShouldBe(2, "it waits on the connection it has");
        Guide.Emit(new PhdSample(_clock, 0, 2));
        Service.Read().Samples.ShouldBe([new(0, 5)], "by the scale PHD2 has now");
        Service.Stop();
        Ended();
        (_world.DecMode, _owed.Mode, _world.Made().Last()).ShouldBe(("Auto", null, "stop_capture"));
    }

    // Started with PHD2's own Guide button, a calibration is followed by guiding.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // PHD2 may still say that it has the one before
    public void PHD2_that_calibrates_is_left_alone_and_the_stage_goes_on_with_its_guiding(bool calibrated)
    {
        var asked = ComesBack("Calibrating", calibrated);
        WaitsForACalibration(asked);
        AskedAgain();
        Since(asked).ShouldBe(["set_dec:Auto"]);

        _world.AppState = "Guiding";
        _world.Calibrated = true;
        WaitFor(DriftPhase.Measuring);

        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Off"], "it guides already");
        Service.Read().Phd.ShouldBe(DriftPhdLink.Guiding);
        Service.Stop();
        Ended();
        (_world.DecMode, _world.Made().Last()).ShouldBe(("Auto", "stop_capture"));
    }

    [Fact]
    public void The_wait_for_a_calibration_is_logged_as_it_begins_as_it_changes_and_as_it_ends()
    {
        var asked = ComesBack("Stopped", false);
        WaitsForACalibration(asked);
        AskedAgain(5);
        AtTheNextAsk("Calibrating", false);
        Until(() => Lines("PHD2 has no calibration, its state is Calibrating").Length == 1, "the change");
        AskedAgain(5);
        AtTheNextAsk("Guiding", true);
        Until(() => Lines("got through").Length == 1, "the reconnection");

        InOrder("PHD2 answered get_calibrated: no", "PHD2 is back without a calibration, its state is Stopped",
            "to PHD2: set_dec_guide_mode Auto", "PHD2 has no calibration, its state is Calibrating",
            "PHD2 is calibrated, its state is Guiding", ": the stage goes on",
            "to PHD2: set_dec_guide_mode Off", "got through");
        Lines("to PHD2: get_calibrated").Length.ShouldBe(3,
            "at the start, before the slew and as it came back: not a line for each ask");
        Lines("its state is").Length.ShouldBe(3);
    }

    [Theory]
    [InlineData("Stopped")]
    [InlineData("Calibrating")]
    public void Stop_while_the_stage_waits_for_a_calibration_leaves_PHD2_with_its_own_guide_mode_and_not_stopped(
        string state)
    {
        var asked = ComesBack(state, false);
        WaitsForACalibration(asked);

        Service.Stop();
        Ended();

        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        Since(asked).ShouldAllBe(c => c == "set_dec:Auto");
        (_world.DecMode, _owed.Mode, _world.AppState).ShouldBe(("Auto", null, state));
        AllClosed();
    }

    // Stop comes before the reconnection has reached PHD2, and the stage's end finds it calibrating.
    [Fact]
    public void A_stage_stopped_before_PHD2_is_reached_again_does_not_break_off_its_calibration()
    {
        _world.ConnectHeedsCancel = true;
        Measuring();
        // The try is held, and gives up as the stage is stopped.
        _world.HoldConnect = new TaskCompletionSource();
        var (asked, attempts) = (_world.Made().Length, _world.ConnectAttempts);
        (_world.AppState, _world.Calibrated) = ("Calibrating", false);
        Guide.Drop();
        Until(() => _world.ConnectAttempts > attempts, "the reconnection to reach for PHD2");
        _world.HoldConnect = null;

        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"]);
        (_world.AppState, _owed.Mode).ShouldBe(("Calibrating", null));
    }

    [Fact]
    public void The_connection_going_again_while_a_calibration_is_waited_for_starts_the_reconnection_over()
    {
        var asked = ComesBack("Stopped", false);
        WaitsForACalibration(asked);

        _world.Refuse = true;
        Guide.Drop();
        Until(() => Service.Read() is { Note: DriftNote.ConnectionLost, Phd: DriftPhdLink.Off },
            "PHD2 said to be gone");
        Service.Read().Phase.ShouldBe(DriftPhase.Paused);
        Until(() => Lines("reconnection try 2 failed").Length == 1, "tries at reconnecting");
        Lines("reconnection try 1 failed").Length.ShouldBe(2, "counted from the first again");

        _world.Refuse = false;
        Until(() => Service.Read().Note == DriftNote.NoCalibration, "the wait for a calibration again");
        _world.Calibrated = true;
        WaitFor(DriftPhase.Measuring);
        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Auto", "set_dec:Off", "loop", "find_star", "guide"]);
        AllButTheLastClosed();
    }

    private void AllButTheLastClosed()
    {
        lock (_world.Guides) _world.Guides.SkipLast(1).ShouldAllBe(g => g.Disposed);
    }

    // Started again, PHD2 answers before its camera and mount are connected, and has no calibration to show until then.
    [Fact]
    public void PHD2_back_without_its_camera_and_mount_is_still_said_to_be_away_and_not_uncalibrated()
    {
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        Measuring();
        var asked = _world.Made().Length;
        (_world.AppState, _world.Connected, _world.Calibrated) = ("Stopped", false, false);
        Guide.Drop();

        Until(() => Lines("try 2 failed at get_connected").Length == 1, "two tries");
        Service.Read().Note.ShouldBe(DriftNote.ConnectionLost);
        Since(asked).ShouldBeEmpty();
        Lines("PHD2 is back without").ShouldBeEmpty();

        // Connected, it loads the calibration it had.
        _world.Calibrated = true;
        _world.Connected = true;
        WaitFor(DriftPhase.Measuring);
        Since(asked).ShouldBe(["set_dec:Off", "loop", "find_star", "guide"]);
    }

    // The button is pressed as the connection drops: the stage is on its way when PHD2 comes back uncalibrated.
    [Fact]
    public void Measure_again_waits_for_a_calibration_too_and_then_measures()
    {
        var (connect, asked) = WaitingForPhd2ToMeasureAgain();
        _world.Calibrated = false;
        connect.SetResult();
        WaitsForACalibration(asked);

        _world.Calibrated = true;
        WaitFor(DriftPhase.Measuring);

        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Off", "loop", "find_star", "guide",
            "set_dec:Off", "loop", "find_star", "guide"], "by the reconnection, and by the stage for the moved star");
        _mount.Slews.Count.ShouldBe(1);
    }

    // The connection drops as the last sample comes, and the report writes over the pause: the stage is shown as
    // waiting for the knob while the reconnection waits for a calibration. Measure again pauses it for that. The order
    // is forced: the last sample is given on the thread that pauses the stage, with the service's lock held, in the
    // line that says that the measurement is over. So the report can begin only once the loss has been taken up.
    [Fact]
    public void Measure_again_after_a_connection_that_dropped_as_the_measurement_ended_waits_for_a_calibration()
    {
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        Measuring();
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = ("Stopped", false);
        var first = Guide;
        for (var t = 0; t < 180; t += 10) first.Emit(new PhdSample(_clock + t, 0.1, 2 * t / 60.0 / _world.Scale));
        _log.Logged = line =>
        {
            if (!line.Contains("measurement ended")) return;
            _log.Logged = null;
            first.Emit(new PhdSample(_clock + 180, 0.1, 6 / _world.Scale));
        };

        first.Drop();
        Until(() => Lines("PHD2 is back without a calibration").Length == 1, "the reconnection to wait");
        WaitFor(DriftPhase.Adjusting);
        InOrder("paused, ConnectionLost", "phase Reporting", "phase Adjusting");

        Service.MeasureAgain();
        WaitsForACalibration(asked);

        _world.Calibrated = true;
        WaitFor(DriftPhase.Measuring);
    }

    // The word of the loss comes last: the stage has found the connection gone itself, on its way to measure again, and
    // its reconnection waits for a calibration by then.
    [Fact]
    public void A_late_word_of_the_lost_connection_does_not_say_that_PHD2_is_away_once_it_is_back()
    {
        var rest = Resting();
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        var late = _world.LateLoss = new TaskCompletionSource();
        Measuring();
        _world.LateLoss = null;
        Feed(2);
        WaitFor(DriftPhase.Adjusting);
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = ("Stopped", false);
        Guide.Drop();
        Service.MeasureAgain();
        WaitsForACalibration(asked);
        // With the clock still nothing of the service's runs from here on but what the late word starts.
        SessionHarness.Until(() => Lines("the connection to PHD2 closed").Length == 1 && rest.Inside == 0,
            "the service to be at rest");
        var entered = rest.Entered;

        late.SetResult();
        SessionHarness.Until(() => rest.Entered > entered && rest.Inside == 0, "the late word to be taken in");

        (Service.Read().Note, Service.Read().Phd).ShouldBe((DriftNote.NoCalibration, DriftPhdLink.Connected));
    }

    // At the slew question the stage connects again itself, and ends for want of a calibration. The PHD2 it finds is
    // not the one it had guide.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // PHD2 may still say that it has the one before
    public void A_stage_that_finds_PHD2_calibrating_before_a_slew_ends_without_stopping_it(bool calibrated)
    {
        AtTheQuestionWithAReconnectionHeld("connect");
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = ("Calibrating", calibrated);

        Service.Confirm();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"]);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdNotCalibrated));
        _mount.Slews.Count.ShouldBe(1, "the slew to the first star");
        _world.AppState.ShouldBe("Calibrating");
    }

    // PHD2 may still say that it has the calibration of before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stage_is_not_started_while_PHD2_calibrates(bool calibrated)
    {
        (_world.AppState, _world.Calibrated) = ("Calibrating", calibrated);

        Service.Start(DriftStage.Azimuth);
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.AwaitingConfirm,
            "the end, or the question");
        Service.Stop();
        Ended();

        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdNotCalibrated));
        _world.Made().ShouldBeEmpty();
        _mount.Slews.ShouldBeEmpty();
        _world.AppState.ShouldBe("Calibrating");
    }

    // The question of the first star, or of a fresh one with PHD2 guiding for the stage until then. The connection has
    // held all the while.
    private int AtTheQuestion(bool fresh)
    {
        if (fresh)
        {
            Measuring();
            Feed(2);
            WaitFor(DriftPhase.Adjusting);
            Carry(1);
            Service.MeasureAgain();
        }
        else Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        return _world.Made().Length;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_calibration_begun_while_the_slew_question_waits_is_not_broken_off(bool fresh, bool calibrated)
    {
        var asked = AtTheQuestion(fresh);
        var slews = _mount.Slews.Count;
        (_world.AppState, _world.Calibrated) = ("Calibrating", calibrated);

        Service.Confirm();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(fresh ? ["set_dec:Auto"] : [], "the user's own guide mode, if the stage had changed it");
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdNotCalibrated));
        _mount.Slews.Count.ShouldBe(slews);
        (_world.AppState, _world.DecMode, _owed.Mode).ShouldBe(("Calibrating", "Auto", null));
    }

    // It may be calibrating: nothing is slewed on that. The stage's end stops it only if the stage had it guide.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_PHD2_that_does_not_tell_its_state_before_a_slew_ends_the_stage_and_nothing_moves(bool fresh)
    {
        var asked = AtTheQuestion(fresh);
        var slews = _mount.Slews.Count;
        _world.NoState = new PhdException("PHD2 did not answer get_app_state");

        Service.Confirm();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(fresh ? ["set_dec:Auto", "stop_capture"] : []);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdFailed));
        _mount.Slews.Count.ShouldBe(slews);
    }

    // ---- One rule on every road: PHD2 is looked at after each wait for the user, and as the stage ends -------

    // The stage waits for the user on a connection that holds, having had PHD2 guide.
    private int WaitsForTheUser(string at)
    {
        if (at == "question") return AtTheQuestion(true);
        Measuring();
        if (at == "paused") Guide.Say(new PhdEvent(PhdEventKind.GuidingStopped, ""));
        else Feed(2);
        WaitFor(at == "paused" ? DriftPhase.Paused : DriftPhase.Adjusting);
        return _world.Made().Length;
    }

    // What the log says the stage has sent to PHD2 since a line, the questions too.
    private string[] SentSince(string line) =>
        [.. Lines().SkipWhile(l => !l.Contains(line)).Where(l => l.Contains("to PHD2: "))
            .Select(l => l.Split("to PHD2: ")[1])];

    [Theory]
    [InlineData("paused", false)]
    [InlineData("paused", true)]
    [InlineData("adjusting", false)]
    [InlineData("adjusting", true)]
    [InlineData("question", false)]
    [InlineData("question", true)]
    public void Stop_does_not_break_off_a_calibration_made_by_hand_while_the_stage_waits(string at, bool calibrated)
    {
        var asked = WaitsForTheUser(at);
        (_world.AppState, _world.Calibrated) = ("Calibrating", calibrated);

        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"]);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Idle, DriftNote.None));
        (_world.AppState, _world.DecMode, _owed.Mode).ShouldBe(("Calibrating", "Auto", null));
    }

    [Fact]
    public void Stop_looks_at_a_PHD2_that_guides_and_then_stops_it()
    {
        Measuring();

        Service.Stop();
        Ended();

        SentSince("asked to stop").ShouldBe(
            ["set_dec_guide_mode Auto", "get_connected", "get_calibrated", "get_app_state", "stop_capture"]);
        (_world.AppState, _world.DecMode).ShouldBe(("Stopped", "Auto"));
    }

    // It cannot be calibrating, and may still be looping, or guiding if only its mount has gone.
    [Fact]
    public void Stop_still_stops_a_PHD2_that_has_lost_its_camera_or_mount()
    {
        var asked = WaitsForTheUser("adjusting");
        (_world.AppState, _world.Connected, _world.Calibrated) = ("Looping", false, false);

        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto", "stop_capture"]);
        InOrder("asked to stop", "PHD2 answered get_connected: no", "to PHD2: stop_capture");
        Service.Read().Phase.ShouldBe(DriftPhase.Idle);
        (_world.AppState, _world.DecMode, _owed.Mode).ShouldBe(("Stopped", "Auto", null));
    }

    [Fact]
    public void A_PHD2_that_does_not_answer_the_look_at_the_end_is_stopped_once_its_time_is_up()
    {
        _time = new FakeTimeProvider();
        var asked = WaitsForTheUser("adjusting");
        (_world.CalibratedHeedsCancel, _world.HoldCalibrated) = (true, new TaskCompletionSource());

        Service.Stop();
        Until(() => Service.Finished.IsCompleted, "the end of the stage");

        Since(asked).ShouldBe(["set_dec:Auto", "stop_capture"]);
        InOrder("asked to stop", "to PHD2: get_calibrated", "PHD2 failed get_calibrated: given up here",
            "to PHD2: stop_capture");
    }

    [Theory]
    [InlineData("Calibrating", false)]
    [InlineData("Calibrating", true)]
    [InlineData("Stopped", false)]
    public void Measure_again_does_not_break_off_a_calibration_made_by_hand_nor_have_PHD2_make_one(
        string state, bool calibrated)
    {
        var asked = WaitsForTheUser("adjusting");
        (_world.AppState, _world.Calibrated) = (state, calibrated);

        Service.MeasureAgain();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"]);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdNotCalibrated));
        _mount.Slews.Count.ShouldBe(1, "the slew to the first star");
        (_world.AppState, _world.DecMode, _owed.Mode).ShouldBe((state, "Auto", null));
    }

    // The stage has learnt that PHD2 calibrates, and it is not asked again as the stage ends: with no answer then it
    // would be stopped.
    [Theory]
    [InlineData("question")]
    [InlineData("adjusting")]
    public void PHD2_found_calibrating_is_left_alone_though_it_says_no_more(string at)
    {
        var asked = WaitsForTheUser(at);
        _world.AppState = "Calibrating";
        var looks = 0;
        _world.CalibrationAsked = () =>
        {
            if (Interlocked.Increment(ref looks) > 1) throw new PhdException("PHD2 did not answer get_calibrated");
        };

        if (at == "adjusting") Service.MeasureAgain();
        else Service.Confirm();
        WaitFor(DriftPhase.Failed);
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"]);
        (Service.Read().Note, _world.AppState).ShouldBe((DriftNote.PhdNotCalibrated, "Calibrating"));
    }

    // As a new connection says it. Without its camera or its mount PHD2 may show no calibration either.
    [Theory]
    [InlineData("first question")]
    [InlineData("question")]
    [InlineData("adjusting")]
    public void PHD2_that_has_lost_its_camera_or_mount_while_the_stage_waited_is_said_to_have(string at)
    {
        var asked = at == "first question" ? AtTheQuestion(false) : WaitsForTheUser(at);
        var slews = _mount.Slews.Count;
        (_world.AppState, _world.Connected, _world.Calibrated) = ("Stopped", false, false);

        if (at == "adjusting") Service.MeasureAgain();
        else Service.Confirm();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(at == "first question" ? [] : ["set_dec:Auto"]);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdNotConnected));
        _mount.Slews.Count.ShouldBe(slews);
    }

    [Fact]
    public void Measure_again_ends_the_stage_when_PHD2_does_not_tell_its_state()
    {
        var asked = WaitsForTheUser("adjusting");
        _world.NoState = new PhdException("PHD2 did not answer get_app_state");

        Service.MeasureAgain();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring, "the stage to end or measure");
        Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto", "stop_capture"]);
        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Failed, DriftNote.PhdFailed));
    }

    // It is a loss like any other: waited for, and looked at again by the reconnection.
    [Fact]
    public void A_connection_that_drops_as_PHD2_is_looked_at_for_Measure_again_does_not_end_the_stage()
    {
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        WaitsForTheUser("adjusting");
        var first = Guide;
        _world.CalibrationAsked = () =>
        {
            _world.CalibrationAsked = null;
            first.Drop();
            throw new PhdException("The connection to PHD2 has closed");
        };

        Service.MeasureAgain();
        Until(() => Service.Read().Phase is DriftPhase.Failed or DriftPhase.Measuring && first.Disposed,
            "the stage to end, or measure on another connection");

        (Service.Read().Phase, Service.Read().Note).ShouldBe((DriftPhase.Measuring, DriftNote.None));
        _mount.Slews.Count.ShouldBe(1);
    }

    // The stage has connected again at the question, and ends before PHD2 has said whether it is calibrated. It had
    // the PHD2 of before guide, and knows nothing of this one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stage_that_ends_before_a_PHD2_reached_again_has_told_of_its_calibration_does_not_stop_it(
        bool stopped)
    {
        AtTheQuestionWithAReconnectionHeld("connect");
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = ("Calibrating", false);
        var told = new TaskCompletionSource();
        _world.CalibrationAsked = () => told.TrySetResult();
        if (stopped) (_world.CalibratedHeedsCancel, _world.HoldCalibrated) = (true, new TaskCompletionSource());
        else _world.NoCalibration = new PhdException("PHD2 did not answer get_calibrated");

        Service.Confirm();
        Until(() => told.Task.IsCompleted, "PHD2 to be asked for its calibration");
        if (stopped) Service.Stop();
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto"], "nothing that would stop a PHD2 nobody has looked at");
        (Service.Read().Phase, Service.Read().Note).ShouldBe(stopped
            ? (DriftPhase.Idle, DriftNote.None)
            : (DriftPhase.Failed, DriftNote.PhdFailed));
        _mount.Slews.Count.ShouldBe(1);
        (_world.AppState, _owed.Mode).ShouldBe(("Calibrating", null));
    }

    // The same error may well come again as the stage ends and PHD2 is to be put back: the end is still finished.
    [Fact]
    public void A_stage_ended_by_an_error_that_keeps_coming_still_ends_with_the_guide_mode_owed()
    {
        Measuring();
        var ended = 0;
        Service.Ended += () => Interlocked.Increment(ref ended);
        _world.ConnectInstead = _ => throw new InvalidOperationException("Something unforeseen");

        Guide.Drop();
        WaitFor(DriftPhase.Failed);
        Ended();

        var state = Service.Read();
        (state.Note, state.DecModeOwed, state.Phd, ended).ShouldBe(
            (DriftNote.Unexpected, "Auto", DriftPhdLink.Off, 1));
        _world.ConnectInstead = null;
        Service.Start(DriftStage.Azimuth).ShouldBeTrue();
    }

    // Looked at and found calibrated, it is the PHD2 the stage had guide, and guides still.
    [Fact]
    public void A_stage_that_ends_before_a_slew_once_PHD2_is_known_to_be_calibrated_stops_its_guiding()
    {
        AtTheQuestionWithAReconnectionHeld("connect");
        var asked = _world.Made().Length;
        (_world.AppState, _world.Calibrated) = ("Guiding", true);
        _world.NoScale = new PhdException("PHD2 did not answer get_pixel_scale");

        Service.Confirm();
        WaitFor(DriftPhase.Failed);
        Ended();

        Since(asked).ShouldBe(["set_dec:Auto", "stop_capture"]);
        (_world.AppState, _mount.Slews.Count).ShouldBe(("Stopped", 1));
    }

    // ---- What ends the wait, and what does not -------------------------------------------------------------

    // PHD2 guides on through a dropped socket, and answers no question about its calibration as the stage ends.
    [Fact]
    public void A_PHD2_that_never_tells_of_its_calibration_is_still_stopped_as_the_stage_ends()
    {
        _time = new FakeTimeProvider();
        _world.DeadWhenDropped = true;
        Measuring();
        var asked = _world.Made().Length;
        (_world.CalibratedHeedsCancel, _world.HoldCalibrated) = (true, new TaskCompletionSource());
        Guide.Drop();
        Until(() => Lines("to PHD2: get_calibrated").Length == 2, "the reconnection to ask");

        Service.Stop();
        Until(() => Service.Finished.IsCompleted, "the end of the stage");

        Since(asked).ShouldBe(["set_dec:Auto", "stop_capture"]);
        (_world.DecMode, _world.AppState).ShouldBe(("Auto", "Stopped"));
        InOrder("asked to stop", "to PHD2: get_calibrated", "PHD2 failed get_calibrated: given up here",
            "to PHD2: stop_capture");
    }

    [Fact]
    public void PHD2_has_long_enough_to_tell_of_its_calibration_as_a_stage_ends() =>
        new DriftOptions().CalibrationAnswer.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(5),
            "a calibration broken off costs the user minutes, and a slower end seconds");

    [Fact]
    public void PHD2_that_refuses_its_own_guide_mode_is_waited_for_all_the_same()
    {
        _world.RefuseRestore = true;
        var asked = ComesBack("Stopped", false);
        Until(() => Service.Read().Note == DriftNote.NoCalibration, "the wait for a calibration");
        AskedAgain(5);

        Lines(": reconnection try ").ShouldHaveSingleItem().ShouldEndWith("try 1");
        Lines("PHD2 is back without").ShouldHaveSingleItem();
        Service.Read().Note.ShouldBe(DriftNote.NoCalibration);
        AtTheNextAsk("Guiding", true);
        WaitFor(DriftPhase.Measuring);
        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Off"]);
        Service.Stop();
        Ended();
        Service.Read().DecModeOwed.ShouldBe("Auto", "said on the card, with a button to try again");
    }

    [Fact]
    public void An_ask_that_fails_on_an_open_connection_is_a_failed_try_and_not_another_loss()
    {
        var asked = ComesBack("Stopped", false);
        WaitsForACalibration(asked);

        _world.CalibrationAsked = () =>
        {
            _world.CalibrationAsked = null;
            _world.NoCalibration = new PhdException("PHD2 did not answer get_calibrated");
        };
        Until(() => Lines("failed at get_calibrated").Length > 0, "the try to fail");
        _world.NoCalibration = null;
        Until(() => Lines("PHD2 is back without").Length == 2, "the next to wait");

        Lines(": reconnection try ").Where(l => !l.Contains("failed")).Select(l => l[^5..]).Take(2)
            .ShouldBe(["try 1", "try 2"]);
    }

    // Given up by something of its own, and not because the stage was stopped.
    [Fact]
    public void A_reconnection_given_up_with_nobody_having_stopped_it_ends_the_stage()
    {
        Measuring();
        var once = 0;
        _world.ConnectInstead = _ => Interlocked.Increment(ref once) == 1
            ? throw new OperationCanceledException("Something gave up")
            : Task.FromResult<IPhdGuide>(new FakeGuide(_world));

        Guide.Drop();
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.Unexpected);
        (_world.DecMode, _owed.Mode).ShouldBe(("Auto", null));
    }

    // The message of an error that is not PHD2's own may name a computer. The card shows it, and the log its type.
    [Theory]
    [InlineData(true, "stopped, Unexpected: InvalidOperationException, while reconnecting to PHD2")]
    [InlineData(false, "stopped, Unexpected: InvalidOperationException, in phase Preparing")]
    public void An_unexpected_error_is_named_in_the_log_and_told_on_the_card(bool reconnecting, string line)
    {
        const string said = "No such host is known: observatory-pc.example";
        if (reconnecting) Measuring();
        _world.ConnectInstead = _ => throw new InvalidOperationException(said);

        if (reconnecting) Guide.Drop();
        else Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.Failed);
        Ended();

        (Service.Read().Note, Service.Read().Detail).ShouldBe((DriftNote.Unexpected, said));
        Lines("stopped, Unexpected").ShouldHaveSingleItem().ShouldEndWith(line);
        Lines().ShouldNotContain(l => l.Contains("observatory"));
    }

    [Fact]
    public void A_mount_that_slews_while_a_calibration_is_waited_for_ends_the_stage_and_not_the_calibration()
    {
        _mount.Mount = Pointing;
        var asked = ComesBack("Calibrating", false);
        WaitsForACalibration(asked);

        _mount.Mount = Pointing with { Slewing = true };
        WaitFor(DriftPhase.Failed);
        Ended();

        Service.Read().Note.ShouldBe(DriftNote.MountChanged);
        LeftCalibrating(asked);
    }

    [Fact]
    public void Closing_the_server_while_a_calibration_is_waited_for_does_not_break_it_off()
    {
        // Closing waits no longer than this for PHD2 to be put back, and that is looked at straight after.
        _fast = _fast with { RestoreTimeout = TimeSpan.FromSeconds(30) };
        var asked = ComesBack("Calibrating", false);
        WaitsForACalibration(asked);

        Service.Dispose();

        Service.Finished.IsCompleted.ShouldBeTrue("nothing is left running");
        LeftCalibrating(asked);
    }

    // The stage is over with PHD2 as its owner has it.
    private void LeftCalibrating(int asked)
    {
        Since(asked).ShouldBe(["set_dec:Auto", "set_dec:Auto"], "as the wait began, and as the stage ended");
        (_world.DecMode, _owed.Mode, _world.AppState).ShouldBe(("Auto", null, "Calibrating"));
        AllClosed();
    }
}
