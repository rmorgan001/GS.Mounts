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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pec;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// PEC's idea of where its curve sits along the worm: resyncing it, and what the mount's step count counts from. The
/// Simulator turns a worm in 20 seconds, the shortest it allows, and is its own error source.
/// </summary>
public sealed class PecResyncEngineTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public PecResyncEngineTests()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
    }

    public void Dispose() => _h.Dispose();

    private PecEngine ConnectAndTrack(out MountSession session)
    {
        session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        // The engine has looked at the connection and learned the worm: a capture begun sooner would be ended by that look.
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // Looks now and then: the engine's own timer shares the lock that reading its state takes, and a tight loop of reads would starve it.
    private static void Wait(Func<bool> condition, string what, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // Captures a worm turn of the Simulator's own error and returns the model's name.
    // The engine looks twice a second, and a computer busy enough to miss nearly half its looks in a worm turn leaves
    // too few samples for a curve: that says nothing of what these tests are about, and the turn is captured again.
    private static string Capture(PecEngine pec)
    {
        PecCaptureState capture;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                "a worm turn to be captured", 120);
            capture = pec.Read().Capture;
        } while (capture.Stage == PecCaptureStage.Failed && ++tries < 4
                 && capture.Message?.Contains("samples are needed", StringComparison.Ordinal) == true);
        capture.Stage.ShouldBe(PecCaptureStage.Done, capture.Message);
        return capture.ModelName!;
    }

    // Playback is off, so that what the tab says about the curve's step is read for the curve and not for the playing.
    private static void Quiet(PecEngine pec)
    {
        pec.SetPlayback(false);
        Wait(() => !pec.Read().Playback.Running, "playback to stop");
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_after_the_step_count_changes_finds_the_shift_and_puts_the_curve_in_step()
    {
        // A half turn must give the resync its 20 samples at the engine's two a second: 20 seconds' worm is too short.
        _h.Configure(1, c => c with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
        var pec = ConnectAndTrack(out _);
        var made = pec.Export(Capture(pec), pemPro: false);
        var original = JsonSerializer.Deserialize<PecModel>(made.Contents, Json)!;
        original.StepsPerWormCycle.ShouldBeGreaterThan(0);
        Quiet(pec);

        // As if the step count had moved a quarter of a worm turn from under the curve.
        var moved = original with
        {
            ZeroPhaseSteps = original.ZeroPhaseSteps + (long)Math.Round(original.StepsPerWormCycle / 4)
        };
        var name = pec.Import(JsonSerializer.Serialize(moved, Json), "moved.json");
        pec.Select(name);
        pec.Read().OutOfSync.ShouldBeTrue();

        pec.StartResync(PecSource.Simulator, 0.5);
        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
            "the resync to end", 60);

        var ended = pec.Read().Capture;
        ended.Stage.ShouldBe(PecCaptureStage.Done, ended.Message);
        ended.ResyncOf.ShouldBe(name);
        ended.Resync.ShouldNotBeNull().Good.ShouldBeTrue();
        // The figure from before is a whole worm turn's, though half a turn was measured: 10, 3.3 and 1.25 seconds of
        // arc at one, two and three times the worm's frequency are 7.5 RMS.
        pec.Read().BeforeRmsArcseconds.ShouldNotBeNull().ShouldBeInRange(6.0, 9.5);
        Quiet(pec);
        var after = pec.Read();
        after.OutOfSync.ShouldBeFalse();
        // Put back to within a few degrees of where it was made.
        double left = Math.Abs(after.Selected!.ZeroPhaseSteps - original.ZeroPhaseSteps);
        left.ShouldBeLessThan(original.StepsPerWormCycle * 0.03);
        after.Selected.Lineage.ShouldBe(_h.Settings.GetSlot(1).Pec.Lineage);
        // The curve as it was is kept beside it, so that a resync can be gone back on.
        var kept = after.Models.Single(m => m.Name == name + " before resync").Name;
        JsonSerializer.Deserialize<PecModel>(pec.Export(kept, pemPro: false).Contents, Json)!
            .ZeroPhaseSteps.ShouldBe(moved.ZeroPhaseSteps);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_curve_made_after_an_auto_home_is_in_step_after_an_unparked_reconnect_and_another_auto_home()
    {
        var pec = ConnectAndTrack(out var session);
        session.ConnectedAtPark.ShouldBeFalse();
        AutoHome(session);
        Wait(() => _h.Settings.GetSlot(1).Pec.Lineage.StartsWith(PecEngine.SensorLineage), "the sensor lineage");
        session.Command(layer => layer.Tracking = true);
        var name = Capture(pec);
        pec.Read().Selected!.Lineage.ShouldStartWith(PecEngine.SensorLineage);
        Quiet(pec);
        pec.Read().OutOfSync.ShouldBeFalse();

        // Not parked: the step count starts afresh, and the curve's no longer counts from where this one does.
        session.Disconnect(1);
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeFalse();
        Wait(() => pec.Read().OutOfSync, "the new connection to be seen");
        var unsynced = pec.Read();
        unsynced.SensorTied.ShouldBeTrue();
        unsynced.HomeWouldSync.ShouldBeTrue();

        AutoHome(session);
        Wait(() => !pec.Read().OutOfSync, "the auto home to be taken up");
        pec.Read().Selected!.Name.ShouldBe(name);
        pec.Read().HomeWouldSync.ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_of_the_axes_puts_a_curve_made_before_it_out_of_step()
    {
        var pec = ConnectAndTrack(out var session);
        var name = Capture(pec);
        Quiet(pec);
        pec.Read().OutOfSync.ShouldBeFalse();

        session.Command(layer => layer.ReSyncToHome());
        Wait(() => pec.Read().OutOfSync, "the ReSync to be seen");
        pec.Read().Selected!.Name.ShouldBe(name);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_session_log_says_what_was_captured_and_what_is_playing_and_what_it_did()
    {
        var pec = ConnectAndTrack(out _);
        var name = Capture(pec);
        Quiet(pec);
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Active, "playback to correct");
        Quiet(pec);

        var said = _h.Monitor.Entries.Select(e => e.Message).Where(m => m.StartsWith("PEC")).ToList();
        var log = string.Join(Environment.NewLine, said);
        said.ShouldContain(m => Regex.IsMatch(m, @"^PEC capture started: 1 worm turns from Simulator; worm \d+ steps, [\d.]+ s \(from the (mount|worm period setting)\); declination -?[\d.]+°$"), log);
        said.ShouldContain(m => Regex.IsMatch(m, @"^PEC capture summary: curve made; \d+ samples, [\d.]+ of 1 turns, \d+ s$"), log);
        said.ShouldContain(m => Regex.IsMatch(m, $@"^PEC playback started: curve {Regex.Escape(name)}, gain [\d.]+, phase shift [+-]?[\d.]+°, worm \d+ steps, step offset -?\d+$"), log);
        said.ShouldContain(m => Regex.IsMatch(m, @"^PEC playback stopped after [\d.]+ min: \d+ worm turns, largest correction [\d.]+″/s, paused \d+ times, \d+ failed looks$"), log);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_that_ends_without_a_curve_says_how_far_it_got()
    {
        var pec = ConnectAndTrack(out _);
        pec.StartCapture(PecSource.Simulator, 1);
        Thread.Sleep(2000);
        pec.StopCapture();

        _h.Monitor.Entries.Select(e => e.Message)
            .ShouldContain(m => Regex.IsMatch(m, @"^PEC capture summary: Stopped; \d+ samples, [\d.]+ of 1 turns, \d+ s$"));
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_status_says_why_playback_cannot_start()
    {
        var pec = ConnectAndTrack(out _);
        pec.Status().ShouldBe(new PecStatus(false, false, false, PecWhy.NoCurve, null));

        pec.StartCapture(PecSource.Simulator, 1);
        pec.Status().Why.ShouldBe(PecWhy.Busy);
        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed, "the capture to end", 60);
        Quiet(pec);

        var ready = pec.Status();
        ready.Ready.ShouldBeTrue();
        ready.Why.ShouldBe(PecWhy.None);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_live_error_is_drawn_only_while_something_runs_and_is_kept_when_tracking_stops_and_goes_on_when_it_resumes()
    {
        var pec = ConnectAndTrack(out var session);
        // Nothing runs: nothing is recorded.
        Thread.Sleep(1500);
        pec.Read().Trace.ShouldBeEmpty();

        Capture(pec);
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running && pec.Read().Trace.Count > 3, "playback to be recorded");

        // Tracking stops: what was drawn stays as it was, and is no longer added to.
        session.Command(layer => layer.Tracking = false);
        // The engine's looks come late on a busy computer, and one may be under way as tracking stops: the line is
        // watched until it has stayed as it was for three looks' time. A line still added to would never stay so.
        var held = pec.Read().Trace;
        for (var go = 0;; go++)
        {
            Thread.Sleep(1500);
            var now = pec.Read().Trace;
            if (now.Count == held.Count) break;
            go.ShouldBeLessThan(10, "the line was still added to with tracking stopped");
            held = now;
        }
        held.Count.ShouldBeGreaterThan(3);

        // Tracking again: the line goes on to the right of what was drawn, not back over it.
        session.Command(layer => layer.Tracking = true);
        Wait(() => pec.Read().Trace.Count > held.Count + 3, "the recording to resume");

        var seconds = pec.Read().Trace.Select(t => t.Seconds).ToArray();
        seconds.ShouldBe([.. seconds.OrderBy(x => x)]);
        seconds.Take(held.Count).ShouldBe(held.Select(t => t.Seconds));
        Quiet(pec);
        Wait(() => pec.Read().Trace.Count == 0, "the recording to stop with playback");
    }

    [Fact]
    public void Watching_draws_the_error_with_no_curve_playing_until_it_is_stopped()
    {
        var pec = ConnectAndTrack(out _);
        Thread.Sleep(1200);
        pec.Read().Trace.ShouldBeEmpty();

        pec.SetWatch(true);
        Wait(() => pec.Read().Trace.Count > 3, "the error to be drawn");
        var watching = pec.Read();
        watching.Watching.ShouldBeTrue();
        watching.Playback.Running.ShouldBeFalse();

        pec.SetWatch(false);
        Wait(() => pec.Read().Trace.Count == 0, "the chart to clear");
        pec.Read().Watching.ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void An_imported_curve_starts_out_of_step_where_one_made_here_is_not()
    {
        var pec = ConnectAndTrack(out _);
        var made = Capture(pec);
        Quiet(pec);
        pec.Read().OutOfSync.ShouldBeFalse();

        var name = pec.Import(pec.Export(made, pemPro: false).Contents, "carried.json");
        name.ShouldNotBe(made);
        pec.Select(name);

        pec.Read().OutOfSync.ShouldBeTrue();
        pec.Read().Selected!.Lineage.ShouldBe(PecEngine.ImportedLineage);
        pec.Select(made);
        pec.Read().OutOfSync.ShouldBeFalse();
    }

    // ---- A sync rewrites the step count: the worm has not moved ------------------------------------------

    // Syncs a little east or west, by a part of the 30 second worm: 0.125 degrees of the axis is one turn of it.
    private static void SyncAlong(MountSession session, double wormTurns) => session.Command(layer =>
    {
        var there = session.Mount.State.Current.RaDec;
        layer.SyncToCoordinates(there with
        {
            RightAscensionHours = (there.RightAscensionHours + wormTurns * 30 * 15.041 / 3600 / 15 + 24) % 24
        });
    });

    // Worm turns, either way round.
    private static double Apart(double a, double b) => Math.Abs((a - b + 1.5) % 1 - 0.5);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_sync_leaves_the_worm_where_it_is()
    {
        var pec = ConnectAndTrack(out var session);
        // What playback corrects by is read, not only what the card draws.
        pec.Select(pec.Import(PecReviewTests.Curve("first"), "first.json"));
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Phase is not null, "playback's first look");
        Thread.Sleep(600);
        var before = pec.Read();
        var since = DateTime.UtcNow;

        SyncAlong(session, 0.4);
        var synced = _h.Clock.GetTimestamp();
        Wait(() => _h.Settings.GetSlot(1).Pec.StepOffset != 0, "the sync to be counted");
        // Both have seen the sync: the mount has been read since it, and playback has looked since that read and since
        // the offset was saved. Its phase moves with the worm at every look, so a phase that is not the one read after
        // both is from a look made later still.
        var mount = session.Mount;
        Wait(() => session.StepCountSaved && mount.State.Current.SampleTicks > synced, "a position of after the sync");
        var seen = pec.Read().Playback.Phase;
        Wait(() => pec.Read().Playback.Phase != seen, "a look of playback's after the sync");

        // The worm turns once in 30 seconds, so it has moved by the time gone and no more; the sync alone was 0.4 of a turn.
        // What was read before is as old as playback's last look, which is late on a busy computer: a tenth of a turn,
        // three seconds, is allowed for that, and a phase the sync had moved would still be far outside it.
        var after = pec.Read();
        var turned = (DateTime.UtcNow - since).TotalSeconds / 30;
        Apart(after.Playback.Phase!.Value, before.Playback.Phase!.Value).ShouldBeLessThan(turned + 0.1);
        Apart(after.Phase!.Value, before.Phase!.Value).ShouldBeLessThan(turned + 0.1);
        after.Playback.Running.ShouldBeTrue();
        pec.SetPlayback(false);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_sync_during_a_capture_ends_it()
    {
        var pec = ConnectAndTrack(out var session);
        PecCaptureState ended;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);

            SyncAlong(session, 0.4);

            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed, "the capture to end", 60);
            ended = pec.Read().Capture;
            // A sync stops tracking for a moment, and a look that falls in that moment ends the capture for that: tried
            // again, for a look that comes after it.
        } while (ended.Message == "Tracking stopped during the capture" && ++tries < 8);
        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        // Ended by the sync, and not by anything else that ends a capture.
        ended.Message.ShouldBe("A sync moved the step count during the capture");
        _h.Monitor.Entries.ShouldContain(e => e.Message == "PEC capture ended: a sync moved the step count during it");
        pec.Read().Models.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_new_curve_is_played_where_it_was_captured_whatever_shift_the_last_one_had()
    {
        var pec = ConnectAndTrack(out _);
        pec.SetPhaseShift(40);

        Capture(pec);

        _h.Settings.GetSlot(1).Pec.PhaseShiftDegrees.ShouldBe(0);
    }

    // PHD2's distance is positive where it would pulse west, so the mount is behind: east. It is measured on the sky,
    // where the axis turns through more the nearer the pole.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData(0, 1.0)]
    [InlineData(60, 2.0)]
    public void A_PHD2_error_is_taken_as_east_of_where_the_axis_should_be_and_in_axis_seconds(double declination, double factor)
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, declination));
        });
        _ = session.Phd.Connect(new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdUnguided, 1);
        Thread.Sleep(1500);

        phd.Send("""{"Event":"GuideStep","RADistanceRaw":1.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        // One pixel of 2 seconds of arc.
        pec.Read().Capture.Samples[0].ErrorArcseconds.ShouldBe(-2 * factor, 0.02);
        pec.StopCapture();
    }

    // "Reverse PHD2's right ascension" turns the same error the other way.
    [Fact]
    [Trait("Category", "Slow")]
    public void Reversing_PHD2s_right_ascension_takes_its_error_as_west()
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        _h.Settings.UpdateSlot(1, s => s with { Pec = s.Pec with { ReversePhd = true } });
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, 0));
        });
        _ = session.Phd.Connect(new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdUnguided, 1);
        Thread.Sleep(1500);

        phd.Send("""{"Event":"GuideStep","RADistanceRaw":1.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        pec.Read().Capture.Samples[0].ErrorArcseconds.ShouldBe(2, 0.02);
        pec.StopCapture();
    }

    // Guiding, the star stays where it is because the mount was moved: a mount guided west to hold it would have been
    // east of where it should be by as much, which is an error below nothing.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_guided_capture_takes_what_the_mount_was_moved_west_off_the_error()
    {
        using var phd = new Phd2Tests.FakePhd();
        var pec = ConnectAndTrack(out var session);
        session.Command(layer =>
        {
            var there = session.Mount.State.Current.RaDec;
            layer.SlewToCoordinates(new EquatorialCoordinates((there.RightAscensionHours + 22) % 24, 0));
        });
        _ = session.Phd.Connect(new GS.Mounts.Abstractions.Settings.PhdSettings { Host = "127.0.0.1", Port = phd.Port });
        Wait(() => session.Phd.Read().Link == PhdLink.Connected, "PHD2");
        pec.StartCapture(PecSource.PhdGuided, 1);
        Thread.Sleep(700);

        // A second west at half the sidereal rate: 7.5 seconds of arc.
        var mount = session.Mount;
        session.Command(layer => layer.PulseGuide(GuideDirection.West, 1000, 0.5 * 15.041 / 3600));
        // The step comes once the whole pulse is in what the capture has gathered: the mount says the pulse is over, it
        // has been read since, and the engine has looked since that read. A step is placed between the positions
        // gathered either side of it, and one from before the pulse ended would give it only a part of the pulse.
        Wait(() => !mount.Layer.IsPulseGuiding, "the pulse to be over");
        var over = _h.Clock.GetTimestamp();
        Wait(() => mount.State.Current.SampleTicks > over, "a position of after the pulse");
        var looks = pec.Looks;
        Wait(() => pec.Looks >= looks + 2, "the capture to gather a position of after the pulse");
        phd.Send("""{"Event":"GuideStep","RADistanceRaw":0.0,"DECDistanceRaw":0.0}""");

        Wait(() => pec.Read().Capture.Samples.Count > 0, "the step to be taken");
        var capture = pec.Read().Capture;
        capture.Message.ShouldBeNull();
        capture.Samples[0].ErrorArcseconds.ShouldBe(-7.5, 1.0);
        pec.StopCapture();
    }

    private static void AutoHome(MountSession session)
    {
        var mount = session.Mount;
        var before = mount.Layer.AutoHomeOutcome;
        session.Command(layer => _ = layer.AutoHome());
        Wait(() => mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded } done
                                   && !ReferenceEquals(done, before), "the auto home to succeed", 60);
        // The outcome is given a moment before the motion is over, and tracking is refused until it is.
        Wait(() => mount.Layer.SlewState == SlewState.None, "the auto home's motion to end", 20);
    }
}
