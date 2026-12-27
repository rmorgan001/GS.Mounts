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
using System.Security.AccessControl;
using System.Security.Principal;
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

    private readonly List<SlotManager> _others = [];

    public void Dispose()
    {
        foreach (var slots in _others) slots.Dispose();
        _h.Dispose();
    }

    // With something of the services changed for the engine, if that is given.
    private PecEngine ConnectAndTrack(out MountSession session, SessionServices? services = null)
    {
        if (services is not null) _others.Add(new SlotManager(services));
        session = services is null ? _h.Session() : _others[^1][1];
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

    // The engine has looked at things as they are now, and has done whatever a look of them does: its looks come one at
    // a time, so the second to end from now began after now.
    private static void Looked(PecEngine pec, string what = "the engine to look")
    {
        var from = pec.Looks;
        Wait(() => pec.Looks >= from + 2, what);
    }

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

    // The worm's phase as the card gives it, and when the position it was worked out from was measured, by the mount's
    // clock. The card is read between two readings of the mount's position, and taken when both are the same one.
    internal static (double Phase, long Ticks) CardPhase(PecEngine pec, MountSession session)
    {
        var mount = session.Mount;
        (double Phase, long Ticks) found = default;
        Wait(() =>
        {
            var position = mount.State.Current;
            if (pec.Read().Phase is not { } phase || mount.State.Current.SampleTicks != position.SampleTicks)
                return false;
            found = (phase, position.SampleTicks);
            return true;
        }, "the card's phase of one position");
        return found;
    }

    // How far playback's phase is from the card's, in worm turns.
    private static double PlaybackFromCard(PecEngine pec)
    {
        var read = pec.Read();
        return Apart(read.Playback.Phase!.Value, read.Phase!.Value);
    }

    // Captures a worm turn of the Simulator's own error and returns the model's name.
    // The engine looks twice a second, and a computer busy enough to miss nearly half its looks in a worm turn leaves
    // too few samples for a curve: that says nothing of what these tests are about, and the turn is captured again.
    private static string Capture(PecEngine pec)
    {
        var capture = CaptureToItsEnd(pec);
        capture.Stage.ShouldBe(PecCaptureStage.Done, capture.Message);
        return capture.ModelName!;
    }

    // The same, to whatever end it comes with the samples it needs. Something can be held from when it has begun.
    private static PecCaptureState CaptureToItsEnd(PecEngine pec, Func<IDisposable>? held = null)
    {
        PecCaptureState capture;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);
            using (held?.Invoke())
                Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                    "a worm turn to be captured", 120);
            capture = pec.Read().Capture;
        } while (capture.Stage == PecCaptureStage.Failed && ++tries < 4
                 && capture.Message?.Contains("samples are needed", StringComparison.Ordinal) == true);
        return capture;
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
    public void A_resync_of_a_curve_whose_file_has_become_a_newer_one_writes_nothing()
    {
        var pec = ConnectAndTrack(out _);
        var name = Capture(pec);
        var folder = Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));
        const string newer = """{ "formatVersion": 2, "a": { "sine": [8] } }""";
        File.WriteAllText(Path.Combine(folder, name + ".json"), newer);

        var ended = Resync(pec);

        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldNotBeNull().ShouldContain(name + ".json");
        Directory.GetFiles(folder).Select(Path.GetFileName).ShouldBe([name + ".json"]);
        File.ReadAllText(Path.Combine(folder, name + ".json")).ShouldBe(newer);
        pec.Read().Models.Select(m => m.Name).ShouldBe([name]);
    }

    // Resyncs the chosen curve over a worm turn, as far as the writing of it. A busy computer may give the resync too
    // few samples or a poor fit: it then never comes to writing, and is made again.
    private static PecCaptureState Resync(PecEngine pec)
    {
        PecCaptureState ended;
        var tries = 0;
        do
        {
            pec.StartResync(PecSource.Simulator, 1);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                "the resync to end", 120);
            ended = pec.Read().Capture;
        } while (ended is { Stage: PecCaptureStage.Failed, Resync: not { Good: true } } && ++tries < 4);

        ended.Resync.ShouldNotBeNull(ended.Message).Good.ShouldBeTrue(ended.Message);
        return ended;
    }

    private string CurveFolder => Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));

    private string[] CurveFiles() => [.. Directory.GetFileSystemEntries(CurveFolder).Select(p => Path.GetFileName(p))];

    // As a backup program or this program's own copier reads it: Windows replaces no file that anything has open.
    private FileStream ReadShared(string name) => new(Path.Combine(CurveFolder, name + ".json"), FileMode.Open,
        FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_waits_for_a_curve_file_that_is_being_read_and_is_not_lost()
    {
        FileStream? reader = null;
        var waited = 0;
        var pec = ConnectAndTrack(out _, _h.Services with
        {
            PecWait = () =>
            {
                if (reader is null) return;
                waited++;
                reader.Dispose();
            }
        });
        var name = Capture(pec);

        using (reader = ReadShared(name))
        {
            var ended = Resync(pec);
            ended.Stage.ShouldBe(PecCaptureStage.Done, ended.Message);
        }

        waited.ShouldBeGreaterThan(0);
        CurveFiles().ShouldBe([name + ".json", name + " before resync.json"], ignoreOrder: true);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_resync_whose_curve_file_stays_open_elsewhere_ends_and_leaves_no_copies()
    {
        var pec = ConnectAndTrack(out _, _h.Services with { PecWait = () => { } });
        var name = Capture(pec);
        var before = File.ReadAllText(Path.Combine(CurveFolder, name + ".json"));

        using (ReadShared(name))
        {
            var ended = Resync(pec);

            ended.Stage.ShouldBe(PecCaptureStage.Failed);
            ended.Message.ShouldNotBeNull().ShouldContain(name + ".json");
            ended.Message.ShouldContain("another program");
            pec.IsCapturing.ShouldBeFalse(); // so no later look can write another
            CurveFiles().ShouldBe([name + ".json"]);
        }

        File.ReadAllText(Path.Combine(CurveFolder, name + ".json")).ShouldBe(before);
        pec.Read().Models.Select(m => m.Name).ShouldBe([name]);
        // Let go of, it can be made again.
        Resync(pec).Stage.ShouldBe(PecCaptureStage.Done);
        CurveFiles().ShouldBe([name + ".json", name + " before resync.json"], ignoreOrder: true);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_whose_curve_may_not_be_written_ends()
    {
        var pec = ConnectAndTrack(out _);
        var folder = Directory.CreateDirectory(CurveFolder);
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles,
            AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(refused);
        folder.SetAccessControl(access);
        try
        {
            var ended = CaptureToItsEnd(pec);

            ended.Stage.ShouldBe(PecCaptureStage.Failed);
            ended.Message.ShouldNotBeNull().ShouldContain("could not be written");
            pec.IsCapturing.ShouldBeFalse();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            folder.SetAccessControl(access);
        }
        CurveFiles().ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_capture_whose_choice_of_curve_cannot_be_saved_ends_and_keeps_one_curve()
    {
        var pec = ConnectAndTrack(out _);

        // Held once it has begun, as beginning saves the settings too.
        var ended = CaptureToItsEnd(pec,
            () => new FileStream(_h.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read));

        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldNotBeNull().ShouldContain("settings.json");
        pec.IsCapturing.ShouldBeFalse();
        CurveFiles().ShouldHaveSingleItem();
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
        // Five turns, so that it is nowhere near ending by itself when it is stopped.
        pec.StartCapture(PecSource.Simulator, 5);
        // Stopped once it has got somewhere, however late the engine's looks come.
        Wait(() => pec.Read().Capture is { Samples.Count: >= 3, CyclesDone: > 0.02 },
            "the capture to gather something");
        var got = pec.Read().Capture;
        pec.StopCapture();

        var said = _h.Monitor.Entries.Select(e => e.Message).ToList();
        var summary = said
            .Select(m => Regex.Match(m, @"^PEC capture summary: Stopped; (\d+) samples, ([\d.]+) of 5 turns, \d+ s$"))
            .SingleOrDefault(m => m.Success);
        summary.ShouldNotBeNull(string.Join(Environment.NewLine, said));
        // No less than it had got to when it was last read, which was somewhere.
        int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(got.Samples.Count);
        double.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(got.CyclesDone - 0.01);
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
        var mount = session.Mount;
        // Nothing runs: nothing is recorded, though the engine has looked at the mount tracking, which is when it would
        // have been.
        mount.State.Current.Tracking.ShouldBeTrue();
        Looked(pec);
        pec.Read().Trace.ShouldBeEmpty();

        Capture(pec);
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running && pec.Read().Trace.Count > 3, "playback to be recorded");

        // Tracking stops: what was drawn stays as it was, and is no longer added to.
        session.Command(layer => layer.Tracking = false);
        Wait(() => !mount.State.Current.Tracking, "the mount to say that tracking has stopped");
        // A look may be under way as tracking stops, and adds what it saw before. The second look to end from now began
        // with the mount no longer tracking, so what is drawn after it is all there is to be: looks made after that,
        // however late they come, leave it as it is. A line still added to would be longer for each of them.
        Looked(pec);
        var held = pec.Read().Trace;
        Looked(pec);
        pec.Read().Trace.Count.ShouldBe(held.Count, "the line was still added to with tracking stopped");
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
        var pec = ConnectAndTrack(out var session);
        // Not asked to watch, the engine has looked at the mount tracking and drawn nothing.
        session.Mount.State.Current.Tracking.ShouldBeTrue();
        Looked(pec);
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
        // The capture is gathering by the time the step comes: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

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
        // The capture is gathering by the time the step comes: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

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
        // The capture has gathered a position of before the pulse: the engine has looked since it began.
        Looked(pec, "the capture to be under way");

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
