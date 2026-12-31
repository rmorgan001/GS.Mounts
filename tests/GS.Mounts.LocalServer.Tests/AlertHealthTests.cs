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
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which alerts colour a mount (docs/specs/mount-health.md).</summary>
public sealed class AlertHealthTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 30, 21, 0, 0, TimeSpan.Zero));
    private readonly AlertService _alerts;

    public AlertHealthTests() => _alerts = new AlertService(_h.Monitor, _time);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private Alert Raise(string key, int? slot = 1, AlertSeverity severity = AlertSeverity.Error) =>
        _alerts.Raise(key, severity, slot, "Mount", key);

    private HealthImpact Impact(int slot = 1) => AlertHealth.Of(_alerts.All(), slot, Now).Impact;

    private void Read() => _alerts.AcknowledgeAll();

    private void Later(TimeSpan time) => _time.Advance(time);

    [Fact]
    public void A_server_wide_alert_colours_no_mount()
    {
        _alerts.Raise(AlertCatalog.Log(0, "Server", "broke"), AlertSeverity.Error, null, "Log", "broke");

        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void Another_mounts_alert_colours_this_one_not_at_all()
    {
        Raise(AlertCatalog.Slew(2), slot: 2);

        (Impact(1), Impact(2)).ShouldBe((HealthImpact.None, HealthImpact.Amber));
    }

    [Fact]
    public void An_alert_with_no_impact_is_ignored()
    {
        Raise(AlertCatalog.Link(1), severity: AlertSeverity.Critical);

        Impact().ShouldBe(HealthImpact.None);
    }

    // The oldest of a colour goes as a new one comes, but not a condition that is still so (docs/specs/notices.md).
    [Fact]
    public void A_condition_still_present_is_not_pushed_out_by_later_notices()
    {
        Raise(AlertCatalog.Motion(1));
        for (var i = 0; i < AlertLimit.Each; i++)
        {
            Later(TimeSpan.FromSeconds(1));
            _alerts.Raise(AlertCatalog.Log(1, "Move", $"failure {(char)('a' + i % 26)}{(char)('a' + i / 26)}"),
                AlertSeverity.Error, 1, "Log", "failed");
        }

        _alerts.All().ShouldContain(a => a.Key == AlertCatalog.Motion(1) && !a.Resolved);
        Later(TimeSpan.FromHours(1));
        Impact().ShouldBe(HealthImpact.Amber);
        // Room is made from what is over: the oldest event went in its place.
        _alerts.All().Count(a => a.Slot == 1).ShouldBe(AlertLimit.Each);

        // Once ended it takes its turn like any other.
        _alerts.Resolve(AlertCatalog.Motion(1));
        _alerts.Raise(AlertCatalog.Log(1, "Move", "one more"), AlertSeverity.Error, 1, "Log", "failed");
        _alerts.All().ShouldNotContain(a => a.Key == AlertCatalog.Motion(1));
        _alerts.All().Count(a => a.Slot == 1).ShouldBe(AlertLimit.Each);
    }

    // Nothing that is still so is dropped to keep the number: the list is then longer than its limit.
    [Fact]
    public void Conditions_all_still_present_are_all_kept_past_the_limit()
    {
        for (var i = 0; i < AlertLimit.Each + 3; i++)
        {
            Raise(AlertCatalog.Phd(1), severity: AlertSeverity.Warning);
            // Read, so that the next is listed anew while this one goes on.
            Read();
            Later(TimeSpan.FromSeconds(1));
        }

        _alerts.All().Count(a => a.Key == AlertCatalog.Phd(1) && !a.Resolved).ShouldBe(AlertLimit.Each + 3);
    }

    [Fact]
    public void A_condition_colours_until_resolved_read_or_not()
    {
        Raise(AlertCatalog.Phd(1), severity: AlertSeverity.Warning);
        Later(TimeSpan.FromHours(3));
        Read();

        Impact().ShouldBe(HealthImpact.Amber);
        _alerts.Resolve(AlertCatalog.Phd(1));
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void An_event_colours_for_one_minute_after_it_last_happened()
    {
        Raise(AlertCatalog.Slew(1));

        Later(TimeSpan.FromSeconds(59));
        Impact().ShouldBe(HealthImpact.Amber);
        Later(TimeSpan.FromSeconds(1));
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void A_logged_error_that_happens_again_colours_for_a_minute_from_the_repeat()
    {
        var error = AlertCatalog.Log(1, "Connect", "Could not find file COM3");
        _alerts.Raise(error, AlertSeverity.Error, 1, "Connect", "Could not find file COM3");
        Later(TimeSpan.FromSeconds(50));
        _alerts.Raise(error, AlertSeverity.Error, 1, "Connect", "Could not find file COM3");

        Later(TimeSpan.FromSeconds(50));
        Impact().ShouldBe(HealthImpact.Amber);
        Later(TimeSpan.FromSeconds(10));
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void Reading_clears_an_event_even_once_it_is_over()
    {
        Raise(AlertCatalog.Slew(1));

        Read();

        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void A_repeat_after_reading_is_listed_again_and_colours_again()
    {
        Raise(AlertCatalog.Slew(1));
        Read();
        Later(TimeSpan.FromMinutes(1));

        Raise(AlertCatalog.Slew(1));

        Impact().ShouldBe(HealthImpact.Amber);
        _alerts.All().Select(a => a.Unread).ShouldBe([false, true], ignoreOrder: true);
        Later(TimeSpan.FromSeconds(1));
        Read();
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void What_happens_again_is_listed_as_unread_and_can_be_read_there()
    {
        var view = new WebUI.ViewModels.AlertsViewModel(_alerts);
        Raise(AlertCatalog.Slew(1));
        Read();
        view.Shown.ShouldBeEmpty();
        Later(TimeSpan.FromMinutes(1));
        Raise(AlertCatalog.Slew(1));

        var again = view.Shown.ShouldHaveSingleItem();
        again.Unread.ShouldBeTrue();
        Later(TimeSpan.FromSeconds(1));
        view.Acknowledge(again.Id);

        // Read from the page, it goes to the Read list, with the one read before, until the read ones are removed.
        view.Shown.ShouldBeEmpty();
        view.UnreadHere.ShouldBe(0);
        view.Tab = WebUI.ViewModels.NoticeTab.Read;
        view.Shown.Count.ShouldBe(2);
        view.ClearRead();
        view.Shown.ShouldBeEmpty();
    }

    [Fact]
    public void A_critical_condition_is_red_until_it_is_over_and_its_notice_stays_unread()
    {
        Raise(AlertCatalog.Fault(1, "Limit"), severity: AlertSeverity.Critical);
        Later(TimeSpan.FromDays(1));
        Impact().ShouldBe(HealthImpact.Red);

        _alerts.Resolve(AlertCatalog.Fault(1, "Limit"));

        Impact().ShouldBe(HealthImpact.None);
        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    // A watchdog's park that failed is not seen to end.
    [Fact]
    public void A_critical_event_is_red_until_read()
    {
        _alerts.Raise("slot1.watchdog.failed", AlertSeverity.Critical, 1, "Safety", "It did not park", lasting: false);
        Later(TimeSpan.FromDays(1));

        Impact().ShouldBe(HealthImpact.Red);
        Read();
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void A_critical_condition_still_there_stays_red_when_read()
    {
        Raise(AlertCatalog.Fault(1, "Pulse"), severity: AlertSeverity.Critical);

        Read();

        Impact().ShouldBe(HealthImpact.Red);
        _alerts.Resolve(AlertCatalog.Fault(1, "Pulse"));
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void A_site_change_colours_until_read_however_long()
    {
        Raise(AlertCatalog.SiteChanged(1), severity: AlertSeverity.Warning);
        Later(TimeSpan.FromHours(1));

        Impact().ShouldBe(HealthImpact.Amber);
        Read();
        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void An_emergency_stop_colours_nothing()
    {
        // The server raises it for no mount, which colours none. Its key has no colour of its own either: raised for
        // this mount, as here, and as serious as it can be, it still colours nothing.
        _alerts.Raise(AlertCatalog.EmergencyStop, AlertSeverity.Critical, 1, "Safety", "stopped", lasting: false);

        Impact().ShouldBe(HealthImpact.None);
    }

    [Fact]
    public void The_worst_active_alert_decides_and_is_named()
    {
        Raise(AlertCatalog.Slew(1));
        Raise(AlertCatalog.Fault(1, "Limit"), severity: AlertSeverity.Critical);

        var (impact, worst) = AlertHealth.Of(_alerts.All(), 1, Now);

        impact.ShouldBe(HealthImpact.Red);
        worst!.Key.ShouldBe(AlertCatalog.Fault(1, "Limit"));
    }

    [Fact]
    public void A_refused_pulse_is_noted()
    {
        MountConnection.NotePulseRefused(_alerts, 1);

        var notice = _alerts.All().ShouldHaveSingleItem();
        (notice.Key, notice.Severity, notice.Slot, notice.Quiet, notice.HealthImpact, notice.Message).ShouldBe(
            (AlertCatalog.PulseRejected(1), AlertSeverity.Warning, 1, true, HealthImpact.Amber,
                "GS Mount 1 refused a guide pulse"));
    }
}
