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
using System.Text.Json;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a phone needs to keep its screen on, to put the hand control on its home screen, and to stop everything.</summary>
public sealed class HandControlInstallTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<(WebUiHost Host, HttpClient Client)> Start()
    {
        _h.Configure(1);
        var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        return (host, new HttpClient { BaseAddress = host.Address });
    }

    [Fact]
    public async Task The_manifest_opens_the_hand_control_full_screen_with_icons_that_are_there()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var response = await client.GetAsync("hc.webmanifest");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/manifest+json");
        using var manifest = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = manifest.RootElement;
        root.GetProperty("start_url").GetString().ShouldBe("/hc");
        root.GetProperty("scope").GetString().ShouldBe("/hc");
        root.GetProperty("display").GetString().ShouldBe("standalone");
        var icons = root.GetProperty("icons").EnumerateArray().ToList();
        icons.Select(i => i.GetProperty("sizes").GetString()).ShouldBe(["192x192", "512x512"]);
        foreach (var icon in icons)
        {
            var bytes = await client.GetByteArrayAsync(icon.GetProperty("src").GetString()!.TrimStart('/'));
            bytes.Take(8).ToArray().ShouldBe([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        }
    }

    [Fact]
    public async Task Every_page_points_to_the_manifest_and_the_phones_own_icon()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await client.GetStringAsync("hc");

        page.ShouldContain("rel=\"manifest\" href=\"/hc.webmanifest\"");
        page.ShouldContain("rel=\"apple-touch-icon\"");
        page.ShouldContain("name=\"apple-mobile-web-app-capable\"");
        (await client.GetAsync("_content/GS.Mounts.WebUI/hc-icon-180.png")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_page_keeps_the_screen_on_while_it_is_shown_and_lets_it_sleep_when_it_is_left()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var script = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.js");

        script.ShouldContain("navigator.wakeLock.request('screen')");
        // Asked for again when the page comes back, as the phone lets the lock go when it is hidden.
        script.ShouldContain("else keepAwake()");
        script.ShouldContain("letSleep();");
    }

    [Fact]
    public async Task The_script_asks_for_the_emergency_stop_after_two_seconds_on_Stop_or_on_Space()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var script = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.js");
        var styles = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.css");

        script.ShouldContain("call('AskEmergency')");
        script.ShouldContain("}, 2000);");
        script.ShouldContain("addEventListener('keyup'");
        styles.ShouldContain(".hc-stop[data-filling]::after { width:100%; transition:width 2s linear; }");
    }

    [Fact]
    public async Task The_Overview_warns_of_an_address_that_is_shut_out_of_the_hand_control()
    {
        _h.Configure(1);
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        pin.Set("123");
        for (var i = 0; i < 5; i++) pin.Enter("192.168.1.77", "000");
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            server: new ServerSetup(_h.Settings, _h.Clock, 5050, pin: pin, network: true));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("");

        page.ShouldContain("data-section=\"phones\"");
        page.ShouldContain("192.168.1.77");
    }

    [Fact]
    public async Task The_Overview_has_no_phone_section_when_nothing_is_served_to_phones()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        (await client.GetStringAsync("")).ShouldNotContain("data-section=\"phones\"");
    }
}
