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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Tours;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The Menu Items card of Server Settings: a box for each item of the left menu, ticked while it is shown, saved with
/// the page's Save (asked for by the owner, 2026-12-29).
/// </summary>
public sealed class MenuItemsCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public static TheoryData<string> Items => [.. MenuItems.All];

    public void Dispose() => _h.Dispose();

    private IReadOnlyList<string> Hidden => _h.Settings.Server.HiddenMenuItems;

    // What a server started again would read.
    private IEnumerable<string?> HiddenInTheFile =>
        JsonNode.Parse(File.ReadAllText(_h.SettingsFile))!["server"]!["hiddenMenuItems"]!.AsArray()
            .Select(name => name?.GetValue<string>());

    private void Hide(params string[] names) =>
        _h.Settings.UpdateServer(_h.Settings.Server with { HiddenMenuItems = names });

    private ServerSettingsViewModel View() => new(new ServerSetup(_h.Settings, _h.Clock, listeningPort: 5050));

    private static void Saved(ServerSettingsViewModel view) => view.Save().ShouldBeTrue(view.ErrorMessage);

    // ---- The page -----------------------------------------------------------------------------------------------

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port, slots: _h.Slots), settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));
    }

    private static string Card(string page, string name) => Regex.Match(page,
        $"<section data-card=\"{name}\"[^>]*>.*?</section>", RegexOptions.Singleline).Value;

    // The boxes of the card, in order: the name, the words beside it, and whether it is ticked.
    private static List<(string Name, string Label, bool Ticked)> Boxes(string card) =>
    [
        .. Regex.Matches(card, "<label class=\"check\"><input ([^>]*)>([^<]*)</label>").Select(box => (
            Regex.Match(box.Groups[1].Value, "\\bname=\"([^\"]*)\"").Groups[1].Value, box.Groups[2].Value.Trim(),
            Regex.IsMatch(box.Groups[1].Value, "\\bchecked\\b")))
    ];

    private static List<string> Unticked(string card) =>
        [.. Boxes(card).Where(box => !box.Ticked).Select(box => box.Name)];

    [Fact]
    public async Task The_card_has_a_ticked_box_for_each_item_in_the_menus_order()
    {
        var card = Card(await Page(), "menu");

        card.ShouldContain(">Menu Items</h3>");
        var line = card.IndexOf(">Ticked items are shown in the menu.</p>", StringComparison.Ordinal);
        line.ShouldBeGreaterThan(card.IndexOf("</h3>", StringComparison.Ordinal));
        line.ShouldBeLessThan(card.IndexOf("<input", StringComparison.Ordinal));
        var boxes = Boxes(card);
        boxes.Select(box => box.Name).ShouldBe(MenuItems.All.Select(name => "menu-" + name));
        boxes.Select(box => box.Label).ShouldBe([
            "Overview", "GS Mount 1", "GS Mount 2", "GS Mount 3", "GS Mount 4", "GS Mount 5", "GS Mount 6", "Sites",
            "Notices", "Logs", "Support", "Donation"
        ]);
        boxes.ShouldAllBe(box => box.Ticked);
        Regex.Count(card, "<input").ShouldBe(boxes.Count);
        Regex.Match(card, "<details class=\"help-tip\">.*?<p>([^<]*)</p>", RegexOptions.Singleline).Groups[1].Value
            .ShouldStartWith("Chooses what the menu at the left shows");
    }

    [Fact]
    public async Task A_mount_with_a_name_of_its_own_shows_it()
    {
        _h.Configure(2, slot => slot with { DisplayName = "EQ6-R" });

        Boxes(Card(await Page(), "menu")).Single(box => box.Name == "menu-mount2").Label.ShouldBe("GS Mount 2: EQ6-R");
    }

    [Fact]
    public async Task A_hidden_item_is_not_ticked()
    {
        Hide("logs");

        Unticked(Card(await Page(), "menu")).ShouldBe(["menu-logs"]);
    }

    // The menu shows it for as long as it is connected; the box says what was chosen.
    [Fact]
    public async Task A_hidden_mount_that_is_connected_is_not_ticked()
    {
        Hide("mount1");
        _h.Slots[1].Connect(1);

        var page = await Page();

        page.ShouldContain("data-menu=\"mount1\"");
        Unticked(Card(page, "menu")).ShouldBe(["menu-mount1"]);
    }

    // The way back when nothing is left in the menu but Settings.
    [Fact]
    public async Task With_everything_hidden_the_page_still_has_the_card_with_every_box_unticked()
    {
        Hide([.. MenuItems.All]);

        var page = await Page();

        Unticked(Card(page, "menu")).ShouldBe(MenuItems.All.Select(name => "menu-" + name));
        Regex.Matches(page, "data-menu=\"([^\"]*)\"").Select(link => link.Groups[1].Value).ShouldBe(["settings"]);
    }

    [Fact]
    public async Task The_card_comes_after_the_notices_and_before_the_updates()
    {
        var cards = Regex.Matches(await Page(), "<section[^>]*data-card=\"([a-z]+)\"").Select(m => m.Groups[1].Value);

        cards.Take(4).ShouldBe(["server", "alerts", "menu", "updates"]);
    }

    private sealed class At : NavigationManager
    {
        public At() => Initialize("http://localhost:5050/", "http://localhost:5050/settings");
        protected override void NavigateToCore(string uri, NavigationOptions options) { }
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    // The page itself, with its boxes and its buttons pressed.
    [Fact]
    public async Task A_box_unticked_on_the_page_hides_its_item_once_Save_is_pressed_and_Discard_ticks_it_again()
    {
        await using var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(new SlotDirectory(_h.Slots, _h.Settings))
            .AddSingleton<IServerSetup>(new ServerSetup(_h.Settings, _h.Clock, listeningPort: 5050))
            .AddSingleton<NavigationManager>(new At()).AddSingleton<IJSRuntime>(new NoScript())
            .BuildServiceProvider();
        using var page = new TestRenderer(services);
        await page.Show(builder =>
        {
            builder.OpenComponent<WebUI.Pages.ServerSettings>(0);
            builder.CloseComponent();
        });
        async Task<TestRenderer.Element> Box(string name) =>
            (await page.Read()).Elements.Single(element => element["name"] == "menu-" + name);
        async Task Untick(string name) =>
            await page.Fire(await Box(name), "onchange", new ChangeEventArgs { Value = false });
        async Task Press(string words) => await page.Fire(
            (await page.Read()).Elements.Single(element => element.Name == "button" && element.Inner == words));

        await Untick("logs");
        await Press("Discard changes");
        (await Box("logs"))["checked"].ShouldNotBeNull();
        await Untick("mount3");
        (await Box("mount3"))["checked"].ShouldBeNull();
        Hidden.ShouldBeEmpty();
        await Press("Save settings");

        page.Failures.ShouldBeEmpty();
        Hidden.ShouldBe(["mount3"]);
    }

    // ---- What is saved -----------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Items))]
    public void An_item_unticked_is_hidden_once_saved_and_not_before(string name)
    {
        var view = View();

        view.ShowMenuItem(name, false);
        view.ShowsMenuItem(name).ShouldBeFalse();
        Hidden.ShouldBeEmpty();
        Saved(view);
        Hidden.ShouldBe([name]);
        view.ShowsMenuItem(name).ShouldBeFalse();

        view.ShowMenuItem(name, true);
        view.ShowsMenuItem(name).ShouldBeTrue();
        Saved(view);
        Hidden.ShouldBeEmpty();
    }

    [Fact]
    public void Discard_puts_the_ticks_back()
    {
        var view = View();
        view.ShowMenuItem("logs", false);

        view.Load();

        view.ShowsMenuItem("logs").ShouldBeTrue();
        Saved(view);
        Hidden.ShouldBeEmpty();
    }

    [Fact]
    public void Saving_something_else_leaves_the_list_as_it_was()
    {
        Hide("settings", "gallery", null!, "Logs");
        var view = View();

        view.ToastWarnings = !view.ToastWarnings;
        var chosen = view.ToastWarnings;
        Saved(view);

        _h.Settings.Server.ToastWarnings.ShouldBe(chosen);
        Hidden.ShouldBe(["settings", "gallery", null!, "Logs"]);
        HiddenInTheFile.ShouldBe(["settings", "gallery", null, "Logs"]);
    }

    [Fact]
    public void A_box_unticked_leaves_the_names_not_known_in_the_list()
    {
        Hide("settings", "gallery", null!, "Logs");
        var view = View();

        view.ShowMenuItem("sites", false);
        Saved(view);

        Hidden.ShouldBe(["settings", "gallery", null!, "Logs", "sites"]);
        HiddenInTheFile.ShouldBe(["settings", "gallery", null, "Logs", "sites"]);
    }

    [Fact]
    public void Two_pages_that_each_hide_an_item_both_count()
    {
        var (one, other) = (View(), View());
        one.ShowMenuItem("logs", false);
        other.ShowMenuItem("sites", false);
        Saved(one);
        Saved(other);
        Hidden.ShouldBe(["logs", "sites"], ignoreOrder: true);
        HiddenInTheFile.ShouldBe(["logs", "sites"], ignoreOrder: true);

        (one, other) = (View(), View());
        one.ShowMenuItem("logs", true);
        Saved(one);
        other.ToastWarnings = !other.ToastWarnings;
        Saved(other);
        Hidden.ShouldBe(["sites"]);
        HiddenInTheFile.ShouldBe(["sites"]);
    }

    // A box put back as it was is not a change of this page's, so what another page saved meanwhile stands.
    [Fact]
    public void A_box_unticked_and_ticked_again_does_not_undo_another_pages_choice()
    {
        var (one, other) = (View(), View());
        other.ShowMenuItem("logs", false);
        other.ShowMenuItem("logs", true);
        one.ShowMenuItem("logs", false);
        Saved(one);

        Saved(other);

        Hidden.ShouldBe(["logs"]);
    }

    // ---- The tour and the words --------------------------------------------------------------------------------

    [Fact]
    public void The_settings_tour_shows_the_card()
    {
        var steps = TourSteps.SettingsPage.ToList();

        var at = steps.FindIndex(step => step.Key == "SettingsMenu");

        at.ShouldBeGreaterThan(0);
        steps[at].ShouldBe(new TourStep("[data-card=\"menu\"]", "SettingsMenu", "settings"));
        (steps[at - 1].Key, steps[at + 1].Key).ShouldBe(("SettingsStartup", "SettingsUpdates"));
    }

    // ---- Other savers ------------------------------------------------------------------------------------------

    // Each is made before the item is hidden, as a page opened earlier is: the settings it was filled from are old.
    [Fact]
    public void A_language_chosen_leaves_the_hidden_items_as_they_are()
    {
        var menu = new LanguageMenuViewModel(new ServerSetup(_h.Settings, _h.Clock, listeningPort: 5050));
        Hide("logs", "gallery", "mount2");

        menu.Choose("de-DE").ShouldBeTrue();

        _h.Settings.Server.Language.ShouldBe("de-DE");
        HiddenInTheFile.ShouldBe(["logs", "gallery", "mount2"]);
    }

    [Fact]
    public void The_updates_card_saved_from_a_page_opened_earlier_leaves_the_hidden_items_as_they_are()
    {
        var view = View();
        Hide("logs", "gallery", "mount2");
        view.CheckUpdates = !view.CheckUpdates;

        Saved(view);

        _h.Settings.Server.Updates.CheckDaily.ShouldBe(view.CheckUpdates);
        HiddenInTheFile.ShouldBe(["logs", "gallery", "mount2"]);
    }

    [Fact]
    public void The_phone_alerts_card_saved_from_a_page_opened_earlier_leaves_the_hidden_items_as_they_are()
    {
        var phone = new PhoneAlertsViewModel(new PhoneSetup(
            _h.Settings, new DpapiSecretStore(null), [], _ => new PhoneStatus(null, null)));
        Hide("logs", "gallery", "mount2");
        phone.Cooldown = "17";

        phone.Save().ShouldBeTrue(phone.ErrorMessage);

        _h.Settings.Server.PhoneAlerts.CooldownMinutes.ShouldBe(17);
        HiddenInTheFile.ShouldBe(["logs", "gallery", "mount2"]);
    }

    private static Dictionary<string, string> Words(string file)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return XDocument.Load(Path.Combine(root, "src", "GS.Mounts.Localization", file)).Root!.Elements("data")
            .ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.de-DE.resx")]
    [InlineData("Strings.fr-FR.resx")]
    [InlineData("Strings.it-IT.resx")]
    [InlineData("Strings.zh-CN.resx")]
    public void The_words_are_in_every_language(string file)
    {
        var words = Words(file);

        foreach (var key in new[]
                 {
                     "MenuItems", "MenuItemsLine", "MenuItemDonation", "TipMenuItems", "TourSettingsMenuTitle",
                     "TourSettingsMenuBody"
                 })
            words.GetValueOrDefault(key).ShouldNotBeNullOrWhiteSpace(key);
        words["TourShellMenuBody"].ShouldContain(words["MenuItems"]);
    }

    // A mount may not be in the menu, so the quick start names the Overview page too; nor may Logs, so the tour of the
    // logs speaks of the page and not of the menu.
    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.de-DE.resx")]
    [InlineData("Strings.fr-FR.resx")]
    [InlineData("Strings.it-IT.resx")]
    [InlineData("Strings.zh-CN.resx")]
    public void No_words_send_the_reader_to_an_item_that_may_not_be_in_the_menu(string file)
    {
        var words = Words(file);

        words["QuickStartStep3"].ShouldContain(words["Overview"]);
        words["TourLogMonitorBody"].ShouldContain(words["Logs"]);
        words["TourLogMonitorBody"].ShouldNotContain(words["Menu"], Case.Insensitive);
    }
}
