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
    public async Task Stop_and_Space_act_at_once()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var script = await client.GetStringAsync("_content/GS.Mounts.WebUI/handcontrol.js");

        // What the script does cannot be run here: that it calls Stop for the keys, and no longer asks first. What the
        // page then does (stopped first, tracking off offered after) is in HandControlPageTests.
        script.ShouldContain("call('StopNow')");
        script.ShouldNotContain("AskEmergency");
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

    private async Task<(WebUiHost Host, HttpClient Client)> StartServed(bool phoneAccess, bool secure = true)
    {
        _h.Configure(1, s => s with { PhoneAccess = phoneAccess });
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        pin.Set("123");
        var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            server: new ServerSetup(_h.Settings, _h.Clock, 5050, pin: pin, network: true,
                httpsPort: secure ? 5443 : null, authority: true));
        return (host, new HttpClient { BaseAddress = host.Address });
    }

    [LanFact]
    public async Task The_code_for_a_mount_is_on_its_setup_page_beside_the_phone_access_switch()
    {
        var (host, client) = await StartServed(phoneAccess: true);
        await using var _ = host;
        using var __ = client;

        var page = await client.GetStringAsync("mount/1/setup");

        page.ShouldContain("data-qr=\"1\"");
        page.ShouldMatch("data-url=\"https://\\d+\\.\\d+\\.\\d+\\.\\d+:5443/hc/1\"");
        // Not on the Overview, which holds only the warning for addresses that are shut out.
        (await client.GetStringAsync("")).ShouldNotContain("data-qr=");
    }

    [LanFact]
    public async Task A_mount_that_is_not_let_in_has_no_code()
    {
        var (host, client) = await StartServed(phoneAccess: false);
        await using var _ = host;
        using var __ = client;

        (await client.GetStringAsync("mount/1/setup")).ShouldNotContain("data-qr=");
    }

    // A code is read by whoever sees the screen, so what it holds gets a phone no further than the keypad.
    [LanFact]
    public async Task No_address_on_a_code_carries_the_PIN()
    {
        var found = new List<string>();
        foreach (var secure in new[] { true, false })
        {
            var (host, client) = await StartServed(phoneAccess: true, secure);
            await using var _ = host;
            using var __ = client;
            foreach (var path in new[] { "mount/1/setup", "settings" })
            {
                found.AddRange(System.Text.RegularExpressions.Regex
                    .Matches(await client.GetStringAsync(path), "data-url=\"([^\"]*)\"")
                    .Select(m => m.Groups[1].Value));
            }
        }

        // Each is the address of a page and no more: nothing after it for the PIN to ride on.
        found.Select(u => System.Text.RegularExpressions.Regex.Replace(u, @"\d+\.\d+\.\d+\.\d+", "this"))
            .ShouldBe(["https://this:5443/hc/1", "http://this:5050/ca.crt", "http://this:5050/hc/1"]);
    }

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    // A mount let in with nothing a phone could reach it by showed nothing at all where its code would be, and
    // the owner was left to guess that the server had to be restarted. Now a pop-up says what is missing as Phone
    // access is ticked. The owner asked for the pop-up and nothing on the page beside it (2026-12-25).
    [Fact]
    public void Ticking_phone_access_with_something_missing_raises_a_warning_and_keeps_the_tick()
    {
        _h.Configure(1);
        var view = new GS.Mounts.WebUI.ViewModels.SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);
        view.PhoneWarning.ShouldBeNull();

        view.TickPhoneAccess(true, "PhoneNeedsRestart");

        view.PhoneAccess.ShouldBeTrue();
        view.PhoneWarning.ShouldBe("PhoneNeedsRestart");
        // Read and closed: the tick stays, to be saved, and works once the server has been restarted.
        view.ClosePhoneWarning();
        view.PhoneWarning.ShouldBeNull();
        view.PhoneAccess.ShouldBeTrue();
    }

    [Fact]
    public void Ticking_phone_access_with_nothing_missing_and_unticking_it_raise_no_warning()
    {
        _h.Configure(1);
        var view = new GS.Mounts.WebUI.ViewModels.SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

        view.TickPhoneAccess(true, null);
        view.PhoneAccess.ShouldBeTrue();
        view.PhoneWarning.ShouldBeNull();

        // Taking the tick off says nothing, and takes away a warning still showing.
        view.TickPhoneAccess(true, "PhoneNeedsNetwork");
        view.TickPhoneAccess(false, "PhoneNeedsNetwork");
        view.PhoneAccess.ShouldBeFalse();
        view.PhoneWarning.ShouldBeNull();
    }

    // The page asks what is missing as the box is ticked, and shows the answer as a pop-up to be closed. No test
    // here presses a button on a page, so the page is held to this by its source.
    [Fact]
    public void The_setup_page_asks_what_is_missing_as_the_box_is_ticked_and_says_it_in_a_pop_up()
    {
        var page = File.ReadAllText(Path.Combine(
            Root(), "src", "GS.Mounts.WebUI", "Pages", "SlotSetup.razor"));

        page.ShouldContain("name=\"PhoneAccess\" checked=\"@_view.PhoneAccess\" "
                           + "@onchange=\"e => _view.TickPhoneAccess(e.Value is true, PhoneMissing())\"");
        var from = page.IndexOf("@if (_view.PhoneWarning is { } unreachable)", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0);
        var popUp = page[from..page.IndexOf("<div class=\"cards-all setup-all\">", from, StringComparison.Ordinal)];
        popUp.ShouldContain("class=\"confirm phone-unreachable\" role=\"alertdialog\" aria-modal=\"true\"");
        popUp.ShouldContain("@Text[unreachable]");
        popUp.ShouldContain("@onclick=\"_view.ClosePhoneWarning\"");
        // Nothing is said on the page itself.
        page.ShouldNotContain("limit-warning phone-unreachable");
    }

    // A page opened on a mount that is already let in says nothing: the warning is for the moment of ticking. The
    // server here does not listen on the network, so nothing depends on what networks this computer has.
    [Fact]
    public async Task A_setup_page_opened_on_a_mount_already_let_in_raises_no_warning()
    {
        _h.Configure(1, s => s with { PhoneAccess = true });
        var pin = new AccessPin(new GS.Mounts.Infrastructure.Settings.DpapiSecretStore(null), TimeProvider.System);
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: pin,
            server: new ServerSetup(_h.Settings, _h.Clock, 5050, pin: pin, network: false));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("mount/1/setup");

        page.ShouldContain("name=\"PhoneAccess\"");
        page.ShouldNotContain("data-qr=");
        page.ShouldNotContain("phone-unreachable");
    }

    // What is said, for each way a phone can be kept out: the first thing that is missing, in the order it is
    // put right. With an address to give, the code is shown and nothing is missing.
    [Theory]
    [InlineData(false, false, false, "PhoneNeedsNetwork")]
    [InlineData(false, true, false, "PhoneNeedsNetwork")]
    [InlineData(true, false, false, "PhoneNeedsRestart")]
    [InlineData(true, true, false, "PhoneNeedsAddress")]
    [InlineData(true, true, true, null)]
    [InlineData(false, true, true, null)]
    public void What_keeps_a_phone_from_a_mount_is_named(bool saved, bool listening, bool address, string? words)
    {
        GS.Mounts.WebUI.ViewModels.PhoneLinks.Missing(saved, listening, address).ShouldBe(words);
    }

    [LanFact]
    public async Task The_code_to_trust_this_server_is_on_the_Server_Settings_page()
    {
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
