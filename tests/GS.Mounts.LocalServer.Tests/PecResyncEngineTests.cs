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
    private static void Wait(Func<bool> condition, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // Captures a worm turn of the Simulator's own error and returns the model's name.
    private static string Capture(PecEngine pec)
    {
        pec.StartCapture(PecSource.Simulator, 1);
        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
            "a worm turn to be captured", 60);
        var capture = pec.Read().Capture;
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
        Quiet(pec);
        var after = pec.Read();
        after.OutOfSync.ShouldBeFalse();
        // Put back to within a few degrees of where it was made.
        double left = Math.Abs(after.Selected!.ZeroPhaseSteps - original.ZeroPhaseSteps);
        left.ShouldBeLessThan(original.StepsPerWormCycle * 0.03);
        after.Selected.Lineage.ShouldBe(_h.Settings.GetSlot(1).Pec.Lineage);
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
        Thread.Sleep(1500);
        var held = pec.Read().Trace;
        held.Count.ShouldBeGreaterThan(3);
        Thread.Sleep(1500);
        pec.Read().Trace.Count.ShouldBe(held.Count);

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

    private static void AutoHome(MountSession session)
    {
        var mount = session.Mount;
        var before = mount.Layer.AutoHomeOutcome;
        session.Command(layer => _ = layer.AutoHome());
        Wait(() => mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded } done
                                   && !ReferenceEquals(done, before), "the auto home to succeed", 60);
    }
}
