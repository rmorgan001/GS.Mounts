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

    private async Task<(string Menu, string Script, string Style)> Served()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        return (Regex.Match(page, "<nav.*?</nav>", RegexOptions.Singleline).Value,
            await client.GetStringAsync("/_content/GS.Mounts.WebUI/theme.js"),
            await client.GetStringAsync("/_content/GS.Mounts.WebUI/app.css"));
    }

    [Fact]
    public async Task Every_entry_has_a_picture_its_name_and_a_tooltip()
    {
        var menu = (await Served()).Menu;

        var links = Regex.Matches(menu, "<a ([^>]*)>(.*?)</a>", RegexOptions.Singleline);

        links.Count.ShouldBe(10); // overview, six mounts, sites, settings, logs
        foreach (Match link in links)
        {
            link.Groups[1].Value.ShouldContain("title=\"", customMessage: link.Value);
            link.Groups[2].Value.ShouldContain("<svg", customMessage: link.Value);
            link.Groups[2].Value.ShouldContain("class=\"label\"", customMessage: link.Value);
        }
    }

    // Folded, six pictures of a mount must still be told apart.
    [Fact]
    public async Task Each_mounts_picture_carries_its_number()
    {
        var menu = (await Served()).Menu;

        Regex.Matches(menu, "<b class=\"number\">([1-6])</b>").Select(m => m.Groups[1].Value)
            .ShouldBe(["1", "2", "3", "4", "5", "6"]);
    }

    [Fact]
    public async Task A_button_folds_the_menu_and_the_browser_remembers()
    {
        var (menu, script, style) = await Served();

        menu.ShouldContain("onclick=\"gsmToggleMenu()\"");
        menu.ShouldContain("aria-label=\"Collapse or expand the menu\"");
        script.ShouldContain("window.gsmToggleMenu");
        script.ShouldContain("gsm-menu-collapsed");
        style.ShouldContain(".menu-collapsed nav .label");
    }
}
