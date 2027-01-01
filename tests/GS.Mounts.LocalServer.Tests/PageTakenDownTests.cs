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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A page asked for by its address is drawn once for the answer, and what drew it is taken down when the answer has
/// gone, after the services it was drawn with. Nothing on a page may fail then.
/// </summary>
public sealed class PageTakenDownTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);

    public void Dispose() => _h.Dispose();

    /// <summary>
    /// Reads a page, and returns once the server has finished with the request, the taking down of what drew the page
    /// too. The answer is a page: a request that was turned away or found nothing drew none to take down.
    /// </summary>
    internal static async Task<string> ReadToItsEnd(Uri server, string path)
    {
        var connections = 0;
        using var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (context, token) =>
            {
                Interlocked.Increment(ref connections);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(context.DnsEndPoint, token);
                return new NetworkStream(socket, ownsSocket: true);
            }
        };
        using var client = new HttpClient(handler) { BaseAddress = server };
        using var answer = await client.GetAsync(path);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        var page = await answer.Content.ReadAsStringAsync();
        // The server takes one request of a connection at a time, and takes down what drew a page before it reads the
        // next: so once this is answered over the same connection, that is done and anything it logged is in the log.
        await client.GetStringAsync("/_content/GS.Mounts.WebUI/app.css");
        connections.ShouldBe(1);
        return page;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/quickstart")]
    [InlineData("/settings")]
    [InlineData("/sites")]
    [InlineData("/notices")]
    [InlineData("/logs")]
    [InlineData("/help")]
    [InlineData("/gamepad")]
    [InlineData("/wizard")]
    [InlineData("/mount/1")]
    [InlineData("/mount/1?tab=polar")]
    [InlineData("/mount/1?tab=points")]
    [InlineData("/mount/1?tab=gym")]
    [InlineData("/mount/1/setup")]
    [InlineData("/mount/1/wizard")]
    [InlineData("/mount/1/actions")]
    [InlineData("/mount/1/charts")]
    [InlineData("/mount/1/coordinates")]
    [InlineData("/mount/1/gauges")]
    [InlineData("/mount/1/hand")]
    [InlineData("/mount/1/model")]
    [InlineData("/mount/1/pec")]
    [InlineData("/mount/1/snap")]
    [InlineData("/mount/1/drift-start")]
    [InlineData("/mount/1/points-start")]
    [InlineData("/hc")]
    [InlineData("/hc/1")]
    [InlineData("/hc/1/actions")]
    [InlineData("/hc/1/gauges")]
    [InlineData("/hc/1/settings")]
    public async Task No_page_logs_an_error_when_its_answer_has_gone(string path)
    {
        _h.Configure(1, s => s with { ShowGymTab = true });
        // A connected mount has the most to say: the setup page then opens with a message on it.
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), sites: _h.Sites, alerts: _h.Alerts,
            settings: _h.Settings);

        var page = await ReadToItsEnd(host.Address, path);

        page.Contains("gym-stop-bar").ShouldBe(path.EndsWith("=gym"));
        _h.Monitor.Entries.Where(e => e.Type == MonitorType.Error).Select(e => e.Message).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_setup_page_of_a_connected_mount_is_served_with_its_message()
    {
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));

        (await ReadToItsEnd(host.Address, "/mount/1/setup")).ShouldContain("Disconnect GS Mount 1 to change");
    }
}
