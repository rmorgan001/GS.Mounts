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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a stage writes to the session log, enough to tell what PHD2 and the mount did.</summary>
public sealed partial class DriftAlignTests
{
    private string[] Lines()
    {
        lock (_log.Lines)
            return [.. _log.Lines.Where(l => l.Category == MonitorCategory.Alignment).Select(l => l.Message)];
    }

    private string[] Lines(string holding) => [.. Lines().Where(l => l.Contains(holding))];

    // The lines hold each of these, each after the one before it.
    private void InOrder(params string[] parts)
    {
        var lines = Lines();
        var at = -1;
        foreach (var part in parts)
        {
            at = Array.FindIndex(lines, at + 1, l => l.Contains(part));
            at.ShouldBeGreaterThanOrEqualTo(0, $"'{part}' in its place in:\n{string.Join("\n", lines)}");
        }
    }

    // The stage has told PHD2 to guide, and PHD2 has not settled yet.
    private TaskCompletionSource Settling()
    {
        _time = new FakeTimeProvider();
        var hold = _world.HoldGuide = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        Until(() => _world.Made().Any(c => c.StartsWith("guide")), "PHD2 to be told to guide");
        return hold;
    }

    [Fact]
    public void Each_phase_of_a_stage_is_logged_as_it_is_entered()
    {
        Measuring();
        Feed(0.3);
        WaitFor(DriftPhase.Done);
        Ended();

        Lines(": phase ").ShouldBe(new[]
        {
            "Preparing", "AwaitingConfirm", "Slewing", "Acquiring", "Settling", "Measuring", "Reporting", "Done"
        }.Select(p => $"Drift Azimuth: phase {p}"));
    }

    [Fact]
    public void The_settings_a_stage_runs_with_are_logged_as_it_starts()
    {
        _settings = _settings with
        {
            Phd2Instance = 2, SettlePixels = 1.25, SettleSeconds = 8, SettleTimeoutSeconds = 40
        };
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);

        var line = Lines("settings:").ShouldHaveSingleItem();
        line.ShouldContain("settle within 1.25 px for 8 s, at most 40 s");
        line.ShouldContain("measure 3 min");
        Lines("limits:").ShouldHaveSingleItem().ShouldContain("star lost 0.25 s");
        InOrder("settings:", "connecting to PHD2 instance 2, port 4401, on this computer",
            "PHD2 connected, version 2.6.13dev4, after");
    }

    [Fact]
    public void Each_call_to_PHD2_is_logged_as_it_is_sent_and_as_it_is_answered()
    {
        _world.Star = (512.5, 300.25);
        Measuring();

        InOrder(
            "to PHD2: stop_capture", "PHD2 answered stop_capture",
            "to PHD2: set_dec_guide_mode Off", "PHD2 answered set_dec_guide_mode",
            "to PHD2: loop", "PHD2 answered loop: ok",
            "to PHD2: find_star", "PHD2 answered find_star: star at 512.50, 300.25",
            "to PHD2: guide, settle within 1.5 px for 10 s, at most 60 s", "PHD2 answered guide: settled");
    }

    [Fact]
    public void A_call_that_fails_is_logged_with_PHD2s_code_and_message()
    {
        _world.NoStar = new PhdException("PHD2: could not find star", 3);
        _world.FailFinds = 1;

        Measuring();

        InOrder("to PHD2: find_star", "PHD2 failed find_star: PhdException, code 3, PHD2: could not find star",
            "to PHD2: find_star", "PHD2 answered find_star");
    }

    [Fact]
    public void A_slew_is_logged_as_it_is_asked_for_and_as_it_returns_with_its_time_and_what_the_mount_reports()
    {
        _time = new FakeTimeProvider();
        _mount.Mount = Pointing with { Side = PierSide.East, Pointing = new EquatorialCoordinates(12.25, -5) };
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        // The clock is moved by nothing but the test from here to the end of the slew.
        SessionHarness.Until(() =>
        {
            lock (_mount.Slews) return _mount.Slews.Count == 1;
        }, "the slew");

        _time.Advance(TimeSpan.FromSeconds(42));
        _mount.Mount = Pointing with
        {
            Side = PierSide.West, Pointing = new EquatorialCoordinates(6.5, 10), SlewingToClients = true
        };
        _mount.Slew.SetResult();
        SessionHarness.Until(() => Lines("the slew returned").Length == 1, "the slew's second line");

        var asked = Lines("slewing to").ShouldHaveSingleItem();
        asked.ShouldContain("RA 6.5000 h, Dec 10.00");
        asked.ShouldContain("RA 12.2500 h, Dec -5.00, pier side East");
        var over = Lines("the slew returned").ShouldHaveSingleItem();
        over.ShouldContain("after 42.0 s");
        over.ShouldContain("RA 6.5000 h, Dec 10.00, pier side West");
        over.ShouldContain("slewing no (to ASCOM clients yes)");
    }

    [Fact]
    public async Task What_an_ASCOM_client_reads_as_slewing_is_what_the_mount_is_said_to_report()
    {
        using var h = new SessionHarness();
        h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 0.1, ["acceleration"] = 20 }
        });
        var session = h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var layer = session.Mount.Layer;
        layer.ReSyncToPark(new Core.Pointing.AxisGeometry(layer.Options.Geometry).PrimaryFromHourAngle(-0.5, 40));
        var mount = new SessionDriftMount(session, _ => 0);
        SessionHarness.Until(() => mount.Info()!.SlewingToClients == false, "a mount at rest");

        // Some 37 degrees, which at a tenth of a degree a second is over in minutes: it ends only by the abort.
        var slew = mount.SlewTo(new EquatorialCoordinates(Angles.Normalize24(layer.SiderealTimeHours + 3), 20));

        // The command is over, and the mount has been measured since.
        mount.Info()!.SlewingToClients.ShouldBe(true);
        mount.AbortSlew();
        // Ended or cancelled, whichever the abort makes of it.
        _ = await Record.ExceptionAsync(() => slew.WaitAsync(TimeSpan.FromSeconds(60)));
        slew.IsCompleted.ShouldBeTrue("the abort ends the slew");
        SessionHarness.Until(() => mount.Info()!.SlewingToClients == false, "the poll that finds the slew over");
    }

    [Fact]
    public void Each_try_at_reconnecting_is_logged_with_the_reason_it_failed_or_that_it_got_through()
    {
        _time = new FakeTimeProvider();
        Measuring();
        _world.AppState = "Stopped";
        _world.NoStar = new PhdException("PHD2: could not find star", 3);
        _world.FailFinds = 3; // every look for a star of the first try that connects
        _world.Refuse = true;
        Guide.Drop();
        Until(() => Lines("reconnection try 1 failed").Length == 1, "the first try");
        _world.Refuse = false;
        Until(() => Lines("got through").Length == 1, "the try that gets through");

        Lines("reconnection try 1 failed").Single().ShouldContain("at connect");
        var half = Lines("at find_star").ShouldHaveSingleItem();
        half.ShouldContain("failed at find_star");
        half.ShouldContain("PhdException, code 3, PHD2: could not find star");
        InOrder("the connection to PHD2 closed", "reconnection try 1", "reconnection try 1 failed",
            "failed at find_star", "got through", "resumed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_slew_that_fails_or_is_stopped_is_logged_with_its_time_and_so_is_the_stop(bool stopped)
    {
        _time = new FakeTimeProvider();
        _mount.Mount = Pointing;
        _mount.Slew = new TaskCompletionSource();
        Service.Start(DriftStage.Azimuth);
        WaitFor(DriftPhase.AwaitingConfirm);
        Service.Confirm();
        // The clock is moved by nothing but the test from here on.
        SessionHarness.Until(() =>
        {
            lock (_mount.Slews) return _mount.Slews.Count == 1;
        }, "the slew");
        _time.Advance(TimeSpan.FromSeconds(7));

        if (stopped) Service.Stop();
        else _mount.Slew.SetException(new InvalidOperationException("The mount did not reach the target"));
        Ended();

        var over = Lines(stopped ? "the slew was ended" : "the slew failed").ShouldHaveSingleItem();
        over.ShouldContain("after 7.0 s; the mount is at RA 6.5000 h, Dec 10.00, pier side East");
        Lines("the slew returned").ShouldBeEmpty();
        Lines("asked to stop").Length.ShouldBe(stopped ? 1 : 0);
        if (stopped) InOrder("asked to stop", "the slew was ended", "phase Idle");
        else InOrder("the slew failed", "phase Failed");
    }

    // Any other error ends the tries, with no more to come: the log says that they are over.
    [Fact]
    public void A_reconnection_that_ends_by_an_error_that_is_not_PHD2s_is_logged()
    {
        Measuring();
        var hold = _world.HoldConnect = new TaskCompletionSource();
        Guide.Drop();
        WaitFor(DriftPhase.Paused);

        hold.SetException(new InvalidOperationException("No such host is known"));

        Until(() => Lines("reconnecting has ended").Length == 1, "the end of the tries");
        Lines("reconnecting has ended").Single().ShouldEndWith("with no more tries: InvalidOperationException");
    }

    [Fact]
    public void PHD2s_state_calibration_and_pixel_scale_are_logged_at_the_start_and_after_a_reconnection()
    {
        Measuring();
        InOrder("PHD2 answered get_calibrated: yes", "PHD2 answered get_app_state: Looping",
            "PHD2 answered get_pixel_scale: 2.000 arcsec");
        (_world.AppState, _world.Scale) = ("Stopped", 2.5);

        Guide.Drop();
        Until(() => Lines("got through").Length == 1, "the reconnection");

        InOrder("the connection to PHD2 closed", "PHD2 answered get_calibrated: yes",
            "PHD2 answered get_app_state: Stopped", "PHD2 answered get_pixel_scale: 2.500 arcsec", "got through");
    }

    // One request at a time, as everywhere else: the reconnection asks nothing more until this is answered.
    [Fact]
    public void The_calibration_read_after_a_reconnection_is_waited_for()
    {
        var rest = Resting();
        Measuring();
        _world.AppState = "Stopped";
        var hold = _world.HoldCalibrated = new TaskCompletionSource();
        _world.CalibrationAsked = rest.Watch;

        Guide.Drop();
        Until(() => rest.Reached, "the reconnection to have gone as far as it can");

        Lines("to PHD2:").Last().ShouldEndWith("to PHD2: get_calibrated");
        hold.SetResult();
        Until(() => Lines("got through").Length == 1, "the reconnection");
    }

    // PHD2 is not told to guide while it is not known to have a calibration: guiding would have it make one.
    [Fact]
    public void A_calibration_that_cannot_be_read_after_a_reconnection_fails_the_try_and_the_next_is_made()
    {
        Measuring();
        var asked = _world.Made().Length;
        _world.AppState = "Stopped";
        _world.NoCalibration = new PhdException("PHD2 did not answer get_calibrated");

        Guide.Drop();
        Until(() => Lines("try 2 failed at get_calibrated").Length == 1, "two tries");
        _world.Made().Length.ShouldBe(asked);
        _world.NoCalibration = null;
        Until(() => Lines("got through").Length == 1, "the reconnection");

        InOrder("PHD2 failed get_calibrated: PhdException, PHD2 did not answer get_calibrated",
            "try 1 failed at get_calibrated", "to PHD2: loop", "got through");
    }

    [Fact]
    public void PHD2s_exposure_is_logged_before_it_is_asked_to_loop()
    {
        Measuring();

        InOrder("the slew returned", "to PHD2: get_exposure", "PHD2 answered get_exposure: 2000 ms", "to PHD2: loop");
    }

    [Fact]
    public void An_exposure_that_cannot_be_read_is_logged_and_the_stage_goes_on()
    {
        _world.NoExposure = new PhdException("PHD2: method not found", -32601);

        Measuring();

        InOrder("PHD2 failed get_exposure: PhdException, code -32601, PHD2: method not found", "phase Measuring");
        Service.Read().Note.ShouldBe(DriftNote.None);
    }

    [Fact]
    public void A_star_lost_for_another_reason_is_logged_at_once_and_what_was_held_back_as_settling_ends()
    {
        var hold = Settling();

        // All in one moment of the test's clock.
        Guide.Tell("StarLost", "Frame 1, Status low SNR", "low SNR");
        Guide.Tell("StarLost", "Frame 2, Status low HFD", "low HFD");
        Guide.Tell("StarLost", "Frame 3, Status low HFD", "low HFD");
        Guide.Tell("StarLost", "Frame 4, Status low HFD", "low HFD");
        Lines("PHD2 reports StarLost").Length.ShouldBe(2);
        Lines("PHD2 reports StarLost: Frame 2, Status low HFD").Length.ShouldBe(1);
        Guide.Tell("SettleDone", "Status 1, Error timed-out", "1");

        InOrder("StarLost: 2 more since the last line, the last: Frame 4, Status low HFD", "PHD2 reports SettleDone");
        Lines("PHD2 reports StarLost").Length.ShouldBe(3, "the reason with none held back has no line more");
        hold.SetResult();
    }

    [Fact]
    public void What_was_held_back_of_a_lost_star_is_logged_when_the_stage_ends()
    {
        var hold = Settling();
        Guide.Tell("StarLost", "Frame 1, Status low HFD", "low HFD");
        Guide.Tell("StarLost", "Frame 2, Status low HFD", "low HFD");

        Service.Stop();
        hold.SetResult();
        Ended();

        Lines("StarLost: 1 more since the last line, the last: Frame 2, Status low HFD").Length.ShouldBe(1);
    }

    [Fact]
    public void A_star_that_stays_lost_is_a_line_every_ten_seconds_after_the_first_minute()
    {
        var hold = Settling();
        void Lose(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                Guide.Tell("StarLost", "Status low HFD", "low HFD");
                _time!.Advance(TimeSpan.FromSeconds(1));
            }
        }

        Lose(60);
        Lines("PHD2 reports StarLost").Length.ShouldBe(60);
        Lose(300);
        var lines = Lines("PHD2 reports StarLost");
        // The first of them 10 seconds after the last of the first minute.
        lines.Length.ShouldBe(90, "one every 10 of the 300 seconds");
        lines[60].ShouldContain("9 more since the last line");
        Guide.Tell("StarLost", "Status low SNR", "low SNR");
        Lines("PHD2 reports StarLost").Length.ShouldBe(91, "another reason is not held back");

        // The star is seen once, and lost again: the run is broken, and each second has its line.
        Guide.Emit(new PhdSample(_clock, 0, 0));
        _time!.Advance(TimeSpan.FromSeconds(1));
        Lose(20);
        Lines("PHD2 reports StarLost").Length.ShouldBe(111);
        hold.SetResult();
    }

    // A reason with a figure in it is another text at each frame.
    [Fact]
    public void Reasons_for_a_lost_star_that_never_repeat_are_held_back_as_one_after_the_first_sixteen()
    {
        var hold = Settling();

        // Four a second, all within the first minute.
        for (var i = 0; i < 200; i++)
        {
            Guide.Tell("StarLost", $"Frame {i}, Status mass {i}", $"mass {i}");
            _time!.Advance(TimeSpan.FromSeconds(0.25));
        }

        var lines = Lines("PHD2 reports StarLost");
        lines.Length.ShouldBe(16 + 46, "the first 16 at once, and the other 184 as one reason: one in four");
        lines[17].ShouldEndWith("StarLost: Frame 20, Status mass 20 (3 more since the last line)");
        Guide.Tell("SettleDone", "Status 1, Error timed-out", "1");
        InOrder("StarLost: 3 more since the last line, the last: Frame 199, Status mass 199",
            "PHD2 reports SettleDone");
        Lines("PHD2 reports StarLost").Length.ShouldBe(16 + 46 + 1);
        hold.SetResult();
    }

    [Fact]
    public void What_PHD2_reports_while_it_settles_is_logged_in_its_own_words()
    {
        var hold = Settling();

        Guide.Tell("LoopingExposures", "Frame 1");
        Guide.Tell("LoopingExposures", "Frame 2");
        Guide.Tell("SettleBegin");
        Guide.Emit(new PhdSample(_clock, 0.1, 0.2, 5.25, 812, 1.1));
        Guide.Tell("StarLost", "Frame 7, StarMass 640, SNR 4.1, Status Star lost - low HFD");
        Guide.Tell("Alert", "Msg Camera disconnected, Type error");
        _time!.Advance(TimeSpan.FromSeconds(12));
        Guide.Tell("GuidingStopped");
        Guide.Tell("AppState", "State Stopped");
        Guide.Tell("AppState", "State Stopped");
        Guide.Tell("SettleDone", "Status 1, Error timed-out waiting for guider to settle");
        _world.Unsettled = new PhdException("PHD2 did not settle: timed-out waiting for guider to settle");
        hold.SetResult();
        WaitFor(DriftPhase.Failed);
        Ended();

        Lines("PHD2 reports LoopingExposures").ShouldHaveSingleItem("a line as looping starts, and not one a frame")
            .ShouldContain("Frame 1");
        Lines("PHD2 reports StarLost: Frame 7, StarMass 640, SNR 4.1, Status Star lost - low HFD").Length.ShouldBe(1);
        Lines("PHD2 reports Alert: Msg Camera disconnected, Type error").Length.ShouldBe(1);
        Lines("PHD2 reports AppState").ShouldHaveSingleItem("only when it changes").ShouldContain("State Stopped");
        // The first is of the stop before the slew, asked for here. This one was made in PHD2 itself: the last thing
        // asked here was to guide.
        var stopped = Lines("PHD2 reports GuidingStopped")[1];
        stopped.ShouldContain("last asked here: guide, ");
        double.Parse(Regex.Match(stopped, @"guide, ([\d.]+) s before").Groups[1].Value, CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(12);
        var done = Lines("PHD2 reports SettleDone").ShouldHaveSingleItem();
        done.ShouldContain("Status 1, Error timed-out waiting for guider to settle");
        done.ShouldContain("SNR 5.3, mass 812, HFD 1.10", Case.Sensitive, "the star it could not settle on");
        InOrder("PHD2 reports SettleDone", "PHD2 failed guide: PhdException, PHD2 did not settle");
        // And the stop of the stage's end was asked for here.
        Lines("PHD2 reports GuidingStopped").Last().ShouldContain("last asked here: stop_capture, ");
    }

    [Fact]
    public void Settling_that_goes_on_is_a_line_every_few_seconds_and_a_star_lost_at_most_one_a_second()
    {
        var hold = Settling();

        for (var i = 0; i < 60; i++)
        {
            Guide.Tell("Settling", $"Distance {i}");
            Guide.Tell("StarLost", $"Frame {2 * i}");
            Guide.Tell("StarLost", $"Frame {2 * i + 1}");
            _time!.Advance(TimeSpan.FromSeconds(1));
        }

        Lines("PHD2 reports Settling").Length.ShouldBe(12, "one every 5 of the 60 seconds");
        var lost = Lines("PHD2 reports StarLost");
        lost.Length.ShouldBe(60);
        lost[1].ShouldContain("1 more since the last line");
        hold.SetResult();
    }

    [Fact]
    public void The_frames_of_a_measurement_are_a_line_every_ten_seconds_with_the_totals_at_its_end()
    {
        _time = new FakeTimeProvider();
        Measuring();

        for (var t = 0; t <= 180; t++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Guide.Emit(new PhdSample(_clock + t, 0.1, t / 60.0 / _world.Scale, 12.34, 4321, 2.5));
        }
        WaitFor(DriftPhase.Adjusting);

        var lines = Lines("Drift Azimuth: measuring, ");
        lines.Length.ShouldBe(18, "a line every 10 seconds of 181 frames a second apart");
        lines[1].ShouldContain("frames: 10 new, 20 in all");
        lines[1].ShouldContain("RA 0.10 px, Dec 0.16 px");
        lines[1].ShouldContain("drift so far 1.000 arcsec/min");
        lines[1].ShouldContain("SNR 12.3, mass 4321, HFD 2.50");
        Lines("measurement ended").ShouldHaveSingleItem().ShouldContain("181 in all, over 180 s");
        InOrder("measurement ended", "phase Reporting");
    }

    [Fact]
    public void A_mount_that_moved_is_logged_with_where_it_was_and_where_it_is()
    {
        _mount.Mount = Pointing;
        Measuring();

        _mount.Mount = Pointing with { Pointing = new EquatorialCoordinates(6.5, 12) };
        WaitFor(DriftPhase.Failed);

        var line = Lines("the mount changed").ShouldHaveSingleItem();
        line.ShouldContain("Dec 12.00");
        line.ShouldContain("Dec 10.00");
    }

    [Fact]
    public void No_line_of_a_stage_or_of_a_reconnection_names_the_computer_PHD2_is_on()
    {
        const string host = "observatory-pc.example";
        _settings = _settings with { Phd2Host = host };
        // As the real connection fails.
        _world.Refusal = new PhdException($"PHD2 at {host}:4400 did not answer: refused",
            unnamed: "PHD2 did not answer: ConnectionRefused");
        _time = new FakeTimeProvider();
        Measuring();
        _world.Refuse = true;
        Guide.Drop();
        Until(() => Lines("reconnection try 2 failed").Length == 1, "two tries");
        _world.Refuse = false;
        Until(() => Service.Read().Phase == DriftPhase.Measuring, "the reconnection");
        Feed(0.3);
        WaitFor(DriftPhase.Done);
        Ended();

        Lines("PHD2 did not answer: ConnectionRefused").ShouldNotBeEmpty();
        Lines("port 4400, on a computer not known to be this one").ShouldNotBeEmpty();
        Lines().ShouldNotContain(l => l.Contains("observatory", StringComparison.OrdinalIgnoreCase));
    }

    // The stage's state keeps the whole message, and the card shows none of it for this note.
    [Theory]
    [InlineData("start")]
    [InlineData("question")]
    [InlineData("button")]
    public async Task A_connection_that_fails_does_not_name_the_computer_PHD2_is_on_in_the_log(string at)
    {
        const string said = "PHD2 at observatory-pc.example:4400 did not answer: refused";
        _world.Refusal = new PhdException(said, unnamed: "PHD2 did not answer: ConnectionRefused");
        if (at == "question")
        {
            _world.DeadWhenDropped = true;
            Service.Start(DriftStage.Azimuth);
            WaitFor(DriftPhase.AwaitingConfirm);
            Guide.Drop();
        }
        if (at == "button") _owed.Mode = "Auto";
        _world.Refuse = true;

        if (at == "start") Service.Start(DriftStage.Azimuth);
        else if (at == "question") Service.Confirm();
        else await Service.RestoreDecGuiding();
        if (at != "button")
        {
            WaitFor(DriftPhase.Failed);
            Ended();
            (Service.Read().Note, Service.Read().Detail).ShouldBe((DriftNote.PhdNotRunning, said));
            Lines("stopped, PhdNotRunning").ShouldHaveSingleItem()
                .ShouldEndWith("PHD2 did not answer: ConnectionRefused");
        }

        Lines("PHD2 did not answer: ConnectionRefused").Length.ShouldBe(2, "as it failed, and what came of it");
        Lines().ShouldNotContain(l => l.Contains("observatory", StringComparison.OrdinalIgnoreCase));
    }
}
