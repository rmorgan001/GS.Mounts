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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pec;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A step count that changes with no write of it through the server, as when the controller loses its power and the
/// link gets over it by itself: the count no longer runs on from what it was, and what it counts from is renewed as for
/// a ReSync (the reviews of 2026-12-25, Medium 3).
/// </summary>
public sealed class PecStepCountJumpTests : IDisposable
{
    private const int SkyWatcher = 6;
    private const string Old = "run:old";
    // Some 20 degrees of the fake mount's axis: far beyond what a read may be out by.
    private const long Far = 500_000;
    // Half of a sync of two degrees.
    private const long Near = 25_000;

    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _fake = new();
    private readonly SlotManager _slots;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public PecStepCountJumpTests() =>
        _slots = new SlotManager(_h.Services with
        {
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_fake)]
        });

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private PecSettings Pec(int slot) => _h.Settings.GetSlot(slot).Pec;

    private int Said(string start) =>
        _h.Monitor.Entries.Count(e => e.Message.StartsWith(start, StringComparison.Ordinal));

    // Looks now and then: the engine's own timer shares the lock that reading its state takes.
    private static void Wait(Func<bool> condition, string what, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // The Sky-Watcher's slot, its step count counting from an earlier run, with a curve made in that run chosen.
    private void Kept(bool pecTab, bool atPark)
    {
        _h.Settings.Save(SessionHarness.Simulated(SkyWatcher) with
        {
            DriverId = "SkyWatcher", ShowPecTab = pecTab,
            Park = new ParkSettings { AtPark = atPark },
            Pec = new PecSettings { Model = "kept", Lineage = Old, StepOffset = 1234 }
        });
        var folder = Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(SkyWatcher));
        Directory.CreateDirectory(folder);
        var curve = JsonSerializer.Deserialize<PecModel>(PecReviewTests.Curve("kept"), Json)! with { Lineage = Old };
        File.WriteAllText(Path.Combine(folder, "kept.json"), JsonSerializer.Serialize(curve, Json));
    }

    // The controller's counter of axis 1 is somewhere else, and nothing was written through the server.
    private void CounterStartsAgain() => _fake.Axis1.Position += Far;

    [Fact]
    public void A_step_count_that_starts_again_under_a_connection_puts_its_curves_out_of_step_and_stops_playback()
    {
        Kept(pecTab: true, atPark: true);
        var session = _slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        var pec = session.Pec;
        Wait(() => pec.Read().Available && pec.Read().Phase is not null, "the engine to see the mount");
        // Parked since the run the curve was made in: in step, and played without a question.
        pec.Read().OutOfSync.ShouldBeFalse();
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running, "playback to run");

        CounterStartsAgain();

        Wait(() => Pec(SkyWatcher).Lineage != Old, "a new lineage");
        var renewed = Pec(SkyWatcher).Lineage;
        renewed.ShouldStartWith("run:");
        Pec(SkyWatcher).StepOffset.ShouldBe(0);
        Wait(() => !pec.IsPlaying, "playback to stop");
        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        pec.Read().OutOfSyncWhy.ShouldBe(PecOutOfStep.Jumped);
        Said("PEC playback stopped: the step count jumped from under the curve playing").ShouldBe(1);
        // Said once the lineage is saved, a moment after it can be read.
        Wait(() => Said("PEC: the mount's position jumped with no write of the step count by the server") > 0,
            "the session to say why");
        Said("PEC: the mount's position jumped").ShouldBe(1);
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true));

        // Parked connections after it go on from the count that started again, and not from the curve's.
        session.Disconnect(1);
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        Wait(() => pec.Read().Available, "the engine to see the mount again");
        Pec(SkyWatcher).Lineage.ShouldBe(renewed);
        pec.Read().OutOfSync.ShouldBeTrue();
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true));
    }

    [Fact]
    public void A_step_count_that_starts_again_renews_the_lineage_with_the_PEC_tab_off()
    {
        Kept(pecTab: false, atPark: true);
        var session = _slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        Pec(SkyWatcher).Lineage.ShouldBe(Old);

        CounterStartsAgain();

        Wait(() => Pec(SkyWatcher).Lineage != Old, "a new lineage");
        Pec(SkyWatcher).Lineage.ShouldStartWith("run:");
        Pec(SkyWatcher).StepOffset.ShouldBe(0);
    }

    // The server's own writes of the count are not jumps: a sync adds its size to the offset, and what the count counts
    // from stays.
    [Fact]
    public void A_sync_still_adds_its_size_to_the_step_offset_and_renews_nothing()
    {
        Kept(pecTab: true, atPark: false);
        var session = _slots[SkyWatcher];
        session.Connect(1);
        var mount = session.Mount;
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        // A sync to coordinates needs tracking.
        session.Command(layer => layer.Tracking = true);
        // Not parked, the connection began a lineage of its own. An offset from earlier syncs, to be added to.
        _h.Settings.UpdateSlot(SkyWatcher, s => s with { Pec = s.Pec with { StepOffset = 1234 } });
        var before = Pec(SkyWatcher);
        before.Lineage.ShouldNotBe(Old);

        // Two degrees, some 50,000 steps: four times what a read may be out by before it is a jump.
        long steps = 0;
        session.Command(layer =>
        {
            var there = mount.State.Current;
            steps = there.Axis1.Steps;
            layer.SyncToCoordinates(there.RaDec with
            {
                RightAscensionHours = (there.RaDec.RightAscensionHours + 2.0 / 15) % 24
            });
        });

        // A good position from the far side of the sync has been taken: whether the sync was a jump is settled by then,
        // and a jump is told of before the position that shows it is given out. Tracking takes four minutes over as
        // many steps as the half of the sync that tells the two sides apart.
        Wait(() => mount.State.Current is { Quality: PositionQuality.Good } now
                   && Math.Abs(now.Axis1.Steps - steps) > Near, "a good position of after the sync");
        Wait(() => session.StepCountSaved, "the sync to be counted");

        var after = Pec(SkyWatcher);
        after.Lineage.ShouldBe(before.Lineage);
        // Added to, and not begun again: begun again it would be nothing.
        Math.Abs(after.StepOffset - before.StepOffset).ShouldBeGreaterThan(Near);
        Said("PEC: the mount's position jumped").ShouldBe(0);
    }

    // ---- The Simulator, its own source of errors, loses its power: its counters read nothing where they are ------

    private PecEngine SimulatorTracking(out MountSession session)
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
        session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        // The engine has looked at the connection and learned the worm: a capture begun sooner would be ended by that
        // look.
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // The count's jump of a quarter turn of the axis is hundreds of worm turns: it once passed for the turns wanted.
    [Fact]
    public void A_step_count_that_starts_again_during_a_capture_ends_it_without_a_curve()
    {
        var pec = SimulatorTracking(out _);
        var lineage = Pec(1).Lineage;
        // Five worm turns, two and a half minutes: the capture is nowhere near its end when the power goes.
        pec.StartCapture(PecSource.Simulator, 5);
        Wait(() => pec.Read().Capture.Samples.Count > 0, "the capture to gather");

        _h.Simulator.Controller(1).LosePower();

        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed, "the capture to end");
        var ended = pec.Read().Capture;
        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldBe("The step count jumped during the capture");
        pec.Read().Models.ShouldBeEmpty();
        Wait(() => Pec(1).Lineage != lineage, "a new lineage");
    }

    // A curve made during a connection is in step for the rest of it, whatever the lineage: not after such a jump.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_curve_made_this_connection_is_out_of_step_once_the_step_count_starts_again()
    {
        var pec = SimulatorTracking(out _);
        PecCaptureState capture;
        var tries = 0;
        // A computer busy enough to miss nearly half the engine's looks in a worm turn leaves too few samples for a
        // curve: that says nothing of what this test is about, and the turn is captured again.
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                "a worm turn to be captured", 120);
            capture = pec.Read().Capture;
        } while (capture.Stage == PecCaptureStage.Failed && ++tries < 4
                 && capture.Message?.Contains("samples are needed", StringComparison.Ordinal) == true);
        capture.Stage.ShouldBe(PecCaptureStage.Done, capture.Message);
        pec.Read().Selected!.Name.ShouldBe(capture.ModelName);
        pec.Read().OutOfSync.ShouldBeFalse();

        _h.Simulator.Controller(1).LosePower();

        Wait(() => pec.Read().OutOfSync, "the curve to be out of step");
        pec.Read().Selected!.Name.ShouldBe(capture.ModelName);
        // The jump is why, and not that the Simulator was not parked when it connected: the curve was made since.
        pec.Read().OutOfSyncWhy.ShouldBe(PecOutOfStep.Jumped);
    }
}
