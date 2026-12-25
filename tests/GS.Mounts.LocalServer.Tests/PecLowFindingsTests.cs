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
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Pec;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The settings, with a slot's saves made to wait when a test says so: a save is then seen late, as on a busy disk.</summary>
public class HeldSettings : DispatchProxy
{
    private ISettingsService _real = null!;
    private readonly ManualResetEventSlim _free = new(true);
    private TimeSpan _longest;

    /// <summary>The settings, behind a door.</summary>
    public static ISettingsService Over(ISettingsService real, out HeldSettings door)
    {
        var made = Create<ISettingsService, HeldSettings>();
        door = (HeldSettings)(object)made;
        door._real = real;
        return made;
    }

    /// <summary>Saves of a slot wait from now, for this long at most, or until <see cref="Release"/>.</summary>
    public void Hold(TimeSpan longest)
    {
        _longest = longest;
        _free.Reset();
    }

    /// <summary>Saves go through again.</summary>
    public void Release() => _free.Set();

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(ISettingsService.UpdateSlot)) _free.Wait(_longest);
        try
        {
            return targetMethod.Invoke(_real, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }
}

/// <summary>The low findings of the review of the fixes, 2026-12-24: what plays unasked, and a sync under PEC.</summary>
public sealed class PecLowFindingsTests : IDisposable
{
    private const int SkyWatcher = 6;
    private const string Old = "run:old";

    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;
    private readonly HeldSettings _door;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public PecLowFindingsTests()
    {
        _h.Configure(1, s => s with
        {
            ShowPecTab = true,
            DriverSettings = new JsonObject { ["wormPeriodSeconds"] = 30, ["periodicErrorArcseconds"] = 10 }
        });
        _slots = new SlotManager(_h.Services with
        {
            Settings = HeldSettings.Over(_h.Settings, out _door),
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(new FakeSkyWatcher())]
        });
    }

    public void Dispose()
    {
        _door.Release();
        _slots.Dispose();
        _h.Dispose();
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

    private int Said(string start) => _h.Monitor.Entries.Count(e => e.Message.StartsWith(start, StringComparison.Ordinal));

    // ---- A mount that connects parked, with curves from the run its step count still counts from ----------------

    private static PecModel Curve(string name) =>
        JsonSerializer.Deserialize<PecModel>(PecReviewTests.Curve(name), Json)! with { Lineage = Old };

    private void Parked(bool playOnConnect, params PecModel[] curves)
    {
        _h.Settings.Save(SessionHarness.Simulated(SkyWatcher) with
        {
            DriverId = "SkyWatcher", ShowPecTab = true,
            Park = new ParkSettings { AtPark = true },
            Pec = new PecSettings { Model = curves[0].Name, Lineage = Old, PlayOnConnect = playOnConnect }
        });
        var folder = Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(SkyWatcher));
        Directory.CreateDirectory(folder);
        foreach (var curve in curves)
            File.WriteAllText(Path.Combine(folder, curve.Name + ".json"), JsonSerializer.Serialize(curve, Json));
    }

    private PecEngine ConnectParked()
    {
        var session = _slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    [Fact]
    public void Play_on_connect_starts_a_good_curve_at_a_parked_connection()
    {
        Parked(playOnConnect: true, Curve("kept"));

        var pec = ConnectParked();

        Wait(() => pec.Read().Playback.Running, "playback to start by itself");
    }

    // P1: the rule held only for the moment after the capture; the curve stays chosen, and the next connection played it.
    [Fact]
    public void Play_on_connect_does_not_start_a_curve_that_explains_little_of_what_was_measured()
    {
        var poor = Curve("kept") with { ResidualRmsArcseconds = 20 };
        poor.Explained.ShouldBeLessThan(PecResyncResult.LeastExplained);
        Parked(playOnConnect: true, poor);

        var pec = ConnectParked();

        Wait(() => Said("PEC playback not started on connecting: kept explains only") == 1, "playback to be held back");
        Thread.Sleep(1200);
        pec.Read().Playback.Running.ShouldBeFalse();
        Said("PEC playback started").ShouldBe(0);

        // The owner may still play it.
        pec.Status().Ready.ShouldBeTrue();
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running, "playback to run when asked for");
        pec.SetPlayback(false);
    }

    // P2: the engine lives on when its tab is switched off, and went on starting playback at each connection.
    [Fact]
    public void Play_on_connect_starts_nothing_with_the_PEC_tab_off()
    {
        Parked(playOnConnect: true, Curve("kept"));
        var pec = ConnectParked();
        Wait(() => pec.Read().Playback.Running, "playback to start by itself");
        var session = _slots[SkyWatcher];
        session.Disconnect(1);

        _h.Settings.UpdateSlot(SkyWatcher, s => s with { ShowPecTab = false });
        session.ApplySettings();
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();

        // The look that takes the connection says that it starts nothing, in the same breath as it decides to.
        Wait(() => Said("PEC playback not started on connecting: the PEC tab is off") == 1,
            "playback to be passed over");
        pec.Read().Playback.Running.ShouldBeFalse();
        Said("PEC playback started").ShouldBe(1);
    }

    // P6: a curve chosen while another plays is taken up if it can be played, and stops playback if it was made for
    // another worm.
    [Fact]
    public void A_curve_chosen_during_playback_is_taken_up_and_one_made_for_another_worm_stops_it()
    {
        Parked(playOnConnect: false, Curve("kept"), Curve("good"), Curve("other") with { StepsPerWormCycle = 12345 });
        var pec = ConnectParked();
        pec.SetPlayback(true);
        Wait(() => pec.Read().Playback.Running, "playback to run");

        pec.Select("good");

        pec.Read().Playback.Running.ShouldBeTrue();
        // The curve playing is now the one chosen: deleting the first does not stop it, as deleting the one playing would.
        pec.Delete("kept");
        pec.Read().Playback.Running.ShouldBeTrue();
        Said("PEC playback stopped").ShouldBe(0);

        pec.Select("other");

        Wait(() => !pec.Read().Playback.Running, "playback to stop");
        pec.Read().Selected!.Name.ShouldBe("other");
        _h.Monitor.Entries.ShouldContain(e => e.Message == "PEC playback stopped: other was chosen and was made for another worm");
    }

    // ---- The Simulator, tracking, its saves made late -----------------------------------------------------------

    private PecEngine ConnectAndTrack(out MountSession session)
    {
        session = _slots[1];
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // 0.125 degrees of the axis is one turn of the 30 second worm.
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

    // P3: the offset is saved off the thread that syncs. A look that saw the new step count before the saved offset took
    // the sync for worm turns made, and fitted a curve from the part gathered.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_sync_of_more_than_the_turns_wanted_ends_a_capture_even_when_its_offset_is_saved_late()
    {
        var pec = ConnectAndTrack(out var session);
        PecCaptureState ended;
        var tries = 0;
        do
        {
            pec.StartCapture(PecSource.Simulator, 1);
            Thread.Sleep(1200);
            var offset = _h.Settings.GetSlot(1).Pec.StepOffset;

            // Held until the capture has been seen to end, however late the engine's look comes: the limit is only so
            // that nothing waits for ever.
            _door.Hold(TimeSpan.FromSeconds(60));
            SyncAlong(session, 1.3);
            Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed, "the capture to end");
            _h.Settings.GetSlot(1).Pec.StepOffset.ShouldBe(offset, "the capture ended before the offset was saved");
            _door.Release();
            Wait(() => _h.Settings.GetSlot(1).Pec.StepOffset != offset, "the sync to be counted");
            ended = pec.Read().Capture;
            // A sync stops tracking for a moment, and a look that falls in that moment ends the capture for that: tried
            // again, for a look that comes after it.
        } while (ended.Message == "Tracking stopped during the capture" && ++tries < 8);

        ended.Stage.ShouldBe(PecCaptureStage.Failed);
        ended.Message.ShouldBe("A sync moved the step count during the capture");
        pec.Read().Models.ShouldBeEmpty();
    }

    // P4: for as long as the offset saved and the step count read were not of the same moment, playback worked the worm's
    // phase out from one before the sync and one after, and corrected for a place the worm was not at.
    [Fact]
    [Trait("Category", "Slow")]
    public void Playback_keeps_the_worms_phase_through_a_sync_whose_offset_is_saved_late()
    {
        var pec = ConnectAndTrack(out var session);
        pec.Select(pec.Import(PecReviewTests.Curve("first"), "first.json"));
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Phase is not null, "playback's first look");

        // Playback carries the worm on for five seconds at most while an offset is not yet saved, and that is not what
        // is tested here. The saves were once each held for two seconds: several in a row, on a busy computer, came to
        // more than the five, and the phase then moved as it is meant to. They are now held until the test lets them go,
        // about a second on, and a go in which this computer took three seconds or more over that is not judged: there
        // is another.
        var worst = double.MinValue;
        var judged = false;
        for (var go = 1; go <= 6 && !judged; go++)
        {
            Thread.Sleep(600);
            var offset = _h.Settings.GetSlot(1).Pec.StepOffset;
            var before = pec.Read().Playback.Phase!.Value;
            var since = DateTime.UtcNow;
            worst = double.MinValue;

            // Looked at through the wait and past it: the worm turns once in 30 seconds, and the sync alone was 0.4 of a
            // turn. What was read before is as old as playback's last look, which is late on a busy computer: a tenth of
            // a turn, three seconds, is allowed for that, and a phase the sync had moved would still be far outside it.
            void Look(double untilSeconds)
            {
                while ((DateTime.UtcNow - since).TotalSeconds < untilSeconds)
                {
                    Thread.Sleep(60);
                    var allowed = (DateTime.UtcNow - since).TotalSeconds / 30 + 0.1;
                    worst = Math.Max(worst, Apart(pec.Read().Playback.Phase!.Value, before) - allowed);
                }
            }

            _door.Hold(TimeSpan.FromSeconds(60));
            SyncAlong(session, 0.4);
            Look(1);
            _h.Settings.GetSlot(1).Pec.StepOffset.ShouldBe(offset, "the offset was saved while its save was held");
            _door.Release();
            judged = (DateTime.UtcNow - since).TotalSeconds < 3;
            Look(3.5);
            Wait(() => _h.Settings.GetSlot(1).Pec.StepOffset != offset, "the sync to be counted");
        }

        judged.ShouldBeTrue("this computer never let the saves go in time");
        worst.ShouldBeLessThan(0, "playback's phase moved by more than the worm turned");
        _h.Settings.GetSlot(1).Pec.StepOffset.ShouldNotBe(0);
        pec.SetPlayback(false);
    }

    // P6: Reset to defaults saves these, and a curve that is playing takes its gain and its phase shift from them.
    [Fact]
    [Trait("Category", "Slow")]
    public void Reset_to_defaults_puts_the_gain_and_the_phase_shift_back_under_a_curve_that_is_playing()
    {
        var standing = new PecSettings
        {
            Model = "kept", Gain = 0.5, PhaseShiftDegrees = 180, WormPeriodSeconds = 480, ReversePhd = true,
            CaptureCycles = 5, Harmonics = 3, Lineage = Old, StepOffset = 77, PlayOnConnect = true
        };
        PecSettings.Defaults(standing).ShouldBe(new PecSettings { Model = "kept", Lineage = Old, StepOffset = 77 });

        var pec = ConnectAndTrack(out _);
        var curve = JsonSerializer.Deserialize<PecModel>(PecReviewTests.Curve("first"), Json)!;
        pec.Select(pec.Import(PecReviewTests.Curve("first"), "first.json"));
        pec.SetGain(0.5);
        pec.SetPhaseShift(180);
        pec.SetPlayback(true, evenIfOutOfSync: true);
        // Half a turn along, the one wave of this curve is upside down: the correction has the sign of the curve's own rate.
        Wait(() => Share(pec, curve) is > 0.35 and < 0.65, "half the curve to be played half a turn along", 30);

        _h.Settings.UpdateSlot(1, s => s with { Pec = PecSettings.Defaults(s.Pec) });

        Wait(() => Share(pec, curve) is < -0.8 and > -1.2, "the whole curve to be played where it is", 30);
        var saved = _h.Settings.GetSlot(1).Pec;
        (saved.Gain, saved.PhaseShiftDegrees).ShouldBe((1, 0));
        pec.Read().Playback.Running.ShouldBeTrue();
        pec.SetPlayback(false);
    }

    // The correction as a share of the curve's rate where the worm is, where that rate is large enough to tell and
    // within what the mount is sent; null elsewhere.
    private static double? Share(PecEngine pec, PecModel curve)
    {
        var playback = pec.Read().Playback;
        if (playback.Phase is not { } phase || !playback.Active) return null;
        var rate = curve.Rate(phase);
        return Math.Abs(rate) is > 0.5 and < 1.2 ? playback.CorrectionArcsecondsPerSecond / rate : null;
    }

    // P5: half a worm turn of a wave, measured by itself, reads low: most of it passes for offset and drift.
    [Fact]
    public void The_figure_from_before_a_half_turn_resync_is_the_whole_turns()
    {
        var curve = new PecModel { Name = "wave", WormPeriodSeconds = 30, StepsPerWormCycle = 1000, A = [8], B = [0], Cycles = 1 };
        // The rising half of the wave, a quarter turn either side of nothing.
        PecSample[] half = [.. Enumerable.Range(0, 41).Select(i =>
        {
            var turns = -0.25 + i * 0.0125;
            return new PecSample(i * 0.375, turns, curve.Error(WormPhaseTracker.Wrap(turns)));
        })];
        var whole = 8 / Math.Sqrt(2);

        PecDrawing.Rms(half).ShouldBeLessThan(whole / 2, "the suspicion: the part measured reads low");

        var found = PecResync.Find(curve, half);
        found.Good.ShouldBeTrue();
        PecResync.WholeTurnRms(curve, found).ShouldBe(whole, 0.3);
    }
}
