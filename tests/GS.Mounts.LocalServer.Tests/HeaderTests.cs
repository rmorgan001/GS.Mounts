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
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The header as in GS Point3D Web: version, stay on top and the languages.</summary>
public sealed class HeaderTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private async Task<string> Page(IWindowPin? pin = null)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port), pin: pin);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/"));
    }

    private static string Header(string page) =>
        Regex.Match(page, "<header.*?</header>", RegexOptions.Singleline).Value;

    // ---- Version ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_version_shows_just_before_help_and_is_the_installers()
    {
        var header = Header(await Page());

        var version = header.IndexOf("brand-version", StringComparison.Ordinal);
        var stop = header.IndexOf(">STOP ALL MOUNTS</button>", StringComparison.Ordinal);
        stop.ShouldBeGreaterThan(0);
        version.ShouldBeGreaterThan(stop);
        version.ShouldBeLessThan(header.IndexOf("class=\"help-button\"", StringComparison.Ordinal));
        var shown = Regex.Match(header, "<span class=\"brand-version\"[^>]*>v([\\d.]+)</span>").Groups[1].Value;

        shown.ShouldNotBeEmpty();
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        var script = File.ReadAllText(Path.Combine(folder.FullName, "installer", "GreenSwampMountsSetup.iss"));
        shown.ShouldBe(Regex.Match(script, "#define MyAppVersion \"([\\d.]+)\"").Groups[1].Value);
    }

    // As in GS Test Harness: the bar across the whole window, the menu and the page side by side beneath it.
    [Fact]
    public async Task The_top_bar_comes_first_with_the_menu_and_page_beneath_it()
    {
        var page = await Page();

        Regex.IsMatch(page, "<div class=\"shell\">\\s*(<!--[^>]*-->\\s*)*<header").ShouldBeTrue("the header is not first");
        Regex.IsMatch(page, "</header>\\s*(<!--[^>]*-->\\s*)*<div class=\"workspace\">\\s*(<!--[^>]*-->\\s*)*<nav")
            .ShouldBeTrue("the menu is not beneath the header");
        var menu = Regex.Match(page, "<nav.*?</nav>", RegexOptions.Singleline).Value;
        menu.ShouldNotContain("brand");
        Header(page).ShouldNotContain("gsmToggleMenu");
    }

    // ---- Languages -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_header_offers_the_languages_by_their_own_names()
    {
        var header = Header(await Page());

        var menu = Regex.Match(header, "<details class=\"lang-menu\".*?</details>", RegexOptions.Singleline).Value;
        menu.ShouldContain("class=\"lang-current\">EN<");
        Regex.Matches(menu, "<button[^>]*lang=\"([\\w-]+)\"").Select(m => m.Groups[1].Value)
            .ShouldBe(["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"]);
        menu.ShouldContain("Deutsch");
        Regex.Match(menu, "<button[^>]*class=\"current\"[^>]*lang=\"([\\w-]+)\"").Groups[1].Value.ShouldBe("en-US");
    }

    [Fact]
    public void Choosing_a_language_saves_it_and_asks_for_the_page_again()
    {
        var view = new LanguageMenuViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050));

        view.Choose("en-US").ShouldBeFalse(); // already showing
        view.Choose("it-IT").ShouldBeTrue();

        _h.Settings.Server.Language.ShouldBe("it-IT");
        view.Current.ShouldBe("it-IT");
        view.ShortCode.ShouldBe("IT");
    }

    // ---- Stay on top -----------------------------------------------------------------------------------

    private sealed class FakePin : IWindowPin
    {
        public bool IsSupported => true;
        public bool Findable { get; set; } = true;
        public bool OnTop { get; private set; }
        public int Searches { get; private set; }
        public string? SoughtTitle { get; private set; }

        public Task<nint> FindAndPinAsync(string title)
        {
            Searches++;
            SoughtTitle = title;
            if (!Findable) return Task.FromResult((nint)0);
            OnTop = true;
            return Task.FromResult((nint)42);
        }

        public bool Pin(nint window, bool onTop)
        {
            if (window != 42 || !Findable) return false;
            OnTop = onTop;
            return true;
        }
    }

    private static (OnTopViewModel View, FakePin Pin, List<string> Titles) OnTop()
    {
        var pin = new FakePin();
        var titles = new List<string>();
        var title = "Overview";
        var view = new OnTopViewModel(pin, next =>
        {
            var previous = title;
            titles.Add(title = next);
            return Task.FromResult(previous);
        });
        return (view, pin, titles);
    }

    [Fact]
    public async Task On_top_finds_the_window_by_a_title_of_its_own_and_puts_the_title_back()
    {
        var (view, pin, titles) = OnTop();

        await view.SetAsync(true);

        view.OnTop.ShouldBeTrue();
        view.Failed.ShouldBeFalse();
        pin.OnTop.ShouldBeTrue();
        titles.Count.ShouldBe(2);
        titles[0].ShouldBe(pin.SoughtTitle);
        titles[1].ShouldBe("Overview");
    }

    [Fact]
    public async Task A_hidden_tab_lets_the_window_go_and_takes_it_back_when_shown()
    {
        var (view, pin, _) = OnTop();
        await view.SetAsync(true);

        await view.VisibleAsync(false);
        pin.OnTop.ShouldBeFalse();
        view.OnTop.ShouldBeTrue(); // still wanted

        await view.VisibleAsync(true);
        pin.OnTop.ShouldBeTrue();
        pin.Searches.ShouldBe(1); // the window is known
    }

    [Fact]
    public async Task Switching_off_and_closing_let_the_window_go()
    {
        var (view, pin, _) = OnTop();
        await view.SetAsync(true);
        await view.SetAsync(false);
        pin.OnTop.ShouldBeFalse();

        await view.SetAsync(true);
        await view.ReleaseAsync();
        pin.OnTop.ShouldBeFalse();
    }

    [Fact]
    public async Task A_window_that_cannot_be_found_leaves_the_box_unticked()
    {
        var (view, pin, titles) = OnTop();
        pin.Findable = false;

        await view.SetAsync(true);

        view.OnTop.ShouldBeFalse();
        view.Failed.ShouldBeTrue();
        titles[^1].ShouldBe("Overview");
    }

    [Fact]
    public async Task In_the_desktop_window_the_window_is_told_and_told_again_as_it_hides_and_shows()
    {
        var told = new List<bool>();
        var view = new OnTopViewModel(new HostPin(told.Add), _ => Task.FromResult("Overview"));

        await view.SetAsync(true);
        await view.VisibleAsync(false);
        await view.VisibleAsync(true);
        await view.SetAsync(false);

        view.Failed.ShouldBeFalse();
        told.ShouldBe([true, false, true, false]);
    }

    [Fact]
    public void A_connected_mount_says_where_home_and_the_usual_park_are_for_ReSync()
    {
        _h.Configure(1);
        var panel = Directory.Panel(1);
        panel.Read().Home.ShouldBeNull();

        panel.Connect();

        panel.Read().Home.ShouldNotBeNull();
        panel.Read().UsualPark.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_box_is_offered_only_where_a_window_can_be_kept_on_top()
    {
        var header = Header(await Page(new FakePin()));
        header.ShouldContain("aria-label=\"On top\"");
        header.ShouldNotContain(">On top<");
        var order = new[] { "brand-mark", "pin-toggle", "<h1" }
            .Select(text => header.IndexOf(text, StringComparison.Ordinal)).ToList();
        order.ShouldAllBe(i => i >= 0);
        order.ShouldBeInOrder();
        Header(await Page()).ShouldNotContain("pin-toggle");
    }

    [Fact]
    public async Task The_header_s_button_says_it_stops_all_mounts() =>
        Header(await Page()).ShouldContain(">STOP ALL MOUNTS</button>");

    [Fact]
    public async Task The_header_ends_with_STOP_ALL_and_help()
    {
        var header = Header(await Page(new FakePin()));

        var order = new[] { "pin-toggle", "theme-switch", "lang-menu", "STOP ALL", "help-button" }
            .Select(text => header.IndexOf(text, StringComparison.Ordinal)).ToList();

        order.ShouldAllBe(i => i >= 0);
        order.ShouldBeInOrder();
    }
}
