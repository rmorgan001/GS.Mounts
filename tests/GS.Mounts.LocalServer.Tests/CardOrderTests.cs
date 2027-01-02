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
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The cards of a mount's setup page, their usual order, and what moving them needs.</summary>
public sealed class CardOrderTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Get(string path)
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task Advanced_is_next_to_the_mount_card_to_start_with()
    {
        var page = await Get("/mount/1/setup");

        var cards = Regex.Matches(page, "<section[^>]*data-card=\"([a-z]+)\"").Select(m => m.Groups[1].Value);
        // Park is under the prompts and keys.
        cards.ShouldBe(["mount", "advanced", "site", "telescope", "can", "prompts", "park", "tabs", "notices", "voice", "limits", "rates", "moverates", "pulserates", "health", "watchdog"]);
    }

    [Fact]
    public async Task A_card_can_be_folded_to_its_heading_and_opened_again()
    {
        var page = await Get("/_content/GS.Mounts.WebUI/cards.js");
        var css = await Get("/_content/GS.Mounts.WebUI/app.css");

        page.ShouldContain("data-collapsed");
        page.ShouldContain("gsm-collapsed.");
        page.ShouldContain("aria-expanded");
        // Putting the order back puts the usual folding back too.
        Regex.Match(page, "reset: function \\(name\\) \\{.*?\\}\\s*\\}", RegexOptions.Singleline).Value.ShouldContain("removeItem(shut(name))");
        page.ShouldContain("data-shut-default");
        css.ShouldContain("[data-collapsed] > :not(h3) { display: none; }");
    }

    [Fact]
    public async Task The_page_can_have_its_cards_moved_and_put_back()
    {
        var page = await Get("/mount/1/setup");

        // The cards of a row open and close together.
        page.ShouldContain("data-cards=\"setup\" data-shut-default data-fold-rows");
        page.ShouldContain("_content/GS.Mounts.WebUI/cards.js");
        Regex.IsMatch(page, "<button [^>]*onclick=\"gsmCards.reset\\('setup'\\)\"[^>]*>Reset card order</button>")
            .ShouldBeTrue();
    }

    [Fact]
    public async Task The_cards_of_the_Main_tab_can_be_moved_and_put_back()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);

        var page = await Get("/mount/1");

        page.ShouldContain("data-cards=\"main\"");
        var cards = Regex.Matches(page, "<section[^>]*data-card=\"([a-z]+)\"").Select(m => m.Groups[1].Value);
        cards.ShouldBe(["actions", "hand", "gauges", "model"]);
        // The Show bar has no button for putting the order back.
        page.ShouldNotContain("Reset card order");
    }

    [Fact]
    public async Task The_coordinates_can_be_dragged_along_their_bar()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);

        var page = await Get("/mount/1");

        page.ShouldContain("data-cards=\"coordinates\"");
        var items = Regex.Matches(page, "<div class=\"cp-row[^\"]*\"[^>]*data-card=\"([a-z]+)\"[^>]*data-handle");
        items.Select(m => m.Groups[1].Value).ShouldBe(["ra", "dec", "az", "alt", "lha", "lst"]);
    }

    [Fact]
    public async Task The_script_that_moves_them_is_served()
    {
        var script = await Get("/_content/GS.Mounts.WebUI/cards.js");

        script.ShouldContain("window.gsmCards");
        script.ShouldContain("hasAttribute('data-fold-rows')");
    }
}
