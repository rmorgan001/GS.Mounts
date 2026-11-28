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

/// <summary>The dashboard's Actions card, and the target in a card of its own.</summary>
public sealed class ActionCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Dashboard()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
    }

    private static string Card(string page, string name) =>
        Regex.Match(page, $"<section class=\"{name}\">(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;

    private static string[] Buttons(string html) =>
        [.. Regex.Matches(html, "<button[^>]*>(.*?)</button>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value.Trim())];

    [Fact]
    public async Task Actions_lists_the_tracking_speed_and_the_buttons_one_under_another()
    {
        var card = Card(await Dashboard(), "card-actions");

        card.ShouldContain("<h3>Actions</h3>");
        var list = Regex.Match(card, "<div class=\"stack\">(.*)</div>", RegexOptions.Singleline).Groups[1].Value;
        Buttons(list).ShouldBe(["Stop", "Tracking off", "Park", "Unpark", "Set park here", "Find home", "Auto home"]);
        list.ShouldContain("<select");
        Regex.Matches(card, "<h3>").Count.ShouldBe(1);
        card.ShouldNotContain("<input");
        // Nothing sits beside anything.
        list.ShouldNotContain("<div");
    }

    [Fact]
    public async Task The_target_has_a_card_of_its_own()
    {
        var page = await Dashboard();
        var card = Card(page, "card-target");

        card.ShouldContain("<h3>Target</h3>");
        Regex.Matches(card, "<input").Count.ShouldBe(2);
        Buttons(card).ShouldBe(["Slew", "Sync"]);
        page.ShouldNotContain("<h3>Tracking</h3>");
    }
}
