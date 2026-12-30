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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What the watchdog is doing, as the state line and the log tell it, and the holds on it
/// (docs/specs/client-watchdog.md).
/// </summary>
public sealed class ClientWatchdogStateTests : IDisposable
{
    private readonly WatchdogRig _r = new();

    public ClientWatchdogStateTests()
    {
        _r.Call(7);
        _r.Target.Tracking = true;
    }

    public void Dispose() => _r.Dispose();

    private const double Minute = 60;

    private int Logged(string start) => _r.Log.Count(line => line.StartsWith(start, StringComparison.Ordinal));

    private string Line(string start) =>
        _r.Log.LastOrDefault(line => line.StartsWith(start, StringComparison.Ordinal)).ShouldNotBeNull(start);

    // A client lost during a capture or a home: the mount is left going once that ends.
    [Theory]
    [InlineData(WatchdogHold.AutoHome)]
    [InlineData(WatchdogHold.PecCapture)]
    [InlineData(WatchdogHold.DriftAlignment)]
    public void A_hold_does_not_let_a_mount_be_closed(WatchdogHold hold)
    {
        _r.Target.Hold = hold;

        _r.Dog.WouldAct().ShouldBeTrue();

        _r.Target.HeldOpen = true;
        _r.Pass(5);

        _r.Target.Closes.ShouldBe(0);
    }

    [Fact]
    public void A_hold_on_a_parked_mount_keeps_nothing_open()
    {
        _r.Target.Tracking = false;
        _r.Target.Parked = true;
        _r.Target.Hold = WatchdogHold.PecCapture;

        _r.Dog.WouldAct().ShouldBeFalse();
    }

    // A program that has stopped calling: the time it will act no longer moves, so it can be shown.
    [Fact]
    public void Armed_and_quiet_it_says_how_long_until_it_acts()
    {
        _r.Pass(4 * Minute);

        var status = _r.Dog.Status();

        status.State.ShouldBe(WatchdogState.Armed);
        status.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(26 * Minute, 1);
    }

    // While a program keeps asking, the time moves on with every call: there is none to show.
    [Fact]
    public void While_a_program_is_calling_it_says_no_time()
    {
        _r.Pass(4 * Minute);
        _r.Call(7);
        _r.Pass(2);

        _r.Dog.Status().DueIn.ShouldBeNull();
    }

    [Fact]
    public void Once_the_warning_is_up_only_the_countdown_is_given()
    {
        _r.Pass(26 * Minute);

        var status = _r.Dog.Status();

        status.ActingIn.ShouldNotBeNull();
        status.DueIn.ShouldBeNull();
    }

    [Fact]
    public void Not_armed_it_says_no_time()
    {
        _r.Target.Tracking = false;
        _r.Pass(4 * Minute);

        _r.Dog.Status().DueIn.ShouldBeNull();
    }

    [Fact]
    public void With_no_park_position_saved_it_stops_tracking_instead()
    {
        _r.Target.HasParkPosition = false;

        _r.Pass(26 * Minute);

        _r.Open(AlertCatalog.WatchdogWarn(1)).ShouldHaveSingleItem().Message.ShouldContain("will stop tracking");
        _r.Dog.Status().Action.ShouldBe(GoneAction.StopTracking);

        _r.Pass(5 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem().Message.ShouldContain("no park position is saved");
    }

    [Fact]
    public void With_Default_picked_by_name_it_parks_with_none_saved()
    {
        _r.Settings = new WatchdogSettings { On = true, ParkName = "Default" };
        _r.Target.HasParkPosition = false;

        _r.Pass(26 * Minute);

        var warning = _r.Open(AlertCatalog.WatchdogWarn(1)).ShouldHaveSingleItem().Message;
        warning.ShouldContain("will park");
        warning.ShouldNotContain("no park position is saved");
        _r.Dog.Status().Action.ShouldBe(GoneAction.Park);

        _r.Pass(5 * Minute);

        _r.Target.Calls.ShouldBe(["park Default"]);
        Line("Watchdog: settings:").ShouldContain("then park at Default");
    }

    [Fact]
    public void The_status_says_what_it_is_doing()
    {
        using var fresh = new WatchdogRig();
        fresh.Dog.Status().State.ShouldBe(WatchdogState.NoClient);

        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
        _r.Dog.Status().Minutes.ShouldBe(30);

        _r.Target.Hold = WatchdogHold.PecCapture;
        _r.Dog.Status().State.ShouldBe(WatchdogState.Held);
        _r.Dog.Status().Hold.ShouldBe(WatchdogHold.PecCapture);

        _r.Target.Hold = WatchdogHold.None;
        _r.Target.Tracking = false;
        _r.Dog.Status().State.ShouldBe(WatchdogState.NotTracking);

        _r.Target.Parked = true;
        _r.Dog.Status().State.ShouldBe(WatchdogState.Parked);

        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = null };
        _r.Dog.Status().State.ShouldBe(WatchdogState.MovesOnly);

        _r.Settings = new WatchdogSettings();
        _r.Dog.Status().State.ShouldBe(WatchdogState.Off);
    }

    [Theory]
    [InlineData(GoneAction.Park, WatchdogState.DidPark)]
    [InlineData(GoneAction.StopTracking, WatchdogState.DidStopTracking)]
    [InlineData(GoneAction.AlertOnly, WatchdogState.DidAlert)]
    public void The_status_says_what_it_did_and_how_long_ago(GoneAction action, WatchdogState state)
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = action };

        _r.Pass(31 * Minute);
        _r.Pass(10 * Minute);

        var status = _r.Dog.Status();
        status.State.ShouldBe(state);
        status.Minutes.ShouldBeInRange(9, 11);
    }

    [Fact]
    public void A_park_that_fails_is_said_until_someone_is_there_again()
    {
        _r.Target.OnPark = () => Task.FromResult(false);

        _r.Pass(31 * Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.Failed);

        _r.Target.Tracking = true;
        _r.Call(7);

        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
    }

    [Fact]
    public void Its_settings_and_arming_are_logged_once_each_time_they_change()
    {
        _r.Pass(5);

        Logged("Watchdog: settings:").ShouldBe(1);
        Line("Watchdog: settings:").ShouldContain("gone 30 min, then park");
        Logged("Watchdog: armed:").ShouldBe(1);
        Line("Watchdog: armed:").ShouldContain("client 7");

        _r.Target.Parked = true;
        _r.Target.Tracking = false;
        _r.Pass(5);

        Logged("Watchdog: not armed: the mount is parked").ShouldBe(1);

        _r.Target.Parked = false;
        _r.Target.Tracking = true;
        _r.Target.Hold = WatchdogHold.PecCapture;
        _r.Pass(5);

        Logged("Watchdog: held off: a PEC capture is running").ShouldBe(1);

        _r.Settings = new WatchdogSettings { On = false };
        _r.Pass(5);

        Logged("Watchdog: off").ShouldBe(1);
    }

    [Fact]
    public void The_warning_why_it_cleared_and_the_action_are_logged()
    {
        _r.Pass(26 * Minute);

        Line("Watchdog: warning:").ShouldContain("last sign: a call by client 7, 25 min ago");

        _r.Dog.KeepGoing();
        _r.Pass(2);

        Line("Watchdog: warning cleared:").ShouldContain("Keep going");

        _r.Pass(31 * Minute);

        Line("Watchdog: acting:").ShouldContain("park");
        Logged("Watchdog: done: parked").ShouldBe(1);
    }

    [Fact]
    public void A_watched_move_is_logged_to_its_end()
    {
        _r.Target.Rates[0] = 1;
        _r.Dog.MoveStarted(7, Axis.Axis1, 1);
        _r.Dog.MoveEnded(Axis.Axis1);
        _r.Dog.MoveEnded(Axis.Axis1);

        Logged("Watchdog: axis 1 is no longer watched").ShouldBe(1);

        _r.Dog.MoveStarted(7, Axis.Axis1, 1);
        _r.Pass(12);

        Line("Watchdog: stopping axis 1:").ShouldContain("client 7 made no call for 10 s");
    }

    // A park takes minutes. Its task is the test's to end, and the mount slews meanwhile.
    private TaskCompletionSource<bool> AParkThatTakesTime()
    {
        var park = new TaskCompletionSource<bool>();
        _r.Target.OnPark = () =>
        {
            _r.Target.Tracking = false;
            _r.Target.Moving = true;
            return park.Task;
        };
        return park;
    }

    private void Arrive(TaskCompletionSource<bool> park)
    {
        _r.Target.Moving = false;
        _r.Target.Parked = true;
        park.SetResult(true);
        SessionHarness.Until(() => Logged("Watchdog: done: parked") == 1, "the park to be told of");
    }

    [Fact]
    public void While_its_own_park_runs_the_bar_says_it_is_parking()
    {
        var park = AParkThatTakesTime();

        _r.Pass(31 * Minute);

        var status = _r.Dog.Status();
        status.State.ShouldBe(WatchdogState.Acting);
        status.Action.ShouldBe(GoneAction.Park);
        status.ActingIn.ShouldBeNull();
        status.DueIn.ShouldBeNull();
        _r.Dog.Describe().ShouldBe("it is acting");

        Arrive(park);
        _r.Pass(2 * Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.DidPark);
    }

    // Probe B of the review: the bar went to "armed, parks in 30 min" while the mount slewed to park.
    [Fact]
    public void Keep_going_pressed_while_it_parks_does_not_end_the_park_and_the_bar_goes_on_saying_so()
    {
        var park = AParkThatTakesTime();
        _r.Pass(31 * Minute);

        _r.Dog.KeepGoing();
        _r.Pass(5);

        var status = _r.Dog.Status();
        status.State.ShouldBe(WatchdogState.Acting);
        status.DueIn.ShouldBeNull();
        status.ActingIn.ShouldBeNull();
        _r.Target.Calls.ShouldBe(["park"]);
        Line("Watchdog: Keep going was pressed").ShouldContain("it carries on");
        Logged("Watchdog: warning cleared").ShouldBe(0);

        // Afterwards it is the watchdog that parked the mount, and the bar says so.
        Arrive(park);
        _r.Pass(2 * Minute);

        var after = _r.Dog.Status();
        after.State.ShouldBe(WatchdogState.DidPark);
        after.Minutes.ShouldBe(2);
        Line("Watchdog: warning cleared").ShouldContain("it has acted");
    }

    [Fact]
    public void A_use_of_the_pages_while_it_parks_does_not_hide_that_it_parked_the_mount()
    {
        var park = AParkThatTakesTime();
        _r.Pass(31 * Minute);

        _r.Dog.UiTouched();
        _r.Dog.SetGoing();
        _r.Pass(5);

        _r.Dog.Status().State.ShouldBe(WatchdogState.Acting);

        Arrive(park);
        _r.Pass(2 * Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.DidPark);
    }

    // The settings may change while it parks: the bar says what it is doing, not what it would do next time.
    [Fact]
    public void The_bar_says_what_it_is_doing_whatever_the_setting_is_changed_to_meanwhile()
    {
        var park = AParkThatTakesTime();
        _r.Pass(31 * Minute);

        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };

        _r.Dog.Status().Action.ShouldBe(GoneAction.Park);
        Arrive(park);
    }

    // Someone who comes after the park has ended is there: the bar goes back to why it is not armed.
    [Fact]
    public void Keep_going_after_the_park_has_ended_still_counts()
    {
        var park = AParkThatTakesTime();
        _r.Pass(31 * Minute);
        Arrive(park);
        _r.Pass(Minute);
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidPark);

        _r.Dog.KeepGoing();

        _r.Dog.Status().State.ShouldBe(WatchdogState.Parked);
    }
}
