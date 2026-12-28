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
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A move by hand goes on only while the page keeps saying that a finger is on the button.</summary>
public sealed class HandControlSessionTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));
    private readonly ConcurrentQueue<(string Method, object?[] Args)> _calls = new();
    private readonly List<Axis> _lost = [];

    public void Dispose() => _h.Dispose();

    private (HandControlSession Session, MountDashboardViewModel View) Open()
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 } });
        var (panel, meddle) = MeddledPanel.Around(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        meddle.Before = (method, args) => _calls.Enqueue((method, args));
        var view = new MountDashboardViewModel(panel) { OneClick = false };
        view.ConnectCommand.Execute(null);
        var session = new HandControlSession(view, panel, _time, sweep: false);
        session.HeartbeatLost += (_, axis) => _lost.Add(axis);
        return (session, view);
    }

    private bool Slewing => _h.Slots[1].Mount.Layer.Slewing;

    private double[] Moves(Axis axis) =>
        [.. _calls.Where(c => c.Method == "MoveAxis" && (Axis)c.Args[0]! == axis).Select(c => (double)c.Args[1]!)];

    // The view sends its commands to the mount one after another, and a stop is done when the axis is at rest. A
    // command that moves nothing, sent now and waited for, is so done after every one sent before it: a stop or a move
    // that the session had sent would show at the mount by then. No wait of any length shows that none is on its way.
    private static Task Sent(MountDashboardViewModel view) =>
        view.StartMoves([]).WaitAsync(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task Holding_a_button_moves_the_axis_and_letting_go_stops_it()
    {
        var (session, _) = Open();

        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");
        await session.Release(Axis.Axis2);
        SessionHarness.Until(() => !Slewing, "the move to end");

        Moves(Axis.Axis2).ShouldBe([Moves(Axis.Axis2)[0], 0]);
        Moves(Axis.Axis2)[0].ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task A_button_whose_page_goes_quiet_is_let_go_after_three_hundred_milliseconds()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");

        _time.Advance(TimeSpan.FromMilliseconds(299));
        session.Sweep();
        await Sent(view);
        Slewing.ShouldBeTrue();
        _lost.ShouldBeEmpty();
        _time.Advance(TimeSpan.FromMilliseconds(2));
        session.Sweep();

        SessionHarness.Until(() => !Slewing, "the dead-man to stop the axis");
        _lost.ShouldBe([Axis.Axis2]);
    }

    [Fact]
    public async Task A_heartbeat_every_hundred_milliseconds_keeps_the_move_going()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");

        for (var i = 0; i < 10; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            session.Heartbeat(Axis.Axis2);
            session.Sweep();
        }
        await Sent(view);

        Slewing.ShouldBeTrue();
        _lost.ShouldBeEmpty();
        await session.Release(Axis.Axis2);
    }

    [Fact]
    public async Task Each_axis_has_its_own_dead_man()
    {
        var (session, _) = Open();
        await session.Hold(Axis.Axis1, 1);
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the moves to begin");

        _time.Advance(TimeSpan.FromMilliseconds(200));
        session.Heartbeat(Axis.Axis1);
        _time.Advance(TimeSpan.FromMilliseconds(150));
        session.Sweep();

        SessionHarness.Until(() => Moves(Axis.Axis2).Contains(0), "the quiet axis to be stopped");
        Moves(Axis.Axis1).ShouldNotContain(0);
        _lost.ShouldBe([Axis.Axis2]);
        await session.ReleaseAll();
    }

    [Fact]
    public async Task Letting_go_of_one_axis_leaves_the_other_held()
    {
        var (session, _) = Open();
        await session.Hold(Axis.Axis1, 1);
        await session.Hold(Axis.Axis2, -1);
        SessionHarness.Until(() => Slewing, "the moves to begin");

        await session.Release(Axis.Axis2);

        Moves(Axis.Axis2).Last().ShouldBe(0);
        Moves(Axis.Axis1).ShouldNotContain(0);
        await session.ReleaseAll();
    }

    [Fact]
    public async Task A_heartbeat_after_the_dead_man_does_not_start_the_move_again()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();
        SessionHarness.Until(() => !Slewing, "the dead-man to stop the axis");
        var before = Moves(Axis.Axis2).Length;

        session.Heartbeat(Axis.Axis2);
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();
        await Sent(view);

        Moves(Axis.Axis2).Length.ShouldBe(before);
        Slewing.ShouldBeFalse();
        _lost.ShouldBe([Axis.Axis2]);
    }

    [Fact]
    public void A_heartbeat_for_an_axis_nobody_holds_does_nothing()
    {
        var (session, _) = Open();

        session.Heartbeat(Axis.Axis1);
        _time.Advance(TimeSpan.FromSeconds(5));
        session.Sweep();

        Moves(Axis.Axis1).ShouldBeEmpty();
        _lost.ShouldBeEmpty();
    }

    [Fact]
    public async Task Closing_the_session_lets_go_of_everything_held()
    {
        var (session, _) = Open();
        await session.Hold(Axis.Axis1, 1);
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the moves to begin");

        session.Dispose();

        SessionHarness.Until(() => !Slewing, "the moves to end");
    }

    [Fact]
    public async Task Stop_ends_what_is_held_and_the_page_is_not_left_holding_it()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");

        await session.Stop();

        SessionHarness.Until(() => !Slewing, "the stop");
        // The dead-man has nothing left to let go.
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();
        _lost.ShouldBeEmpty();
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public async Task A_lost_heartbeat_is_in_the_log()
    {
        var (panel, meddle) = MeddledPanel.Around(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        var noted = new List<string>();
        meddle.Before = (method, args) =>
        {
            if (method == "NoteHandLost") noted.Add(args[0]!.ToString()!);
        };
        var view = new MountDashboardViewModel(panel) { OneClick = false };
        view.ConnectCommand.Execute(null);
        var session = new HandControlSession(view, panel, _time, sweep: false);
        await session.Hold(Axis.Axis1, 1);

        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();

        noted.ShouldBe(["Axis1"]);
        session.Dispose();
    }

    // ---- Emergency all stop ------------------------------------------------------------------------------

    private bool Tracking(MountDashboardViewModel view)
    {
        view.Refresh();
        return view.State.Snapshot?.Tracking ?? false;
    }

    [Fact]
    public async Task An_emergency_stop_ends_the_move_stops_tracking_and_says_so()
    {
        var (session, view) = Open();
        view.ToggleTrackingCommand.Execute(null);
        SessionHarness.Until(() => Tracking(view), "tracking to begin");
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");

        await session.EmergencyStop("iPhone 192.168.1.40");

        SessionHarness.Until(() => !Slewing, "the move to end");
        SessionHarness.Until(() => !Tracking(view), "tracking to end");
        _calls.Select(c => c.Method).ShouldContain("EmergencyStop");
        _calls.Single(c => c.Method == "NoteHandEmergency").Args[0].ShouldBe("iPhone 192.168.1.40");
        session.Emergency.ShouldBeTrue();
    }

    [Fact]
    public async Task The_normal_stop_comes_before_the_emergency_stop()
    {
        var (session, _) = Open();
        await session.Hold(Axis.Axis1, 1);

        await session.EmergencyStop("here");

        var order = _calls.Select(c => c.Method).ToList();
        order.IndexOf("Abort").ShouldBeGreaterThanOrEqualTo(0);
        order.IndexOf("Abort").ShouldBeLessThan(order.IndexOf("EmergencyStop"));
    }

    [Fact]
    public async Task After_an_emergency_stop_the_dead_man_has_nothing_to_let_go_and_nothing_restarts()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis1, 1);

        await session.EmergencyStop("here");
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();
        session.Heartbeat(Axis.Axis1);
        await Sent(view);

        _lost.ShouldBeEmpty();
        Slewing.ShouldBeFalse();
        Tracking(view).ShouldBeFalse();
    }

    [Fact]
    public async Task The_emergency_shows_until_tracking_is_turned_on_again()
    {
        var (session, view) = Open();
        view.ToggleTrackingCommand.Execute(null);
        SessionHarness.Until(() => Tracking(view), "tracking to begin");

        await session.EmergencyStop("here");
        SessionHarness.Until(() => !Tracking(view), "tracking to end");
        // The page looks at the mount every quarter of a second: a tick sees it stopped.
        session.Update(view.State.Snapshot);
        session.Emergency.ShouldBeTrue();

        view.ToggleTrackingCommand.Execute(null);
        SessionHarness.Until(() => Tracking(view), "tracking to begin");
        session.Update(view.State.Snapshot);

        session.Emergency.ShouldBeFalse();
    }

    [Fact]
    public async Task Another_mount_is_not_touched_by_an_emergency_stop()
    {
        var (session, _) = Open();
        _h.Configure(2);
        var other = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(2)) { OneClick = false };
        other.ConnectCommand.Execute(null);
        other.ToggleTrackingCommand.Execute(null);
        SessionHarness.Until(() => Tracking(other), "tracking to begin on the other");

        await session.EmergencyStop("here");

        // The stop is done when it returns, and a mount it had reached would no longer be tracking: the mount itself is
        // asked, not what was last read of it, which is a poll behind.
        _h.Slots[2].Mount.Layer.Tracking.ShouldBeTrue();
        other.Dispose();
    }

    // The page can still be showing a GoTo that is ending when the finger goes down: the new press keeps its cut-off.
    [Fact]
    public async Task A_late_goto_reading_does_not_disarm_the_cut_off_of_a_new_press()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");

        session.Update(view.State.Snapshot! with { Slew = SlewState.RaDec });
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();

        SessionHarness.Until(() => !Slewing, "the dead-man to stop the axis");
    }

    // Once the GoTo is over, a page that goes quiet is a lost heartbeat again, and is logged as one.
    [Fact]
    public async Task After_a_goto_a_quiet_page_is_logged_as_lost_again()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis2, 1);
        session.Update(view.State.Snapshot! with { Slew = SlewState.RaDec });
        session.Update(view.State.Snapshot! with { Slew = SlewState.None });

        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();

        _lost.ShouldBe([Axis.Axis2]);
    }

    [Fact]
    public void Asking_for_tracking_off_twice_leaves_it_off()
    {
        var (_, view) = Open();
        view.SetTracking(true);
        SessionHarness.Until(() => Tracking(view), "tracking to begin");

        view.SetTracking(false);
        SessionHarness.Until(() => !Tracking(view), "tracking to end");
        view.SetTracking(false);

        // The command is done when it returns: the mount itself is asked, not what was last read of it.
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeFalse();
        Tracking(view).ShouldBeFalse();
    }

    [Fact]
    public async Task A_goto_started_elsewhere_lets_go_of_the_moves_the_page_holds()
    {
        var (session, view) = Open();
        await session.Hold(Axis.Axis1, 1);
        SessionHarness.Until(() => Slewing, "the move to begin");
        var goTo = view.State.Snapshot! with { Slew = SlewState.RaDec };

        session.Update(goTo);
        _time.Advance(TimeSpan.FromSeconds(1));
        session.Sweep();
        await Sent(view);

        // The move is stopped, and the log has no lost heartbeat for it: the GoTo had ended it.
        Moves(Axis.Axis1).Last().ShouldBe(0);
        SessionHarness.Until(() => !Slewing, "the move to end");
        _lost.ShouldBeEmpty();
    }
}
