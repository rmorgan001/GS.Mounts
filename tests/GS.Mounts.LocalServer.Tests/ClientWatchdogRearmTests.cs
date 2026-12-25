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
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Rule 2 after it has acted: a command from the web pages that sets the mount going arms it again, whether or not
/// using the web pages counts (docs/specs/client-watchdog.md).
/// </summary>
public sealed class ClientWatchdogRearmTests : IDisposable
{
    private readonly WatchdogRig _r = new();

    public ClientWatchdogRearmTests()
    {
        // A client has connected and sent a command, and the mount is tracking.
        _r.Call(7);
        _r.Target.Tracking = true;
    }

    public void Dispose() => _r.Dispose();

    private const double Minute = 60;

    private static WatchdogSettings NotCounting(GoneAction action = GoneAction.StopTracking) =>
        new() { On = true, GoneAction = action, UiCountsAsPresence = false };

    private bool Warning => _r.Alerts.All().Any(a => a.Key == AlertCatalog.WatchdogWarn(1) && !a.Resolved);

    // What the panel does for tracking turned on, a GoTo or a move: the command is a use of the pages too.
    private void PagesSetItGoing()
    {
        _r.Dog.UiTouched();
        _r.Target.Tracking = true;
        _r.Dog.SetGoing();
    }

    [Fact]
    public void Tracking_turned_on_from_the_pages_arms_it_again_when_the_pages_do_not_count()
    {
        _r.Settings = NotCounting();
        _r.Pass(31 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidStopTracking);

        PagesSetItGoing();

        // The bar says armed with the whole gone-time to run, not what it did before.
        var armed = _r.Dog.Status();
        armed.State.ShouldBe(WatchdogState.Armed);
        armed.Minutes.ShouldBe(30);
        armed.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(30 * Minute, 1);

        // Nothing at once, though the client's last call is long past: the warning first, at 25 minutes.
        _r.Pass(24 * Minute);
        Warning.ShouldBeFalse();
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
        _r.Pass(2 * Minute);
        Warning.ShouldBeTrue();
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Dog.Status().ActingIn.ShouldNotBeNull().TotalSeconds.ShouldBe(4 * Minute, 2);

        _r.Pass(5 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
        Warning.ShouldBeFalse();
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidStopTracking);
    }

    // The probe of the review: it stayed "stopped tracking 181 min ago" with the mount tracking.
    [Fact]
    public void A_mount_set_going_from_the_pages_is_not_left_going_for_hours()
    {
        _r.Settings = NotCounting();
        _r.Pass(31 * Minute);

        PagesSetItGoing();
        _r.Pass(180 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
        _r.Target.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_park_with_no_position_saved_is_armed_again_the_same_way()
    {
        _r.Settings = NotCounting(GoneAction.Park);
        _r.Target.HasParkPosition = false;
        _r.Pass(31 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking"]);

        PagesSetItGoing();
        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
        _r.Pass(31 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    // Alert only leaves the mount tracking: a GoTo from the pages is what says someone took it in hand.
    [Fact]
    public void A_slew_from_the_pages_after_an_alert_only_arms_it_again()
    {
        _r.Settings = NotCounting(GoneAction.AlertOnly);
        _r.Pass(31 * Minute);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(1);
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);

        PagesSetItGoing();

        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
        _r.Pass(29 * Minute);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(1);
        _r.Pass(2 * Minute);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(2);
    }

    [Fact]
    public void A_use_of_the_pages_that_sets_nothing_going_does_not_arm_it_again_when_the_pages_do_not_count()
    {
        _r.Settings = NotCounting(GoneAction.AlertOnly);
        _r.Pass(31 * Minute);

        _r.Dog.UiTouched();
        _r.Pass(60 * Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(1);
    }

    [Fact]
    public void Before_it_has_acted_a_command_from_the_pages_does_not_hold_it_off_when_the_pages_do_not_count()
    {
        _r.Settings = NotCounting();
        _r.Pass(20 * Minute);

        PagesSetItGoing();
        _r.Pass(11 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking"]);
    }

    [Fact]
    public void An_open_page_does_not_hold_it_off_after_it_is_armed_again()
    {
        _r.Settings = NotCounting();
        _r.Pass(31 * Minute);
        PagesSetItGoing();
        _r.Pass(20 * Minute);

        // The page is used, but nothing is set going: the wait still runs from the command.
        _r.Dog.UiTouched();
        _r.Pass(11 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    // Until a client or Keep going is heard again, the pages are all there is: each such command is the owner's wish.
    [Fact]
    public void Each_command_that_sets_it_going_starts_the_wait_again_while_only_the_pages_have_it()
    {
        _r.Settings = NotCounting();
        _r.Pass(31 * Minute);
        PagesSetItGoing();
        _r.Pass(20 * Minute);

        PagesSetItGoing();
        _r.Pass(29 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    // After its own park the owner unparks from the pages and sets the mount going from them later. The unpark is
    // not a client heard again: each command that follows is still the owner's wish, as after a stop of tracking.
    [Fact]
    public void After_its_own_park_a_later_command_from_the_pages_starts_the_whole_wait_again()
    {
        _r.Settings = NotCounting(GoneAction.Park);
        _r.Pass(31 * Minute);
        _r.Target.Parked.ShouldBeTrue();

        // The unpark from the pages, as the panel and then the session tell of it. Tracking is left off.
        _r.Dog.UiTouched();
        _r.Target.Parked = false;
        _r.Dog.SetGoing();
        _r.Dog.Unparked();
        _r.Pass(26 * Minute);
        var calls = _r.Target.Calls.ToArray();

        PagesSetItGoing();

        // The whole gone-time from this command, not what is left of it since the unpark.
        var armed = _r.Dog.Status();
        armed.State.ShouldBe(WatchdogState.Armed);
        armed.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(30 * Minute, 1);
        _r.Pass(24 * Minute);
        Warning.ShouldBeFalse();
        _r.Target.Calls.ShouldBe(calls);

        _r.Pass(2 * Minute);
        Warning.ShouldBeTrue();
        _r.Pass(5 * Minute);
        _r.Target.Parked.ShouldBeTrue();
    }

    // An unpark by a program is a call of that program, and ends it as any call does.
    [Fact]
    public void After_its_own_park_an_unpark_by_a_client_stops_the_pages_counting()
    {
        _r.Settings = NotCounting(GoneAction.Park);
        _r.Pass(31 * Minute);
        _r.Target.Parked.ShouldBeTrue();

        _r.Call(7);
        _r.Target.Parked = false;
        _r.Dog.Unparked();
        _r.Pass(26 * Minute);

        PagesSetItGoing();

        // Nothing starts again: the wait runs from the client's call, 26 minutes ago, so the warning is due.
        _r.Pass(Minute);
        Warning.ShouldBeTrue();
    }

    [Fact]
    public void Once_a_client_calls_again_the_pages_stop_counting()
    {
        _r.Settings = NotCounting();
        _r.Pass(31 * Minute);
        PagesSetItGoing();
        _r.Pass(Minute);
        _r.Call(7);
        _r.Pass(20 * Minute);

        PagesSetItGoing();
        _r.Pass(11 * Minute);

        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    // Scenario D of the review: the pages armed it again while they counted, and the box is then unticked.
    [Fact]
    public void Unticking_the_box_does_not_undo_the_pages_having_armed_it_again()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };
        _r.Pass(31 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        PagesSetItGoing();
        _r.Pass(Minute);
        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);

        _r.Settings = NotCounting();
        _r.Pass(Minute);

        var status = _r.Dog.Status();
        status.State.ShouldBe(WatchdogState.Armed);
        status.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(28 * Minute, 1);
        _r.Pass(22 * Minute);
        Warning.ShouldBeFalse();
        _r.Pass(2 * Minute);
        Warning.ShouldBeTrue();
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Pass(5 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    // The same when what armed it again was any use of the pages, as after an alert only.
    [Fact]
    public void Unticking_the_box_does_not_undo_it_after_an_alert_only_either()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.AlertOnly };
        _r.Pass(31 * Minute);
        _r.Dog.UiTouched();
        _r.Pass(Minute);
        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);

        _r.Settings = NotCounting(GoneAction.AlertOnly);
        _r.Pass(Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.Armed);
        _r.Pass(29 * Minute);
        _r.Open(AlertCatalog.WatchdogGone(1)).Single().Count.ShouldBe(2);
    }

    // The box ticked and unticked with no use of the pages between: nobody came, so it is as it was. An alert only
    // leaves the mount tracking, and what the bar says of it is true at each step.
    [Fact]
    public void Ticking_and_unticking_the_box_with_no_use_of_the_pages_between_arms_nothing()
    {
        _r.Settings = NotCounting(GoneAction.AlertOnly);
        _r.Pass(31 * Minute);
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);
        // A use of the pages that sets nothing going, while they do not count.
        _r.Dog.UiTouched();
        _r.Pass(1 * Minute);
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);

        // Ticked: that use counts now, and the bar says armed, which it is: the wait runs from that use.
        _r.Settings = _r.Settings with { UiCountsAsPresence = true };
        var ticked = _r.Dog.Status();
        ticked.State.ShouldBe(WatchdogState.Armed);
        ticked.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(29 * Minute, 2);
        _r.Pass(10);

        // Unticked: it has acted, as before, and does nothing more until someone comes.
        _r.Settings = _r.Settings with { UiCountsAsPresence = false };
        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);
        _r.Pass(120 * Minute);

        _r.Dog.Status().State.ShouldBe(WatchdogState.DidAlert);
        Warning.ShouldBeFalse();
        _r.Alerts.All().Single(a => a.Key == AlertCatalog.WatchdogGone(1)).Count.ShouldBe(1);
        _r.Target.Tracking.ShouldBeTrue();
        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void With_the_pages_counting_it_is_armed_again_as_before()
    {
        _r.Settings = new WatchdogSettings { On = true, GoneAction = GoneAction.StopTracking };
        _r.Pass(31 * Minute);

        PagesSetItGoing();

        var status = _r.Dog.Status();
        status.State.ShouldBe(WatchdogState.Armed);
        status.DueIn.ShouldNotBeNull().TotalSeconds.ShouldBe(30 * Minute, 1);
        // Any use of the pages still starts the wait again.
        _r.Pass(20 * Minute);
        _r.Dog.UiTouched();
        _r.Pass(29 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking"]);
        _r.Pass(2 * Minute);
        _r.Target.Calls.ShouldBe(["stop tracking", "stop tracking"]);
    }

    [Fact]
    public void With_the_pages_counting_a_command_before_it_acts_holds_it_off_as_any_use_does()
    {
        _r.Pass(20 * Minute);

        PagesSetItGoing();
        _r.Pass(29 * Minute);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2 * Minute);

        _r.Target.Calls.ShouldBe(["park"]);
    }

    [Fact]
    public void Off_means_no_stamp_is_kept()
    {
        _r.Settings = new WatchdogSettings { On = false };

        _r.Dog.SetGoing();

        _r.Dog.LastSetGoing.ShouldBe(0);
    }
}
