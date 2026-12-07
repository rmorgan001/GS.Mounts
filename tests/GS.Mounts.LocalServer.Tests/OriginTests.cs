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
using System.Net.WebSockets;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A page on another site can reach this server through the browser, which sends its own site's name as the origin.
/// Only these pages' own origin is let in.
/// </summary>
public sealed class OriginTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<WebUiHost> Host() => await WebUiHost.StartAsync(
        TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));

    private static async Task<HttpStatusCode> Post(WebUiHost host, string path, string? origin)
    {
        using var client = new HttpClient { BaseAddress = host.Address };
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (origin is not null) request.Headers.TryAddWithoutValidation("Origin", origin);
        return (await client.SendAsync(request)).StatusCode;
    }

    [Theory]
    [InlineData("http://evil.example")]
    [InlineData("null")]
    [InlineData("http://localhost:1")]
    public async Task A_request_from_another_origin_is_refused(string origin)
    {
        await using var host = await Host();

        (await Post(host, "/_blazor/negotiate?negotiateVersion=1", origin)).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_request_from_these_pages_own_origin_is_let_in()
    {
        await using var host = await Host();

        (await Post(host, "/_blazor/negotiate?negotiateVersion=1", host.Address.GetLeftPart(UriPartial.Authority)))
            .ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_request_with_no_origin_is_let_in()
    {
        await using var host = await Host();

        (await Post(host, "/_blazor/negotiate?negotiateVersion=1", null)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_web_socket_from_another_origin_is_refused()
    {
        await using var host = await Host();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", "http://evil.example");

        var refused = await Should.ThrowAsync<WebSocketException>(() =>
            socket.ConnectAsync(new Uri($"ws://127.0.0.1:{host.Address.Port}/_blazor"), CancellationToken.None));

        refused.Message.ShouldContain("403");
    }
}
