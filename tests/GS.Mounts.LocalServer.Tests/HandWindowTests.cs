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

/// <summary>The hand control in a window of its own.</summary>
public sealed class HandWindowTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path, bool connected = true)
    {
        _h.Configure(1);
        if (connected) _h.Slots[1].Connect(1);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static string Card(string page) =>
        Regex.Match(page, "<section class=\"move\">(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;

    [Fact]
    public async Task The_card_has_an_icon_at_the_top_that_opens_the_window()
    {
        var card = Card(await Page("/mount/1"));

        var link = Regex.Match(card, "<a class=\"breakout\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
        link.Success.ShouldBeTrue(card);
        foreach (var attribute in new[]
                 {
                     "href=\"mount/1/hand\"", "target=\"gs-mounts-hand-1\"", "title=\"Open in its own window\"",
                     "window.open"
                 })
            link.Value.ShouldContain(attribute);
        link.Groups[1].Value.ShouldContain("<svg");
        link.Index.ShouldBeLessThan(card.IndexOf("<select", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_window_holds_the_hand_control_and_that_mounts_stop_and_nothing_else()
    {
        var page = await Page("/mount/1/hand");

        var card = Card(page);
        card.ShouldContain("<h3>Hand control</h3>");
        Regex.Matches(Regex.Match(card, "<div class=\"pad\">(.*?)</div>", RegexOptions.Singleline).Value, "<button")
            .Count.ShouldBe(8);
        card.ShouldContain("class=\"pulse-rate\"");
        card.ShouldContain("One click");
        card.ShouldNotContain("breakout");
        Regex.IsMatch(page, "<button[^>]*class=\"stop stop-one\"[^>]*>\\s*STOP MOUNT 1").ShouldBeTrue();
        page.ShouldContain("Mount 1");
        page.ShouldNotContain("<nav");
        page.ShouldNotContain("<header");
        page.ShouldNotContain("card-actions");
    }

    [Fact]
    public async Task Without_a_connection_the_window_offers_one()
    {
        var page = await Page("/mount/1/hand", connected: false);

        Regex.IsMatch(page, "<button[^>]*>Connect</button>").ShouldBeTrue();
        Card(page).ShouldBeEmpty();
        page.ShouldContain("STOP MOUNT 1");
    }

    [Fact]
    public async Task A_mount_that_does_not_exist_says_so() =>
        (await Page("/mount/9/hand")).ShouldContain("There is no such mount");
}
