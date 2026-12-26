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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Actions page of the phone's hand control: the Actions card's commands, each asked about first.</summary>
public sealed class HandControlActionsTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Get(string path)
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["mountType"] = "GermanPolar" } });
        _h.Slots[1].Connect(1);
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task The_hand_control_view_menu_has_an_actions_item()
    {
        var page = await Get("/hc/1");

        page.ShouldContain("class=\"hc-actions-open\"");
        page.ShouldContain("hc-home-open");
    }

    // Listed by the script only once the View button has been held: the page has it ready.
    [Fact]
    public async Task The_hand_control_view_menu_holds_the_game()
    {
        var page = await Get("/hc/1");

        page.ShouldContain("class=\"hc-game\"");
    }

    [Fact]
    public async Task The_actions_page_has_the_same_view_button_with_home_first()
    {
        var page = await Get("/hc/1/actions");

        page.ShouldContain("class=\"hc-view\"");
        page.IndexOf("hc-home-open", StringComparison.Ordinal).ShouldBeLessThan(page.IndexOf("hc-model-open", StringComparison.Ordinal));
        // All four pages are listed, and the one being looked at is marked.
        foreach (var name in new[] { "hc-home-open", "hc-model-open", "hc-polar-open" })
        {
            page.ShouldContain($"class=\"{name}\"");
        }
        page.ShouldContain("class=\"hc-actions-open current\"");
    }

    [Fact]
    public void Every_page_of_the_phone_has_the_view_button()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        var mount = File.ReadAllText(Path.Combine(pages, "HcMount.razor"));
        // The hand control itself, its 3D model and its pole-star clock; the Actions page is the fourth.
        mount.Split("<HcViewMenu", StringSplitOptions.None).Length.ShouldBe(4);
        mount.ShouldContain("Current=\"model\"");
        mount.ShouldContain("Current=\"polar\"");
        File.ReadAllText(Path.Combine(pages, "HcActions.razor")).ShouldContain("<HcViewMenu Current=\"actions\"");
    }

    [Theory]
    [InlineData(null, "hc/2")]
    [InlineData("model", "hc/2?view=model")]
    [InlineData("polar", "hc/2?view=polar")]
    [InlineData("gauges", "hc/2/gauges")]
    [InlineData("actions", "hc/2/actions")]
    [InlineData("settings", "hc/2/settings")]
    public void Each_page_of_the_phone_has_one_address(string? view, string address) =>
        PhonePages.Address(2, view).ShouldBe(address);

    // Found by the owner on a phone, 2026-12-25: from the Actions page, Gauges and Settings in the View menu went to
    // the hand control. The page sent every choice there with ?view=, which the hand control knows only for its own
    // model and clock. Each page had its own way of making the addresses; there is now one.
    [Fact]
    public void Every_page_of_the_phone_takes_its_menu_s_addresses_from_one_place()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        foreach (var name in new[] { "HcMount", "HcActions", "HcGauges", "HcSettings" })
        {
            var page = File.ReadAllText(Path.Combine(pages, name + ".razor"));
            page.ShouldContain("PhonePages.Address(Slot", customMessage: name);
            page.ShouldNotContain("?view={", customMessage: name);
            page.ShouldNotContain("hc/{Slot}/", customMessage: name);
        }
        // What the hand control is asked for with ?view= is what it knows to open.
        var mount = File.ReadAllText(Path.Combine(pages, "HcMount.razor"));
        mount.ShouldContain("case \"model\": OpenModel();");
        mount.ShouldContain("case \"polar\": OpenPolar();");
    }

    [Theory]
    [InlineData("gauges")]
    [InlineData("actions")]
    [InlineData("settings")]
    public async Task The_address_of_each_page_of_its_own_serves_that_page(string view)
    {
        var page = await Get("/" + PhonePages.Address(1, view));

        page.ShouldContain($"hc-{view}-open current");
    }

    [Fact]
    public async Task The_actions_page_has_a_button_for_each_action_and_a_stop_that_is_not_asked_about()
    {
        var page = await Get("/hc/1/actions");

        foreach (var name in new[] { "goto", "spiral", "flip", "home", "autohome", "resync", "info", "ppec" })
        {
            page.ShouldContain($"hc-act-{name}");
        }
        page.ShouldContain("class=\"hc-stop\"");
        // Nothing is asked about at the start.
        page.ShouldNotContain("hc-ask");
    }

    [Fact]
    public void Every_command_that_moves_the_mount_or_changes_its_position_is_asked_about_first()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcActions.razor"));
        var code = page[page.IndexOf("@code", StringComparison.Ordinal)..];

        foreach (var command in new[]
                 {
                     "FlipSideOfPierCommand", "FindHomeCommand", "ConfirmSlew", "ConfirmSync", "SpiralNew", "SpiralOut", "SpiralIn",
                     "ConfirmReSync", "StartAutoHome", "SetPec(", "StartPecAnyway", "SetPPec("
                 })
        {
            // Wherever it is named, it is handed to Ask, to be run when the phone says yes.
            var lines = code.Split('\n').Where(l => l.Contains(command, StringComparison.Ordinal)).ToList();
            lines.ShouldNotBeEmpty(command);
            lines.ShouldAllBe(l => l.Contains("Ask(", StringComparison.Ordinal) || l.Contains("slew ?", StringComparison.Ordinal)
                                   || l.Contains("step ", StringComparison.Ordinal), command);
        }
        // The markup never calls one directly.
        page[..page.IndexOf("@code", StringComparison.Ordinal)].ShouldNotContain("Command.Execute");
    }

    [Fact]
    public async Task The_settings_page_has_the_phone_and_desktop_links_and_the_red_button()
    {
        var page = await Get("/hc/1/settings");

        page.ShouldContain("class=\"hc-links\"");
        page.ShouldContain("Phone");
        page.ShouldContain("Desktop");
        page.ShouldContain("class=\"hc-red-toggle\"");
        page.ShouldContain("class=\"hc-settings-open current\"");
    }

    [Theory]
    [InlineData("/hc/1")]
    [InlineData("/hc/1/actions")]
    public async Task The_phone_and_desktop_links_and_the_red_button_are_no_longer_on_the_other_pages(string path)
    {
        var page = await Get(path);

        page.ShouldNotContain("hc-links");
        page.ShouldNotContain("hc-red-toggle");
        page.ShouldNotContain("hc-dots");
        // The menu is three bars, and it leads to the settings.
        page.ShouldContain("class=\"hc-bars\"");
        page.ShouldContain("hc-settings-open");
    }

    [Fact]
    public async Task A_message_is_only_ever_in_the_bottom_bar_and_that_is_there_only_when_there_is_one()
    {
        // The harness's mount is connected from another client, not this phone, so the pad has no message to give.
        var page = await Get("/hc/1");

        page.ShouldNotContain("hc-note\">Connect first");
        var source = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcStatusBar.razor"));
        source.ShouldContain("StateWord(state, state.Snapshot)");
        source.ShouldContain("@if (messages.Count > 0)");
        source.ShouldContain("Text[\"HcConnectFirst\"]");
        foreach (var name in new[] { "HcMount", "HcActions", "HcSettings" })
        {
            // The state word is the bar's, not the page's.
            File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", name + ".razor")).ShouldNotContain("class=\"hc-state");
            var markup = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", name + ".razor"));
            markup.ShouldContain("<HcStatusBar");
            markup.ShouldNotContain("Text[\"HcConnectFirst\"]");
            markup.ShouldNotContain("class=\"hc-note");
        }
    }

    [Fact]
    public async Task The_gauges_page_has_the_gauges_card_and_is_in_every_pages_menu()
    {
        var page = await Get("/hc/1/gauges");

        page.ShouldContain("class=\"gauges-card\"");
        page.ShouldContain("data-gauge=\"Headroom\"");
        page.ShouldContain("class=\"hc-gauges-open current\"");
        (await Get("/hc/1")).ShouldContain("hc-gauges-open");
        (await Get("/hc/1/settings")).ShouldContain("hc-gauges-open");
    }

    [Fact]
    public void The_list_of_mounts_has_a_view_menu_with_only_settings()
    {
        var list = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcSlots.razor"));
        list.ShouldContain("SettingsOnly=\"true\"");
        var menu = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcViewMenu.razor"));
        menu.ShouldContain("@if (!SettingsOnly)");
    }

    [Fact]
    public void The_phone_connects_apart_from_the_desktop()
    {
        var directory = new SlotDirectory(_h.Slots, _h.Settings);
        _h.Configure(1);
        var desktop = directory.Panel(1);
        var phone = directory.PhonePanel(1);

        // The desktop opens the mount: the phone sees nothing of it until it connects itself.
        desktop.Connect();
        desktop.Read().Snapshot.ShouldNotBeNull();
        phone.Read().Snapshot.ShouldBeNull();
        phone.Read().Connected.ShouldBeFalse();
        desktop.Disconnect();

        // And the other way: what only the phone has open is not shown as the desktop's.
        phone.Connect();
        phone.Read().Snapshot.ShouldNotBeNull();
        desktop.Read().Snapshot.ShouldBeNull();
        desktop.Read().Connected.ShouldBeFalse();
        phone.Disconnect();

        phone.Connect();
        phone.Read().ConnectedHere.ShouldBeTrue();
        desktop.Read().ConnectedHere.ShouldBeFalse();

        desktop.Connect();
        desktop.Read().ConnectedHere.ShouldBeTrue();

        // Each closes only its own: the mount stays open for the other.
        phone.Disconnect();
        phone.Read().ConnectedHere.ShouldBeFalse();
        desktop.Read().ConnectedHere.ShouldBeTrue();
        desktop.Read().Connected.ShouldBeTrue();

        desktop.Disconnect();
        desktop.Read().Connected.ShouldBeFalse();
    }

    [Fact]
    public async Task The_settings_page_chooses_which_readings_the_home_page_shows()
    {
        var page = await Get("/hc/1/settings");

        // A button for each of the ten, all lit to start with.
        System.Text.RegularExpressions.Regex.Matches(page, "class=\"hc-show\" aria-pressed=\"true\"").Count.ShouldBe(10);
        var home = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));
        foreach (var reading in new[] { "PierSide", "Axis1", "Axis2", "Clients", "Headroom", "Tracking" })
        {
            home.ShouldContain($"Shown(\"{reading}\")");
        }
        home.ShouldContain("Shown(c.Label)");
        // All ten in one grid of equal columns.
        home.ShouldContain("class=\"hc-readings ");
        System.Text.RegularExpressions.Regex.Matches(home, "<dl").Count.ShouldBe(1);
    }

    [Fact]
    public void The_home_page_shows_both_axes_in_degrees_with_the_coordinates()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));

        page.ShouldContain("Text[\"Axis1\"]");
        page.ShouldContain("Text[\"Axis2\"]");
        page.ShouldContain("snap.Axis1.Degrees:F4");
        page.ShouldContain("snap.Axis2.Degrees:F4");
    }

    [Fact]
    public async Task The_home_page_has_one_list_of_move_rates_and_no_rate_buttons()
    {
        var page = await Get("/hc/1");

        page.ShouldContain("class=\"hc-rate-list\"");
        // Rate 1 up to the mount's own rates, to ten at most.
        page.ShouldContain("<option value=\"1\"");
        page.ShouldNotContain("<option value=\"11\"");
        System.Text.RegularExpressions.Regex.IsMatch(page, "class=\"hc-rates\"[^>]*>\\s*<button").ShouldBeFalse();
    }

    [Fact]
    public void The_status_bar_stays_over_the_3d_model_and_the_pole_clock()
    {
        var css = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "handcontrol.css"));

        css.Split('\n').Single(l => l.StartsWith(".hc-page.hc-polar-on >", StringComparison.Ordinal)).ShouldContain(":not(.hc-statusbar)");
    }

    [Fact]
    public void The_actions_page_scrolls_and_lets_a_box_take_typing()
    {
        var css = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "handcontrol.css"));

        css.ShouldContain(".hc-page.hc-actions { display:flex; flex-direction:column; overflow-y:auto; touch-action:pan-y; }");
        css.ShouldContain("user-select:text");
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GS.Mounts.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The solution folder was not found");
    }
}
