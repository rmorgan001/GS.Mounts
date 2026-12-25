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
using System.IO.Compression;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Notices kept from one run to the next (docs/specs/notices.md).</summary>
public sealed class NoticeFileTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-notices-" + Guid.NewGuid().ToString("N"));

    public NoticeFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string Saved => Path.Combine(_folder, "notices.json");

    // The clock is the test's own. The save that follows a change was once waited for on the real clock by reading
    // the file over and over: a read that had the file open as the timer came to replace it made that one save fail,
    // and nothing saves again until the next change, so the wait ran out on a slow computer.
    private readonly FakeTimeProvider _time = new();

    private AlertService Service() => new(_h.Monitor, _time, Saved);

    private string? SavedText => File.Exists(Saved) ? File.ReadAllText(Saved) : null;

    // The time after which a change is saved goes by: the timer's save is made before this returns.
    private void SaveIsDue() => _time.Advance(AlertService.SaveAfter);

    private static Alert Raise(AlertService service, string key, AlertSeverity severity = AlertSeverity.Error,
        bool lasting = true) => service.Raise(key, severity, 1, "Mount", key, lasting: lasting);

    [Fact]
    public void Unread_and_read_notices_come_back_with_numbering_continued()
    {
        using (var first = Service())
        {
            first.Note("a", AlertSeverity.Error, 1, "Page", "kept");
            first.Acknowledge(first.Note("b", AlertSeverity.Info, null, "Server", "seen").Id);
        }

        using var next = Service();

        next.All().Select(a => (a.Message, a.Unread)).Order().ShouldBe([("kept", true), ("seen", false)]);
        next.Note("c", AlertSeverity.Info, null, "Server", "new").Id.ShouldBe(3);
    }

    [Fact]
    public void A_saved_condition_comes_back_ended_and_is_raised_afresh()
    {
        long old;
        using (var first = Service()) old = Raise(first, "link").Id;

        using var next = Service();

        var back = next.All().ShouldHaveSingleItem();
        (back.Resolved, back.Unread, back.ResolvedUtc.HasValue).ShouldBe((true, true, true));
        Raise(next, "link").Id.ShouldNotBe(old);
    }

    [Fact]
    public void An_earlier_run_s_errors_are_unread_but_colour_nothing()
    {
        using (var first = Service())
        {
            Raise(first, "stop", AlertSeverity.Critical, lasting: false);
            Raise(first, "broke", lasting: false);
        }

        using var next = Service();

        next.All().Count(a => a.Unread).ShouldBe(2);
        TrayState.Of(next.All()).Level.ShouldBe(TrayLevel.Normal);
        new AlertsViewModel(next).Worst(1).ShouldBeNull();
    }

    [Fact]
    public void A_saved_event_does_not_take_in_what_happens_after_a_restart()
    {
        using (var first = Service())
            first.Acknowledge(Raise(first, "stop", AlertSeverity.Critical, lasting: false).Id);

        using var next = Service();
        var again = Raise(next, "stop", AlertSeverity.Critical, lasting: false);

        (again.Count, again.Unread).ShouldBe((1, true));
        next.All().Count.ShouldBe(2);
    }

    [Fact]
    public void Saved_notices_make_no_message_or_notification()
    {
        using (var first = Service()) Raise(first, "stop", AlertSeverity.Critical, lasting: false);

        using var next = Service();
        var toasts = new ToastsViewModel(next);
        toasts.Refresh();
        var tray = new TrayNotices(next, () => true, fromStart: true);

        toasts.Shown.ShouldBeEmpty();
        tray.New().ShouldBeEmpty();
        Raise(next, "new", AlertSeverity.Critical);
        tray.New().ShouldHaveSingleItem().Key.ShouldBe("new");
    }

    [Fact]
    public void What_went_wrong_as_the_server_started_is_still_told()
    {
        using (var first = Service()) Raise(first, "old", AlertSeverity.Critical, lasting: false);

        using var next = Service();
        Raise(next, "starting", AlertSeverity.Critical);

        new TrayNotices(next, () => true, fromStart: true).New().ShouldHaveSingleItem().Key.ShouldBe("starting");
    }

    [Fact]
    public void A_change_is_saved_shortly_after_without_closing()
    {
        using var service = Service();

        Raise(service, "a");

        // Not as the change is made, and not before the time is up.
        _time.Advance(AlertService.SaveAfter - TimeSpan.FromMilliseconds(1));
        SavedText.ShouldBeNull();
        SaveIsDue();
        SavedText.ShouldNotBeNull().ShouldContain("\"Error\"");
    }

    [Fact]
    public void A_change_is_saved_shortly_after_in_a_run_that_started_from_a_saved_file()
    {
        using (var first = Service()) Raise(first, "earlier");
        using var next = Service();

        Raise(next, "later");

        SavedText.ShouldNotBeNull().ShouldNotContain("\"later\"");
        SaveIsDue();
        SavedText.ShouldNotBeNull().ShouldContain("\"later\"");
    }

    [Fact]
    public void A_change_after_a_failed_write_is_saved_shortly_after()
    {
        Directory.CreateDirectory(Saved);
        using var service = Service();
        Raise(service, "a");
        // The timer's own save has to be the one that fails.
        SaveIsDue();
        _h.Monitor.Entries.ShouldContain(e => e.Message.Contains("could not be written"));
        Directory.Delete(Saved);

        Raise(service, "b");

        SaveIsDue();
        SavedText.ShouldNotBeNull().ShouldContain("\"b\"");
    }

    [Fact]
    public void A_failed_write_is_tried_again_with_no_change_to_ask_for_it()
    {
        Directory.CreateDirectory(Saved);
        using var service = Service();
        Raise(service, "a");
        SaveIsDue();
        _h.Monitor.Entries.ShouldContain(e => e.Message.Contains("could not be written"));

        // Still in the way at the first new try, and gone by the second. Nothing changes in between.
        _time.Advance(AlertService.RetryAfter);
        SavedText.ShouldBeNull();
        Directory.Delete(Saved);
        _time.Advance(AlertService.RetryAfter - TimeSpan.FromMilliseconds(1));
        SavedText.ShouldBeNull();
        _time.Advance(TimeSpan.FromMilliseconds(1));

        SavedText.ShouldNotBeNull().ShouldContain("\"a\"");
        _h.Monitor.Entries.Count(e => e.Message.Contains("could not be written")).ShouldBe(1);
    }

    [Fact]
    public void A_failed_write_is_not_tried_again_after_closing()
    {
        Directory.CreateDirectory(Saved);
        using (var service = Service())
        {
            Raise(service, "a");
            SaveIsDue();
        }

        Directory.Delete(Saved);
        _time.Advance(AlertService.RetryAfter + AlertService.RetryAfter);

        SavedText.ShouldBeNull();
    }

    [Fact]
    public void The_save_made_at_closing_is_not_tried_again_when_it_fails()
    {
        using (var first = Service()) Raise(first, "earlier");
        // Read from the file and not changed since: no timer was ever made, and the one save is the one at closing.
        var service = Service();
        File.Delete(Saved);
        Directory.CreateDirectory(Saved);

        service.Dispose();

        _h.Monitor.Entries.ShouldContain(e => e.Message.Contains("could not be written"));
        Directory.Delete(Saved);
        _time.Advance(AlertService.RetryAfter + AlertService.RetryAfter);
        SavedText.ShouldBeNull();
    }

    [Fact]
    public void Saving_at_once_writes_before_returning()
    {
        using var service = Service();
        Raise(service, "a");

        service.Save();

        File.ReadAllText(Saved).ShouldContain("\"Error\"");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"version\": 1, \"alerts\": [")]
    [InlineData("{ \"version\": 99, \"alerts\": [] }")]
    [InlineData("{ \"version\": 1, \"alerts\": [ { \"severity\": \"Dire\" } ] }")]
    [InlineData("{ \"version\": 1, \"alerts\": [ null ] }")]
    [InlineData("{ \"version\": 1, \"alerts\": [ { \"id\": 1 } ] }")]
    [InlineData("[]")]
    public void A_file_that_cannot_be_read_starts_empty_with_one_warning(string content)
    {
        File.WriteAllText(Saved, content);

        using var service = Service();

        var warning = service.All().ShouldHaveSingleItem();
        (warning.Key, warning.Severity, warning.Lasting).ShouldBe(("server.notices", AlertSeverity.Warning, false));
        File.ReadAllText(Saved + ".bad").ShouldBe(content);
    }

    [Fact]
    public void A_file_that_cannot_be_written_logs_one_warning_and_no_error()
    {
        Directory.CreateDirectory(Saved);

        using (var service = Service())
        {
            Raise(service, "a", AlertSeverity.Warning);
            service.Save();
            Raise(service, "b", AlertSeverity.Warning);
            service.Save();
        }

        _h.Monitor.Entries.Count(e => e.Message.Contains("notices.json")).ShouldBe(1);
        _h.Monitor.Entries.Single(e => e.Message.Contains("notices.json")).Type.ShouldBe(MonitorType.Warning);
        _h.Monitor.Entries.ShouldNotContain(e => e.Type == MonitorType.Error);
    }

    [Fact]
    public void There_is_no_file_when_simulating_all_or_with_no_data_folder()
    {
        AlertService.FileFor(_folder, simulateAll: true).ShouldBeNull();
        AlertService.FileFor(null, simulateAll: false).ShouldBeNull();
        AlertService.FileFor(_folder, simulateAll: false).ShouldBe(Saved);
    }

    [Fact]
    public void A_support_package_holds_the_notices()
    {
        using (var service = Service()) Raise(service, "a");
        using var snapshots = new SnapshotService(
            _folder, Path.Combine(_folder, "documents"), new SnapshotEnvironment("1", "w", "n", () => null),
            (_, _) => { });

        var package = snapshots.Package(Path.Combine(_folder, "logs"));

        using var zip = ZipFile.OpenRead(package);
        zip.Entries.Select(e => e.FullName).ShouldContain("Notices/notices.json");
    }
}
