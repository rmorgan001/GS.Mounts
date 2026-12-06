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
        // The harness has no park positions to manage, so no park card.
        cards.Where(c => c != "park").ShouldBe(["mount", "advanced", "site", "voice", "limits", "rates", "health"]);
    }

    [Fact]
    public async Task The_page_can_have_its_cards_moved_and_put_back()
    {
        var page = await Get("/mount/1/setup");

        page.ShouldContain("data-cards=\"setup\"");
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
        Regex.IsMatch(page, "<button [^>]*onclick=\"gsmCards.reset\\('main'\\)[^\"]*\"[^>]*>Reset card order</button>")
            .ShouldBeTrue(page);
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
        // The one button puts both orders back.
        page.ShouldContain("gsmCards.reset('coordinates')");
    }

    [Fact]
    public async Task The_script_that_moves_them_is_served()
    {
        var script = await Get("/_content/GS.Mounts.WebUI/cards.js");

        script.ShouldContain("window.gsmCards");
    }
}
