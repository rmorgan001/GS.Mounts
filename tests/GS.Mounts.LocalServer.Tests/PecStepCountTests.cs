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
/// Where the curve sits along the worm: what the mount's step count counts from, what a sync, a ReSync, an auto
/// home or an import does to that, and putting a curve back in step.
/// </summary>
public sealed class PecStepCountTests : PecEngineTestBase
{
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

    // The same of playback, which looks by itself. Its phase moves with the worm at every look while the mount tracks,
    // and its looks come one at a time: the second change from now is of a look that began after now.
    private static void PlaybackLooked(PecEngine pec)
    {
        for (var looks = 0; looks < 2; looks++)
        {
            var seen = pec.Read().Playback.Phase;
            Wait(() => pec.Read().Playback.Phase != seen, "a look of playback's");
        }
    }

    // How far playback's phase is from the card's, in worm turns.
    private static double PlaybackFromCard(PecEngine pec)
    {
        var read = pec.Read();
        return Apart(read.Playback.Phase!.Value, read.Phase!.Value);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_sync_leaves_the_worm_where_it_is()
    {
        var pec = ConnectAndTrack(out var session);
        // What playback corrects by is read, not only what the card draws.
        pec.Select(pec.Import(PecReviewTests.Curve("first"), "first.json"));
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Phase is not null, "playback's first look");
        Wait(() => PlaybackFromCard(pec) < 0.02, "playback to be at the worm's phase before the sync");
        var before = CardPhase(pec, session);

        SyncAlong(session, 0.4);
        var synced = _h.Clock.GetTimestamp();
        Wait(() => _h.Settings.GetSlot(1).Pec.StepOffset != 0, "the sync to be counted");
        // Both have seen the sync: the mount has been read since it, and playback has looked since that read and since
        // the offset was saved.
        var mount = session.Mount;
        Wait(() => session.StepCountSaved && mount.State.Current.SampleTicks > synced, "a position of after the sync");
        PlaybackLooked(pec);

        // The worm turns once in 30 seconds. Where it has got to is worked out from when the two positions were
        // measured, so it is known however long this computer took over the sync, and a phase that the sync had moved
        // is 0.4 of a turn from it. A fifth of a turn is allowed for the moment the worm stands still in a sync and for
        // what the curve playing, of 8 seconds of arc, puts it ahead or behind by.
        var after = CardPhase(pec, session);
        var turned = _h.Clock.GetElapsedTime(before.Ticks, after.Ticks).TotalSeconds / 30;
        Apart(after.Phase, WormPhaseTracker.Wrap(before.Phase + turned)).ShouldBeLessThan(0.2);
        // Playback's own phase has no time to it: it is held against the card's, which was shown to be the worm's. The
        // two are read a moment apart on a busy computer, so they are looked at more than once, and a phase the sync
        // had moved would never come within a fiftieth of a turn.
        Wait(() => PlaybackFromCard(pec) < 0.02, "playback to be at the worm's phase after the sync");
        pec.Read().Playback.Running.ShouldBeTrue();
        pec.SetPlayback(false);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_sync_during_a_capture_ends_it()
    {
        // The slot's saves go through a door, by which the engine is kept from looking while the sync is made.
        using var slots = new SlotManager(_h.Services with { Settings = HeldSettings.Over(_h.Settings, out var door) });
        var session = slots[1];
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var mount = session.Mount;
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        pec.StartCapture(PecSource.Simulator, 1);

        // A sync stops tracking for a moment, and a look of the engine's that fell in that moment would end the capture
        // for that and not for the sync. However long this computer takes over the sync, the engine does not look until
        // it is over and the mount is seen to track again: the limit is only so that nothing waits for ever.
        Task held;
        try
        {
            held = door.HoldEngine(pec, 1, TimeSpan.FromSeconds(60));
            SyncAlong(session, 0.4);
            Wait(() => mount.State.Current is { Tracking: true, Slew: SlewState.None },
                "the mount to be seen tracking after the sync");
        }
        finally
        {
            door.Release();
        }
        Wait(() => held.IsCompleted, "the engine to be let go");
        held.IsCompletedSuccessfully.ShouldBeTrue(held.Exception?.ToString());

        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
            "the capture to end", 60);
        var ended = pec.Read().Capture;
        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        // Ended by the sync, and not by anything else that ends a capture.
        ended.Message.ShouldBe("A sync moved the step count during the capture");
        _h.Monitor.Entries.ShouldContain(e => e.Message == "PEC capture ended: a sync moved the step count during it");
        pec.Read().Models.ShouldBeEmpty();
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
