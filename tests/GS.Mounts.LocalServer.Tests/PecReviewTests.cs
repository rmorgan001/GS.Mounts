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
using GS.Mounts.Core.Pec;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the review of PEC of 2026-12-22 found.</summary>
public sealed class PecReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public PecReviewTests() => _h.Configure(1, s => s with
    {
        ShowPecTab = true,
        DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
    });

    public void Dispose() => _h.Dispose();

    private PecEngine ConnectAndTrack(out MountSession session)
    {
        session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    private static void Wait(Func<bool> condition, string what, int seconds = 30)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException($"Waited for {what}");
            Thread.Sleep(100);
        }
    }

    // Every look the engine had begun by now has wholly finished, and one begun after now as well: whatever a look
    // decided before now has been done, a start of playback made outside its lock included. The engine counts its
    // looks as finished in the order they came, never one ahead of an earlier look that is still at work.
    private static void LooksFinished(PecEngine pec)
    {
        var from = pec.Looks;
        Wait(() => pec.LooksFinished >= from + 2, "the engine's looks to finish");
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

    // A curve of one harmonic, taken in as a file, so that no capture has to be waited for.
    internal static string Curve(string name) => JsonSerializer.Serialize(new PecModel
    {
        Name = name, CreatedUtc = DateTime.UtcNow, Source = "test", WormPeriodSeconds = 30, StepsPerWormCycle = 0,
        A = [8], B = [0], Cycles = 1
    }, Json);

    private static string Playing(PecEngine pec)
    {
        var name = pec.Import(Curve("first"), "first.json");
        pec.Select(name);
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Running, "playback to run");
        return name;
    }

    // The worm ring greys on this: agreeing to play such a curve does not put it in step.
    [Fact]
    public void A_curve_played_though_out_of_step_is_still_said_to_be_out_of_step()
    {
        var pec = ConnectAndTrack(out _);

        Playing(pec);

        pec.Read().OutOfSync.ShouldBeTrue();
        pec.Read().HomeWouldSync.ShouldBeFalse("an auto home is not offered while a curve plays");
    }

    // 1: Reset to defaults, or anything else that saves the settings, reaches the curve that is playing.
    [Fact]
    public void A_saved_gain_reaches_the_curve_that_is_playing()
    {
        var pec = ConnectAndTrack(out _);
        Playing(pec);
        Wait(() => Math.Abs(pec.Read().Playback.CorrectionArcsecondsPerSecond) > 0.1, "a correction to be made");

        _h.Settings.UpdateSlot(1, s => s with { Pec = s.Pec with { Gain = 0 } });

        Wait(() => pec.Read().Playback.CorrectionArcsecondsPerSecond == 0, "the saved gain to be taken up");
    }

    // 2: another curve chosen while one plays is checked as it would be before playing.
    [Fact]
    public void Choosing_a_curve_that_is_out_of_step_during_playback_stops_it()
    {
        var pec = ConnectAndTrack(out _);
        Playing(pec);
        var other = pec.Import(Curve("second"), "second.json");

        pec.Select(other);

        Wait(() => !pec.Read().Playback.Running, "playback to stop");
        pec.Read().Selected!.Name.ShouldBe(other);
    }

    // 4: the tab switched off ends a capture as well.
    [Fact]
    public void Turning_the_PEC_tab_off_ends_a_capture()
    {
        var pec = ConnectAndTrack(out var session);
        pec.StartCapture(PecSource.Simulator, 1, tonight: true);
        Wait(() => pec.IsCapturing, "the capture to start");

        _h.Settings.UpdateSlot(1, s => s with { ShowPecTab = false });
        session.ApplySettings();

        Wait(() => !pec.IsCapturing, "the capture to end");
        pec.Read().Capture.Stage.ShouldBe(PecCaptureStage.Failed);
    }

    // The save may be made under the engine's own lock, which a thread that holds the mount's commands waits for.
    [Fact]
    public async Task Turning_the_PEC_tab_off_stops_the_curve_without_the_save_waiting_for_the_mounts_commands()
    {
        var pec = ConnectAndTrack(out var session);
        Playing(pec);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // Raised with the mount's commands held, and before anything is asked of the mount.
        session.Mount.Layer.ParkingAtNamed += (_, _) =>
        {
            held.Set();
            release.Wait();
        };
        var parking = Task.Run(() => session.Command(layer => layer.ParkAt(new(90, 60), "Here")));
        try
        {
            held.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();

            var saving = Task.Run(() => _h.Settings.UpdateSlot(1, s => s with { ShowPecTab = false }));

            // Only a save that waits for the commands is still at it then.
            await saving.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            release.Set();
        }
        await parking.WaitAsync(TimeSpan.FromSeconds(60));
        Wait(() => !pec.IsPlaying, "the curve to stop");
    }

    // The switch-off comes a moment after the save, and the tab may be on again by then.
    [Fact]
    public void A_curve_goes_on_playing_when_the_tab_is_on_again_before_the_switch_off_is_acted_on()
    {
        var pec = ConnectAndTrack(out _);
        Playing(pec);

        pec.EndWithTabOff();

        pec.IsPlaying.ShouldBeTrue();
    }

    // 8: a capture that is refused changes nothing.
    [Fact]
    public void A_refused_capture_leaves_playback_running()
    {
        var pec = ConnectAndTrack(out _);
        Playing(pec);

        Should.Throw<InvalidOperationException>(() => pec.StartCapture(PecSource.PhdUnguided, 1));

        pec.Read().Playback.Running.ShouldBeTrue();
    }

    // 3: a curve that explains little of what was measured is kept, not played by itself.
    [Fact]
    [Trait("Category", "Slow")]
    public void Tonights_curve_that_explains_little_is_kept_but_not_played()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 0.02 }
        });
        var pec = ConnectAndTrack(out _);

        // The engine looks twice a second, and a computer busy enough to miss nearly half its looks in a worm turn
        // leaves too few samples for a curve: that says nothing of what is tested here, and the turn is captured again.
        PecPanelState after;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1, tonight: true);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed,
                "the capture to end", 120);
            after = pec.Read();
        } while (after.Capture.Stage == PecCaptureStage.Failed && ++tries < 4
                 && after.Capture.Message?.Contains("samples are needed", StringComparison.Ordinal) == true);

        after.Capture.Stage.ShouldBe(PecCaptureStage.Done, after.Capture.Message);
        after.Models.Count.ShouldBe(1);
        // Nearly all noise, so poor as a rule. A loaded computer's late readings can pass for a curve, so the rule is
        // checked whichever way this one came out.
        if (after.Selected!.Explained < PecResyncResult.LeastExplained)
        {
            // The look that ended the capture said so as it decided not to ask for the curve to be played: the message
            // is the decision. A start asked for after all is made once that look has let go of the engine, so the
            // look is waited for until it has wholly finished, and nothing has started.
            after.Capture.Message.ShouldNotBeNull().ShouldContain("not played");
            LooksFinished(pec);
            pec.Read().Playback.Running.ShouldBeFalse();
            _h.Monitor.Entries.ShouldNotContain(e => e.Message.StartsWith("PEC playback started"));
        }
        else
        {
            // Started by the look that ended the capture, once it has let go of the engine.
            after.Capture.Message.ShouldBeNull();
            Wait(() => pec.Read().Playback.Running, "tonight's curve to be played");
        }
    }

    [Fact]
    public void How_much_a_curve_explains_is_its_share_of_what_was_measured()
    {
        new PecModel { A = [2], B = [0], ResidualRmsArcseconds = Math.Sqrt(2) }.Explained.ShouldBe(0.5, 1e-9);
        new PecModel { A = [8], B = [0], ResidualRmsArcseconds = 0 }.Explained.ShouldBe(1, 1e-9);
        new PecModel().Explained.ShouldBe(0);
    }

    // 9: a steady drift is not periodic error, and there is a figure to hold the live one against.
    [Fact]
    public void A_steady_drift_does_not_count_in_the_live_figure()
    {
        PecSample[] drifting = [.. Enumerable.Range(0, 100).Select(i => new PecSample(i * 0.5, 0, 3 + 0.2 * i))];

        PecDrawing.Rms(drifting).ShouldBe(0, 1e-9);
        PecDrawing.Rms([new(0, 0, 1), new(1, 0, -1), new(2, 0, -1), new(3, 0, 1)]).ShouldBe(1, 1e-9);
    }

    // The review of 2026-12-24: a curve with no steps of its own (every EQMOD or PEMPro file) is given the worm's when
    // it is played. Renamed while playing, it was put back without them, and played from a clock from then on.
    [Fact]
    public void Renaming_the_curve_that_is_playing_leaves_it_at_the_worms_phase()
    {
        var pec = ConnectAndTrack(out var session);
        var name = Playing(pec);
        Wait(() => pec.Read().Playback.Phase is not null, "playback's first look");
        Wait(() => Apart(pec) < 0.02, "playback to be at the worm's phase before the rename");

        pec.Rename(name, "renamed");

        pec.Read().Selected!.Name.ShouldBe("renamed");
        pec.Read().Playback.Running.ShouldBeTrue();
        // A clock goes round as fast as the worm, and one that started near the top of a worm turn would pass for the
        // worm. So, once playback is seen at the worm's phase, the worm is stood still for a tenth of its turn and
        // more, which a clock goes on through: playback that is at the worm's phase after that as well was never on a
        // clock. Stood still for most of a turn, a clock would be nearly back where the worm is, so a computer that
        // took that long over it stands the worm still again.
        var tries = 0;
        bool told;
        do
        {
            // Playback has looked with the curve as the rename left it. Its phase is looked at more than once, as it
            // and the worm's are read a moment apart on a busy computer.
            PlaybackLooked(pec);
            Wait(() => Apart(pec) < 0.02, "playback to be at the worm's phase after the rename");
            var from = _h.Clock.GetTimestamp();
            session.Command(layer => layer.Tracking = false);
            var stopped = _h.Clock.GetTimestamp();
            Wait(() => _h.Clock.GetElapsedTime(stopped).TotalSeconds >= 3, "the worm to stand still for three seconds");
            session.Command(layer => layer.Tracking = true);
            told = _h.Clock.GetElapsedTime(from).TotalSeconds < 27;
        } while (!told && ++tries < 4);
        told.ShouldBeTrue("this computer never stood the worm still for less than most of a turn");
        PlaybackLooked(pec);
        Wait(() => Apart(pec) < 0.02, "playback to be at the worm's phase after the worm stood still");
    }

    // The review of 2026-12-25: file names ignore case here, so the curve under its new name was written over the old
    // file, and erasing the old name then erased it. The curve stayed in memory and was gone at the next start.
    [Fact]
    public void Renaming_a_curve_to_the_same_name_in_another_case_keeps_its_file()
    {
        var pec = ConnectAndTrack(out _);
        var name = Playing(pec);
        name.ShouldBe("first");
        var folder = Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));

        pec.Rename(name, "First");

        pec.Read().Models.Select(m => m.Name).ShouldBe(["First"]);
        pec.Read().Selected!.Name.ShouldBe("First");
        _h.Settings.GetSlot(1).Pec.Model.ShouldBe("First");
        pec.Read().Playback.Running.ShouldBeTrue();
        // One file, under the new name as it was typed, and nothing left beside it.
        Directory.GetFiles(folder).Select(Path.GetFileName).ShouldBe(["First.json"]);
        JsonSerializer.Deserialize<PecModel>(File.ReadAllText(Path.Combine(folder, "First.json")), Json)!
            .Name.ShouldBe("First");

        // As at the next start of the server: the folder is read afresh.
        using var restarted = new SlotManager(_h.Services);
        var read = restarted[1].Pec.Read();
        read.Models.Select(m => m.Name).ShouldBe(["First"]);
        read.Selected!.Name.ShouldBe("First");
        JsonSerializer.Deserialize<PecModel>(restarted[1].Pec.Export("First", pemPro: false).Contents, Json)!
            .A.ShouldBe([8]);
    }

    [Fact]
    public void A_curve_that_cannot_be_deleted_goes_on_playing()
    {
        var pec = ConnectAndTrack(out _);
        var name = Playing(pec);
        var folder = Path.Combine(_h.Services.PecFolder!, Infrastructure.Logging.LogFiles.FolderOf(1));

        using (new FileStream(Path.Combine(folder, name + ".json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Should.Throw<InvalidOperationException>(() => pec.Delete(name));

        pec.IsPlaying.ShouldBeTrue();
        pec.Read().Models.Select(m => m.Name).ShouldBe([name]);
    }

    // How far playback's phase is from the worm's, in turns, the shorter way round.
    private static double Apart(PecEngine pec)
    {
        var read = pec.Read();
        var apart = Math.Abs(read.Playback.Phase!.Value - read.Phase!.Value);
        return Math.Min(apart, 1 - apart);
    }

    [Fact]
    public void The_card_asks_before_putting_the_settings_back_and_shows_the_figure_from_before()
    {
        var card = Source("GS.Mounts.WebUI", "Pages", "PecCard.razor");

        card.ShouldContain("Question=\"@Text[\"ConfirmPecDefaults\"]\"");
        card.ShouldContain("pec.BeforeRmsArcseconds");
        // An imported curve has a question of its own, asked where the questions of a curve out of step are all made.
        card.ShouldContain("PecOutOfStepText.Question(Text, pec.OutOfSyncWhy, model.Name)");
        Source("GS.Mounts.WebUI", "Pages", "PecOutOfStepText.cs")
            .ShouldContain("text[\"PecImportedQuestion\", curve]");
    }

    [Fact]
    public void Its_messages_point_at_places_that_are_there()
    {
        var engine = Source("GS.Mounts.LocalServer", "Sessions", "PecEngine.cs");

        engine.ShouldNotContain("Charts tab");
        engine.ShouldContain("on the Plots tab");
        engine.ShouldContain("on the back of the PEC card");
        Source("GS.Mounts.Localization", "Strings.resx").ShouldContain("counted in steps from it");
    }

    private static string Source(params string[] path)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine([root, "src", .. path]));
    }
}
