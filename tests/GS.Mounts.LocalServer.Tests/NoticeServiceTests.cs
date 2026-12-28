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
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Notices (docs/specs/notices.md).</summary>
public sealed class NoticeServiceTests : IDisposable
{
    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private readonly SessionHarness _h = new();
    private readonly Time _time = new();
    private readonly AlertService _alerts;

    public NoticeServiceTests() => _alerts = new AlertService(_h.Monitor, _time);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
    }

    private Alert Raise(string key, AlertSeverity severity = AlertSeverity.Error, int? slot = 1, string message = "m") =>
        _alerts.Raise(key, severity, slot, "Mount", message);

    private void Later(double seconds = 1) => _time.Now += TimeSpan.FromSeconds(seconds);

    private void Logged(string message, int slot = 1) => _alerts.LogError(new MonitorEntry(
        _time.Now.UtcDateTime, 0, 1, slot, MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Error, 1,
        "Move", message));

    [Fact]
    public void A_page_failure_is_a_quiet_unlogged_event_counted_on_repeat()
    {
        var logged = _h.Monitor.Entries.Count;

        _alerts.Failed(1, "Port 3 is busy");
        _alerts.Failed(1, "Port 4 is busy");

        var alert = _alerts.All().ShouldHaveSingleItem();
        (alert.Severity, alert.Lasting, alert.Quiet, alert.Count, alert.Unread, alert.Problem)
            .ShouldBe((AlertSeverity.Warning, false, true, 2, true, false));
        _h.Monitor.Entries.Count.ShouldBe(logged);
    }

    [Fact]
    public void A_long_message_is_held_whole_under_a_short_key()
    {
        var message = new string('x', 1000) + "\r\nsecond";

        _alerts.Failed(null, message);

        var alert = _alerts.All().ShouldHaveSingleItem();
        alert.Message.ShouldBe(message);
        alert.Key.Length.ShouldBeLessThanOrEqualTo(200);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failure_also_logged_as_an_error_is_one_notice(bool pageFirst)
    {
        if (pageFirst) _alerts.Failed(1, "boom");
        Logged("Error moving: boom");
        if (!pageFirst) _alerts.Failed(1, "boom");

        var alert = _alerts.All().ShouldHaveSingleItem();
        (alert.Severity, alert.Quiet, alert.Lasting).ShouldBe((AlertSeverity.Error, false, false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failure_that_already_raises_an_alert_is_one_notice(bool pageFirst)
    {
        if (pageFirst) _alerts.Failed(1, "no reply");
        Raise("slot1.connect", message: "GS Mount 1 could not connect: no reply");
        if (!pageFirst) _alerts.Failed(1, "no reply");

        var alert = _alerts.All().ShouldHaveSingleItem();
        (alert.Key, alert.Severity, alert.Lasting, alert.Quiet)
            .ShouldBe(("slot1.connect", AlertSeverity.Error, true, false));
    }

    [Fact]
    public void The_same_two_more_than_two_seconds_apart_are_two()
    {
        _alerts.Failed(1, "boom");
        Later(3);
        Logged("Error moving: boom");

        _alerts.All().Count.ShouldBe(2);
    }

    [Fact]
    public void Another_mount_s_failure_is_not_merged()
    {
        _alerts.Failed(1, "boom");
        Logged("Error moving: boom", slot: 2);

        _alerts.All().Count.ShouldBe(2);
    }

    [Fact]
    public void Clear_read_removes_what_is_read_and_over()
    {
        var lasting = Raise("present");
        var ended = Raise("ended");
        var noted = _alerts.Note("event", AlertSeverity.Info, null, "Server", "woke");
        _alerts.Note("unread", AlertSeverity.Info, null, "Server", "unread");
        _alerts.Resolve("ended");
        foreach (var id in new[] { lasting.Id, ended.Id, noted.Id }) _alerts.Acknowledge(id);

        _alerts.ClearRead();

        _alerts.All().Select(a => a.Key).Order().ShouldBe(["present", "unread"]);
    }

    [Fact]
    public void Trimming_takes_the_oldest_of_a_colour_that_is_over_unread_or_not()
    {
        Raise("unread-ended");
        _alerts.Resolve("unread-ended");
        Later();
        _alerts.Acknowledge(_alerts.Note("read-event", AlertSeverity.Info, null, "Server", "m").Id);
        for (var i = 0; i < AlertService.KeptEach; i++)
        {
            Later(0.01);
            Raise($"k{i}");
        }

        var all = _alerts.All();

        all.ShouldNotContain(a => a.Key == "unread-ended");
        all.ShouldContain(a => a.Key == "read-event");
        all.Count(a => a.Key.StartsWith('k')).ShouldBe(AlertService.KeptEach);
    }

    [Fact]
    public void Info_and_page_failures_make_no_message_notification_or_tray_colour()
    {
        var toasts = new ToastsViewModel(_alerts, _time) { Warnings = true };
        var tray = new TrayNotices(_alerts, () => true);
        Raise("i", AlertSeverity.Info);
        _alerts.Failed(1, "refused");

        toasts.Refresh();

        toasts.Shown.ShouldBeEmpty();
        tray.New().ShouldBeEmpty();
        TrayState.Of(_alerts.All()).ShouldBe(TrayState.Of([]));
        new AlertsViewModel(_alerts).Worst(1).ShouldBeNull();
        _h.Monitor.Entries.Single(e => e.Message == "Mount: m").Type.ShouldBe(MonitorType.Information);
    }

    [Fact]
    public void A_logged_error_still_colours_the_tray_until_read()
    {
        Logged("broke");
        TrayState.Of(_alerts.All()).Level.ShouldBe(TrayLevel.Error);

        _alerts.AcknowledgeAll();

        TrayState.Of(_alerts.All()).Level.ShouldBe(TrayLevel.Normal);
    }

    [Theory]
    [InlineData(AlertSeverity.Warning, false, TrayLevel.Normal)]
    [InlineData(AlertSeverity.Warning, true, TrayLevel.Warning)]
    [InlineData(AlertSeverity.Error, false, TrayLevel.Error)]
    [InlineData(AlertSeverity.Critical, false, TrayLevel.Critical)]
    public void Only_what_is_still_so_and_this_run_s_errors_colour_the_tray_and_dots(
        AlertSeverity severity, bool lasting, TrayLevel expected)
    {
        _alerts.Raise("a", severity, 1, "Mount", "m", lasting: lasting);

        TrayState.Of(_alerts.All()).Level.ShouldBe(expected);
        new AlertsViewModel(_alerts).Worst(1).ShouldBe(expected == TrayLevel.Normal ? null : severity);
    }

    [Fact]
    public void The_tray_menu_counts_every_unread_notice()
    {
        Raise("ended");
        _alerts.Resolve("ended");
        _alerts.Failed(1, "refused");
        _alerts.Acknowledge(Raise("read").Id);
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var menu = new TrayMenu(_h.Slots, lifetime, _ => true, _ => { }, null, alerts: _alerts);

        // The one that has ended and the page's refusal, and not the one that has been read.
        menu.AlertsEntry.ShouldBe("Notices (2)");
    }
}
