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

    // Park is drawn again after Unpark; a button drawn later is only bound if the page binds after every drawing.
    [Fact]
    public void The_page_binds_its_buttons_after_every_drawing()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));

        page.ShouldContain("gsmHc.bind");
    }

    [Fact]
    public async Task Stop_and_Space_act_at_once()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var script = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.js");
        var page = Page("HcMount.razor");

        script.ShouldContain("call('StopNow')");
        script.ShouldNotContain("AskEmergency");
        // The mount is stopped first; only then is tracking off offered.
        var stop = System.Text.RegularExpressions.Regex.Match(page, "public async Task StopNow\\(\\)[\\s\\S]*?\n    }").Value;
        stop.ShouldContain("await _session.Stop();");
        stop.IndexOf("await _session.Stop();", StringComparison.Ordinal).ShouldBeLessThan(stop.IndexOf("_prompt.Open();", StringComparison.Ordinal));
        page.ShouldContain("data-hc-now=\"StopNow\"");
        page.ShouldNotContain("ConfirmStop");
    }

    // A button that greys out under a finger may never say that the finger came up.
    [Fact]
    public async Task A_direction_is_let_go_when_its_button_greys_out_or_the_lift_lands_elsewhere()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var script = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.js");

        script.ShouldContain("document.addEventListener('pointerup', up, true)");
        script.ShouldContain("document.addEventListener('pointercancel', up, true)");
        script.ShouldContain("releaseGreyed();");
        script.ShouldContain("if (h.button.disabled)");
    }

    // The question was put for one state: the answer asks for that, whatever has changed meanwhile.
    [Fact]
    public void A_confirmed_switch_says_which_way_and_does_not_flip_whatever_is_there()
    {
        var hand = Page("HcMount.razor");
        hand.ShouldContain("case PhoneAction.TrackingOn: _view.SetTracking(true); break;");
        hand.ShouldContain("case PhoneAction.TrackingOff: _view.SetTracking(false); break;");
        hand.ShouldNotContain("ToggleTrackingCommand");

        var actions = Page("HcActions.razor");
        actions.ShouldNotContain("TogglePPecCommand");
        actions.ShouldNotContain("_view.TogglePec)");
        actions.ShouldContain("_view.SetPPec(on)");
        actions.ShouldContain("_view.SetPec(on)");
    }

    private static string Page(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "..", "..", "..", "..", "..", "src", "GS.Mounts.WebUI", "Pages", name)).Replace("\r\n", "\n");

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

    [Fact]
    public async Task The_codes_are_drawn_white_on_the_pages_they_are_on()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var css = await client.GetStringAsync("_content/GS.Mounts.WebUI/app.css");

        css.ShouldContain(".qr svg { width:180px; height:180px; background:#fff;");
    }

    [Fact]
    public async Task A_phone_held_across_gets_a_layout_that_fits_its_height_and_the_buttons_show_their_speed()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var css = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.css");

        css.ShouldContain("@media (max-height:520px) and (orientation:landscape) {");
        css.ShouldContain("--cell:clamp(44px, 19vh, 68px)");
        css.ShouldContain(".hc-rates button small { display:block;");
    }

    private static bool HasLan() => System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                    && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                  && !a.Address.ToString().StartsWith("169.254", StringComparison.Ordinal));

    private async Task<(WebUiHost Host, HttpClient Client)> StartServed(bool phoneAccess)
    {
        _h.Configure(1, s => s with { PhoneAccess = phoneAccess });
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        pin.Set("123");
        var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            server: new ServerSetup(_h.Settings, _h.Clock, 5050, pin: pin, network: true, httpsPort: 5443, authority: true));
        return (host, new HttpClient { BaseAddress = host.Address });
    }

    [Fact]
    public async Task The_code_for_a_mount_is_on_its_setup_page_beside_the_phone_access_switch()
    {
        if (!HasLan()) return;
        var (host, client) = await StartServed(phoneAccess: true);
        await using var _ = host;
        using var __ = client;

        var page = await client.GetStringAsync("mount/1/setup");

        page.ShouldContain("data-qr=\"1\"");
        page.ShouldMatch("data-url=\"https://\\d+\\.\\d+\\.\\d+\\.\\d+:5443/hc/1\"");
        // Not on the Overview, which holds only the warning for addresses that are shut out.
        (await client.GetStringAsync("")).ShouldNotContain("data-qr=");
    }

    [Fact]
    public async Task A_mount_that_is_not_let_in_has_no_code()
    {
        if (!HasLan()) return;
        var (host, client) = await StartServed(phoneAccess: false);
        await using var _ = host;
        using var __ = client;

        (await client.GetStringAsync("mount/1/setup")).ShouldNotContain("data-qr=");
    }

    [Fact]
    public async Task The_code_to_trust_this_server_is_on_the_Server_Settings_page()
    {
        if (!HasLan()) return;
        var (host, client) = await StartServed(phoneAccess: true);
        await using var _ = host;
        using var __ = client;

        var page = await client.GetStringAsync("settings");

        page.ShouldContain("data-qr=\"trust\"");
        page.ShouldMatch("data-url=\"http://\\d+\\.\\d+\\.\\d+\\.\\d+:5050/ca\\.crt\"");
    }

    [Fact]
    public async Task The_layout_can_shrink_to_a_phone_of_either_orientation_and_the_buttons_stack_their_text()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var css = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.css");

        // Columns that can shrink below their text, so nothing pushes the page wider than the screen.
        css.ShouldContain("grid-template-columns:repeat(4, minmax(0,1fr))");
        css.ShouldContain(".hc-row { display:grid; grid-template-columns:minmax(0,1fr) minmax(0,1fr);");
        // A button's name with its small line under it.
        css.ShouldContain(".hc-rates button, .hc-row button { display:flex; flex-direction:column;");
        // A short phone held upright gives the pad the height that is left.
        css.ShouldContain("@media (orientation:portrait) and (max-height:760px) {");
        css.ShouldContain("--pcell:clamp(48px, calc((100dvh - 410px) / 3), 96px)");
    }

    [Fact]
    public async Task Voice_beeps_and_the_clock_are_in_the_notices_and_tray_card_of_the_Server_Settings_page()
    {
        var (host, client) = await StartServed(phoneAccess: false);
        await using var _ = host;
        using var __ = client;

        var page = await client.GetStringAsync("settings");
        var alerts = page.IndexOf("data-card=\"alerts\"", StringComparison.Ordinal);
        var next = page.IndexOf("</section>", alerts, StringComparison.Ordinal);

        page.ShouldNotContain("data-card=\"voice\"");
        foreach (var name in new[] { "VoiceOn", "AllowBeeps", "BeepFrequency", "BeepDuration" })
        {
            var at = page.IndexOf($"name=\"{name}\"", StringComparison.Ordinal);
            at.ShouldBeGreaterThan(alerts);
            at.ShouldBeLessThan(next);
        }
    }
}
