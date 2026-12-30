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
using System.Xml.Linq;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using Alerts = GS.Mounts.WebUI.Pages.Alerts;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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
    private void RaiseOneOfEach(int slot = 2)
    {
        foreach (var severity in Enum.GetValues<AlertSeverity>())
            _alerts.Raise($"k{slot}.{severity}", severity, slot, "Mount", severity.ToString());
    }

    // Keeps the addresses a page asked to go to.
    private sealed class Moves : NavigationManager
    {
        public List<string> Went { get; } = [];
        public Moves(string path) => Initialize("http://localhost/", "http://localhost/" + path);
        protected override void NavigateToCore(string uri, NavigationOptions options) => Went.Add(uri);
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

        (shown.Critical, shown.Error, shown.Warning).ShouldBe((true, true, false));
    }

    // As on that mount's tab of the Notices page (owner, 2026-12-30): its own notices, at every level, whatever is
    // ticked for the corner messages.
    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    [InlineData("/mount/1/hand")]
    public async Task A_mounts_page_counts_that_mounts_own_notices_at_every_level(string path)
    {
        RaiseOneOfEach(1);
        RaiseOneOfEach(2);
        _alerts.Raise("server", AlertSeverity.Error, null, "Server", "of the server");

        Badge(await Get(path)).ShouldBe(("1", "1", "1", "1"));
    }

    // The badge of the Notices page follows the tab chosen there (owner, 2026-12-30).
    [Fact]
    public async Task The_notices_page_counts_the_tab_it_opens_on()
    {
        RaiseOneOfEach(2);
        _alerts.Raise("e", AlertSeverity.Error, 1, "Mount", "of mount 1");
        _alerts.Raise("s", AlertSeverity.Warning, null, "Server", "of the server");

        Badge(await Get("/notices?slot=1")).ShouldBe(("", "1", "", ""));
        Badge(await Get("/notices?slot=0")).ShouldBe(("", "", "1", ""));
        // With none named, the tab with the most red.
        Badge(await Get("/notices")).ShouldBe(("1", "1", "1", "1"));
    }

    [Fact]
    public async Task The_top_badge_follows_the_tab_pressed_on_the_notices_page()
    {
        RaiseOneOfEach(2);
        _alerts.Raise("e", AlertSeverity.Error, 1, "Mount", "of mount 1");
        var chosen = new ChosenTab();
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<NavigationManager>(new Moves("notices")).AddSingleton<IAlertService>(_alerts)
            .AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        using var drawn = new TestRenderer(services);
        await drawn.Show(window =>
        {
            window.OpenComponent<AlertCentre>(0);
            window.AddComponentParameter(1, nameof(AlertCentre.Tab), chosen);
            window.CloseComponent();
            window.OpenComponent<CascadingValue<ChosenTab>>(2);
            window.AddComponentParameter(3, nameof(CascadingValue<ChosenTab>.Value), chosen);
            window.AddComponentParameter(4, nameof(CascadingValue<ChosenTab>.ChildContent), (RenderFragment)(page =>
            {
                page.OpenComponent<Alerts>(0);
                page.CloseComponent();
            }));
            window.CloseComponent();
        });
        Badge((await drawn.Read()).Html).ShouldBe(("1", "1", "1", "1"));

        await drawn.Press(elements => elements.Single(e => e["data-tab"] == "1"));

        Badge((await drawn.Read()).Html).ShouldBe(("", "1", "", ""));
        drawn.Failures.ShouldBeEmpty();
    }

    // The browser's scripts, none of which the pages need here.
    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/help")]
    public async Task Other_pages_count_them_all(string path)
    {
        RaiseOneOfEach();

        Badge(await Get(path)).ShouldBe(("1", "1", "1", "1"));
    }

    // The ticks choose what pops up in the corner of a mount's pages, from any mount; its badge opens its own notices.
    [Fact]
    public async Task A_mounts_page_pops_up_what_is_ticked_for_it_and_its_badge_opens_its_own_notices()
    {
        Choose(1, new PageNoticeSettings { Critical = false, Error = true });
        var at = new Moves("mount/1/hand");
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<NavigationManager>(at).AddSingleton<IAlertService>(_alerts)
            .AddSingleton(new AlertPreferences(() => true, slot => _h.Settings.GetSlot(slot).PageNotices))
            .BuildServiceProvider();
        using var drawn = new TestRenderer(services);
        await drawn.Show(builder =>
        {
            builder.OpenComponent<AlertCentre>(0);
            builder.CloseComponent();
        });

        _alerts.Raise("c", AlertSeverity.Critical, 2, "Mount", "a stop on mount 2");
        _alerts.Raise("e", AlertSeverity.Error, 1, "Mount", "a failure on mount 1");
        // Raised after the other, so a look that shows it has seen both.
        for (var i = 0; i < 600 && !(await drawn.Read()).Html.Contains("a failure on mount 1"); i++) await Task.Delay(50);
        var page = await drawn.Read();
        page.Html.ShouldContain("a failure on mount 1");
        page.Html.ShouldNotContain("a stop on mount 2");

        await drawn.Fire(page.Elements.Single(e => e.Is("alert-badge")));
        at.Went.ShouldBe(["notices?slot=1"]);
        drawn.Failures.ShouldBeEmpty();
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
        caution.ShouldContain("no corner message for a safety stop");
        caution.ShouldEndWith("The Notices page still shows them, and so does the menu while Notices is in it.");
        // Another mount's card is not cautioned.
        (await Get("/mount/2/setup")).ShouldNotContain("notice-critical-off");
    }

    // The menu shows Notices only while it is ticked on the Menu Items card, so neither note may promise it there.
    [Theory]
    [InlineData("Strings.resx",
        "The Notices page keeps them all, and so does the menu count while Notices is in the menu.",
        "The Notices page still shows them, and so does the menu while Notices is in it.")]
    [InlineData("Strings.de-DE.resx",
        "Die Seite „Meldungen“ behält alle, ebenso der Zähler im Menü, solange „Meldungen“ darin steht.",
        "Die Seite „Meldungen“ zeigt sie weiterhin, ebenso das Menü, solange „Meldungen“ darin steht.")]
    [InlineData("Strings.fr-FR.resx",
        "La page Notifications les garde toutes, et le compteur du menu aussi tant que Notifications y figure.",
        "La page Notifications les montre toujours, et le menu aussi tant que Notifications y figure.")]
    [InlineData("Strings.it-IT.resx",
        "La pagina Notifiche le tiene tutte, e anche il contatore del menu finché Notifiche è nel menu.",
        "La pagina Notifiche le mostra comunque, e anche il menu finché Notifiche vi compare.")]
    [InlineData("Strings.zh-CN.resx", "“通知”页面保留全部通知；菜单中有“通知”时，菜单计数也保留全部通知。",
        "“通知”页面仍会显示；菜单中有“通知”时，菜单也会显示。")]
    public void The_notes_promise_the_menus_count_only_while_Notices_is_in_the_menu(
        string file, string keptEnding, string criticalEnding)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var words = XDocument.Load(Path.Combine(root, "src", "GS.Mounts.Localization", file)).Root!.Elements("data")
            .ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);

        words["PageNoticesNote"].ShouldEndWith(keptEnding, Case.Sensitive);
        words["PageNoticesCriticalOff"].ShouldEndWith(criticalEnding, Case.Sensitive);
    }

    [Fact]
    public async Task Setup_offers_every_level_that_can_pop_up_and_keeps_the_ticks()
    {
        var page = await Get("/mount/1/setup");

        foreach (var (name, ticked) in new[] { ("noticeCritical", true), ("noticeError", true), ("noticeWarning", false) })
            Regex.Match(page, $"<input[^>]*name=\"{name}\"[^>]*>").Value.ShouldSatisfyAllConditions(
                box => box.ShouldNotBeEmpty(name), box => box.Contains("checked").ShouldBe(ticked, name));
        // Information never pops up, so there is nothing to choose for it.
        page.ShouldNotContain("name=\"noticeInfo\"");

        var view = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);
        view.Load();
        (view.NoticeCritical, view.NoticeWarning) = (false, true);
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1).PageNotices;
        (saved.Critical, saved.Error, saved.Warning).ShouldBe((false, true, true));
    }
}
