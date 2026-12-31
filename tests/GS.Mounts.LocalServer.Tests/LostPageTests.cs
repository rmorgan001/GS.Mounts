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

/// <summary>What a page says when it is no longer connected: a crashed page looked like a working one.</summary>
public sealed class LostPageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    // Blazor switches these on itself: the first when the connection is lost, the second when the page has crashed. So
    // they are part of the page as it is sent, and not of what Blazor draws, which by then draws nothing.
    [Theory]
    [InlineData("/")]
    [InlineData("/mount/1/hand")]
    [InlineData("/hc")]
    public async Task Every_page_carries_what_Blazor_shows_when_it_is_no_longer_connected(string address)
    {
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(address));

        foreach (var id in new[] { "components-reconnect-modal", "blazor-error-ui" })
        {
            var bar = Regex.Match(page, $"<div id=\"{id}\".*?</button>", RegexOptions.Singleline).Value;
            bar.ShouldContain("This page is no longer connected", customMessage: id);
            bar.ShouldContain("onclick=\"location.reload()\"", customMessage: id);
        }
        page.ShouldContain("_content/GS.Mounts.WebUI/lost.js");
    }
}
