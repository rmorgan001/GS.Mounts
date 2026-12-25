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
using GS.Mounts.Core.Domain;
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
    private readonly Lock _gate = new();
    // The saves that are waiting, the one that has waited longest first.
    private readonly List<ManualResetEventSlim> _waiting = [];
    private bool _held;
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
        lock (_gate) (_longest, _held) = (longest, true);
    }

    /// <summary>Saves go through again.</summary>
    public void Release()
    {
        lock (_gate)
        {
            _held = false;
            foreach (var save in _waiting) save.Set();
            _waiting.Clear();
        }
    }

    /// <summary>The save that has waited longest goes through. The rest wait on, and so do those still to come.</summary>
    public void ReleaseFirst()
    {
        lock (_gate)
        {
            if (_waiting.Count == 0) return;
            _waiting[0].Set();
            _waiting.RemoveAt(0);
        }
    }

    /// <summary>How many saves are waiting.</summary>
    public int Waiting
    {
        get { lock (_gate) return _waiting.Count; }
    }

    /// <summary>
    /// Holds the saves as <see cref="Hold"/> does, and keeps the PEC engine from looking: its gain is set to what it
    /// is, which waits for its save with the engine's lock held, and a look that cannot have the lock is not made. That
    /// save is the first to wait, so <see cref="ReleaseFirst"/> lets the engine look again with the rest still held.
    /// Nothing else is to be asked of the engine meanwhile: it would wait for the same lock.
    /// </summary>
    /// <returns>The setting of the gain, which ends once its save has gone through.</returns>
    public Task HoldEngine(PecEngine pec, int slot, TimeSpan longest)
    {
        var gain = _real.GetSlot(slot).Pec.Gain;
        Hold(longest);
        var setting = Task.Run(() => pec.SetGain(gain));
        SessionHarness.Until(() => Waiting == 1 || setting.IsCompleted, "the engine to be held");
        // Faulted or let through, it holds nothing.
        setting.IsCompleted.ShouldBeFalse("the engine was not held");
        return setting;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(ISettingsService.UpdateSlot))
        {
            ManualResetEventSlim? free = null;
            TimeSpan longest;
            lock (_gate)
            {
                longest = _longest;
                if (_held) _waiting.Add(free = new ManualResetEventSlim());
            }
            if (free is not null && !free.Wait(longest))
                lock (_gate) _waiting.Remove(free);
        }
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

    // Every look the engine had begun by now has wholly finished, and one begun after now as well: whatever a look
    // decided before now has been done, a start of playback made outside its lock included. The engine counts its
    // looks as finished in the order they came, never one ahead of an earlier look that is still at work.
    private static void LooksFinished(PecEngine pec)
    {
        var from = pec.Looks;
        Wait(() => pec.LooksFinished >= from + 2, "the engine's looks to finish");
    }

    // The same of playback, which looks by itself. Its phase moves with the worm at every look while the mount tracks,
    // and its looks come one at a time: the second change from now is of a look that began after now. What is to be
    // done at each look for it meanwhile is done.
    private static void PlaybackLooked(PecEngine pec, Action? meanwhile = null)
    {
        for (var looks = 0; looks < 2; looks++)
        {
            var seen = pec.Read().Playback.Phase;
            Wait(() =>
            {
                meanwhile?.Invoke();
                return pec.Read().Playback.Phase != seen;
            }, "a look of playback's");
        }
    }

    // How far playback's phase is from the card's, in worm turns.
    private static double PlaybackFromCard(PecEngine pec)
    {
        var read = pec.Read();
        return Apart(read.Playback.Phase!.Value, read.Phase!.Value);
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

        // The look that takes the connection says that it holds the curve back, in the same breath as it decides to:
        // the line is the decision. A start asked for after all is made once that look has let go of the engine, so
        // the look is waited for until it has wholly finished, and nothing has started.
        Wait(() => Said("PEC playback not started on connecting: kept explains only") == 1, "playback to be held back");
        LooksFinished(pec);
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

        // The look that takes the connection says that it starts nothing, in the same breath as it decides to. A
        // start asked for after all is made once that look has let go of the engine, so the look is waited for until
        // it has wholly finished, and nothing has started.
        Wait(() => Said("PEC playback not started on connecting: the PEC tab is off") == 1,
            "playback to be passed over");
        LooksFinished(pec);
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
        var mount = session.Mount;
        pec.StartCapture(PecSource.Simulator, 1);
        // The capture has gathered a part of a turn by the time of the sync, however late the engine's looks come.
        Wait(() => pec.Read().Capture is not { Stage: PecCaptureStage.Capturing, Samples.Count: < 2 },
            "the capture to gather something");
        var offset = _h.Settings.GetSlot(1).Pec.StepOffset;

        // A sync stops tracking for a moment, and a look of the engine's that fell in that moment would end the capture
        // for that and not for the sync. However long this computer takes over the sync, the engine does not look until
        // it is over and the mount is seen to track again, at a step count of after it. The saves are held from the
        // same moment, and the offset's until the capture has been seen to end, however late the engine's look comes:
        // the limit is only so that nothing waits for ever.
        var held = _door.HoldEngine(pec, 1, TimeSpan.FromSeconds(60));
        SyncAlong(session, 1.3);
        var synced = _h.Clock.GetTimestamp();
        Wait(() => mount.State.Current is { Tracking: true, Slew: SlewState.None } position
                   && position.SampleTicks > synced, "the mount to be seen tracking after the sync");
        _door.ReleaseFirst();
        Wait(() => held.IsCompleted, "the engine to be let go");
        held.IsCompletedSuccessfully.ShouldBeTrue(held.Exception?.ToString());
        Wait(() => pec.Read().Capture.Stage is PecCaptureStage.Done or PecCaptureStage.Failed, "the capture to end");
        _h.Settings.GetSlot(1).Pec.StepOffset.ShouldBe(offset, "the capture ended before the offset was saved");
        _door.Release();
        Wait(() => _h.Settings.GetSlot(1).Pec.StepOffset != offset, "the sync to be counted");

        var ended = pec.Read().Capture;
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
        var mount = session.Mount;
        var clock = _h.Clock;
        pec.Select(pec.Import(PecReviewTests.Curve("first"), "first.json"));
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Phase is not null, "playback's first look");

        // While an offset is not yet saved, playback carries the worm on from where it last knew it to be, for five
        // seconds at most: after that it takes the step count as it is, and the phase moves as it is meant to. That is
        // not what is tested here, and five seconds of this computer's time are not to decide anything: the carrying is
        // given longer than any wait of the test's. The saves are held until the test lets them go, not for a time.
        pec.LongestCarried = TimeSpan.FromMinutes(30);
        Wait(() => PlaybackFromCard(pec) < 0.02, "playback to be at the worm's phase before the sync");
        // Playback's last look before the sync begins after this moment.
        var from = clock.GetTimestamp();
        PlaybackLooked(pec);
        var offset = _h.Settings.GetSlot(1).Pec.StepOffset;
        var before = PecResyncEngineTests.CardPhase(pec, session);
        var worst = double.MinValue;

        // Playback's phase, whenever it is read, is of a look made between that moment and the reading. The worm turns
        // once in 30 seconds, and where it was at a moment between is known: so then is where it was from the first of
        // those to the last, and the phase read is to be no further from that than an eighth of a turn, allowed for the
        // moment the worm stands still in a sync and for what the curve playing puts it ahead or behind by. The sync
        // alone is 0.4 of a turn, which is far outside it.
        void Look()
        {
            var phase = pec.Read().Playback.Phase!.Value;
            var now = clock.GetTimestamp();
            var earliest = -clock.GetElapsedTime(from, before.Ticks).TotalSeconds / 30;
            var latest = clock.GetElapsedTime(before.Ticks, now).TotalSeconds / 30;
            var middle = WormPhaseTracker.Wrap(before.Phase + (earliest + latest) / 2);
            worst = Math.Max(worst, Apart(phase, middle) - (latest - earliest) / 2 - 0.125);
        }

        // Held for longer than the waits below can take, and let go whatever comes of them.
        _door.Hold(TimeSpan.FromMinutes(10));
        try
        {
            SyncAlong(session, 0.4);
            var synced = clock.GetTimestamp();
            // The mount has been read since the sync, and playback has looked since that read: at a step count of
            // after the sync and an offset of before it.
            Wait(() =>
            {
                Look();
                return mount.State.Current.SampleTicks > synced;
            }, "a position of after the sync");
            PlaybackLooked(pec, Look);
            Look();
            _h.Settings.GetSlot(1).Pec.StepOffset.ShouldBe(offset, "the offset was saved while its save was held");
        }
        finally
        {
            // Looked at as the save goes through as well, and past it.
            _door.Release();
        }
        var released = clock.GetTimestamp();
        Wait(() =>
        {
            Look();
            return _h.Settings.GetSlot(1).Pec.StepOffset != offset && session.StepCountSaved
                   && mount.State.Current.SampleTicks > released;
        }, "the sync to be counted, and a position of after that");
        PlaybackLooked(pec, Look);
        Look();
        worst.ShouldBeLessThan(0, "playback's phase moved by more than the worm turned");
        // With the offset saved, however long that took, playback is where the worm is: held against the card's
        // phase, which is the worm's again.
        Wait(() => PlaybackFromCard(pec) < 0.02, "playback to be at the worm's phase once the offset is saved");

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
