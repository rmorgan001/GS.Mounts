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
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which notices show on a mount's own pages (notices spec, "On a mount's pages").</summary>
public sealed class MountPageNoticesTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;

    public MountPageNoticesTests()
    {
        _alerts = new AlertService(_h.Monitor);
        _h.Configure(1);
        _h.Configure(2);
    }

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
    }

    // One of each level, from a mount that is not necessarily the one whose page is looked at.
    private void RaiseOneOfEach()
    {
        foreach (var severity in Enum.GetValues<AlertSeverity>())
            _alerts.Raise($"k.{severity}", severity, 2, "Mount", severity.ToString());
    }

    private async Task<string> Get(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), alerts: _alerts,
            alertPreferences: new AlertPreferences(() => true, slot => _h.Settings.GetSlot(slot).PageNotices),
            settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static (string Critical, string Error, string Warning, string Info) Badge(string page)
    {
        string Count(string level) => Regex.Match(page, $"class=\"badge {level}\"[^>]*>(\\d+)<").Groups[1].Value;
        return (Count("critical"), Count("error"), Count("warning"), Count("info"));
    }

    private void Choose(int slot, PageNoticeSettings shown) => _h.Settings.UpdateSlot(slot, s => s with { PageNotices = shown });

    [Fact]
    public void Critical_and_errors_are_ticked_to_start_with()
    {
        var shown = new SlotSettings { Slot = 1 }.PageNotices;

        (shown.Critical, shown.Error, shown.Warning, shown.Info).ShouldBe((true, true, false, false));
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    [InlineData("/mount/1/hand")]
    public async Task A_mounts_page_counts_only_what_is_ticked_for_it(string path)
    {
        RaiseOneOfEach();

        Badge(await Get(path)).ShouldBe(("1", "1", "", ""));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/notices")]
    public async Task Other_pages_count_them_all(string path)
    {
        RaiseOneOfEach();

        Badge(await Get(path)).ShouldBe(("1", "1", "1", "1"));
    }

    [Fact]
    public async Task Each_mount_has_its_own_ticks()
    {
        RaiseOneOfEach();
        Choose(2, new PageNoticeSettings { Critical = true, Error = false, Warning = true, Info = true });

        Badge(await Get("/mount/2")).ShouldBe(("1", "", "1", "1"));
        Badge(await Get("/mount/1")).ShouldBe(("1", "1", "", ""));
    }

    [Fact]
    public void A_level_not_ticked_gives_no_message_in_the_corner()
    {
        var toasts = new ToastsViewModel(_alerts) { Warnings = true };
        var ticked = new PageNoticeSettings();
        toasts.Shows = severity => ticked.Shows(severity);
        RaiseOneOfEach();
        toasts.Refresh();

        toasts.Shown.Select(t => t.Alert.Severity).ShouldBe([AlertSeverity.Critical, AlertSeverity.Error], ignoreOrder: true);
        toasts.More.ShouldBe(0);

        // Held, not thrown away: a page that shows every level still has the warning.
        toasts.Shows = _ => true;
        toasts.Shown.Select(t => t.Alert.Severity).ShouldContain(AlertSeverity.Warning);
    }

    [Fact]
    public async Task A_notices_link_to_the_session_log_says_which_mount_it_is_about()
    {
        _alerts.Raise("a", AlertSeverity.Error, 2, "Mount", "of mount 2");
        _alerts.Raise("b", AlertSeverity.Error, null, "Server", "of the server");

        Regex.Match(await Get("/notices?slot=2"), "class=\"goto-logs\" href=\"([^\"]*)\"").Groups[1].Value.ShouldEndWith("&session=1&slot=2");
        Regex.Match(await Get("/notices?slot=0"), "class=\"goto-logs\" href=\"([^\"]*)\"").Groups[1].Value.ShouldEndWith("&session=1&slot=0");
    }

    // The tick may be taken off; the card then says what will not be shown here, and where it still is.
    [Fact]
    public async Task Setup_cautions_while_critical_is_unticked_and_not_otherwise()
    {
        (await Get("/mount/1/setup")).ShouldNotContain("notice-critical-off");

        Choose(1, new PageNoticeSettings { Critical = false });

        var caution = Regex.Match(await Get("/mount/1/setup"), "<p[^>]*notice-critical-off[^>]*>(.*?)</p>").Groups[1].Value;
        caution.ShouldContain("no badge and no corner message for a safety stop");
        caution.ShouldContain("The Notices page and the menu still show them");
        // Another mount's card is not cautioned.
        (await Get("/mount/2/setup")).ShouldNotContain("notice-critical-off");
    }

    [Fact]
    public async Task Setup_offers_every_level_and_keeps_the_ticks()
    {
        var page = await Get("/mount/1/setup");

        foreach (var (name, ticked) in new[] { ("noticeCritical", true), ("noticeError", true), ("noticeWarning", false), ("noticeInfo", false) })
            Regex.Match(page, $"<input[^>]*name=\"{name}\"[^>]*>").Value.ShouldSatisfyAllConditions(
                box => box.ShouldNotBeEmpty(name), box => box.Contains("checked").ShouldBe(ticked, name));

        var view = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);
        view.Load();
        (view.NoticeCritical, view.NoticeWarning) = (false, true);
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1).PageNotices;
        (saved.Critical, saved.Error, saved.Warning, saved.Info).ShouldBe((false, true, true, false));
    }
}
