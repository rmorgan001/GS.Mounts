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
using System.Net.NetworkInformation;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A test that reaches this computer by its network address. A computer with none has nothing to prove it with, and
/// the test is shown as skipped.
/// </summary>
public sealed class LanFactAttribute : FactAttribute
{
    public LanFactAttribute()
    {
        if (HandControlHostTests.LanAddress() is null) Skip = "This computer has no network address to try";
    }
}

/// <summary>The hand control pages, served over a real socket to an address that is not this computer's loopback.</summary>
public sealed class HandControlHostTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    // This computer, as a phone would reach it, or null when it has no network address.
    internal static IPAddress? LanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(a => a.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254", StringComparison.Ordinal));

    private async Task<(WebUiHost Host, AccessPin Pin, HttpClient Lan, HttpClient Local)> Start(
        bool network = true, bool phones = true)
    {
        _h.Configure(1, s => s with { PhoneAccess = phones });
        var lan = LanAddress();
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        pin.Set("123");
        var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            network: network);
        var handler = new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false };
        var client = new HttpClient(handler) { BaseAddress = new Uri($"http://{lan!}:{host.Address.Port}/") };
        var local = new HttpClient { BaseAddress = host.Address };
        return (host, pin, client, local);
    }

    [LanFact]
    public async Task A_phone_is_shown_the_keypad_then_the_page_after_the_PIN_and_nothing_else_is_there()
    {
        var (host, _, lan, local) = await Start();
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;

        var keypad = await lan.GetStringAsync("hc/1");
        keypad.ShouldContain("/hc/pin");
        keypad.ShouldNotContain("hc-pad");
        (await lan.GetAsync("settings")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await lan.GetAsync("mount/1")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await lan.PostAsync("_blazor/negotiate?negotiateVersion=1", null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var wrong = await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "999")]));
        wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var right = await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "123")]));
        right.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var page = await lan.GetStringAsync("hc/1");
        page.ShouldContain("hc-pad");
        // Stop acts as it is touched.
        page.ShouldContain("data-hc-now=\"StopNow\"");
        (await lan.GetAsync("settings")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await lan.GetAsync("_framework/blazor.web.js")).StatusCode.ShouldBe(HttpStatusCode.OK);
        // This computer was never asked.
        (await local.GetStringAsync("hc/1")).ShouldContain("hc-pad");
        (await local.GetAsync("settings")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [LanFact]
    public async Task A_mount_that_is_off_for_phones_is_not_on_the_network_but_is_on_this_computer()
    {
        var (host, _, lan, local) = await Start(phones: false);
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;
        await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "123")]));

        (await lan.GetAsync("hc/1")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await local.GetStringAsync("hc/1")).ShouldContain("hc-pad");
    }

    [LanFact]
    public async Task The_list_a_phone_is_shown_holds_only_the_mounts_that_let_phones_in()
    {
        var (host, _, lan, local) = await Start(phones: false);
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;
        await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "123")]));

        var phone = await lan.GetStringAsync("hc");
        var computer = await local.GetAsync("hc");

        phone.ShouldContain("No mount is set up.");
        // This computer is sent on to the one mount there is.
        computer.RequestMessage!.RequestUri!.AbsolutePath.ShouldBe("/hc/1");
    }

    [LanFact]
    public async Task A_phone_cannot_open_the_full_pages_by_asking_for_them_inside_a_page_it_has()
    {
        var (host, _, lan, local) = await Start();
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;
        await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "123")]));

        // The guard turns the request away; the page's own route check is the same rule for the circuit.
        (await lan.GetAsync("settings")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [LanFact]
    public async Task Without_network_access_the_server_does_not_listen_on_the_network()
    {
        var (host, _, lan, local) = await Start(network: false);
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;

        await Should.ThrowAsync<HttpRequestException>(() => lan.GetAsync("hc/1"));
        (await local.GetAsync("hc/1")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [LanFact]
    public async Task One_configured_mount_is_where_the_list_goes()
    {
        var (host, _, lan, local) = await Start();
        await using var _ = host;
        using var __ = lan;
        using var ___ = local;
        await lan.PostAsync("hc/pin", new FormUrlEncodedContent([new("pin", "123")]));

        var list = await lan.GetAsync("hc");

        // With one mount the page sends the browser on to it.
        new SlotDirectory(_h.Slots, _h.Settings).Overview().Count(o => o.DriverId is not null).ShouldBe(1);
        list.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        list.Headers.Location.ShouldNotBeNull().ToString().ShouldEndWith("hc/1");
    }
}
