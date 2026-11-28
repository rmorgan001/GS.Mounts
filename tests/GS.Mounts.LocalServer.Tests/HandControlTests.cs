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

/// <summary>The dashboard's hand control card.</summary>
public sealed class HandControlTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task It_is_headed_Hand_control_with_the_rate_above_the_arrows()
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

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        var card = Regex.Match(page, "<section class=\"move\">(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value;
        card.TrimStart().ShouldStartWith("<h3>Hand control</h3>");
        var rate = card.IndexOf("<select", StringComparison.Ordinal);
        var arrows = card.IndexOf("class=\"pad\"", StringComparison.Ordinal);
        rate.ShouldBeGreaterThan(0);
        arrows.ShouldBeGreaterThan(rate);
        // The move rate, not the guide pulse's list.
        card.IndexOf("class=\"pulse-rate\"", StringComparison.Ordinal).ShouldBeGreaterThan(arrows);
    }
}
