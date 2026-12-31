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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Rule 3: a client whose program has exited (docs/specs/client-watchdog.md).</summary>
public sealed class ClientWatchdogExitTests : IDisposable
{
    private const double Minute = 60;
    private readonly WatchdogRig _r = new();

    public void Dispose() => _r.Dispose();

    // A client of a program, which has called and is connected.
    private ProcessIdentity Client(long client, int pid = 4321, string name = "NINA")
    {
        var identity = new ProcessIdentity(pid, name, 777);
        _r.Processes.Add(identity);
        _r.Clients.Add(client, identity);
        _r.Call(client);
        _r.Clients.SetIdentity(client, identity);
        return identity;
    }

    private void Moves(long client, Axis axis = Axis.Axis1, double rate = 2.0)
    {
        _r.Target.Rates[(int)axis] = rate;
        _r.Dog.MoveStarted(client, axis, rate);
    }

    private IReadOnlyList<Alert> Exited => _r.Open(AlertCatalog.WatchdogExited(1));

    [Fact]
    public void An_exited_owner_has_its_axis_stopped_at_once_and_the_alert_names_it()
    {
        Client(7);
        Moves(7);

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        var stopped = _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem();
        stopped.Severity.ShouldBe(AlertSeverity.Critical);
        stopped.Message.ShouldContain("NINA exited");
    }

    [Fact]
    public void An_exit_with_no_axis_moving_only_says_so()
    {
        Client(7);

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Target.Calls.ShouldBeEmpty();
        var alert = Exited.ShouldHaveSingleItem();
        alert.Severity.ShouldBe(AlertSeverity.Info);
        alert.Message.ShouldContain("NINA");
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldBeEmpty();
    }

    // The wait still runs from the last call of a program that has gone: the log names it, not "client 7" or "client 0".
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_last_sign_still_names_a_program_that_has_left(bool exited)
    {
        Client(7);
        _r.Target.Tracking = true;
        _r.Pass(2);

        if (exited) _r.Processes.Exit(4321);
        else _r.Clients.Remove(7);
        _r.Pass(26 * Minute);

        _r.Log.ShouldContain(line => line.StartsWith("Watchdog: warning:", StringComparison.Ordinal)
                                     && line.Contains("a call by NINA", StringComparison.Ordinal));
    }

    [Fact]
    public void An_exit_is_said_once()
    {
        Client(7);
        _r.Processes.Exit(4321);

        _r.Pass(5);

        // A repeated raise of one open alert is merged and counted, so the count says how many were raised.
        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    [Fact]
    public void An_exited_client_is_forgotten_so_a_call_it_died_in_no_longer_counts()
    {
        Client(7);
        _r.Clients.Enter(7, _r.Now);
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        _r.Pass(1);
        _r.Clients.InCall(7).ShouldBeFalse();
        _r.Clients.Snapshot().ShouldBeEmpty();
        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldContain("park");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_exited_program_is_released_with_the_card_on_or_off_and_the_mount_is_not_stopped(bool on)
    {
        _r.Settings = new WatchdogSettings { On = on };
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;
        // The other program keeps the mount open, so a GoTo on its way is no reason to wait.
        _r.Target.Finishing = true;

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Target.Released.ShouldBe([7L]);
        _r.Target.Calls.ShouldNotContain("stop tracking");
    }

    // Releasing the last client closes the mount, which would cut off a park or a GoTo that the program started.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_last_program_is_not_released_while_a_park_or_goto_is_on_its_way(bool on)
    {
        _r.Settings = new WatchdogSettings { On = on };
        Client(7);
        _r.Target.Finishing = true;

        _r.Processes.Exit(4321);
        _r.Pass(3);
        _r.Target.Released.ShouldBeEmpty();
        _r.Target.Finishing = false;
        _r.Pass(1);

        _r.Target.Released.ShouldBe([7L]);
    }

    [Fact]
    public void An_exited_program_is_not_released_while_its_axis_is_still_being_stopped()
    {
        var stopped = new TaskCompletionSource<bool>();
        _r.Target.OnStopAxis = _ => stopped.Task;
        Client(7);
        Moves(7);

        _r.Processes.Exit(4321);
        _r.Pass(1);
        // The stop is sent, so the axis reads as no longer moving, and is yet to be confirmed.
        _r.Target.Rates[0] = 0;
        _r.Pass(3);
        _r.Target.Released.ShouldBeEmpty();
        stopped.SetResult(true);
        SessionHarness.Until(() =>
        {
            _r.Pass(1);
            return _r.Target.Released.Count > 0;
        }, "the client to be released once the stop is done");

        _r.Target.Released.ShouldBe([7L]);
    }

    // The last client, and nothing for the gone rule to do: dropping it closes the mount, which is then not tracking.
    [Fact]
    public void An_exit_that_will_close_the_mount_leaves_no_warning_of_one_left_tracking()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = null };
        Client(7);
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        _r.Pass(1);

        Exited.ShouldHaveSingleItem();
        LeftGoing.ShouldBeEmpty();
    }

    // The one case Rule 2 cannot see: the program that was doing the work is gone and another goes on calling.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_program_that_exits_while_the_mount_is_left_going_is_a_warning_for_the_phone(bool tracking, bool moving)
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = tracking;
        _r.Target.Moving = moving;

        _r.Processes.Exit(4321);
        _r.Pass(3);

        var warning = _r.Open(AlertCatalog.WatchdogExitedTracking(1)).ShouldHaveSingleItem();
        warning.Severity.ShouldBe(AlertSeverity.Warning);
        warning.Count.ShouldBe(1);
        warning.Message.ShouldContain("NINA exited");
        warning.Message.ShouldContain("not parked while another program keeps calling");
        _r.Target.Calls.ShouldBeEmpty("it only tells: the other program may be at work");
    }

    [Fact]
    public async Task That_warning_reaches_the_phone_as_a_fault()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;
        _r.Processes.Exit(4321);
        _r.Pass(3);
        var warning = _r.Open(AlertCatalog.WatchdogExitedTracking(1)).ShouldHaveSingleItem();
        // As saved by default, with one channel on.
        var settings = new PhoneAlertSettings { On = true, Ntfy = new NtfyChannel(true, Topic: "t") };
        var rules = new Phone.PhoneRules(() => settings, _ => true, g => g.ToString(), 0);
        var time = new ManualTime();
        var sender = new FakeSender();
        var box = new Phone.PhoneOutbox(sender, new Infrastructure.Alerts.AlertService(new RecordingMonitor()), time);

        foreach (var send in rules.Pass([warning], time.Now.UtcDateTime)) box.Post(send.Alert);
        time.Pass(TimeSpan.FromSeconds(3));
        await box.PumpAsync();

        var sent = sender.Sent.ShouldHaveSingleItem();
        (sent.Event, sent.Group, sent.Severity).ShouldBe((PhoneEvent.Raised, AlertGroup.Faults, AlertSeverity.Warning));
        sent.Title.ShouldBe("GS Mount 1 · Faults");
        sent.Message.ShouldContain("NINA exited");
    }

    [Fact]
    public void With_no_other_program_left_the_warning_does_not_speak_of_one()
    {
        Client(7);
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Open(AlertCatalog.WatchdogExitedTracking(1)).ShouldHaveSingleItem().Message.ShouldNotContain("another program");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_exit_that_leaves_the_mount_parked_or_still_is_not_for_the_phone(bool parked)
    {
        Client(7);
        _r.Target.Parked = parked;

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Open(AlertCatalog.WatchdogExitedTracking(1)).ShouldBeEmpty();
    }

    [Fact]
    public void A_reused_process_id_is_the_exit_of_the_program_that_had_it()
    {
        Client(7);

        _r.Processes.ReplaceStart(4321);
        _r.Pass(1);

        Exited.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_client_that_disconnected_says_nothing_when_its_program_later_exits()
    {
        Client(7);
        _r.Clients.Remove(7);

        _r.Processes.Exit(4321);
        _r.Pass(3);

        Exited.ShouldBeEmpty();
    }

    private IReadOnlyList<Alert> LeftGoing => _r.Open(AlertCatalog.WatchdogExitedTracking(1));

    // What the session does when a client's object is released without a disconnect.
    private void Lose(long client)
    {
        _r.Dog.ClientLost(client);
        _r.Clients.Remove(client);
    }

    // The other program goes on calling, so the gone rule never acts.
    private void OtherCallsFor(long client, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _r.Call(client);
            _r.Pass(1);
        }
    }

    // Windows may run a dead program's objects down before the next check: the exit is said all the same.
    [Fact]
    public void A_program_whose_client_is_released_before_the_next_check_is_still_said_to_have_exited()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        Lose(7);
        OtherCallsFor(8, 5);

        Exited.ShouldHaveSingleItem().Message.ShouldContain("NINA");
        var warning = LeftGoing.ShouldHaveSingleItem();
        warning.Count.ShouldBe(1);
        warning.Message.ShouldContain("NINA exited and the mount is still tracking");
        warning.Message.ShouldContain("not parked while another program keeps calling");
        _r.Target.Calls.ShouldBeEmpty("it only tells: the other program may be at work");
    }

    [Fact]
    public void A_released_client_of_an_exited_program_has_its_axis_stopped_as_exited()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        Moves(7);
        _r.Target.Moving = true;

        _r.Processes.Exit(4321);
        Lose(7);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem().Message.ShouldContain("NINA exited");
        Exited.ShouldHaveSingleItem().Message.ShouldContain("the axis it was moving is being stopped");
        LeftGoing.ShouldBeEmpty("a move that is being stopped is not the mount left moving");
    }

    [Fact]
    public void An_exit_the_check_has_told_of_is_not_told_again_when_the_client_is_released()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;
        _r.Processes.Exit(4321);
        _r.Pass(1);

        Lose(7);
        OtherCallsFor(8, 3);

        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        LeftGoing.ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    [Fact]
    public void A_program_with_two_clients_released_one_after_the_other_is_told_of_once()
    {
        Client(7);
        Client(9);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        Lose(7);
        Lose(9);
        OtherCallsFor(8, 3);

        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        LeftGoing.ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    // A program with two telescope objects and no other program, and nothing for the gone rule to do: it is off
    // (false), or it has acted already (true). Releasing both would close the mount.
    private void TwoClientsOfOneProgramAndNothingForTheGoneRuleToDo(bool acted)
    {
        _r.Settings = new WatchdogSettings
        {
            On = true, GoneMinutes = acted ? 30 : null, GoneAction = GoneAction.AlertOnly
        };
        Client(7);
        Client(9);
        _r.Target.Tracking = true;
        if (acted) _r.Pass(31 * Minute);
        _r.Dog.WouldAct().ShouldBeFalse();
        LeftGoing.ShouldBeEmpty();
    }

    // Windows releases one, and the watchdog finds the other: both are dropped, the mount closes, and there is nothing
    // to warn of.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_program_with_two_clients_has_the_other_released_when_Windows_gives_up_one(bool acted)
    {
        TwoClientsOfOneProgramAndNothingForTheGoneRuleToDo(acted);

        _r.Processes.Exit(4321);
        Lose(7);
        _r.Pass(1);

        _r.Target.Released.ShouldContain(9);
        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        LeftGoing.ShouldBeEmpty();
    }

    // Windows releases both at once: when the last goes the session closes the mount, and there is nothing to warn of.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_program_with_two_clients_released_together_leaves_no_warning_when_the_mount_will_be_closed(bool acted)
    {
        TwoClientsOfOneProgramAndNothingForTheGoneRuleToDo(acted);

        _r.Processes.Exit(4321);
        Lose(7);
        Lose(9);
        _r.Pass(3);

        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        LeftGoing.ShouldBeEmpty();
    }

    // The first released was moving an axis, which is being stopped, and nothing tracks: the mount is not left going,
    // and the release of the second does not take the move that is ending for one.
    [Fact]
    public void A_program_with_two_clients_whose_move_is_being_stopped_has_not_left_the_mount_going()
    {
        TwoClientsOfOneProgramAndNothingForTheGoneRuleToDo(acted: false);
        _r.Target.Tracking = false;
        _r.Target.Moving = true;
        Moves(7);

        _r.Processes.Exit(4321);
        Lose(7);
        Lose(9);
        _r.Pass(3);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        LeftGoing.ShouldBeEmpty();
    }

    // A client can be lost while its program lives: an object the program let go of without disconnecting.
    [Fact]
    public void A_released_client_whose_program_still_runs_has_not_exited()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;

        Lose(7);
        OtherCallsFor(8, 3);

        Exited.ShouldBeEmpty();
        LeftGoing.ShouldBeEmpty();
    }

    // The last client: the mount is kept open, still tracking, for the gone rule to park.
    [Fact]
    public void A_released_last_client_of_an_exited_program_leaves_a_warning_when_the_mount_is_kept_going()
    {
        Client(7);
        _r.Target.Tracking = true;
        _r.Dog.WouldAct().ShouldBeTrue();

        _r.Processes.Exit(4321);
        Lose(7);

        Exited.ShouldHaveSingleItem();
        LeftGoing.ShouldHaveSingleItem().Message.ShouldNotContain("another program");
    }

    // The last client, and nothing for the gone rule to do: the session closes the mount, which is then not tracking.
    [Fact]
    public void A_released_last_client_of_an_exited_program_leaves_no_warning_when_the_mount_will_be_closed()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = null };
        Client(7);
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        Lose(7);

        Exited.ShouldHaveSingleItem();
        LeftGoing.ShouldBeEmpty();
    }

    [Fact]
    public void A_released_client_says_nothing_of_its_program_when_programs_are_not_watched()
    {
        _r.Settings = new WatchdogSettings { On = true, WatchProcesses = false };
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;

        _r.Processes.Exit(4321);
        Lose(7);

        Exited.ShouldBeEmpty();
        LeftGoing.ShouldBeEmpty();
        _r.Processes.IsRunningCalls.ShouldBe(0);
    }

    // NINA is closed: it disconnects, then exits. The check had read "connected" just before, and asks whether the
    // program runs just after.
    [Fact]
    public void A_program_that_disconnects_and_exits_in_the_middle_of_a_check_has_closed_not_crashed()
    {
        Client(7);
        Client(8, pid: 99, name: "PHD2");
        _r.Target.Tracking = true;
        _r.Processes.OnAsked = asked =>
        {
            if (asked.Pid != 4321) return;
            _r.Clients.Remove(7);
            _r.Processes.Exit(4321);
        };

        OtherCallsFor(8, 3);

        Exited.ShouldBeEmpty();
        LeftGoing.ShouldBeEmpty();
    }

    // Of two clients of a program that has gone, one had disconnected: the other is still the program's exit.
    [Fact]
    public void A_program_that_exits_with_one_client_still_connected_has_exited()
    {
        Client(7);
        Client(9);
        _r.Processes.OnAsked = _ =>
        {
            _r.Clients.Remove(7);
            _r.Processes.Exit(4321);
        };

        _r.Pass(1);

        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        _r.Clients.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void Two_instances_of_one_program_go_together_and_the_axis_stops_once()
    {
        Client(7);
        Client(8);
        Moves(8);

        _r.Processes.Exit(4321);
        _r.Pass(1);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        Exited.ShouldHaveSingleItem().Count.ShouldBe(1);
        _r.Clients.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void A_client_that_could_not_be_named_is_logged_once_and_never_taken_for_exited()
    {
        _r.Clients.Add(7);
        _r.Call(7);
        _r.Clients.SetIdentity(7, null);

        _r.Pass(5);

        _r.Log.Count(l => l.Contains("which program client 7 is")).ShouldBe(1);
        Exited.ShouldBeEmpty();
        _r.Clients.Snapshot().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_table_that_throws_is_taken_as_still_running_and_the_checks_go_on()
    {
        Client(7);
        _r.Processes.Throw = true;

        _r.Pass(3);
        Exited.ShouldBeEmpty();

        _r.Processes.Throw = false;
        _r.Processes.Exit(4321);
        _r.Pass(1);
        Exited.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_table_that_keeps_throwing_is_logged_once()
    {
        Client(7);
        _r.Processes.Throw = true;

        _r.Pass(10);

        _r.Log.Count(line => line.Contains("is running failed")).ShouldBe(1);
    }

    [Fact]
    public void Programs_that_exit_in_the_same_second_are_all_named()
    {
        Client(7, 4321, "NINA");
        Client(8, 5555, "PHD2");

        _r.Processes.Exit(4321);
        _r.Processes.Exit(5555);
        _r.Pass(1);

        var alert = Exited.ShouldHaveSingleItem();
        alert.Message.ShouldContain("NINA");
        alert.Message.ShouldContain("PHD2");
    }

    [Fact]
    public void A_client_whose_program_cannot_be_read_is_said_once_for_the_registry_not_each_watchdog()
    {
        _r.Clients.Add(7);
        _r.Call(7);
        _r.Clients.SetIdentity(7, null);

        _r.Pass(3);

        // The registry outlives a watchdog (a wake makes a new one), so it is what remembers having said so.
        _r.Clients.ReportUnreadable(7).ShouldBeFalse();
        _r.Log.Count(line => line.Contains("could not tell which program")).ShouldBe(1);
    }

    [Fact]
    public void A_table_that_throws_does_not_stop_Rule_1_from_running_in_the_same_check()
    {
        Client(7);
        Moves(7);
        _r.Processes.Throw = true;

        _r.Pass(11);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void A_client_that_disconnected_and_then_called_again_is_dropped_without_a_word()
    {
        Client(7);
        _r.Clients.Remove(7);
        // The program disposes its object after disconnecting: that call records the client again.
        _r.Call(7);
        _r.Clients.SetIdentity(7, new ProcessIdentity(4321, "NINA", 777));

        _r.Processes.Exit(4321);
        _r.Pass(3);

        Exited.ShouldBeEmpty();
        _r.Clients.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void A_dead_programs_entry_does_not_take_a_live_one_that_has_its_id()
    {
        Client(7);
        // The id was reused by a new program that started later; the dead one's entry lingered.
        var live = new ProcessIdentity(4321, "NINA", 778);
        _r.Processes.Add(live);
        _r.Clients.Add(8);
        _r.Call(8);
        _r.Clients.SetIdentity(8, live);
        Moves(8);

        _r.Pass(1);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Clients.Snapshot().ShouldHaveSingleItem().Client.ShouldBe(8);
    }

    [Fact]
    public void The_name_survives_a_stop_that_finishes_after_the_entry_is_forgotten()
    {
        var finish = new TaskCompletionSource<bool>();
        _r.Target.OnStopAxis = _ => finish.Task;
        Client(7);
        Moves(7);

        _r.Processes.Exit(4321);
        _r.Pass(1);
        _r.Clients.Snapshot().ShouldBeEmpty();
        finish.SetResult(true);
        SessionHarness.Until(() => _r.Open(AlertCatalog.WatchdogMoveAxis(1)).Count > 0, "the stop to be reported");

        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem().Message.ShouldContain("NINA exited");
    }

    [Fact]
    public void With_watching_off_the_table_is_not_asked()
    {
        _r.Settings = new WatchdogSettings { On = true, WatchProcesses = false };
        Client(7);
        _r.Processes.Exit(4321);

        _r.Pass(3);

        Exited.ShouldBeEmpty();
        _r.Processes.IsRunningCalls.ShouldBe(0);
        _r.Target.Released.ShouldBeEmpty();
    }

    [Fact]
    public void An_exit_seen_after_the_watchdog_ended_says_nothing()
    {
        Client(7);
        _r.Dog.Dispose();

        _r.Processes.Exit(4321);
        _r.Dog.Tick();

        Exited.ShouldBeEmpty();
    }

    [Fact]
    public void A_program_that_died_in_sleep_is_seen_at_the_next_check_after_the_restart()
    {
        Client(7);
        _r.Processes.Exit(4321);

        _r.Dog.Restart();
        _r.Pass(1);

        Exited.ShouldHaveSingleItem();
    }

    [Fact]
    public void The_status_names_the_clients_it_can_and_not_the_rest()
    {
        Client(7);
        _r.Clients.Add(8);
        _r.Call(8);
        _r.Pass(2);

        var clients = _r.Dog.Status().Clients;

        clients.Select(c => c.Name).Order().ToArray().ShouldBe([null, "NINA"]);
        clients.ShouldAllBe(c => c.SecondsAgo >= 0);
    }

    [Fact]
    public void A_name_is_used_where_a_silent_clients_axis_is_stopped()
    {
        Client(7);
        Moves(7);

        _r.Pass(11);

        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem().Message.ShouldContain("NINA made no call");
    }
}
