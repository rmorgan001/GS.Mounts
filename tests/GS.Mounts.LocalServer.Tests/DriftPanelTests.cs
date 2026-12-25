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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The drift alignment as a slot's panel gives it: the real session and mount, and no PHD2 to talk to.</summary>
public sealed class DriftPanelTests : IDisposable
{
    // PHD2 is never reached for on this computer, where one may be running: it is as one that refuses.
    private readonly SessionHarness _h = new(withAlerts: false, phd: true)
    {
        Phd = (_, _) => throw new GS.Mounts.Infrastructure.Phd.PhdException("PHD2 at localhost:4400 did not answer: refused")
    };

    public void Dispose() => _h.Dispose();

    private IMountPanel Panel() => new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites).Panel(1);

    [Fact]
    public void Nothing_is_running_to_start_with()
    {
        var state = Panel().ReadDrift();

        (state.Phase, state.Stage, state.Running).ShouldBe((DriftPhase.Idle, null, false));
    }

    [Fact]
    public void Without_a_connected_mount_a_stage_says_so()
    {
        var panel = Panel();

        panel.StartDrift(DriftStage.Azimuth);

        SessionHarness.Until(() => panel.ReadDrift().Phase == DriftPhase.Failed, "the failure");
        panel.ReadDrift().Note.ShouldBe(DriftNote.NoMount);
    }

    [Fact]
    public void The_mount_is_asked_before_PHD2_and_tracking_off_is_said()
    {
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = false);
        var panel = Panel();

        panel.StartDrift(DriftStage.Azimuth);

        SessionHarness.Until(() => panel.ReadDrift().Phase == DriftPhase.Failed, "the failure");
        panel.ReadDrift().Note.ShouldBe(DriftNote.TrackingOff);
    }

    [Fact]
    public void A_stage_works_out_its_target_from_the_mount_and_stops_where_PHD2_is_not_there_and_the_start_is_logged()
    {
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var panel = Panel();

        // No PHD2 is listening, so the stage stops there; the target is worked out and checked with the mount first.
        panel.StartDrift(DriftStage.Azimuth);
        SessionHarness.Until(() => panel.ReadDrift().Phase == DriftPhase.Failed, "the failure", 30);

        var state = panel.ReadDrift();
        state.Note.ShouldBe(DriftNote.PhdNotRunning);
        state.Target!.Target.DeclinationDegrees.ShouldBe(10);
        state.Target.Target.HourAngleHours.ShouldBe(0);
        _h.Monitor.Entries.ShouldContain(e => e.Message.StartsWith("StartDrift|Azimuth"));
        session.Mount.Layer.Slewing.ShouldBeFalse("nothing is slewed before PHD2 and the person have agreed");
    }

    [Fact]
    public void Stop_with_nothing_running_does_nothing()
    {
        var panel = Panel();

        panel.StopDrift();
        panel.MeasureDriftAgain();
        panel.ConfirmDriftSlew();

        panel.ReadDrift().Phase.ShouldBe(DriftPhase.Idle);
    }
}
