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
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The menu at the left: pictures with names, which can be folded away to the pictures alone.</summary>
public sealed class MenuTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<(string Menu, string Script, string Style, string Header)> Served()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        return (Regex.Match(page, "<nav.*?</nav>", RegexOptions.Singleline).Value,
            await client.GetStringAsync("/_content/GS.Mounts.WebUI/theme.js"),
            await client.GetStringAsync("/_content/GS.Mounts.WebUI/app.css"),
            Regex.Match(page, "<header.*?</header>", RegexOptions.Singleline).Value);
    }

    [Fact]
    public async Task Every_entry_has_a_picture_its_name_and_a_tooltip()
    {
        var menu = (await Served()).Menu;

        var links = Regex.Matches(menu, "<a ([^>]*)>(.*?)</a>", RegexOptions.Singleline);

        links.Count.ShouldBe(13); // overview, six mounts, sites, settings, notices, logs, support, donations
        foreach (Match link in links)
        {
            link.Groups[1].Value.ShouldContain("title=\"", customMessage: link.Value);
            link.Groups[2].Value.ShouldContain("<svg", customMessage: link.Value);
            if (!link.Value.Contains("href=\"mount/"))
                link.Groups[2].Value.ShouldContain("class=\"label\"", customMessage: link.Value);
        }
    }

    // Each mount is named as in the Chooser, with its ProgId and what it is beneath (spec section 13.1).
    [Fact]
    public async Task A_mount_is_named_as_in_the_Chooser_and_has_that_as_its_tooltip()
    {
        _h.Configure(2, s => s with { DisplayName = "EQ6-R" });
        _h.Configure(3, s => s with { DisplayName = "GS Mount 3" });
        var menu = (await Served()).Menu;

        var mounts = Regex.Matches(menu, "<a ([^>]*href=\"mount/(\\d)\"[^>]*)>(.*?)</a>", RegexOptions.Singleline);

        mounts.Count.ShouldBe(6);
        foreach (Match mount in mounts)
        {
            var number = mount.Groups[2].Value;
            var title = number == "2" ? "GS Mount 2: EQ6-R" : $"GS Mount {number}";
            mount.Groups[1].Value.ShouldContain($"title=\"{title}\"");
            mount.Groups[1].Value.ShouldContain($"aria-label=\"{title}\"");
            var shown = Regex.Replace(mount.Groups[3].Value, "<[^>]*>|<!--.*?-->", " ");
            shown.ShouldContain($"GS Mount {number}");
            shown.ShouldContain($"ASCOM.GS.Mount{number}.Telescope");
            // A name the owner gave still shows beside the picture.
            shown.Contains("EQ6-R").ShouldBe(number == "2");
        }
    }

    [Fact]
    public async Task The_top_bar_is_headed_GS_Mounts()
    {
        var header = (await Served()).Header;

        Regex.Match(header, "<h1[^>]*>(.*?)</h1>").Groups[1].Value.ShouldBe("GS Mounts");
    }

    // Folded, six pictures of a mount must still be told apart.
    [Fact]
    public async Task Each_mounts_picture_carries_its_number()
    {
        var menu = (await Served()).Menu;

        Regex.Matches(menu, "<b class=\"number\">([1-6])</b>").Select(m => m.Groups[1].Value)
            .ShouldBe(["1", "2", "3", "4", "5", "6"]);
    }

    [Theory]
    [InlineData("/sites")]
    [InlineData("/settings")]
    [InlineData("/logs")]
    public async Task The_list_and_settings_pages_use_the_whole_window(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));
        var style = await client.GetStringAsync("/_content/GS.Mounts.WebUI/app.css");

        Regex.IsMatch(page, "<h2[^>]*class=\"full-page\"").ShouldBeTrue();
        style.ShouldContain("main:has(> h2.full-page) { max-width: none; }");
    }

    // As GS Test Harness heads its list: the word, then the arrows. Folded, the word goes with the names.
    [Fact]
    public async Task The_menu_is_headed_Menu_beside_the_arrows()
    {
        var menu = (await Served()).Menu;

        Regex.IsMatch(menu,
                "<div class=\"menu-head\">\\s*(<!--[^>]*-->\\s*)*<span class=\"label menu-name\">Menu</span>\\s*(<!--[^>]*-->\\s*)*<button")
            .ShouldBeTrue(menu[..Math.Min(menu.Length, 400)]);
    }

    // As GS Test Harness ends its list: the link for donations, just the heart while the menu is folded.
    [Fact]
    public async Task The_menu_ends_with_a_link_to_support_the_project_on_GoFundMe()
    {
        var (menu, _, style, _) = await Served();

        var last = Regex.Matches(menu, "<a ([^>]*)>(.*?)</a>", RegexOptions.Singleline)[^1];

        foreach (var attribute in new[]
                 {
                     "class=\"donate\"", "href=\"https://www.gofundme.com/f/green-swamp-server\"", "target=\"_blank\"",
                     "rel=\"noopener noreferrer\"", "title=\"Support the GSServer project on GoFundMe (opens in a new tab)\""
                 })
            last.Groups[1].Value.ShouldContain(attribute);
        last.Groups[2].Value.ShouldContain("<svg");
        last.Groups[2].Value.ShouldContain("<span class=\"label\">Support on GoFundMe</span>");
        style.ShouldContain(".workspace > nav a.donate {");
    }

    [Fact]
    public async Task Above_the_donation_link_is_the_link_to_the_support_page()
    {
        var (menu, _, style, _) = await Served();

        var support = Regex.Matches(menu, "<a ([^>]*)>(.*?)</a>", RegexOptions.Singleline)[^2];

        foreach (var attribute in new[]
                 {
                     "class=\"support\"", "href=\"https://greenswamp.org/support\"", "target=\"_blank\"",
                     "rel=\"noopener noreferrer\"", "title=\"Get support on greenswamp.org (opens in a new tab)\""
                 })
            support.Groups[1].Value.ShouldContain(attribute);
        support.Groups[2].Value.ShouldContain("class=\"icon support\"");
        // A solid speech bubble with a question mark cut out of it, to go with the solid heart below.
        support.Groups[2].Value.ShouldContain("class=\"bubble\"");
        support.Groups[2].Value.ShouldContain("class=\"mark\"");
        support.Groups[2].Value.ShouldContain("<span class=\"label\">Support</span>");
        // The two stand together at the foot of the menu.
        style.ShouldContain(".workspace > nav a.support { flex: none; margin-top: auto;");
        style.ShouldContain(".workspace > nav a.support + a.donate { margin-top: 0; }");
        // A button the shape of the one below it, in a quieter colour.
        style.ShouldContain("padding: 8px 10px; border: 1px solid var(--line-strong);");
    }

    [Fact]
    public async Task A_button_folds_the_menu_and_the_browser_remembers()
    {
        var (menu, script, style, _) = await Served();

        // At the head of the menu, as in GS Test Harness: arrows out of the way, or back.
        var button = Regex.Match(menu, "<button [^>]*>(.*?)</button>", RegexOptions.Singleline);
        button.Value.ShouldContain("onclick=\"gsmToggleMenu()\"");
        button.Value.ShouldContain("aria-label=\"Collapse or expand the menu\"");
        button.Index.ShouldBeLessThan(menu.IndexOf("<a ", StringComparison.Ordinal));
        button.Groups[1].Value.ShouldContain("class=\"shut\"");
        button.Groups[1].Value.ShouldContain("class=\"open\"");
        style.ShouldContain(".menu-collapsed .workspace > nav .fold .open");
        script.ShouldContain("window.gsmToggleMenu");
        script.ShouldContain("gsm-menu-collapsed");
        style.ShouldContain(".menu-collapsed .workspace > nav .label");
    }
}
