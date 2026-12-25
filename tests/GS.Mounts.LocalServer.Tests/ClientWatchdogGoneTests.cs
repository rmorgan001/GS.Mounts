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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Rule 2: a mount left tracking with no client for a long time (docs/specs/client-watchdog.md).</summary>
public sealed class ClientWatchdogGoneTests : IDisposable
{
    private readonly WatchdogRig _r = new();

    public ClientWatchdogGoneTests()
    {
        // A client has connected and sent a command, and the mount is tracking.
        _r.Call(7);
        _r.Target.Tracking = true;
    }

    public void Dispose() => _r.Dispose();

    private const double Minute = 60;

    private bool Warning => _r.Alerts.All().Any(a => a.Key == AlertCatalog.WatchdogWarn(1) && !a.Resolved);

    [Fact]
    public void It_warns_before_and_parks_at_the_gone_time()
    {
        _r.Pass(24 * Minute);
        Warning.ShouldBeFalse();

        _r.Pass(2 * Minute);
        Warning.ShouldBeTrue();
        _r.Target.Calls.ShouldBeEmpty();
        _r.Alerts.All().Single(a => a.Key == AlertCatalog.WatchdogWarn(1)).Severity.ShouldBe(AlertSeverity.Warning);

        _r.Pass(5 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
        Warning.ShouldBeFalse();
        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem().Severity.ShouldBe(AlertSeverity.Critical);
    }

    [Fact]
    public void The_warning_is_raised_once_not_every_second()
    {
        _r.Pass(28 * Minute);

        _r.Open(AlertCatalog.WatchdogWarn(1)).ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    [Fact]
    public void A_move_that_will_not_stop_before_a_stop_tracking_is_a_failure_not_silence()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };
        _r.Target.Rates[0] = 1.5;
        _r.Target.OnStopAxis = _ => Task.FromResult(false);

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldContain("stop all");
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_client_call_cancels_the_warning_and_the_action()
    {
        _r.Pass(26 * Minute);
        Warning.ShouldBeTrue();

        _r.Call(7);
        _r.Pass(1);
        Warning.ShouldBeFalse();
        _r.Pass(25 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Keep_going_cancels_them_too()
    {
        _r.Pass(26 * Minute);

        _r.Dog.UiTouched();
        _r.Pass(1);

        Warning.ShouldBeFalse();
        _r.Pass(25 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(5 * Minute);
        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void UI_presence_off_ignores_it()
    {
        _r.Settings = new WatchdogSettings { On = true, UiCountsAsPresence = false };
        _r.Pass(20 * Minute);

        _r.Dog.UiTouched();
        _r.Pass(11 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void A_slot_only_the_web_ui_used_is_never_acted_on()
    {
        using var other = new WatchdogRig();
        other.Target.Tracking = true;

        other.Pass(120 * Minute);

        other.Target.Calls.ShouldBeEmpty();
        other.Alerts.All().ShouldBeEmpty();
    }

    [Fact]
    public void A_parked_mount_is_never_acted_on()
    {
        _r.Target.Parked = true;
        _r.Target.Tracking = false;

        _r.Pass(120 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Alerts.All().ShouldBeEmpty();
    }

    [Fact]
    public void A_mount_that_is_not_tracking_or_moving_is_left_alone()
    {
        _r.Target.Tracking = false;

        _r.Pass(120 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void A_mount_that_is_slewing_without_tracking_is_acted_on()
    {
        _r.Target.Tracking = false;
        _r.Target.Moving = true;

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldContain("park");
    }

    [Fact]
    public void Auto_home_a_PEC_capture_or_a_drift_alignment_holds_it_off_and_the_whole_warning_follows()
    {
        _r.Target.Busy = true;
        _r.Pass(60 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        Warning.ShouldBeFalse();

        _r.Target.Busy = false;
        _r.Pass(1);

        _r.Target.Calls.ShouldBeEmpty("the whole warning comes first");
        Warning.ShouldBeTrue();
        _r.Dog.Status().ActingIn.ShouldNotBeNull().TotalSeconds.ShouldBe(5 * Minute, 2);
        _r.Pass(4 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(1 * Minute + 2);
        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Shortening_the_gone_time_still_gives_the_whole_warning_first()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = 240 };
        _r.Pass(60 * Minute);

        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = 30 };
        _r.Pass(1);

        _r.Target.Calls.ShouldBeEmpty();
        Warning.ShouldBeTrue();
        _r.Dog.Status().ActingIn.ShouldNotBeNull().TotalSeconds.ShouldBe(5 * Minute, 2);
        _r.Pass(5 * Minute + 2);
        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Turning_the_watchdog_off_drops_its_warning()
    {
        _r.Pass(26 * Minute);

        _r.Settings = new WatchdogSettings { On = false };
        _r.Pass(1);

        Warning.ShouldBeFalse();
    }

    [Fact]
    public void Keep_going_counts_even_when_using_the_web_pages_does_not()
    {
        _r.Settings = new WatchdogSettings { On = true, UiCountsAsPresence = false };
        _r.Pass(26 * Minute);
        _r.Open(AlertCatalog.WatchdogWarn(1)).Single().Message.ShouldContain("Keep going");

        _r.Dog.KeepGoing();
        _r.Pass(1);

        Warning.ShouldBeFalse();
        _r.Pass(25 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(5 * Minute);
        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Unparking_restarts_the_timer()
    {
        _r.Pass(10 * Minute);
        _r.Target.Parked = true;
        _r.Target.Tracking = false;
        _r.Pass(40 * Minute);

        // Unparked by hand at 50 minutes: the client's last call was 50 minutes ago.
        _r.Target.Parked = false;
        _r.Target.Tracking = true;
        _r.Dog.Unparked();
        _r.Pass(29 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void The_gone_time_is_the_one_set()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = 60, WarnMinutes = 10 };

        _r.Pass(59 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Gone_minutes_null_means_off()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneMinutes = null };

        _r.Pass(600 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Alerts.All().ShouldBeEmpty();
    }

    [Fact]
    public void Warn_minutes_zero_gives_no_warning()
    {
        _r.Settings = new WatchdogSettings { On = true, WarnMinutes = 0 };

        _r.Pass(29 * Minute);
        _r.Alerts.All().ShouldBeEmpty();
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void It_parks_at_the_position_chosen()
    {
        _r.Settings = new WatchdogSettings { On = true, ParkName = "Roof" };

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park Roof"]);
    }

    [Fact]
    public void Stop_tracking_action()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Target.Tracking.ShouldBeFalse();
        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void Alert_only_leaves_the_mount_tracking_and_says_so_once()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.AlertOnly };

        _r.Pass(31 * Minute);
        _r.Pass(60 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Target.Tracking.ShouldBeTrue();
        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    [Fact]
    public void A_park_by_the_watchdog_closes_a_mount_nobody_uses()
    {
        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
        SessionHarness.Until(() => _r.Target.Closes == 1, "the mount to be closed");
    }

    [Fact]
    public void Stopping_tracking_closes_it_too()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };

        _r.Pass(31 * Minute);

        SessionHarness.Until(() => _r.Target.Closes == 1, "the mount to be closed");
    }

    [Fact]
    public void A_failed_park_and_the_alert_only_action_do_not_close_the_mount_themselves()
    {
        // Each action is over when the watchdog says what it did. A close is asked for before that or not at all, so
        // none asked for by then is none to come.
        void Over(WatchdogState did) =>
            SessionHarness.Until(() => _r.Dog.Status().State == did, $"the watchdog to say {did}");

        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.AlertOnly };
        _r.Pass(31 * Minute);
        Over(WatchdogState.DidAlert);
        _r.Target.Closes.ShouldBe(0);
        _r.Settings = new WatchdogSettings { On = true };
        _r.Target.OnPark = () => Task.FromResult(false);
        _r.Call(1);

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldContain("stop tracking");
        Over(WatchdogState.Failed);
        _r.Target.Closes.ShouldBe(0);
    }

    [Fact]
    public void A_mount_held_open_for_Rule_2_stays_until_there_is_nothing_left_for_it_to_do()
    {
        _r.Target.HeldOpen = true;

        _r.Pass(10 * Minute);

        _r.Target.Closes.ShouldBe(0, "it is tracking and will be parked at the gone-time");
    }

    [Fact]
    public void A_held_mount_is_closed_when_it_stops_tracking_by_itself()
    {
        _r.Target.HeldOpen = true;
        _r.Pass(Minute);

        _r.Target.Tracking = false;
        _r.Pass(2);

        SessionHarness.Until(() => _r.Target.Closes >= 1, "the mount to be closed");
    }

    [Fact]
    public void A_held_mount_is_closed_when_the_watchdog_is_turned_off()
    {
        _r.Target.HeldOpen = true;
        _r.Pass(Minute);

        _r.Settings = new WatchdogSettings { On = false };
        _r.Pass(2);

        SessionHarness.Until(() => _r.Target.Closes >= 1, "the mount to be closed");
    }

    [Fact]
    public void A_held_mount_is_closed_once_Rule_2_has_acted_and_has_nothing_more_to_do()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.AlertOnly };
        _r.Target.HeldOpen = true;

        _r.Pass(31 * Minute);

        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem();
        SessionHarness.Until(() => _r.Target.Closes >= 1, "the mount to be closed");
    }

    [Fact]
    public void A_close_that_came_to_nothing_is_tried_again_while_the_mount_is_still_held()
    {
        _r.Target.HeldOpen = true;
        _r.Pass(Minute);
        _r.Target.Tracking = false;

        // A tick a time, with the pause between ticks the real timer has.
        SessionHarness.Until(() =>
        {
            _r.Pass(1);
            return _r.Target.Closes >= 2;
        }, "the close to be tried again", 60);
    }

    [Fact]
    public void A_mount_not_held_open_is_left_to_its_clients()
    {
        _r.Target.Tracking = false;

        _r.Pass(5 * Minute);

        _r.Target.Closes.ShouldBe(0);
    }

    [Fact]
    public void A_move_in_progress_is_stopped_before_the_park()
    {
        _r.Target.Rates[0] = 1.5;

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["stop Axis1", "park"]);
    }

    [Fact]
    public void A_failed_park_stops_tracking_and_both_axes_and_raises_failed()
    {
        _r.Target.OnPark = () => Task.FromResult(false);

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park", "stop all", "stop tracking"]);
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldHaveSingleItem().Severity.ShouldBe(AlertSeverity.Critical);
    }

    [Fact]
    public void A_park_that_throws_is_a_failed_park()
    {
        _r.Target.OnPark = () => throw new InvalidOperationException("no link");

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park", "stop all", "stop tracking"]);
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_failed_park_still_sends_the_emergency_stop_when_stopping_tracking_throws()
    {
        _r.Target.OnPark = () => Task.FromResult(false);
        _r.Target.OnStopTracking = () => throw new InvalidOperationException("link down");

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldContain("stop all");
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_park_somebody_stopped_is_not_a_failure_and_the_wait_starts_again()
    {
        _r.Target.OnPark = () => throw new OperationCanceledException();

        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park"], "nothing more is done to a mount somebody has taken in hand");
        _r.Target.Tracking.ShouldBeTrue();
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldBeEmpty();
        var told = _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem();
        told.Severity.ShouldBe(AlertSeverity.Warning);
        told.Message.ShouldContain("not parked");

        // Whoever stopped it was there then; if nobody comes again it is warned and parked as before.
        _r.Target.OnPark = null;
        // It was stopped at 30 minutes and it is now 31: the warning is due at 55.
        _r.Pass(23 * Minute);
        Warning.ShouldBeFalse();
        _r.Target.Calls.ShouldBe(["park"]);
        _r.Pass(7 * Minute);
        _r.Target.Calls.ShouldBe(["park", "park"]);
    }

    [Fact]
    public void A_park_cut_short_by_the_mount_closing_is_not_a_failure()
    {
        _r.Target.OnPark = () =>
        {
            _r.Dog.Dispose();
            throw new InvalidOperationException("The mount is not connected");
        };

        _r.Pass(31 * Minute);

        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldBeEmpty();
    }

    [Fact]
    public void A_client_in_a_long_call_is_there_however_long_the_call()
    {
        _r.Clients.Enter(7, _r.Now);

        _r.Pass(120 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Alerts.All().ShouldBeEmpty();
    }

    [Fact]
    public void A_stop_that_never_answers_is_a_failure_after_the_deadline()
    {
        using var quick = new WatchdogRig(TimeSpan.FromMilliseconds(100));
        quick.Call(7);
        quick.Target.Tracking = true;
        quick.Target.Rates[0] = 1.0;
        quick.Target.OnStopAxis = _ => new TaskCompletionSource<bool>().Task;

        quick.Pass(31 * Minute);
        SessionHarness.Until(() => quick.Open(AlertCatalog.WatchdogFailed(1)).Count > 0, "the failure");

        quick.Target.Calls.ShouldContain("stop all");
    }

    [Fact]
    public void A_held_slot_is_tried_again()
    {
        var held = true;
        _r.Target.OnPark = () => held ? throw new MountSuspendedException("asleep") : Task.FromResult(true);

        _r.Pass(31 * Minute);
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldBeEmpty();
        held = false;
        _r.Pass(2);

        _r.Target.Calls.Count(c => c == "park").ShouldBeGreaterThan(1);
        _r.Open(AlertCatalog.WatchdogGone(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void It_acts_again_only_after_something_new_happens()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.AlertOnly };
        _r.Pass(31 * Minute);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(1);

        _r.Call(7);
        _r.Pass(31 * Minute);

        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(2);
    }

    [Fact]
    public void An_open_browser_with_no_action_is_not_presence()
    {
        // Nothing in the watchdog reads whether a page is open: only UiTouched counts.
        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void After_a_wake_the_timer_starts_again()
    {
        _r.Pass(29 * Minute);
        _r.Now += 3 * 3600 * WatchdogRig.PerSecond;

        _r.Dog.Restart();
        _r.Dog.Tick();
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(29 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Off_means_off()
    {
        _r.Settings = new WatchdogSettings { On = false };

        _r.Pass(120 * Minute);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Alerts.All().ShouldBeEmpty();
    }

    [Fact]
    public void The_status_names_the_clients_and_counts_down_once_the_warning_is_up()
    {
        _r.Pass(10);
        _r.Call(8);
        _r.Pass(2);

        var early = _r.Dog.Status();
        early.Clients.Select(c => c.SecondsAgo).Order().ToArray().ShouldBe([2, 12]);
        early.ActingIn.ShouldBeNull();

        _r.Pass(26 * Minute);
        var warned = _r.Dog.Status();
        warned.Action.ShouldBe(GoneAction.Park);
        // Client 8 called 26 minutes and 2 seconds ago: 30 minutes less that.
        warned.ActingIn.ShouldNotBeNull().TotalSeconds.ShouldBe(4 * Minute - 2, 1);
    }

    [Fact]
    public void The_status_is_empty_when_the_watchdog_is_off()
    {
        _r.Settings = new WatchdogSettings { On = false };

        _r.Dog.Status().Clients.ShouldBeEmpty();
        _r.Dog.Status().ActingIn.ShouldBeNull();
    }
}
