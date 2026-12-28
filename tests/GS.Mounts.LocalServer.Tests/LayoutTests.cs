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

/// <summary>How the pages are arranged. What it looks like is checked by eye.</summary>
public sealed class LayoutTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), server: new ServerSetup(_h.Settings, _h.Clock, port));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    // Long forms: Save stays in reach however far the page is scrolled.
    [Theory]
    [InlineData("/mount/1/setup")]
    [InlineData("/settings")]
    public async Task Save_stays_at_the_foot_of_a_long_form(string path) =>
        (await Page(path)).ShouldContain("class=\"row actions sticky\"");

    [Fact]
    public async Task The_dashboard_lays_guide_pulses_out_as_a_compass()
    {
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1");

        var compass = Regex.Match(page, "<div class=\"pad guide\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        Regex.Matches(compass, "<button[^>]*class=\"(\\w+)\"[^>]*>([^<]+)</button>")
            .Select(b => (b.Groups[2].Value.Trim(), b.Groups[1].Value))
            .ShouldBe([("North", "up"), ("South", "down"), ("East", "right"), ("West", "left")], ignoreOrder: true);
    }

    [Fact]
    public async Task The_dashboard_shows_its_state_as_lights_and_groups_its_buttons()
    {
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1");

        // A light to each part of the mount's state: just connected, it stands at home and does nothing.
        var lights = Regex.Matches(page,
            "<span class=\"flag (\\w*)\"><span class=\"dot\"[^>]*></span><span aria-hidden=\"true\">([^<]+)</span>");
        lights.Select(m => (m.Groups[2].Value, m.Groups[1].Value)).ShouldBe(
            [("Tracking", ""), ("Slewing", ""), ("Parked", ""), ("At home", "on"), ("Guiding", "")]);
        // The clients are a badge on the connect button.
        Regex.IsMatch(page, "<span class=\"client-badge\"[^>]*>1</span>").ShouldBeTrue(page);
        page.ShouldNotContain("<span class=\"chip");
        Regex.Matches(page, "<div class=\"buttons\">").Count.ShouldBe(0);
        Regex.Matches(page, "<div class=\"stack\">").Count.ShouldBe(1);
    }
}
