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
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Hosting;
using Microsoft.Extensions.Time.Testing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Alerts (spec section 13.5).</summary>
public sealed class AlertTests : IDisposable
{
    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private readonly SessionHarness _h = new();
    private readonly Time _time = new();
    private readonly AlertService _alerts;

    public AlertTests() => _alerts = new AlertService(_h.Monitor, _time);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
    }

    private Alert Raise(string key, AlertSeverity severity = AlertSeverity.Error, int? slot = 1, string message = "m") =>
        _alerts.Raise(key, severity, slot, "Mount", message);

    private void Later(double seconds = 1) => _time.Now += TimeSpan.FromSeconds(seconds);

    // Something that happened and is over: what the oldest-goes-first rule takes. A condition still so is kept.
    private Alert Happened(string key, AlertSeverity severity = AlertSeverity.Error, int? slot = 1) =>
        _alerts.Raise(key, severity, slot, "Mount", "m", lasting: false);

    // ---- The service ------------------------------------------------------------------------------------

    [Fact]
    public void A_repeat_after_it_was_read_is_listed_again()
    {
        var first = Raise("a", message: "once");
        _alerts.Acknowledge(first.Id);
        Later(5);

        var again = Raise("a", message: "twice");
        var more = Raise("a", message: "thrice");

        again.Id.ShouldNotBe(first.Id);
        // Further repeats are counted on the new one, and the read one is left as it was.
        (more.Id, more.Count, more.Acknowledged).ShouldBe((again.Id, 2, false));
        var read = _alerts.All().Single(a => a.Id == first.Id);
        (read.Count, read.Acknowledged, read.Message).ShouldBe((1, true, "once"));
        _alerts.All().Count.ShouldBe(2);
    }

    [Fact]
    public void An_unresolved_key_raised_again_is_counted_not_repeated()
    {
        var first = Raise("a", message: "once");
        Later(5);

        var again = Raise("a", message: "twice");

        again.Id.ShouldBe(first.Id);
        (again.Count, again.Message).ShouldBe((2, "twice"));
        (again.LastUtc - again.FirstUtc).ShouldBe(TimeSpan.FromSeconds(5));
        _alerts.All().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_resolved_alert_stays_in_history_and_stops_counting()
    {
        Raise("a");
        Later();

        _alerts.Resolve("a");

        var alert = _alerts.All().ShouldHaveSingleItem();
        (alert.Resolved, alert.Open, alert.ResolvedUtc).ShouldBe((true, false, _time.Now.UtcDateTime));
        new AlertsViewModel(_alerts).Errors.ShouldBe(1);
        Raise("a").Id.ShouldNotBe(alert.Id);
    }

    [Fact]
    public void Acknowledging_takes_them_off_the_counts_by_one_or_by_slot()
    {
        var one = Raise("a", slot: 1);
        Raise("b", AlertSeverity.Warning, slot: 2);
        Raise("c", AlertSeverity.Critical, slot: null);
        var view = new AlertsViewModel(_alerts);
        (view.Criticals, view.Errors, view.Warnings).ShouldBe((1, 1, 1));

        _alerts.Acknowledge(one.Id);
        (view.Criticals, view.Errors, view.Warnings).ShouldBe((1, 0, 1));
        _alerts.AcknowledgeAll(2);
        (view.Criticals, view.Errors, view.Warnings).ShouldBe((1, 0, 0));
        view.Slot = 0;
        view.AcknowledgeAll();

        (view.Criticals, view.Errors, view.Warnings).ShouldBe((0, 0, 0));
    }

    [Fact]
    public void A_seen_alert_that_grows_worse_is_news_again()
    {
        var alert = Raise("a", AlertSeverity.Warning);
        _alerts.Acknowledge(alert.Id);

        Raise("a", AlertSeverity.Critical).Open.ShouldBeTrue();
        Raise("a", AlertSeverity.Warning).Severity.ShouldBe(AlertSeverity.Critical);
    }

    [Fact]
    public void Clear_resolved_removes_only_those()
    {
        Raise("a");
        Raise("b");
        _alerts.Resolve("a");
        _alerts.AcknowledgeAll();

        _alerts.ClearRead();

        _alerts.All().ShouldHaveSingleItem().Key.ShouldBe("b");
    }

    [Fact]
    public void The_last_ninety_nine_red_and_ninety_nine_amber_are_kept_and_the_oldest_of_each_goes_first()
    {
        var oldestRed = Raise("red old", AlertSeverity.Error);
        var oldestAmber = Happened("amber old", AlertSeverity.Warning);
        _alerts.Resolve("red old");
        for (var i = 0; i < AlertService.KeptEach; i++)
        {
            Later(0.01);
            Happened($"r{i}", AlertSeverity.Critical);
            Happened($"a{i}", AlertSeverity.Warning);
        }

        var all = _alerts.All();

        all.Count(a => a.Severity >= AlertSeverity.Error).ShouldBe(99);
        all.Count(a => a.Severity == AlertSeverity.Warning).ShouldBe(99);
        all.ShouldNotContain(a => a.Id == oldestRed.Id);
        all.ShouldNotContain(a => a.Id == oldestAmber.Id);
        all.ShouldContain(a => a.Key == "r0");
        all.ShouldContain(a => a.Key == "a0");
    }

    [Theory]
    [InlineData(2, "Mount2Logs")]
    [InlineData(0, "ServerLogs")]
    public async Task Each_tab_shows_the_folder_of_the_logs_its_notices_are_written_to(int slot, string folder)
    {
        var root = Path.Combine(Path.GetTempPath(), "gsm-alert-" + Guid.NewGuid().ToString("N"));
        using var monitor = new MountMonitor(root, _h.Clock, new MonitorSettings());

        var page = await Page($"/notices?slot={slot}", new LogSource(monitor, root));

        var path = Regex.Match(page, "<[^>]*class=\"notice-log-path\"[^>]*>.*?</p>", RegexOptions.Singleline).Value;
        path.ShouldContain(Path.Combine(root, folder));
        page.ShouldContain("class=\"copy-path\"");
    }

    [Fact]
    public void Each_alert_is_logged_once_at_its_level()
    {
        Raise("a", AlertSeverity.Warning, message: "careful");
        Raise("a", AlertSeverity.Warning, message: "careful");
        Raise("b", AlertSeverity.Critical, message: "stopped");

        _h.Monitor.Entries.Where(e => e.Message.Contains("careful")).ShouldHaveSingleItem().Type
            .ShouldBe(MonitorType.Warning);
        _h.Monitor.Entries.Single(e => e.Message.Contains("stopped")).Type.ShouldBe(MonitorType.Error);
    }

    // On a clock the test moves: on the computer's own, a hundred alerts raised slowly were told of twice, and the
    // last telling could come later than was waited for.
    [Fact]
    public void Changes_are_announced_at_most_four_times_a_second_and_the_last_is_told()
    {
        var time = new FakeTimeProvider();
        using var alerts = new AlertService(_h.Monitor, time);
        var told = 0;
        alerts.Changed += (_, _) => Interlocked.Increment(ref told);

        for (var i = 0; i < 100; i++) alerts.Raise($"k{i}", AlertSeverity.Error, 1, "c", "m");
        Volatile.Read(ref told).ShouldBe(1);
        time.Advance(AlertService.Throttle - TimeSpan.FromMilliseconds(1));
        Volatile.Read(ref told).ShouldBe(1);
        time.Advance(TimeSpan.FromMilliseconds(1));

        Volatile.Read(ref told).ShouldBe(2);
        time.Advance(TimeSpan.FromSeconds(5));
        Volatile.Read(ref told).ShouldBe(2);
    }

    // ---- Errors from the log ----------------------------------------------------------------------------

    // A refused command is logged with the exception's name, which tells whoever pressed the button nothing.
    [Theory]
    [InlineData("SlewException: Tracking must be on", "Tracking must be on")]
    [InlineData("InvalidOperationException: The mount is parked", "The mount is parked")]
    // A fault that is not a refusal keeps its name: without it the words may say nothing.
    [InlineData("NullReferenceException: Object reference not set", "NullReferenceException: Object reference not set")]
    public void The_notice_of_a_refusal_says_why_without_the_exception_s_name(string logged, string said)
    {
        _alerts.LogError(new MonitorEntry(
            _time.Now.UtcDateTime, 0, 1, 1, MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Error, 1,
            "Slew", logged));

        _alerts.All().ShouldHaveSingleItem().Message.ShouldBe(said);
    }

    [Fact]
    public void An_error_logged_by_anything_else_becomes_one_alert_and_an_alert_s_own_entry_does_not()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gsm-alert-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var monitor = new MountMonitor(folder, _h.Clock, new MonitorSettings());
            using var alerts = new AlertService(monitor);
            monitor.Alerted += (_, entry) => alerts.LogError(entry);

            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 2, "Request 17 failed");
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 2, "Request 18 failed");
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 2, "only a warning");
            alerts.Raise("mine", AlertSeverity.Error, 2, "Mount", "raised on purpose");
            // The log hands its entries on one at a time, in the order they were logged. A third failure, logged last
            // and seen to have arrived, shows that the warning and the alert's own entry were handed on before it: no
            // wait of any length would show that nothing more is to come of them.
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 2, "Request 19 failed");
            SessionHarness.Until(() => alerts.All().Any(a => a.Count == 3), "the errors");

            var all = alerts.All();
            all.Count.ShouldBe(2);
            var logged = all.Single(a => a.Category == "Log");
            (logged.Severity, logged.Slot, logged.Count, logged.Message)
                .ShouldBe((AlertSeverity.Error, 2, 3, "Request 19 failed"));
        }
        finally
        {
            FolderCleanUp.Delete(folder);
        }
    }

    // ---- Toasts -----------------------------------------------------------------------------------------

    [Fact]
    public void Critical_stays_errors_go_after_fifteen_seconds_and_warnings_are_off()
    {
        var toasts = new ToastsViewModel(_alerts, _time);
        Raise("c", AlertSeverity.Critical);
        Raise("e", AlertSeverity.Error);
        Raise("w", AlertSeverity.Warning);

        toasts.Refresh();
        toasts.Shown.Select(t => t.Alert.Key).ShouldBe(["e", "c"]);
        Later(14);
        toasts.Refresh();
        toasts.Shown.Count.ShouldBe(2);
        Later(2);
        toasts.Refresh();
        toasts.Shown.ShouldHaveSingleItem().Alert.Key.ShouldBe("c");
        Later(3600);
        toasts.Refresh();
        toasts.Shown.ShouldHaveSingleItem();
        toasts.Dismiss(toasts.Shown[0].Alert.Id, read: false);

        toasts.Shown.ShouldBeEmpty();
        _alerts.All().Count(a => a.Open).ShouldBe(3);
    }

    [Fact]
    public void Warnings_show_when_chosen_and_what_was_there_before_the_page_does_not()
    {
        Raise("old", AlertSeverity.Critical);
        var toasts = new ToastsViewModel(_alerts, _time) { Warnings = true };
        Raise("w", AlertSeverity.Warning);

        toasts.Refresh();

        toasts.Shown.ShouldHaveSingleItem().Alert.Key.ShouldBe("w");
    }

    [Fact]
    public void Three_show_with_the_rest_counted_and_a_repeat_makes_no_new_one()
    {
        var toasts = new ToastsViewModel(_alerts, _time);
        for (var i = 1; i <= 5; i++) Raise($"k{i}", AlertSeverity.Critical);
        toasts.Refresh();
        (toasts.Shown.Count, toasts.More).ShouldBe((3, 2));

        Raise("k5", AlertSeverity.Critical);
        toasts.Refresh();

        (toasts.Shown.Count, toasts.More).ShouldBe((3, 2));
        toasts.Shown[0].Alert.Count.ShouldBe(2);
        // Closed and left unread, it is still the one alert, and a repeat of it only counts.
        toasts.Dismiss(toasts.Shown[0].Alert.Id, read: false);
        Raise("k5", AlertSeverity.Critical);
        toasts.Refresh();
        toasts.Shown.ShouldNotContain(t => t.Alert.Key == "k5");
    }

    // ---- The tray ---------------------------------------------------------------------------------------

    [Fact]
    public void The_tray_follows_the_open_alerts()
    {
        TrayState Now() => TrayState.Of(_alerts.All());
        Now().ShouldBe(new TrayState(TrayLevel.Normal, "GreenSwamp Mounts", 0));
        Raise("w1", AlertSeverity.Warning);
        Raise("w2", AlertSeverity.Warning);
        (Now().Level, Now().Tooltip).ShouldBe((TrayLevel.Warning, "GS Mounts - 2 warnings"));
        var error = Raise("e");
        (Now().Level, Now().Tooltip, Now().Open).ShouldBe((TrayLevel.Error, "GS Mounts - 1 error, 2 warnings", 3));

        _alerts.Acknowledge(error.Id);
        Now().Level.ShouldBe(TrayLevel.Warning);
        _alerts.Resolve("w1");
        _alerts.Resolve("w2");
        (Now().Level, Now().Open).ShouldBe((TrayLevel.Normal, 0));
    }

    [Theory]
    [InlineData(true, new[] { "c", "e" })]
    [InlineData(false, new[] { "c" })]
    public void Windows_is_told_of_critical_always_and_errors_if_chosen(bool errors, string[] told)
    {
        Raise("before", AlertSeverity.Critical);
        var notices = new TrayNotices(_alerts, () => errors);
        Raise("c", AlertSeverity.Critical);
        Raise("e");
        Raise("w", AlertSeverity.Warning);

        notices.New().Select(a => a.Key).ShouldBe(told);
        Raise("c", AlertSeverity.Critical);
        notices.New().ShouldBeEmpty();
    }

    [Fact]
    public void The_menu_counts_them_and_opens_the_page()
    {
        Raise("a");
        var opened = new List<string>();
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var menu = new TrayMenu(_h.Slots, lifetime, _ => true, opened.Add, new Uri("http://127.0.0.1:1/"),
            alerts: _alerts);

        menu.AlertsEntry.ShouldBe("Notices (1)");
        menu.OpenAlerts();

        opened.ShouldBe(["http://127.0.0.1:1/notices"]);
    }

    [Theory]
    [InlineData(TrayLevel.Warning)]
    [InlineData(TrayLevel.Error)]
    [InlineData(TrayLevel.Critical)]
    public void Each_level_has_its_own_picture(TrayLevel level)
    {
        var size = new System.Drawing.Size(32, 32);
        using var usual = TrayIcon.AlertPicture(size, TrayLevel.Normal, false).ToBitmap();
        using var marked = TrayIcon.AlertPicture(size, level, false).ToBitmap();

        marked.GetPixel(marked.Width * 3 / 4, marked.Height / 4)
            .ShouldNotBe(usual.GetPixel(usual.Width * 3 / 4, usual.Height / 4));
    }

    [Fact]
    public void Searching_keeps_the_notices_that_hold_every_word_in_any_part_of_them()
    {
        Raise("a", message: "Serial port COM3 missing", slot: 1);
        Raise("b", message: "Site gone", slot: 2);
        var view = new AlertsViewModel(_alerts) { Search = "com3 SERIAL" };

        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("a");
        view.Search = "mount 2";
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");
        view.Search = "serial site";
        view.Shown.ShouldBeEmpty();
        view.Search = "";
        view.Shown.Count.ShouldBe(2);
    }

    [Fact]
    public void A_quoted_phrase_is_searched_as_one_and_can_go_with_other_words()
    {
        Raise("a", message: "Serial port COM3 missing", slot: 1);
        Raise("b", message: "Port serial reversed", slot: 1);
        var view = new AlertsViewModel(_alerts) { Search = "\"serial port\"" };

        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("a");
        view.Search = "\"Serial Port\" com3";
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("a");
        view.Search = "\"port serial\" \"mount 1\"";
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");
        // A quote left open takes the rest of what is typed as the phrase; empty quotes ask for nothing.
        view.Search = "\"serial port c";
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("a");
        view.Search = "\"\"";
        view.Shown.Count.ShouldBe(2);
    }

    [Fact]
    public void The_list_can_be_newest_first_oldest_first_or_most_serious_first()
    {
        Raise("first", AlertSeverity.Warning);
        Later();
        Raise("second", AlertSeverity.Critical);
        Later();
        Raise("third", AlertSeverity.Error);
        var view = new AlertsViewModel(_alerts);

        view.Shown.Select(a => a.Key).ShouldBe(["third", "second", "first"]);
        view.Order = NoticeOrder.Oldest;
        view.Shown.Select(a => a.Key).ShouldBe(["first", "second", "third"]);
        view.Order = NoticeOrder.Worst;
        view.Shown.Select(a => a.Key).ShouldBe(["second", "third", "first"]);
    }

    [Fact]
    public void A_long_list_draws_fifty_and_shows_more_fifty_at_a_time_and_starts_again_when_it_changes()
    {
        for (var i = 0; i < 120; i++)
        {
            Later(0.01);
            Happened($"n{i}", AlertSeverity.Warning, slot: 1);
        }
        var view = new AlertsViewModel(_alerts);

        view.Total.ShouldBe(99);
        view.Groups.Sum(g => g.Rows.Count).ShouldBe(50);
        view.ShowMore();
        view.Groups.Sum(g => g.Rows.Count).ShouldBe(99);
        view.Order = NoticeOrder.Oldest;
        view.Groups.Sum(g => g.Rows.Count).ShouldBe(50);
        view.Csv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(1 + 99);
    }

    [Fact]
    public async Task The_page_has_an_order_list_and_a_show_more_button_when_the_list_is_long()
    {
        for (var i = 0; i < 60; i++) Raise($"w{i}", AlertSeverity.Warning, slot: 1);

        var page = await Page("/notices?slot=1");

        page.ShouldContain("class=\"notice-order\"");
        page.ShouldContain("Showing 50 of 60");
        page.ShouldContain("class=\"show-more\"");
        page.ShouldContain("Show more (10 left)");
    }

    [Theory]
    [InlineData(30, "AlertAgoNow", 0)]
    [InlineData(5 * 60, "AlertAgoMinutes", 5)]
    [InlineData(3 * 3600 + 60, "AlertAgoHours", 3)]
    [InlineData(2 * 86400 + 3600, "AlertAgoDays", 2)]
    public void How_long_ago_is_in_minutes_hours_or_days(int seconds, string key, int n) =>
        AlertsViewModel.Ago(TimeSpan.FromSeconds(seconds)).ShouldBe((key, n));

    [Fact]
    public async Task The_page_has_a_search_box_and_ago_and_dims_a_tab_with_nothing_unread()
    {
        Raise("a", slot: 1);
        _alerts.AcknowledgeAll(2);

        var page = await Page("/notices?slot=1");

        page.ShouldContain("class=\"notice-search\"");
        page.ShouldContain("class=\"alert-ago\"");
        Regex.IsMatch(page, "<button[^>]*notice-slot-tab empty[^>]*data-tab=\"2\"").ShouldBeTrue();
        Regex.IsMatch(page, "<button[^>]*notice-slot-tab empty[^>]*data-tab=\"1\"").ShouldBeFalse();
    }

    [Fact]
    public void Each_mount_and_the_server_keeps_its_own_ninety_nine_of_a_colour()
    {
        for (var i = 0; i < AlertLimit.Each + 5; i++)
        {
            Later(0.01);
            Happened($"one{i}", AlertSeverity.Error, slot: 1);
            Happened($"two{i}", AlertSeverity.Error, slot: 2);
            Happened($"srv{i}", AlertSeverity.Warning, slot: null);
        }

        var view = new AlertsViewModel(_alerts);

        view.Held(1).ShouldBe((99, 0));
        view.Held(2).ShouldBe((99, 0));
        view.Held(0).ShouldBe((0, 99));
        _alerts.All().ShouldContain(a => a.Key == "one5");
        _alerts.All().ShouldNotContain(a => a.Key == "one4");
    }

    [Fact]
    public async Task A_full_colour_says_so_with_how_many_are_kept()
    {
        for (var i = 0; i < AlertLimit.Each; i++) Raise($"r{i}", AlertSeverity.Error);
        Raise("one amber", AlertSeverity.Warning);

        var page = await Page("/notices?slot=1");

        page.ShouldContain("notice-cap-errors");
        page.ShouldNotContain("notice-cap-warnings");
        new AlertsViewModel(_alerts).Held(1).ShouldBe((99, 1));
        new AlertsViewModel(_alerts).Held(2).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(48)]
    public void The_spots_of_every_level_are_the_same_size_and_in_the_same_place(int pixels)
    {
        var size = new System.Drawing.Size(pixels, pixels);
        using var usual = TrayIcon.AlertPicture(size, TrayLevel.Normal, false).ToBitmap();
        using var amber = TrayIcon.AlertPicture(size, TrayLevel.Warning, false).ToBitmap();
        using var red = TrayIcon.AlertPicture(size, TrayLevel.Error, false).ToBitmap();
        using var critical = TrayIcon.AlertPicture(size, TrayLevel.Critical, false).ToBitmap();

        // The pixels each spot changed, by how much of the picture it covers.
        List<(int X, int Y)> Changed(System.Drawing.Bitmap marked) =>
        [
            .. from x in Enumerable.Range(0, Math.Min(marked.Width, usual.Width))
               from y in Enumerable.Range(0, Math.Min(marked.Height, usual.Height))
               where marked.GetPixel(x, y) != usual.GetPixel(x, y)
               select (x, y)
        ];

        var amberAt = Changed(amber);
        amberAt.ShouldNotBeEmpty();
        Changed(red).ShouldBe(amberAt);
        Changed(critical).ShouldBe(amberAt);
    }

    [Theory]
    [InlineData(TrayLevel.Warning)]
    [InlineData(TrayLevel.Error)]
    [InlineData(TrayLevel.Critical)]
    public void The_spot_for_notices_is_small_so_the_icon_stays_recognisable(TrayLevel level)
    {
        var size = new System.Drawing.Size(32, 32);
        using var marked = TrayIcon.AlertPicture(size, level, false).ToBitmap();

        // The spot is drawn in plain red, orange or gold; count what is that colour, and where.
        var (from, to) = level switch
        {
            TrayLevel.Critical => (0, 40),
            TrayLevel.Error => (120, 160),
            _ => (190, 230)
        };
        bool Spot(System.Drawing.Color c) => c.A > 200 && c.R > 220 && c.G >= from && c.G < to && c.B < 40;
        var spots = new List<(int X, int Y)>();
        for (var x = 0; x < marked.Width; x++)
            for (var y = 0; y < marked.Height; y++)
                if (Spot(marked.GetPixel(x, y)))
                    spots.Add((x, y));

        // Under an eighth of the picture (a spot of 0.6 of the width fills about 28%), in the top right corner.
        spots.Count.ShouldBeGreaterThan(0);
        spots.Count.ShouldBeLessThan(marked.Width * marked.Height / 8);
        spots.ShouldAllBe(p => p.X > marked.Width / 2 && p.Y < marked.Height / 2);
    }

    // ---- The mounts -------------------------------------------------------------------------------------

    private SlotManager WithAlerts() => new(_h.Services with { Alerts = _alerts });

    [Fact]
    [Trait("Category", "Slow")]
    public void A_passed_limit_is_critical_and_stays_when_the_mount_is_disconnected()
    {
        using var slots = WithAlerts();
        slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(slots[1], _h.Settings, new PulseHistory());
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        panel.SetTracking(true);
        var west = (panel.Read().Snapshot!.SiderealTimeHours - 4.5 + 24) % 24;
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings(30, 45, 45),
            LimitActions = new LimitActionSettings { HorizonLimitsSlews = false }
        });
        slots[1].ApplySettings();
        panel.Slew(new EquatorialCoordinates(west, 10));

        SessionHarness.Until(() => _alerts.All().Any(a => a.Key == "slot1.fault.Limit"), "the limit", 90);
        var alert = _alerts.All().Single(a => a.Key == "slot1.fault.Limit");
        (alert.Severity, alert.Slot, alert.Resolved).ShouldBe((AlertSeverity.Critical, 1, false));
        alert.Message.ShouldContain("horizon limit");
        watcher.Look();
        _alerts.All().Single(a => a.Id == alert.Id).Resolved.ShouldBeFalse();
        // Disconnecting is no recovery.
        panel.Disconnect();
        watcher.Look();

        _alerts.All().Single(a => a.Id == alert.Id).Resolved.ShouldBeFalse();
    }

    [Fact]
    public void A_connection_that_fails_is_an_error_until_one_succeeds()
    {
        _h.Settings.UpdateSlot(1, s => s with { Site = null });
        using var slots = WithAlerts();
        Should.Throw<Exception>(() => slots[1].Connect(MountPanel.Client));
        _alerts.All().ShouldContain(a => a.Key == "slot1.connect" && a.Severity == AlertSeverity.Error && !a.Resolved);

        _h.Configure(1);
        slots[1].Connect(MountPanel.Client);

        _alerts.All().Single(a => a.Key == "slot1.connect").Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_watcher_raises_a_lasting_condition_once_and_resolves_it()
    {
        var site = _h.Sites.Create(new Abstractions.Sites.SiteInput("Here", 51, 0, 10, 10));
        using var watcher = new AlertWatcher(_h.Slots, _h.Settings, _h.Sites, _alerts);
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(site.Id + 99) });

        watcher.Look();
        watcher.Look();
        var alert = _alerts.All().Single(a => a.Key == "slot1.site.missing");
        (alert.Count, alert.Severity).ShouldBe((1, AlertSeverity.Warning));
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(site.Id) });
        watcher.Look();

        _alerts.All().Single(a => a.Id == alert.Id).Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_notice_is_raised_once_and_goes_when_the_mount_flips_or_stops_tracking()
    {
        // The meridian limit is 20 degrees west, with no tracking allowed past it.
        _h.Configure(1, s => s with { LimitActions = new LimitActionSettings { TrackingLimitDegrees = 0 } });
        using var slots = WithAlerts();
        slots[1].Connect(MountPanel.Client);
        var mount = slots[1].Mount;
        var geometry = new AxisGeometry(mount.Layer.Options.Geometry);
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        static double HoursAt(double minutesLeft) => (20 - minutesLeft * 60 * 15.041 / 3600) / 15;
        void StandShortOfTheLimit()
        {
            mount.Layer.ReSyncToPark(geometry.Alternate(geometry.PrimaryFromHourAngle(HoursAt(8), 40)));
            mount.Layer.Tracking = true;
        }
        Alert[] Look()
        {
            mount.State.Refresh();
            watcher.Look();
            return [.. _alerts.All().Where(a => a.Key == "slot1.meridian.flipOverdue")];
        }
        StandShortOfTheLimit();

        var raised = Look().ShouldHaveSingleItem();
        (raised.Severity, raised.Slot, raised.Category, raised.Resolved)
            .ShouldBe((AlertSeverity.Warning, 1, "Mount", false));
        raised.Message.ShouldMatch(@"^Meridian limit in [78] min — no flip requested$");

        // Three minutes nearer, it is the same notice in the same words, also once it has been read.
        _alerts.Acknowledge(raised.Id);
        mount.Layer.SyncToCoordinates(new EquatorialCoordinates(
            Angles.Normalize24(mount.Layer.SiderealTimeHours - HoursAt(5)), 40));
        var same = Look().ShouldHaveSingleItem();
        (same.Id, same.Count, same.Message, same.Resolved).ShouldBe((raised.Id, 1, raised.Message, false));

        // It goes as the flip sets out. The flip is not waited for: it takes the simulator most of a minute.
        mount.Layer.SideOfPier = mount.Layer.SideOfPier == PierSide.East ? PierSide.West : PierSide.East;
        Look().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        mount.Layer.AbortSlew();

        StandShortOfTheLimit();
        Look().Count(a => !a.Resolved).ShouldBe(1);
        mount.Layer.Tracking = false;
        var over = Look();
        over.Length.ShouldBe(2);
        over.ShouldAllBe(a => a.Resolved);
    }

    [Fact]
    public void A_notice_that_begins_with_under_half_a_minute_left_says_1_minute()
    {
        _h.Configure(1, s => s with { LimitActions = new LimitActionSettings { TrackingLimitDegrees = 0 } });
        using var slots = WithAlerts();
        slots[1].Connect(MountPanel.Client);
        var mount = slots[1].Mount;
        var geometry = new AxisGeometry(mount.Layer.Options.Geometry);
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        const double minutesLeft = 0.4;
        Alert? raised = null;

        // The mount tracks in real time: if it is at the limit before it is looked at, it is stood there again.
        SessionHarness.Until(() =>
        {
            mount.Layer.ReSyncToPark(geometry.Alternate(
                geometry.PrimaryFromHourAngle((20 - minutesLeft * 60 * 15.041 / 3600) / 15, 40)));
            mount.Layer.Tracking = true;
            mount.State.Refresh();
            watcher.Look();
            raised = _alerts.All().FirstOrDefault(a => a.Key == "slot1.meridian.flipOverdue");
            return raised is not null;
        }, "the notice", 90);

        raised!.Message.ShouldBe("Meridian limit in 1 min — no flip requested");
    }

    [Fact]
    public void A_crash_stop_is_critical_and_sleep_a_warning_until_waking()
    {
        var events = new Events();
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        using var safety = new SafetyHandlers(events, _h.Slots, lifetime, _h.Monitor, _alerts);

        events.Sleep();
        _alerts.All().Single(a => a.Key == "server.sleep").Severity.ShouldBe(AlertSeverity.Warning);
        events.Wake();
        _alerts.All().Single(a => a.Key == "server.sleep").Resolved.ShouldBeTrue();
        events.End("unhandled exception");

        _alerts.All().Single(a => a.Key == "server.emergencyStop").Severity.ShouldBe(AlertSeverity.Critical);
    }

    private sealed class Events : ISystemEvents
    {
        public event EventHandler<string>? Ending;
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;
        public void End(string why) => Ending?.Invoke(this, why);
        public void Sleep() => Suspending?.Invoke(this, EventArgs.Empty);
        public void Wake() => Resumed?.Invoke(this, EventArgs.Empty);
    }

    // ---- The pages --------------------------------------------------------------------------------------

    private async Task<string> Page(string path, ILogSource? logs = null)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), logs: logs, alerts: _alerts);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/mount/1")]
    [InlineData("/sites")]
    [InlineData("/mount/1/charts")]
    public async Task Every_page_has_the_badge_with_the_counts(string path)
    {
        Raise("e");
        // The server's on a page of no mount; a mount's pages count that mount's notices alone.
        Raise("c", AlertSeverity.Critical, slot: path.StartsWith("/mount/1", StringComparison.Ordinal) ? 1 : null);
        Raise("w", AlertSeverity.Warning);

        var page = await Page(path);

        // Critical, errors and warnings, each with a count of its own and in that order.
        Regex.IsMatch(page, "<span class=\"badge critical\">1</span>\\s*<span class=\"badge error\">1</span>"
                            + "\\s*<span class=\"badge warning\">1</span>").ShouldBeTrue(page);
    }

    [Theory]
    [InlineData("/mount/1/hand", "gsmOpenNotices(1)")]
    [InlineData("/mount/1/actions", "gsmOpenNotices(1)")]
    [InlineData("/mount/1/charts", "gsmOpenNotices(1)")]
    [InlineData("/help", "gsmOpenNotices()")]
    public async Task A_pop_out_s_notice_button_sends_the_notices_to_the_window_that_opened_it(string path, string call)
    {
        Raise("e");

        var button = Regex.Match(await Page(path), "<button[^>]*class=\"alert-badge\"[^>]*>").Value;

        button.ShouldContain($"onclick=\"{call}\"");
        button.ShouldNotContain("aria-expanded");
    }

    // Each mount chooses the levels its pages show, so the window that opened a pop-out may have no badge while the
    // pop-out has one: the script must not look for it. Read, not run: there is no browser here.
    [Fact]
    public async Task The_script_sends_the_opening_window_to_notices_whether_or_not_it_has_a_badge()
    {
        var script = await Page("/_content/GS.Mounts.WebUI/theme.js");

        var show = Regex.Match(script, @"window\.gsmShowNotices = function \(slot\) \{(.*?)\n    \};", RegexOptions.Singleline)
            .Groups[1].Value;
        show.ShouldNotBeEmpty();
        show.ShouldNotContain("alert-badge");
        show.ShouldNotContain(".click()");
        show.ShouldContain("new URL('notices', document.baseURI)");
        // The mount's own tab, where the pop-out is of a mount.
        show.ShouldContain("notices.search = '?slot=' + slot");
        show.ShouldContain("navigateTo(notices.href)");
        show.ShouldContain("location.assign(notices.href)");
        // A pop-out asked by a pop-out of its own is not a main window, and opens one.
        show.ShouldContain(".alert-centre:not(.floating)");
        script.ShouldContain("main.gsmShowNotices && main.gsmShowNotices(slot)");
    }

    [Fact]
    public async Task The_main_window_s_notice_button_goes_to_the_notices_page_and_opens_no_panel()
    {
        Raise("e");

        var page = await Page("/");
        var button = Regex.Match(page, "<button[^>]*class=\"alert-badge\"[^>]*>").Value;

        button.ShouldNotBeEmpty();
        button.ShouldNotContain("aria-expanded");
        button.ShouldNotContain("gsmOpenNotices");
        page.ShouldNotContain("alert-panel");

        // Pressed, as a page runs it, it goes to the Notices page.
        var at = new Moves();
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<NavigationManager>(at).AddSingleton<IAlertService>(_alerts).BuildServiceProvider();
        using var drawn = new TestRenderer(services);
        await drawn.Show(builder =>
        {
            builder.OpenComponent<AlertCentre>(0);
            builder.CloseComponent();
        });
        await drawn.Fire((await drawn.Read()).Elements.Single(e => e.Is("alert-badge")));

        at.Went.ShouldBe(["notices"]);
        drawn.Failures.ShouldBeEmpty();
    }

    // A notice is raised on a thread of the server, whose language need not be the page's. Drawn from there, the menu's
    // word for Notices turned into English on a Chinese page.
    [Fact]
    public async Task A_notice_that_arrives_leaves_the_page_in_its_own_language()
    {
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<NavigationManager>(new Moves()).AddSingleton<IAlertService>(_alerts).BuildServiceProvider();
        using var drawn = new TestRenderer(services);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        await drawn.Show(builder =>
        {
            builder.OpenComponent<NoticeMenuEntry>(0);
            builder.CloseComponent();
            builder.OpenComponent<SlotAlertDot>(1);
            builder.AddAttribute(2, nameof(SlotAlertDot.Slot), 1);
            builder.CloseComponent();
            builder.OpenComponent<AlertCentre>(3);
            builder.CloseComponent();
        });

        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        Raise("e");

        var page = (await drawn.Read()).Html;
        page.ShouldContain("<span class=\"label\">通知</span>");   // the menu
        page.ShouldContain("当前问题");                              // the mount's dot
        page.ShouldContain("未读通知");                              // the badge
        CultureInfo.CurrentUICulture.Name.ShouldBe("en-US");       // and the server's thread keeps its own
        drawn.Failures.ShouldBeEmpty();
    }

    // Keeps the addresses a page asked to go to.
    private sealed class Moves : NavigationManager
    {
        public List<string> Went { get; } = [];
        public Moves() => Initialize("http://localhost:5050/", "http://localhost:5050/");
        protected override void NavigateToCore(string uri, NavigationOptions options) => Went.Add(uri);
    }

    [Fact]
    public async Task With_nothing_open_there_is_no_badge_and_no_dot()
    {
        var page = await Page("/");

        page.ShouldNotContain("alert-badge");
        page.ShouldNotContain("alert-dot");
    }

    [Fact]
    public async Task A_slot_with_open_alerts_has_a_dot_in_the_menu()
    {
        Raise("w", AlertSeverity.Warning, slot: 2);

        var page = await Page("/");

        Regex.Matches(page, "class=\"alert-dot warning\"").Count.ShouldBe(1);
        page.ShouldNotContain("class=\"alert-dot error\"");
        page.ShouldNotContain("class=\"alert-dot critical\"");
    }

    [Fact]
    public async Task The_notices_page_opens_on_unread_grouped_with_its_actions()
    {
        Raise("a", slot: 3, message: "it broke");
        _alerts.Resolve("a");
        _alerts.Acknowledge(Raise("b", slot: 4, message: "seen already").Id);

        var page = await Page("/notices");

        foreach (var words in new[]
                 {
                     "it broke", "GS Mount 3", "Ended", "Unread (1)", "Read (0)", "Mark all read", "Remove read",
                     "Export CSV"
                 })
            page.ShouldContain(words);
        // Its logs link opens the session log at that time (the & is written as the page's markup has it).
        Regex.IsMatch(page, "href=\"logs\\?at=2026-11-28T12:00:00Z(&amp;|&#x26;|&)session=1(&amp;|&#x26;|&)slot=3\"").ShouldBeTrue();
        page.ShouldNotContain("seen already");
        page.ShouldNotContain("Every state");
    }

    [Fact]
    public async Task A_notice_has_no_mark_read_button_of_its_own_and_an_unread_one_says_a_click_marks_it()
    {
        Raise("a", slot: 3, message: "it broke");

        var page = await Page("/notices");

        // The tab's own button stays; the notice's goes.
        page.ShouldNotContain("class=\"ack\"");
        page.ShouldContain("class=\"ack-all\"");
        var rows = Regex.Matches(page, "<li[^>]*alert-row[^>]*>").Select(m => m.Value).ToList();
        rows.Count.ShouldBe(1);
        rows[0].ShouldContain("unread");
        rows[0].ShouldContain("Click to mark this notice read");
    }

    // Asked for by the owner, 2026-12-27: with every notice marked read on the page, the button said "Unread (0)"
    // and its list still showed them all, dimmed. Unread holds only the unread, and Read only the read.
    [Fact]
    public void A_notice_marked_read_goes_from_the_Unread_list_to_the_Read_list_at_once()
    {
        var a = Raise("a", slot: 1);
        var b = Raise("b", slot: 1);
        var c = Raise("c", slot: 1);
        var view = new AlertsViewModel(_alerts) { Slot = 1 };
        (view.UnreadHere, view.ReadHere).ShouldBe((3, 0));

        view.Acknowledge(a.Id);
        _alerts.Acknowledge(c.Id); // read somewhere else, as by closing its message on a page

        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");
        (view.UnreadHere, view.ReadHere).ShouldBe((1, 2));
        view.Tab = NoticeTab.Read;
        view.Shown.Select(x => x.Key).Order().ShouldBe(["a", "c"]);
        view.Shown.ShouldAllBe(x => x.Acknowledged);

        view.Tab = NoticeTab.Unread;
        view.AcknowledgeAll();

        view.Shown.ShouldBeEmpty();
        (view.UnreadHere, view.ReadHere).ShouldBe((0, 3));
        view.Tab = NoticeTab.Read;
        view.Shown.Count.ShouldBe(3);

        // Remove read takes those that are over; one whose cause is still there stays under Read.
        _alerts.Resolve("a");
        _alerts.Resolve("c");
        view.ClearRead();

        view.Shown.ShouldHaveSingleItem().Id.ShouldBe(b.Id);
        (view.UnreadHere, view.ReadHere).ShouldBe((0, 1));
    }

    // A notice is on one list or the other, never both and never neither.
    [Fact]
    public void Every_notice_is_on_just_one_of_the_two_lists()
    {
        Raise("unread", slot: 1);
        _alerts.Acknowledge(Raise("read", slot: 1).Id);
        Raise("ended", slot: 1);
        _alerts.Resolve("ended");
        _alerts.Acknowledge(Raise("ended and read", slot: 1).Id);
        _alerts.Resolve("ended and read");
        _alerts.Note("info", AlertSeverity.Info, 1, "Mount", "for your information");
        var view = new AlertsViewModel(_alerts) { Slot = 1 };

        var unread = view.Shown.Select(a => a.Key).ToList();
        view.Tab = NoticeTab.Read;
        var read = view.Shown.Select(a => a.Key).ToList();

        unread.Order().ShouldBe(["ended", "info", "unread"]);
        read.Order().ShouldBe(["ended and read", "read"]);
        (view.UnreadHere, view.ReadHere).ShouldBe((3, 2));
    }

    // Asked for by the owner, 2026-12-27: the order, the search and the severity list apply to both lists, and so do
    // the numbers on their buttons.
    [Fact]
    public void The_search_and_the_severity_list_narrow_both_lists_and_the_numbers_on_their_buttons()
    {
        Raise("a", AlertSeverity.Critical, slot: 1, message: "limit reached");
        Raise("b", AlertSeverity.Error, slot: 1, message: "voltage low");
        _alerts.Acknowledge(Raise("c", AlertSeverity.Error, slot: 1, message: "voltage failed").Id);
        _alerts.Acknowledge(Raise("d", AlertSeverity.Warning, slot: 1, message: "voltage sagging").Id);
        _alerts.Acknowledge(Raise("e", AlertSeverity.Error, slot: 1, message: "slew failed").Id);
        Raise("f", AlertSeverity.Error, slot: 2, message: "voltage low on another mount");
        var view = new AlertsViewModel(_alerts) { Slot = 1 };
        (view.UnreadHere, view.ReadHere).ShouldBe((2, 3));

        view.Search = "voltage";

        (view.UnreadHere, view.ReadHere).ShouldBe((1, 2));
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");
        view.Tab = NoticeTab.Read;
        view.Shown.Select(x => x.Key).Order().ShouldBe(["c", "d"]);

        view.Severity = AlertSeverity.Error;

        (view.UnreadHere, view.ReadHere).ShouldBe((1, 1));
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("c");
        view.Tab = NoticeTab.Unread;
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");

        view.Search = "";

        (view.UnreadHere, view.ReadHere).ShouldBe((1, 2));
    }

    [Theory]
    [InlineData(NoticeOrder.Newest, "late warning,middle critical,early error")]
    [InlineData(NoticeOrder.Oldest, "early error,middle critical,late warning")]
    [InlineData(NoticeOrder.Worst, "middle critical,early error,late warning")]
    public void The_order_applies_to_the_Read_list_as_to_the_Unread_one(NoticeOrder order, string expected)
    {
        void Both(string name, AlertSeverity severity)
        {
            Raise("unread " + name, severity, slot: 1, message: name);
            _alerts.Acknowledge(Raise("read " + name, severity, slot: 1, message: name).Id);
            Later();
        }
        Both("early error", AlertSeverity.Error);
        Both("middle critical", AlertSeverity.Critical);
        Both("late warning", AlertSeverity.Warning);
        var view = new AlertsViewModel(_alerts) { Slot = 1, Order = order };

        string.Join(',', view.Shown.Select(a => a.Message)).ShouldBe(expected);
        view.Shown.ShouldAllBe(a => a.Unread);
        view.Tab = NoticeTab.Read;
        string.Join(',', view.Shown.Select(a => a.Message)).ShouldBe(expected);
        view.Shown.ShouldAllBe(a => a.Acknowledged);
    }

    // A file for someone else is not cut in two by which list is showing.
    [Theory]
    [InlineData(NoticeTab.Unread)]
    [InlineData(NoticeTab.Read)]
    public void The_export_holds_both_lists_as_the_search_and_the_severity_list_narrow_them(NoticeTab showing)
    {
        Raise("a", AlertSeverity.Error, slot: 1, message: "voltage low");
        _alerts.Acknowledge(Raise("b", AlertSeverity.Error, slot: 1, message: "voltage failed").Id);
        _alerts.Acknowledge(Raise("c", AlertSeverity.Error, slot: 1, message: "slew failed").Id);
        Raise("d", AlertSeverity.Warning, slot: 1, message: "voltage sagging");
        var view = new AlertsViewModel(_alerts)
        {
            Slot = 1, Tab = showing, Search = "voltage", Severity = AlertSeverity.Error
        };

        var lines = view.Csv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        lines.Length.ShouldBe(3);
        lines.Skip(1).Count(l => l.Contains("\"voltage low\"") && l.Contains(",False,")).ShouldBe(1);
        lines.Skip(1).Count(l => l.Contains("\"voltage failed\"") && l.Contains(",True,")).ShouldBe(1);
    }

    [Fact]
    public async Task A_tab_with_only_information_has_a_plain_count_and_is_the_one_opened_on()
    {
        _alerts.Note("info", AlertSeverity.Info, 4, "Server", "for your information");

        var page = await Page("/notices");

        var four = Regex.Match(page, "<button[^>]*data-tab=\"4\"[^>]*>.*?</button>", RegexOptions.Singleline).Value;
        four.ShouldContain("aria-selected=\"true\"");
        Regex.IsMatch(four, "class=\"tab-count info\"[^>]*>\\s*1\\s*<").ShouldBeTrue(four);
        four.ShouldNotContain(" empty");
    }

    [Fact]
    public void Mark_all_read_leaves_what_the_search_and_the_severity_list_hide()
    {
        Raise("a", AlertSeverity.Critical, slot: 1, message: "limit reached");
        Raise("b", AlertSeverity.Error, slot: 1, message: "voltage low");
        Raise("c", AlertSeverity.Error, slot: 1, message: "slew failed");
        Raise("d", AlertSeverity.Warning, slot: 1, message: "voltage sagging");
        var view = new AlertsViewModel(_alerts) { Slot = 1, Search = "voltage", Severity = AlertSeverity.Error };

        view.AcknowledgeAll();

        _alerts.All().Where(a => a.Unread).Select(a => a.Key).Order().ShouldBe(["a", "c", "d"]);
    }

    // The page says how many there are beyond those drawn, and "all" takes them.
    [Fact]
    public void Mark_all_read_takes_those_past_the_first_page_too()
    {
        for (var i = 0; i < AlertsViewModel.PageSize + 5; i++) Raise($"k{i}", slot: 1);
        var view = new AlertsViewModel(_alerts) { Slot = 1 };

        view.AcknowledgeAll();

        view.UnreadHere.ShouldBe(0);
    }

    [Fact]
    public void A_mount_s_tab_counts_are_its_unread_notices_of_each_level()
    {
        Raise("e1", AlertSeverity.Error, slot: 2);
        Raise("e2", AlertSeverity.Critical, slot: 2);
        Raise("w1", AlertSeverity.Warning, slot: 2);
        _alerts.Acknowledge(Raise("seen", AlertSeverity.Error, slot: 2).Id);
        Raise("other", AlertSeverity.Error, slot: 3);
        Raise("srv", AlertSeverity.Warning, slot: null);
        _alerts.Note("info", AlertSeverity.Info, 2, "Server", "m");
        var view = new AlertsViewModel(_alerts);

        var counts = view.TabCounts();
        counts[2].ShouldBe((1, 1, 1, 1));
        counts[3].ShouldBe((0, 1, 0, 0));
        counts[0].ShouldBe((0, 0, 1, 0));
        counts.ContainsKey(4).ShouldBeFalse();
    }

    [Fact]
    public void Clearing_read_notices_of_one_mount_leaves_the_others()
    {
        Raise("one", slot: 1);
        Raise("two", slot: 2);
        Raise("srv", slot: null);
        _alerts.Resolve("one");
        _alerts.Resolve("two");
        _alerts.Resolve("srv");
        _alerts.AcknowledgeAll(1);
        _alerts.AcknowledgeAll(2);
        _alerts.AcknowledgeAll();

        new AlertsViewModel(_alerts) { Slot = 1 }.ClearRead();
        _alerts.All().Select(a => a.Key).Order().ShouldBe(["srv", "two"]);

        new AlertsViewModel(_alerts) { Slot = 0 }.ClearRead();
        _alerts.All().ShouldHaveSingleItem().Key.ShouldBe("two");
    }

    // An address naming a mount there is not, as a hand-typed one can, still opens on a tab.
    [Theory]
    [InlineData("/notices?slot=7")]
    [InlineData("/notices?slot=-1")]
    [InlineData("/notices?slot=abc")]
    [InlineData("/notices?slot=")]
    [InlineData("/notices?slot=1.5")]
    [InlineData("/notices?slot=-2147483648")]
    [InlineData("/notices?slot=99999999999999999999")]
    public async Task An_address_naming_no_mount_opens_the_tab_with_the_worst(string path)
    {
        Raise("a", AlertSeverity.Error, slot: 3, message: "three broke");

        var page = await Page(path);

        Regex.Match(page, "<button[^>]*data-tab=\"3\"[^>]*>").Value.ShouldContain("aria-selected=\"true\"");
    }

    // With no notice anywhere a tab is still chosen, so that the buttons never act on every mount at once.
    [Theory]
    [InlineData("/notices?slot=abc")]
    [InlineData("/notices?slot=-2147483648")]
    public async Task An_address_naming_no_mount_opens_the_first_mount_when_nothing_is_unread(string path)
    {
        var page = await Page(path);

        Regex.Match(page, "<button[^>]*data-tab=\"1\"[^>]*>").Value.ShouldContain("aria-selected=\"true\"");
    }

    // A notice's link to the logs, mistyped or cut short, opens the Logs page all the same.
    [Theory]
    [InlineData("/logs?at=2026-11-28T12:00:00Z&session=1&slot=abc")]
    [InlineData("/logs?at=2026-11-28T12:00:00Z&session=yes&slot=1")]
    [InlineData("/logs?at=2026-11-28T12:00:00Z&session=1&slot=-2147483648")]
    [InlineData("/logs?at=never&session=1&slot=99")]
    public async Task The_logs_page_opens_whatever_its_address_names(string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "gsm-notice-logs-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var monitor = new MountMonitor(root, _h.Clock, new MonitorSettings());
            var page = await Page(path, new LogSource(monitor, root));

            page.ShouldContain("Live view");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("0", 0)]
    [InlineData("6", 6)]
    [InlineData("7", null)]
    [InlineData("-1", null)]
    [InlineData("-2147483648", null)]
    [InlineData("abc", null)]
    [InlineData(" 3", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_mount_an_address_names_is_a_slot_or_the_server_or_none(string? text, int? slot) =>
        AlertsViewModel.SlotNamed(text).ShouldBe(slot);

    // A notice that comes between the list being drawn and the click has not been seen.
    [Fact]
    public void Mark_all_read_leaves_a_notice_that_came_after_the_list_was_drawn()
    {
        Raise("a", slot: 1);
        Raise("b", AlertSeverity.Warning, slot: 1);
        var view = new AlertsViewModel(_alerts) { Slot = 1 };
        _ = view.Groups; // drawn
        Later();
        Raise("late", AlertSeverity.Critical, slot: 1);

        view.AcknowledgeAll();

        _alerts.All().Where(a => a.Unread).Select(a => a.Key).ShouldBe(["late"]);
        // The two read have gone to the Read list; drawn alone, the next click takes it.
        view.Groups.Sum(g => g.Rows.Count).ShouldBe(1);
        view.AcknowledgeAll();
        _alerts.All().ShouldNotContain(a => a.Unread);
    }

    // A filter changed since the drawing is the filter the click goes by.
    [Fact]
    public void Mark_all_read_goes_by_a_filter_changed_since_the_list_was_drawn()
    {
        Raise("a", slot: 1);
        Raise("b", AlertSeverity.Warning, slot: 1);
        var view = new AlertsViewModel(_alerts) { Slot = 1 };
        _ = view.Groups;

        view.Severity = AlertSeverity.Warning;
        view.AcknowledgeAll();

        _alerts.All().Where(a => a.Unread).Select(a => a.Key).ShouldBe(["a"]);
    }

    // The button takes away what is read and over, on the tab chosen: not a condition still going on.
    [Fact]
    public async Task The_remove_read_button_says_what_it_removes()
    {
        var page = await Page("/notices");

        Regex.Match(page, "<button[^>]*class=\"clear-read\"[^>]*>").Value
            .ShouldContain("Remove the notices on this tab that you have read and that are over");
    }

    [Fact]
    public async Task The_notices_page_has_a_tab_for_each_mount_and_the_server_with_one_count()
    {
        Raise("a", AlertSeverity.Error, slot: 3, message: "three broke");
        Raise("b", AlertSeverity.Warning, slot: 3, message: "three careful");
        Raise("c", AlertSeverity.Warning, slot: 4, message: "four careful");
        Raise("d", AlertSeverity.Error, slot: 5, message: "five broke");

        var page = await Page("/notices?slot=3");

        for (var slot = 1; slot <= 6; slot++) page.ShouldContain($"data-tab=\"{slot}\"");
        page.ShouldContain("data-tab=\"0\"");
        var three = Regex.Match(page, "<button[^>]*data-tab=\"3\"[^>]*>.*?</button>", RegexOptions.Singleline).Value;
        three.ShouldContain("aria-selected=\"true\"");
        // One circle, with all that is unread, in the colour of the worst.
        Regex.Matches(three, "<span class=\"tab-count").Count.ShouldBe(1, three);
        Regex.IsMatch(three, "class=\"tab-count error\"[^>]*>\\s*2\\s*<").ShouldBeTrue(three);
        var four = Regex.Match(page, "<button[^>]*data-tab=\"4\"[^>]*>.*?</button>", RegexOptions.Singleline).Value;
        Regex.IsMatch(four, "class=\"tab-count warning\"[^>]*>\\s*1\\s*<").ShouldBeTrue(four);
        var one = Regex.Match(page, "<button[^>]*data-tab=\"1\"[^>]*>.*?</button>", RegexOptions.Singleline).Value;
        one.ShouldNotContain("tab-count");
        // "Mount 1" without the GS, to keep the tabs small: the tooltip has the whole name.
        Regex.Replace(one, "title=\"[^\"]*\"", "").ShouldNotContain("GS");
        Regex.IsMatch(one, ">\\s*Mount 1\\s*<").ShouldBeTrue(one);
        one.ShouldContain("title=\"GS Mount 1\"");
        Regex.Match(page, "<button[^>]*data-tab=\"0\"[^>]*>.*?</button>", RegexOptions.Singleline).Value.ShouldContain("Server");
        // Only this mount's notices, and no mount to pick in a list.
        page.ShouldContain("three broke");
        page.ShouldContain("three careful");
        page.ShouldNotContain("four careful");
        page.ShouldNotContain("five broke");
        page.ShouldNotContain("aria-label=\"Mount\"");
    }

    [Fact]
    public async Task An_unread_notice_is_not_dimmed_though_it_has_ended()
    {
        Raise("ended", slot: 3, message: "ended unread");
        _alerts.Resolve("ended");
        Raise("read", slot: 3, message: "already read");
        _alerts.Acknowledge(_alerts.All().Single(a => a.Key == "read").Id);
        Raise("open", slot: 3, message: "open unread");
        var view = new AlertsViewModel(_alerts) { Slot = 3 };
        (view.UnreadHere, view.ReadHere).ShouldBe((2, 1));

        var page = await Page("/notices?slot=3");

        string Row(string text) => Regex.Matches(page, "<li[^>]*alert-row[^>]*>.*?</li>", RegexOptions.Singleline)
            .Select(m => m.Value).Single(r => r.Contains(text)).Split('>')[0];
        // The classes that dim a row: neither is on one that is still unread, ended or not.
        foreach (var text in new[] { "ended unread", "open unread" })
        {
            Row(text).ShouldNotContain("seen");
            Row(text).ShouldNotContain("resolved");
            Row(text).ShouldContain("unread");
        }
    }

    [Fact]
    public async Task The_notices_tour_starts_with_the_mount_tabs_and_each_of_its_page_parts_is_on_the_page()
    {
        Raise("a", slot: 3, message: "it broke");
        var root = Path.Combine(Path.GetTempPath(), "gsm-tour-" + Guid.NewGuid().ToString("N"));
        using var monitor = new MountMonitor(root, _h.Clock, new MonitorSettings());
        var page = await Page("/notices?slot=3", new LogSource(monitor, root));

        var steps = WebUI.Tours.TourSteps.Notices;
        steps.Select(x => x.Key).Take(3).ShouldBe(["NoticesBadge", "NoticesGroup", "NoticesTabs"]);
        // The card on a mount's setup that says which levels its pages show.
        steps.Single(x => x.Key == "NoticesMount").ShouldSatisfyAllConditions(
            x => x.Page.ShouldBe("mount/{slot}/setup"), x => x.Selector.ShouldBe("[data-card=\"notices\"]"));
        // Each part the tour points at on this page is there to point at: for each name in its selector, an element of
        // that tag with those classes among its own.
        var elements = Regex.Matches(page, "<(?<tag>[a-z][a-z0-9]*)\\b[^<>]*?\\sclass=\"(?<classes>[^\"]*)\"")
            .Select(m => (Tag: m.Groups["tag"].Value, Classes: m.Groups["classes"].Value.Split(' ')))
            .ToList();
        var here = steps.Where(x => x.Page == "notices" && x.Selector.Length > 0).ToList();
        here.ShouldNotBeEmpty();
        foreach (var step in here)
        {
            foreach (var part in step.Selector.Split(' '))
            {
                var names = part.Split('.');
                elements.Any(e => (names[0].Length == 0 || e.Tag == names[0]) && names[1..].All(e.Classes.Contains))
                    .ShouldBeTrue($"{step.Key}: {part}");
            }
        }
    }

    [Fact]
    public async Task The_unread_button_counts_the_tab_s_notices_not_every_mount_s()
    {
        Raise("a", slot: 3, message: "three broke");
        Raise("b", slot: 4, message: "four broke");
        Raise("c", slot: 4, message: "four again");

        (await Page("/notices?slot=3")).ShouldContain("Unread (1)");
        (await Page("/notices?slot=4")).ShouldContain("Unread (2)");
        new AlertsViewModel(_alerts).UnreadHere.ShouldBe(3);
    }

    [Fact]
    public async Task The_notices_page_opens_on_the_mount_with_the_worst_unread_when_none_is_named()
    {
        Raise("a", AlertSeverity.Warning, slot: 2, message: "two careful");
        Raise("b", AlertSeverity.Error, slot: 5, message: "five broke");

        var page = await Page("/notices");

        page.ShouldContain("five broke");
        page.ShouldNotContain("two careful");
    }

    [Fact]
    public async Task A_notice_has_no_go_to_mount_link_and_its_logs_link_is_the_session_log()
    {
        Raise("a", slot: 3, message: "it broke");

        foreach (var path in new[] { "/notices", "/" })
        {
            var page = await Page(path);
            page.ShouldNotContain("class=\"goto\"");
            page.ShouldNotContain("Go to GS Mount 3");
        }

        var notices = await Page("/notices");
        notices.ShouldContain("Session log at that time");
        notices.ShouldNotContain("Logs at that time");
    }

    [Fact]
    public async Task The_menu_has_notices_with_the_unread_count_just_above_logs()
    {
        Raise("a");
        _alerts.Note("b", AlertSeverity.Info, null, "Server", "woke");

        var page = await Page("/");

        page.ShouldContain("<span class=\"notice-count error\">2</span>");
        var entry = page.IndexOf("href=\"notices\"", StringComparison.Ordinal);
        var settings = page.IndexOf("href=\"settings\"", StringComparison.Ordinal);
        var logs = page.IndexOf("href=\"logs\"", StringComparison.Ordinal);
        entry.ShouldBeGreaterThan(settings);
        entry.ShouldBeLessThan(logs);
        page.ShouldContain("<span class=\"badge info\">1</span>");
    }

    [Theory]
    [InlineData(AlertSeverity.Critical, "critical")]
    [InlineData(AlertSeverity.Error, "error")]
    [InlineData(AlertSeverity.Warning, "warning")]
    [InlineData(AlertSeverity.Info, "info")]
    public async Task The_menu_s_number_takes_the_colour_of_the_worst_unread(AlertSeverity worst, string colour)
    {
        // A worse one already read does not count.
        _alerts.Acknowledge(Raise("read", AlertSeverity.Critical).Id);
        Raise("worst", worst);
        _alerts.Note("info", AlertSeverity.Info, null, "Server", "m");

        var page = await Page("/");

        page.ShouldContain($"<span class=\"notice-count {colour}\">2</span>");
    }

    [Fact]
    public async Task With_nothing_unread_the_menu_has_no_number()
    {
        _alerts.Acknowledge(Raise("a").Id);

        var page = await Page("/");

        page.ShouldContain("href=\"notices\"");
        page.ShouldNotContain("notice-count");
        page.ShouldNotContain("alert-badge");
    }

    [Theory]
    [InlineData("/alerts")]
    [InlineData("/notices")]
    public async Task The_old_address_and_the_new_show_notices(string path)
    {
        Raise("a", message: "it broke");

        var page = await Page(path);

        page.ShouldContain("<h2 class=\"full-page\">Notices"); // and its help button
        page.ShouldContain("it broke");
    }

    [Fact]
    public void Groups_are_mounts_in_order_then_the_server()
    {
        Raise("s", slot: null);
        Raise("two", slot: 2);
        Raise("one", slot: 1);
        Later();
        Raise("one-later", slot: 1);

        var groups = new AlertsViewModel(_alerts).Groups;

        groups.Select(g => g.Label).ShouldBe(["GS Mount 1", "GS Mount 2", "Server"]);
        groups[0].Rows.Select(a => a.Key).ShouldBe(["one-later", "one"]);
    }

    [Fact]
    public void Unread_counts_ended_and_information_and_the_tabs_filter_by_it()
    {
        Raise("ended");
        _alerts.Resolve("ended");
        _alerts.Note("info", AlertSeverity.Info, null, "Server", "m");
        _alerts.Acknowledge(Raise("read").Id);
        var view = new AlertsViewModel(_alerts);

        (view.Unread, view.Errors, view.Warnings, view.Infos).ShouldBe((2, 1, 0, 1));
        view.Tab.ShouldBe(NoticeTab.Unread);
        view.Shown.Count.ShouldBe(2);
        view.Tab = NoticeTab.Read;
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("read");
    }

    [Fact]
    public void Marking_a_group_read_leaves_the_others()
    {
        Raise("s", slot: null);
        Raise("one", slot: 1);
        Raise("two", slot: 2);
        var view = new AlertsViewModel(_alerts);

        view.Slot = 0;
        view.AcknowledgeAll();
        view.Slot = 2;
        view.AcknowledgeAll();
        view.Slot = null;

        // Only the mount left is still unread; the others are on the Read list.
        view.Groups.Select(g => g.Slot).ShouldBe([1]);
        view.Tab = NoticeTab.Read;
        view.Groups.Select(g => g.Slot).ShouldBe([2, null]);
        view.Unread.ShouldBe(1);
        _alerts.All().Single(x => x.Unread).Slot.ShouldBe(1);
    }

    [Fact]
    public void The_filters_and_the_export()
    {
        Raise("a", slot: 1, message: "=cmd, \"quoted\"");
        Raise("b", AlertSeverity.Warning, slot: null, message: "server");
        var view = new AlertsViewModel(_alerts) { Slot = 0 };
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("b");
        (view.Slot, view.Severity) = (null, AlertSeverity.Error);
        view.Shown.ShouldHaveSingleItem().Key.ShouldBe("a");

        var lines = view.Csv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        lines.Length.ShouldBe(2);
        lines[0].ShouldStartWith("Id,Severity,Slot");
        lines[1].ShouldContain("\"GS Mount 1\"");
        lines[1].ShouldContain("\"'=cmd, \"\"quoted\"\"\"");
    }

    [Fact]
    public void The_settings_default_to_no_warning_toasts_and_error_notices()
    {
        var server = _h.Settings.Server;

        (server.ToastWarnings, server.NotifyErrors).ShouldBe((false, true));
        server.MarkReadOnClose.ShouldBeTrue();
    }
}
