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

/// <summary>The abort button in the middle of the hand control's pad.</summary>
public sealed class HandAbortTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/hand")]
    public async Task It_sits_in_the_middle_of_the_pad_on_the_page_and_in_the_window(string path)
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));

        var pad = Regex.Match(page, "<div class=\"pad\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        var buttons = Regex.Matches(pad, "<button[^>]*>(.*?)</button>", RegexOptions.Singleline).ToArray();
        buttons.Length.ShouldBe(9);
        var abort = buttons.Single(b => b.Value.Contains("class=\"stop abort\""));
        abort.Groups[1].Value.Trim().ShouldBe("Abort");
        page.ShouldNotContain("STOP MOUNT");
        // Never disabled.
        abort.Value.ShouldNotContain("disabled");
    }
}
