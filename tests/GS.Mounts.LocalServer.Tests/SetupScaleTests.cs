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

/// <summary>A mount's setup page is drawn to the same scale as its mount page.</summary>
public sealed class SetupScaleTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task The_whole_setup_page_is_at_the_mount_pages_scale()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var main = Regex.Match(page, "<main>(.*?)</main>", RegexOptions.Singleline).Groups[1].Value.Trim();
        // Everything, the heading and the Save bar too, inside the one scaled block.
        Regex.IsMatch(main, "^(<!--.*?-->\\s*)*<div class=\"mount-page setup-page\">\\s*(<!--.*?-->\\s*)*<div class=\"dash-head\">",
            RegexOptions.Singleline).ShouldBeTrue(main[..Math.Min(200, main.Length)]);
        main.ShouldContain("actions sticky");
        Regex.Replace(main, "<!--.*?-->", "", RegexOptions.Singleline).Trim().ShouldEndWith("</div>");
    }
}
