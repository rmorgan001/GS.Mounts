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

/// <summary>The bar of axis positions along the bottom of a mount's page.</summary>
public sealed class StatusBarTests : IDisposable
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

    private static string Bar(string page) =>
        Regex.Match(page, "<footer class=\"status-bar[^\"]*\"[^>]*>(.*?)</footer>", RegexOptions.Singleline)
            .Groups[1].Value;

    [Fact]
    public async Task The_positions_are_along_the_bottom_outside_the_scrolling_content()
    {
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1");

        var bar = Bar(page);
        Regex.Matches(bar, "<dt>(.*?)</dt>").Select(m => m.Groups[1].Value)
            .ShouldBe(["Axis 1", "Axis 2", "Motion"]);
        Regex.IsMatch(bar, "<dd>-?\\d+[.,]\\d{4}°</dd>").ShouldBeTrue(bar);
        // After the page's content, so that it can lie along the foot of the window at its full width.
        page.IndexOf("status-bar", StringComparison.Ordinal)
            .ShouldBeGreaterThan(page.IndexOf("</main>", StringComparison.Ordinal));
        page.ShouldNotContain("<h3>Position</h3>");
        Regex.Matches(page, "<dt>Axis 1</dt>").Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_state_and_the_positions_share_one_line()
    {
        _h.Slots[1].Connect(1);

        var bar = Bar(await Page("/mount/1"));

        var line = Regex.Match(bar.Trim(), "^<div class=\"status-line\">(.*)</div>$", RegexOptions.Singleline);
        line.Success.ShouldBeTrue(bar);
        line.Groups[1].Value.ShouldContain("class=\"cp-state\"");
        line.Groups[1].Value.ShouldContain("<dt>Axis 1</dt>");
    }

    [Fact]
    public async Task Without_a_connection_the_bar_shows_dashes()
    {
        var bar = Bar(await Page("/mount/1"));

        bar.ShouldNotContain("cp-state"); // nothing is known of the mount

        Regex.Matches(bar, "<dd>--</dd>").Count.ShouldBe(3);
    }

    [Fact]
    public async Task Other_pages_have_no_status_bar() =>
        (await Page("/")).ShouldNotContain("status-bar");

    [Fact]
    public async Task The_mount_page_is_drawn_to_its_own_scale_and_no_other_page_is()
    {
        _h.Slots[1].Connect(1);

        var mount = await Page("/mount/1");

        Regex.IsMatch(mount, "<div class=\"mount-page\">\\s*<div class=\"dash-head\">").ShouldBeTrue();
        (await Page("/")).ShouldNotContain("mount-page");
        mount.ShouldContain("<h3>Communications Statistics</h3>");
        mount.ShouldContain("Clients: 1"); // the mount's own count keeps its words
        mount.ShouldNotContain(">Total Clients: 1</span>\n        <span class=\"chip");
    }
}
