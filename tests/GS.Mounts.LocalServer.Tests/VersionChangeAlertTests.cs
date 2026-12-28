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
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What a change of version has to say is an alert until it is acknowledged, also across restarts
/// (docs/specs/settings-backups.md). A change of version is made by setting the note, and the next start by a new
/// alert service and a new note over the same files.
/// </summary>
public sealed class VersionChangeAlertTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeTimeProvider _time = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-version-" + Guid.NewGuid().ToString("N"));

    public VersionChangeAlertTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private AlertService Service() => new(_h.Monitor, _time, Path.Combine(_folder, "notices.json"));

    private VersionChangeNote Note() => new(_folder);

    private void ChangeOfVersion(string said) => Note().Set(said).ShouldBeTrue();

    // A start of the server: a note of its own, read from the folder, and watched.
    private VersionChangeNote Start(IAlertService alerts)
    {
        var note = Note();
        VersionChangeAlert.Watch(alerts, note);
        return note;
    }

    private static List<Alert> Said(IAlertService alerts) =>
        [.. alerts.All().Where(a => a.Key == AlertCatalog.SettingsVersionChange)];

    // Every one the owner has yet to read, whether or not it has ended: what the list and the badge show.
    private static List<Alert> Unread(IAlertService alerts) => [.. Said(alerts).Where(a => a.Unread)];

    // The service tells of a change at most so often, and the last one once that time is up.
    private void Told() => _time.Advance(AlertService.Throttle);

    [Fact]
    public void A_change_of_version_raises_one_warning_with_what_was_done()
    {
        ChangeOfVersion("The settings of 0.1.14 were put back.");
        using var alerts = Service();

        Start(alerts);
        Told();

        var alert = alerts.All().ShouldHaveSingleItem();
        (alert.Key, alert.Severity, alert.Slot, alert.Category, alert.Message).ShouldBe(
            (AlertCatalog.SettingsVersionChange, AlertSeverity.Warning, null, "Settings",
                "The settings of 0.1.14 were put back."));
        (alert.Open, alert.Kind).ShouldBe((true, AlertKind.Condition));
        Note().Pending.ShouldBe("The settings of 0.1.14 were put back.");
    }

    [Fact]
    public void Something_else_changing_does_not_take_it_as_acknowledged()
    {
        ChangeOfVersion("Put back.");
        using var alerts = Service();
        Start(alerts);

        alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Warning, null, "Server", "The clock is out");
        Told();

        Said(alerts).ShouldHaveSingleItem().Open.ShouldBeTrue();
        Note().Pending.ShouldBe("Put back.");
    }

    [Fact]
    public void Not_acknowledged_it_is_raised_again_at_the_next_start()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service()) Start(first);

        using var next = Service();
        Start(next);
        Told();

        var again = Unread(next).ShouldHaveSingleItem();
        (again.Message, again.Open).ShouldBe(("Put back.", true));
    }

    [Fact]
    public void Three_starts_without_acknowledging_leave_one_unread_entry_of_it()
    {
        ChangeOfVersion("Put back.");
        long before = 0;
        for (var start = 1; start <= 2; start++)
        {
            using var earlier = Service();
            Start(earlier);
            var id = Said(earlier).ShouldHaveSingleItem().Id;
            // The number of one left out is not given out again.
            id.ShouldBeGreaterThan(before);
            before = id;
        }

        using var third = Service();
        Start(third);
        Told();

        var alert = Said(third).ShouldHaveSingleItem();
        (alert.Message, alert.Open).ShouldBe(("Put back.", true));
        alert.Id.ShouldBeGreaterThan(before);
    }

    [Fact]
    public void Acknowledged_after_several_starts_nothing_of_it_is_left_unread()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service()) Start(first);
        using (var second = Service()) Start(second);
        using (var third = Service())
        {
            Start(third);
            third.Acknowledge(Said(third).Single(a => a.Open).Id);
            Told();
        }

        using var next = Service();
        Start(next);

        var history = Said(next).ShouldHaveSingleItem();
        (history.Message, history.Unread, history.Open).ShouldBe(("Put back.", false, false));
    }

    [Fact]
    public void Another_notice_not_read_is_loaded_at_the_next_start_as_before()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service())
        {
            Start(first);
            first.Raise(AlertCatalog.ServerClock, AlertSeverity.Warning, null, "Server", "The clock is out");
        }

        using var next = Service();

        var other = next.All().Single(a => a.Key == AlertCatalog.ServerClock);
        (other.Message, other.Unread, other.Resolved).ShouldBe(("The clock is out", true, true));
    }

    [Fact]
    public void Acknowledged_it_is_not_raised_at_the_next_start()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service())
        {
            Start(first);
            first.Acknowledge(Said(first).Single().Id);
            Told();

            Said(first).ShouldHaveSingleItem().Resolved.ShouldBeTrue();
            Note().Pending.ShouldBeNull();
        }

        using var next = Service();
        Start(next);

        Said(next).ShouldHaveSingleItem().Unread.ShouldBeFalse();
    }

    [Fact]
    public void Acknowledged_with_all_the_others_it_is_not_raised_at_the_next_start()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service())
        {
            first.Raise(AlertCatalog.ServerClock, AlertSeverity.Warning, null, "Server", "The clock is out");
            Start(first);
            first.AcknowledgeAll();
            Told();
        }

        using var next = Service();
        Start(next);

        Said(next).ShouldHaveSingleItem().Unread.ShouldBeFalse();
    }

    [Fact]
    public void Acknowledged_after_it_was_raised_again_it_is_not_raised_a_third_time()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service()) Start(first);
        using (var second = Service())
        {
            Start(second);
            second.Acknowledge(Unread(second).ShouldHaveSingleItem().Id);
            Told();
        }

        using var third = Service();
        Start(third);

        Unread(third).ShouldBeEmpty();
        Note().Pending.ShouldBeNull();
    }

    [Fact]
    public void A_second_change_before_it_is_acknowledged_says_the_second()
    {
        ChangeOfVersion("The first.");
        using (var first = Service()) Start(first);

        ChangeOfVersion("The second.");
        using var next = Service();
        Start(next);

        var alert = Unread(next).ShouldHaveSingleItem();
        (alert.Message, alert.Open).ShouldBe(("The second.", true));
    }

    [Fact]
    public void It_has_no_group_and_so_is_never_sent_to_a_phone() =>
        AlertGroups.Of(AlertCatalog.SettingsVersionChange).ShouldBeNull();

    [Fact]
    public void With_nothing_to_say_nothing_is_raised_and_nothing_is_listened_for()
    {
        using var service = Service();
        var alerts = new Watched(service);

        Start(alerts);

        alerts.All().ShouldBeEmpty();
        alerts.Listeners.ShouldBe(0);
    }

    [Fact]
    public void An_alert_that_is_no_longer_held_is_not_taken_as_acknowledged()
    {
        ChangeOfVersion("Put back.");
        using var service = Service();
        var alerts = new Watched(service);
        Start(alerts);

        alerts.HoldsNothing = true;
        alerts.Tell();

        Note().Pending.ShouldBe("Put back.");
        alerts.Resolved.ShouldBe(0);
        alerts.Listeners.ShouldBe(1);
    }

    [Fact]
    public void Told_again_while_it_resolves_and_after_it_resolves_once_and_stops_listening()
    {
        ChangeOfVersion("Put back.");
        using var service = Service();
        var alerts = new Watched(service);
        Start(alerts);
        var listener = alerts.Listener.ShouldNotBeNull();
        // As the service does when the change that resolving makes is told at once.
        alerts.Resolving = () => listener(alerts, EventArgs.Empty);

        service.Acknowledge(Said(service).Single().Id);
        Told();
        // As a telling already under way on another thread does.
        listener(alerts, EventArgs.Empty);

        alerts.Resolved.ShouldBe(1);
        alerts.Listeners.ShouldBe(0);
    }

    [Fact]
    public void An_alert_acknowledged_while_the_note_is_held_is_resolved_and_does_not_come_back()
    {
        ChangeOfVersion("Put back.");
        using (var first = Service())
        {
            var note = Start(first);
            // Held so that it can be read but not replaced or deleted.
            using var held = new FileStream(
                Path.Combine(_folder, VersionChangeNote.Name), FileMode.Open, FileAccess.Read, FileShare.Read);
            first.Acknowledge(Said(first).Single().Id);
            Told();

            Said(first).ShouldHaveSingleItem().Resolved.ShouldBeTrue();
            note.Pending.ShouldBeNull();
        }

        Note().Pending.ShouldBeNull();
        using var next = Service();
        Start(next);

        Unread(next).ShouldBeEmpty();
    }

    // The service has yet to tell of the acknowledgement: that waits on a clock that stands still here.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_acknowledgement_just_before_the_server_stops_counts(bool acknowledged)
    {
        ChangeOfVersion("Put back.");
        using (var first = Service())
        {
            using var watching = VersionChangeAlert.Watch(first, Note());
            Told();
            first.Raise(AlertCatalog.ServerClock, AlertSeverity.Warning, null, "Server", "The clock is out");
            if (acknowledged) first.Acknowledge(Said(first).Single().Id);
            Note().Pending.ShouldBe("Put back.");
        }

        Note().Pending.ShouldBe(acknowledged ? null : "Put back.");
        using var next = Service();
        Start(next);
        Unread(next).Count.ShouldBe(acknowledged ? 0 : 1);
    }

    [Fact]
    public void Once_the_watching_ends_nothing_is_listened_for()
    {
        ChangeOfVersion("Put back.");
        using var service = Service();
        var alerts = new Watched(service);

        VersionChangeAlert.Watch(alerts, Note()).Dispose();

        alerts.Listeners.ShouldBe(0);
        alerts.Resolved.ShouldBe(0);
    }

    // The start's own result has the text when the note's file is held.
    [Fact]
    public void With_the_note_held_at_the_start_what_this_start_did_is_said_all_the_same()
    {
        ChangeOfVersion("An earlier one.");
        VersionChangeNote note;
        using var alerts = Service();
        using (new FileStream(
                   Path.Combine(_folder, VersionChangeNote.Name), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            note = Note();
            note.Pending.ShouldBeNull();

            VersionChangeAlert.Watch(alerts, note, "Put back.");
        }

        Said(alerts).ShouldHaveSingleItem().Message.ShouldBe("Put back.");
        // Let go of since, it is cleared as any other.
        alerts.Acknowledge(Said(alerts).Single().Id);
        Told();
        Said(alerts).ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        Note().Pending.ShouldBeNull();
    }

    // Held a moment ago and not now: it is on file for the next start too.
    [Fact]
    public void What_the_note_lacks_and_can_take_again_is_said_at_the_next_start_too()
    {
        using (var first = Service())
            VersionChangeAlert.Watch(first, Note(), "Put back.");

        using var next = Service();
        Start(next);

        Unread(next).ShouldHaveSingleItem().Message.ShouldBe("Put back.");
    }

    [Fact]
    public void With_the_same_in_the_note_and_from_this_start_one_notice_is_raised()
    {
        ChangeOfVersion("Put back.");
        using var alerts = Service();

        VersionChangeAlert.Watch(alerts, Note(), "Put back.");

        Said(alerts).ShouldHaveSingleItem().Count.ShouldBe(1);
    }

    // An earlier notice was never read, and the note was held while this start made its change and not since.
    [Fact]
    public void What_this_start_did_is_said_and_not_an_earlier_notice()
    {
        ChangeOfVersion("An earlier one.");
        VersionChangeNote note;
        using (new FileStream(
                   Path.Combine(_folder, VersionChangeNote.Name), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            note = Note();
            note.Set("Put back.").ShouldBeTrue();
        }
        using var alerts = Service();

        VersionChangeAlert.Watch(alerts, note, "Put back.");

        Said(alerts).ShouldHaveSingleItem().Message.ShouldBe("Put back.");
        Note().Pending.ShouldBe("Put back.");
    }

    // A page opened after the start, which every page is, with the choices of a new user. A mount's own pages show no
    // warnings by default.
    private ToastsViewModel Page(IAlertService alerts)
    {
        var corner = new ToastsViewModel(alerts, _time) { Shows = new PageNoticeSettings().Shows };
        corner.Refresh();
        return corner;
    }

    // The X of its message, in the corner of a page.
    [Fact]
    public void Closing_its_message_acknowledges_it_and_it_is_not_raised_at_the_next_start()
    {
        using (var first = Service())
        {
            ChangeOfVersion("Put back.");
            Start(first);
            var corner = Page(first);
            var other = Page(first);

            var shown = corner.Shown.ShouldHaveSingleItem();
            (shown.Alert.Message, shown.Until).ShouldBe(("Put back.", null));
            corner.Dismiss(shown.Alert.Id, read: true);
            Told();

            corner.Shown.ShouldBeEmpty();
            Said(first).ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
            Note().Pending.ShouldBeNull();
            corner.Refresh();
            corner.Shown.ShouldBeEmpty();
            // Another page that had it, and one opened now.
            other.Refresh();
            other.Shown.ShouldBeEmpty();
            Page(first).Shown.ShouldBeEmpty();
        }

        using var next = Service();
        Start(next);

        Unread(next).ShouldBeEmpty();
        Page(next).Shown.ShouldBeEmpty();
    }

    [Fact]
    public void Its_message_stays_until_it_is_closed_or_marked_read_elsewhere()
    {
        using var alerts = Service();
        ChangeOfVersion("Put back.");
        Start(alerts);
        var corner = Page(alerts);

        _time.Advance(TimeSpan.FromHours(12));
        corner.Refresh();
        corner.Shown.ShouldHaveSingleItem().Alert.Message.ShouldBe("Put back.");

        alerts.Acknowledge(Said(alerts).Single().Id);
        corner.Refresh();
        corner.Shown.ShouldBeEmpty();
    }

    [Fact]
    public void Others_raised_before_the_page_opened_are_not_shown_and_closing_another_s_message_leaves_this_unread()
    {
        using var alerts = Service();
        ChangeOfVersion("Put back.");
        Start(alerts);
        alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Error, null, "Server", "The clock is out");
        var corner = Page(alerts);
        corner.Shown.ShouldHaveSingleItem().Alert.Key.ShouldBe(AlertCatalog.SettingsVersionChange);

        var later = alerts.Raise(AlertCatalog.Phone("ntfy"), AlertSeverity.Error, null, "Phone", "Not sent");
        corner.Refresh();
        corner.Dismiss(later.Id, read: true);

        corner.Shown.ShouldHaveSingleItem().Alert.Key.ShouldBe(AlertCatalog.SettingsVersionChange);
        alerts.All().Where(a => a.Unread).Select(a => a.Key)
            .ShouldBe([AlertCatalog.SettingsVersionChange, AlertCatalog.ServerClock], ignoreOrder: true);
        Note().Pending.ShouldBe("Put back.");
    }

    // With "Mark notices as Read" unticked on the settings page.
    [Fact]
    public void Closed_where_closing_does_not_mark_read_it_stays_unread_and_shows_in_the_next_window_and_next_start()
    {
        using (var first = Service())
        {
            ChangeOfVersion("Put back.");
            Start(first);
            var corner = Page(first);

            corner.Dismiss(corner.Shown.ShouldHaveSingleItem().Alert.Id, read: false);
            Told();

            // It stays closed in the window it was closed in.
            corner.Refresh();
            corner.Shown.ShouldBeEmpty();
            Said(first).ShouldHaveSingleItem().Unread.ShouldBeTrue();
            Note().Pending.ShouldBe("Put back.");
            Page(first).Shown.ShouldHaveSingleItem().Alert.Message.ShouldBe("Put back.");
        }

        using var next = Service();
        Start(next);

        Unread(next).ShouldHaveSingleItem().Message.ShouldBe("Put back.");
        Page(next).Shown.ShouldHaveSingleItem().Alert.Message.ShouldBe("Put back.");
    }

    [Fact]
    public void Its_message_is_not_pushed_behind_newer_ones()
    {
        using var alerts = Service();
        ChangeOfVersion("Put back.");
        Start(alerts);
        var corner = Page(alerts);

        for (var i = 1; i <= ToastsViewModel.Most; i++)
            alerts.Raise(AlertCatalog.Phone($"channel{i}"), AlertSeverity.Error, null, "Phone", $"Not sent {i}");
        corner.Refresh();

        corner.Shown.Select(t => t.Alert.Message).ShouldBe(["Put back.", "Not sent 3", "Not sent 2"]);
        corner.More.ShouldBe(1);
    }

    // The service, with a count of those who listen, and ways to tell them and to hide what it holds.
    private sealed class Watched : IAlertService
    {
        private readonly IAlertService _inner;

        public Watched(IAlertService inner)
        {
            _inner = inner;
            inner.Changed += (_, _) => Tell();
        }

        public EventHandler? Listener { get; private set; }
        public int Listeners => Listener?.GetInvocationList().Length ?? 0;
        public int Resolved { get; private set; }
        public Action? Resolving { get; set; }
        public bool HoldsNothing { get; set; }

        public void Tell() => Listener?.Invoke(this, EventArgs.Empty);

        public event EventHandler? Changed
        {
            add => Listener += value;
            remove => Listener -= value;
        }

        public void Resolve(string key)
        {
            Resolved++;
            _inner.Resolve(key);
            // Once: a listener that resolves each time it is told must not go round for ever.
            var resolving = Resolving;
            Resolving = null;
            resolving?.Invoke();
        }

        public IReadOnlyList<Alert> All() => HoldsNothing ? [] : _inner.All();

        public Alert Raise(string key, AlertSeverity severity, int? slot, string category, string message,
            string? details = null, bool lasting = true) =>
            _inner.Raise(key, severity, slot, category, message, details, lasting);

        public Alert Note(string key, AlertSeverity severity, int? slot, string category, string message,
            bool quiet = false) => _inner.Note(key, severity, slot, category, message, quiet);

        public void Failed(int? slot, string message) => _inner.Failed(slot, message);
        public void FailureRead(int? slot, string message) => _inner.FailureRead(slot, message);
        public AlertSeverity? LevelOf(int? slot, string message) => _inner.LevelOf(slot, message);
        public void Acknowledge(long id) => _inner.Acknowledge(id);
        public void AcknowledgeAll(int? slot = null, Func<Alert, bool>? which = null) =>
            _inner.AcknowledgeAll(slot, which);
        public void ClearRead(int? slot = null) => _inner.ClearRead(slot);
        public void Save() => _inner.Save();
        public long LastSaved => _inner.LastSaved;
    }
}
