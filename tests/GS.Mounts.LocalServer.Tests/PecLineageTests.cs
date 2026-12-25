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
/// What a slot's step count counts from is kept by the session, whether or not PEC is running: a curve is not taken as in
/// step because the PEC tab was off when the count started afresh (the review of 2026-12-24, High 4).
/// </summary>
public sealed class PecLineageTests : IDisposable
{
    private const int SkyWatcher = 6;
    private const string Old = "run:old";

    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public PecLineageTests() =>
        _slots = new SlotManager(_h.Services with
        {
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(new FakeSkyWatcher())]
        });

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private PecSettings Pec(int slot) => _h.Settings.GetSlot(slot).Pec;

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
    private static void Looked(PecEngine pec)
    {
        var from = pec.Looks;
        Wait(() => pec.Looks >= from + 2, "the engine to look");
    }

    // Every look the engine had begun by now has wholly finished, and one begun after now as well: whatever a look
    // decided before now has been done, a start of playback made outside its lock included. The engine counts its
    // looks as finished in the order they came, never one ahead of an earlier look that is still at work.
    private static void LooksFinished(PecEngine pec)
    {
        var from = pec.Looks;
        Wait(() => pec.LooksFinished >= from + 2, "the engine's looks to finish");
    }

    // A slot whose step count counts from an earlier run, with a curve made in that run chosen.
    private void Kept(int slot, string driver, bool pecTab, bool atPark = false, bool playOnConnect = false)
    {
        _h.Settings.Save(SessionHarness.Simulated(slot) with
        {
            DriverId = driver, ShowPecTab = pecTab,
            Park = new ParkSettings { AtPark = atPark },
            Pec = new PecSettings { Model = "kept", Lineage = Old, StepOffset = 1234, PlayOnConnect = playOnConnect }
        });
        var folder = Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(slot));
        Directory.CreateDirectory(folder);
        var curve = JsonSerializer.Deserialize<PecModel>(PecReviewTests.Curve("kept"), Json)! with { Lineage = Old };
        File.WriteAllText(Path.Combine(folder, "kept.json"), JsonSerializer.Serialize(curve, Json));
    }

    // The PEC tab is off for a connection that was not parked; the mount is then parked, and connected with the tab on.
    private PecEngine ParkedAgainAfterAnUnparkedConnectionWithTheTabOff()
    {
        var pec = ConnectedParkedAgainAfterAnUnparkedConnectionWithTheTabOff(playOnConnect: false).Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        return pec;
    }

    // The same, with the engine left to itself: nothing has read it, as when no page is open on the PEC tab.
    private MountSession ConnectedParkedAgainAfterAnUnparkedConnectionWithTheTabOff(bool playOnConnect)
    {
        Kept(SkyWatcher, "SkyWatcher", pecTab: false, playOnConnect: playOnConnect);
        var session = _slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeFalse();
        session.Disconnect(1);

        _h.Settings.UpdateSlot(SkyWatcher, s => s with { ShowPecTab = true, Park = s.Park with { AtPark = true } });
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        return session;
    }

    [Fact]
    public void A_connection_that_is_not_parked_starts_a_new_lineage_with_the_PEC_tab_off()
    {
        Kept(SkyWatcher, "SkyWatcher", pecTab: false);

        _slots[SkyWatcher].Connect(1);

        _slots[SkyWatcher].ConnectedAtPark.ShouldBeFalse();
        Pec(SkyWatcher).Lineage.ShouldNotBe(Old);
        Pec(SkyWatcher).Lineage.ShouldStartWith("run:");
        Pec(SkyWatcher).StepOffset.ShouldBe(0);
    }

    [Fact]
    public void A_curve_from_before_an_unparked_connection_with_the_tab_off_is_out_of_step_and_is_not_played_unasked()
    {
        var pec = ParkedAgainAfterAnUnparkedConnectionWithTheTabOff();

        pec.Read().OutOfSync.ShouldBeTrue();
        // This connection was parked: it is not given as the reason. The last one was not, which the session noted
        // with the tab off and no engine there.
        pec.Read().OutOfSyncWhy.ShouldBe(PecOutOfStep.NotParkedEarlier);
        var status = pec.Status();
        status.Ready.ShouldBeTrue();
        status.OutOfSync.ShouldBeTrue();
        status.OutOfSyncWhy.ShouldBe(PecOutOfStep.NotParkedEarlier);
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true));
        pec.Read().Playback.Running.ShouldBeFalse();

        // The owner may still say it is to be used.
        pec.SetPlayback(true, evenIfOutOfSync: true);
        Wait(() => pec.Read().Playback.Running, "playback to run");
        pec.SetPlayback(false);
    }

    [Fact]
    public void Play_on_connect_does_not_start_a_curve_from_before_an_unparked_connection_with_the_tab_off()
    {
        // The engine is not read until it has decided: reading it reads the curves in, and it once judged the curve
        // before it had read them itself, at the first connection after the server started with no page open.
        var session = ConnectedParkedAgainAfterAnUnparkedConnectionWithTheTabOff(playOnConnect: true);

        // The look that would have started it says that it holds the curve back in the same breath as it decides to,
        // so the line is the decision. A start asked for after all is made once that look has let go of the engine,
        // so the look is waited for until it has wholly finished, and nothing has started. Counting its looks does
        // not read it.
        Wait(() => _h.Monitor.Entries.Any(e => e.Message.StartsWith("PEC playback not started on connecting")),
            "playback to be held back");
        // This connection was parked, and the log does not say otherwise: it was the one before that was not.
        _h.Monitor.Entries.Single(e => e.Message.StartsWith("PEC playback not started on connecting")).Message
            .ShouldBe("PEC playback not started on connecting: the mount was not parked when an earlier connection " +
                      "was made, so the curve is probably out of step");
        LooksFinished(session.Pec);
        session.Pec.Read().Playback.Running.ShouldBeFalse();
        // Held back for what it is, and not refused only when the start was tried.
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.StartsWith("PEC: starting PEC playback on connecting"));
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.StartsWith("PEC playback started"));
    }

    [Fact]
    public void An_auto_home_sets_the_lineage_from_the_sensor_with_the_PEC_tab_off()
    {
        Kept(1, "Simulator", pecTab: false);
        var session = _h.Session();
        session.Connect(1);

        var mount = session.Mount;
        session.Command(layer => _ = layer.AutoHome());
        Wait(() => mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded }, "the auto home to succeed", 60);

        Wait(() => Pec(1).Lineage.StartsWith(PecEngine.SensorLineage), "the sensor lineage");
        Wait(() => Pec(1).StepOffset == 0, "the step offset to start again");
    }

    [Fact]
    public void A_resync_of_the_axes_starts_a_new_lineage_with_the_PEC_tab_off()
    {
        Kept(1, "Simulator", pecTab: false);
        var session = _h.Session();
        session.Connect(1);
        // Whatever the connection made of it: only the ReSync's doing is looked for.
        _h.Settings.UpdateSlot(1, s => s with { Pec = s.Pec with { Lineage = Old, StepOffset = 1234 } });

        session.Command(layer => layer.ReSyncToHome());

        Wait(() => Pec(1).Lineage != Old, "a new lineage");
        Pec(1).Lineage.ShouldStartWith("run:");
        Wait(() => Pec(1).StepOffset == 0, "the step offset to start again");
    }

    [Fact]
    public void With_the_PEC_tab_on_a_parked_connection_keeps_the_lineage_and_an_unparked_one_renews_it_once()
    {
        Kept(SkyWatcher, "SkyWatcher", pecTab: true, atPark: true);
        var session = _slots[SkyWatcher];
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeTrue();
        var pec = session.Pec;
        Wait(() => pec.Read().Available, "the engine to see the mount");
        Looked(pec);
        Pec(SkyWatcher).Lineage.ShouldBe(Old);
        Pec(SkyWatcher).StepOffset.ShouldBe(1234);
        pec.Read().OutOfSync.ShouldBeFalse();
        pec.Status().OutOfSync.ShouldBeFalse();
        session.Disconnect(1);

        _h.Settings.UpdateSlot(SkyWatcher, s => s with { Park = s.Park with { AtPark = false } });
        session.Connect(1);
        session.ConnectedAtPark.ShouldBeFalse();
        Wait(() => pec.Read().OutOfSync, "the new connection to be seen");
        pec.Read().OutOfSyncWhy.ShouldBe(PecOutOfStep.NotParked);
        var renewed = Pec(SkyWatcher).Lineage;
        renewed.ShouldNotBe(Old);
        Pec(SkyWatcher).StepOffset.ShouldBe(0);
        Should.Throw<PecOutOfSyncException>(() => pec.SetPlayback(true));
        // Renewed once, by the session as it connected: the engine's look at the connection leaves it be.
        Looked(pec);
        Pec(SkyWatcher).Lineage.ShouldBe(renewed);
        session.Disconnect(1);

        // Parked again: the count runs on from that connection, and its lineage with it.
        _h.Settings.UpdateSlot(SkyWatcher, s => s with { Park = s.Park with { AtPark = true } });
        session.Connect(1);
        Wait(() => pec.Read().Available, "the engine to see the mount");
        Looked(pec);
        Pec(SkyWatcher).Lineage.ShouldBe(renewed);
    }

    [Fact]
    public void A_slot_with_no_lineage_is_given_one_when_it_connects_parked()
    {
        _h.Settings.Save(SessionHarness.Simulated(SkyWatcher) with
        {
            DriverId = "SkyWatcher", Park = new ParkSettings { AtPark = true }
        });

        _slots[SkyWatcher].Connect(1);

        _slots[SkyWatcher].ConnectedAtPark.ShouldBeTrue();
        Pec(SkyWatcher).Lineage.ShouldStartWith("run:");
    }
}
