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
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The user guide, opened from the far right of the header.</summary>
public sealed class HelpTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task Help_is_the_last_thing_in_the_header_and_opens_its_own_window()
    {
        var header = Regex.Match(await Page("/"), "<header.*?</header>", RegexOptions.Singleline).Value;

        var link = Regex.Match(header, "<a [^>]*class=\"help-button\"[^>]*>.*?</a>", RegexOptions.Singleline);
        link.Success.ShouldBeTrue();
        link.Value.ShouldContain("href=\"help\"");
        link.Value.ShouldContain("target=\"gs-mounts-help\"");
        link.Value.ShouldContain("aria-label=\"Help\"");
        header.IndexOf(link.Value, StringComparison.Ordinal)
            .ShouldBeGreaterThan(header.IndexOf("STOP ALL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_guide_stands_alone_with_contents_that_lead_to_their_sections()
    {
        var page = await Page("/help");

        page.ShouldNotContain("<nav class=\"menu\"");
        page.ShouldNotContain("STOP ALL</button>");
        var links = Regex.Matches(page, "href=\"help#([\\w-]+)\"").Select(m => m.Groups[1].Value).ToList();
        var sections = Regex.Matches(page, "<section id=\"([\\w-]+)\"").Select(m => m.Groups[1].Value).ToList();
        links.Count.ShouldBeGreaterThan(8);
        // In-page links go through "help#": a bare fragment would resolve against the site's root.
        links.Distinct().ShouldBe(sections);
        page.ShouldNotContain("href=\"#");
    }

    // What the guide says an application connects to must be what is registered.
    [Fact]
    public async Task The_guide_names_what_applications_connect_to()
    {
        var page = await Page("/help");

        var first = ComClasses.All.First(c => c.IsTelescope && c.Slot == 1).ProgId;
        page.ShouldContain(first);
        page.ShouldContain(first[..^1] + "6");
        page.ShouldContain(ComClasses.All.First(c => !c.IsTelescope && c.Slot == 1).ProgId);
        foreach (var topic in new[]
                 {
                     "ASCOM only", "API only", "Shared", "STOP ALL", "Save as new site", "Import from GSServer",
                     "Flip Angle East of meridian", "5050", "settings.json", "sites.json"
                 })
            page.ShouldContain(topic);
    }
}
