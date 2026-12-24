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
using System.Text;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What the review of 2026-12-24 found of the network guard and the PIN: every route the server has, asked for from
/// the network; a circuit with no PIN seen; and wrong PINs counted for each address.
/// </summary>
public sealed class HandControlGuardTests : IDisposable
{
    private sealed class Secrets : ISecretStore
    {
        private readonly Dictionary<string, string> _all = [];
        public string? Get(string name) => _all.GetValueOrDefault(name);
        public void Set(string name, string? value)
        {
            if (string.IsNullOrEmpty(value)) _all.Remove(name);
            else _all[name] = value;
        }
        public IReadOnlyCollection<string> Names => [.. _all.Keys];
        public string? Problem => null;
    }

    private readonly SessionHarness _h = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 21, 0, 0, TimeSpan.Zero));
    private readonly List<string> _log = [];
    private readonly AccessPin _pin;

    public HandControlGuardTests()
    {
        _pin = new AccessPin(new Secrets(), _time, _log.Add);
        _pin.Set("123");
    }

    public void Dispose() => _h.Dispose();

    // ---- 1: every route, from the network -----------------------------------------------------------------------

    private (int Status, bool Reached) Ask(
        string path, bool cookie, bool phones = true, string method = "GET", string? origin = null, string? pin = null,
        string address = "192.168.1.77")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Request.Path = path;
        context.Request.Method = method;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("192.168.1.20:5050");
        context.Response.Body = new MemoryStream();
        if (cookie) context.Request.Headers.Cookie = $"{AccessPin.CookieName}={_pin.Cookie()}";
        if (origin is not null) context.Request.Headers.Origin = origin;
        if (pin is not null)
        {
            var body = Encoding.UTF8.GetBytes("pin=" + pin);
            context.Request.ContentType = "application/x-www-form-urlencoded";
            context.Request.Body = new MemoryStream(body);
            context.Request.ContentLength = body.Length;
        }
        var reached = false;
        new LanGuard(_pin, () => true, _ => phones).Check(context, () =>
        {
            reached = true;
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        return (context.Response.StatusCode, reached);
    }

    // A route's pattern as addresses a browser could ask for: each part to be filled in is given a number where one is
    // wanted, and otherwise names that end as scripts, styles and data files do.
    private static IEnumerable<string> Addresses(string pattern)
    {
        var route = "/" + pattern.TrimStart('/');
        if (!route.Contains('{')) return [route];
        return new[] { "curve.json", "curve.dat", "anything.js", "a.css", "a.png", "a.wasm", "a.map", "plain" }.Select(name =>
            Regex.Replace(route, @"\{[^}]*\}", part =>
                part.Value.Contains(":int", StringComparison.Ordinal) ? "1"
                : part.Value.Contains(":guid", StringComparison.Ordinal) ? "3f2b8c1e-0d4a-4a55-9a51-6a1c2b3d4e5f"
                : name));
    }

    // Where the pages' own files are, which hold nothing and are needed before the PIN can be asked for.
    private static bool IsOpen(string path) =>
        path.StartsWith("/_content/", StringComparison.Ordinal) || path.StartsWith("/_framework/", StringComparison.Ordinal)
        || path == "/hc.webmanifest";

    private async Task<List<string>> EveryAddress()
    {
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        var all = host.Routes.SelectMany(Addresses).Distinct().ToList();
        // The walk is of the real server: these are known to be among its routes.
        all.ShouldContain("/export/pec/1/anything.js");
        all.ShouldContain("/export/server");
        all.ShouldContain("/hc/1/actions");
        all.ShouldContain(a => a.StartsWith("/_content/GS.Mounts.WebUI/handcontrol", StringComparison.Ordinal));
        all.Count.ShouldBeGreaterThan(40);
        return all;
    }

    [Fact]
    public async Task Without_the_PIN_the_network_reaches_only_the_pages_own_files_whatever_a_route_is_called()
    {
        var reached = (await EveryAddress()).Where(a => Ask(a, cookie: false).Reached).ToList();

        reached.Where(a => !IsOpen(a)).ShouldBeEmpty();
        // And what a new phone needs is still there.
        reached.ShouldContain("/hc.webmanifest");
        reached.ShouldContain(a => a.StartsWith("/_content/GS.Mounts.WebUI/handcontrol", StringComparison.Ordinal));
        reached.ShouldContain(a => a.StartsWith("/_framework/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_the_PIN_the_network_reaches_the_hand_control_and_its_circuit_and_nothing_more()
    {
        var reached = (await EveryAddress()).Where(a => Ask(a, cookie: true).Reached).ToList();

        reached.Where(a => !IsOpen(a) && a != "/hc" && !a.StartsWith("/hc/", StringComparison.Ordinal)
                           && a != "/_blazor" && !a.StartsWith("/_blazor/", StringComparison.Ordinal)).ShouldBeEmpty();
        reached.ShouldContain("/hc/1/actions");
        reached.ShouldNotContain("/export/pec/1/anything.js");
    }

    [Fact]
    public async Task A_mount_that_is_off_for_phones_has_no_route_a_phone_reaches()
    {
        var reached = (await EveryAddress()).Where(a => Ask(a, cookie: true, phones: false).Reached).ToList();

        reached.Where(a => !IsOpen(a) && a != "/hc" && a != "/_blazor" && !a.StartsWith("/_blazor/", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/export/pec/1/curve.json")]
    [InlineData("/export/pec/1/curve.dat")]
    [InlineData("/export/pec/1/anything.js")]
    [InlineData("/settings.js")]
    [InlineData("/css/site.css")]
    [InlineData("/favicon.ico")]
    public void A_name_that_ends_like_a_file_of_the_pages_is_not_one(string path)
    {
        Ask(path, cookie: false).ShouldBe((404, false));
        Ask(path, cookie: true).ShouldBe((404, false));
    }

    [Fact]
    public void The_pages_own_files_are_only_read_never_posted_to()
    {
        Ask("/_content/GS.Mounts.WebUI/handcontrol.js", cookie: false).Reached.ShouldBeTrue();
        Ask("/_content/GS.Mounts.WebUI/handcontrol.js", cookie: false, method: "HEAD").Reached.ShouldBeTrue();
        Ask("/_content/GS.Mounts.WebUI/handcontrol.js", cookie: false, method: "POST").ShouldBe((404, false));
    }

    // Asking for a model that is not there is not someone at the pages: nothing is logged and the watchdog is not told.
    [Fact]
    public void An_export_that_finds_nothing_is_not_counted_as_someone_at_the_pages()
    {
        var log = new RecordingMonitor();
        var panel = new SlotDirectory(_h.Slots, _h.Settings, monitor: log).Panel(1);

        Should.Throw<KeyNotFoundException>(() => panel.ExportPecModel("anything.js", false));
        Should.Throw<KeyNotFoundException>(() => panel.PointingExportModel(Guid.NewGuid()));

        log.Records.Where(r => r.Device == MonitorDevice.Ui).ShouldBeEmpty();
    }

    // ---- 2: a circuit that never saw the PIN --------------------------------------------------------------------

    [Fact]
    public void A_phones_circuit_with_no_PIN_seen_is_not_let_in()
    {
        var unseen = new CircuitOrigin { Pin = _pin };
        var phone = new CircuitOrigin { FromNetwork = true, Pin = _pin };
        var here = new CircuitOrigin { FromNetwork = false, Pin = _pin };
        // A server that asks for no PIN has nothing to have seen.
        var none = new CircuitOrigin { FromNetwork = true };

        unseen.Revoked.ShouldBeTrue();
        phone.Revoked.ShouldBeTrue();
        here.Revoked.ShouldBeFalse();
        none.Revoked.ShouldBeFalse();
        _pin.Set("456");
        unseen.Revoked.ShouldBeTrue();
    }

    // ---- 8: wrong PINs, counted for each address ----------------------------------------------------------------

    // Five wrong, then the five minutes it is shut out for, as a device that keeps guessing would.
    private int GuessFrom(string address, int rounds)
    {
        var wrong = 0;
        for (var round = 0; round < rounds; round++)
        {
            for (var i = 0; i < AccessPin.Attempts; i++)
                if (_pin.Enter(address, "000") == PinResult.Wrong) wrong++;
            _time.Advance(AccessPin.LockOut + TimeSpan.FromSeconds(1));
        }
        return wrong;
    }

    [Fact]
    public void One_device_that_keeps_guessing_shuts_itself_out_for_a_day_long_before_it_shuts_out_every_phone()
    {
        GuessFrom("10.0.0.66", 4).ShouldBe(AccessPin.AddressDayAttempts - 4);
        // However long it goes on, none of it is counted any more.
        for (var i = 0; i < 500; i++) _pin.Enter("10.0.0.66", "000").ShouldBe(PinResult.LockedOut);

        // It is shut out, with the right PIN too; another phone is not.
        _pin.Enter("10.0.0.66", "123").ShouldBe(PinResult.LockedOut);
        _pin.Enter("10.0.0.7", "123").ShouldBe(PinResult.Ok);
        _pin.LockedOut.ShouldContain("10.0.0.66");
        _log.ShouldContain(l => l.Contains("10.0.0.66") && l.Contains($"{AccessPin.AddressDayAttempts} wrong PINs within a day"));
        _log.ShouldNotContain(l => l.Contains($"{AccessPin.DayAttempts} wrong PINs within a day"));

        _time.Advance(TimeSpan.FromHours(23));
        _pin.Enter("10.0.0.66", "123").ShouldBe(PinResult.LockedOut);
        _time.Advance(TimeSpan.FromHours(2));
        _pin.Enter("10.0.0.66", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void A_few_wrong_PINs_and_then_the_right_one_leave_nothing_counted_against_the_address()
    {
        for (var day = 0; day < 10; day++)
        {
            for (var i = 0; i < 4; i++) _pin.Enter("10.0.0.5", "000").ShouldBe(PinResult.Wrong);
            _pin.Enter("10.0.0.5", "123").ShouldBe(PinResult.Ok);
            _time.Advance(TimeSpan.FromHours(1));
        }
    }

    [Fact]
    public void Many_devices_together_still_reach_the_limit_for_the_whole_network()
    {
        // Five devices, twenty wrong each: the hundred of the day.
        foreach (var device in Enumerable.Range(1, 5)) GuessFrom($"10.0.1.{device}", 4);

        _pin.Enter("10.0.0.7", "123").ShouldBe(PinResult.LockedOut);
        _log.ShouldContain(l => l.Contains($"{AccessPin.DayAttempts} wrong PINs within a day"));
    }

    [Fact]
    public void Typing_the_same_PIN_again_at_the_server_clears_every_lock()
    {
        GuessFrom("10.0.0.66", 4);
        foreach (var device in Enumerable.Range(1, 4)) GuessFrom($"10.0.1.{device}", 4);
        _pin.Enter("10.0.0.7", "123").ShouldBe(PinResult.LockedOut);

        // What Server Settings does when a PIN is typed and saved, the same one or another.
        new ServerSetup(_h.Settings, _h.Clock, 5050, pin: _pin).SetPin("123");

        _pin.LockedOut.ShouldBeEmpty();
        _pin.Enter("10.0.0.66", "123").ShouldBe(PinResult.Ok);
        _pin.Enter("10.0.0.7", "123").ShouldBe(PinResult.Ok);
    }

    // The owner is told at the server computer, and told how to let phones in again.
    [Fact]
    public async Task The_server_computer_says_when_every_new_phone_is_shut_out_and_how_to_let_them_in()
    {
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, pin: _pin, network: true);
        async Task<(string Overview, string Settings)> Pages()
        {
            await using var host = await WebUiHost.StartAsync(
                TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
                setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: _pin, server: setup);
            using var client = new HttpClient { BaseAddress = host.Address };
            return (WebUtility.HtmlDecode(await client.GetStringAsync("")), WebUtility.HtmlDecode(await client.GetStringAsync("settings")));
        }
        const string all = "Every phone not yet let in is shut out for wrong PINs.";
        const string how = "Type the PIN again in Server Settings and save to let them in.";

        var quiet = await Pages();
        quiet.Overview.ShouldNotContain(all);
        quiet.Overview.ShouldNotContain(how);
        setup.AllLockedOut.ShouldBeFalse();

        foreach (var device in Enumerable.Range(1, 5)) GuessFrom($"10.0.1.{device}", 4);
        setup.AllLockedOut.ShouldBeTrue();
        var locked = await Pages();

        locked.Overview.ShouldContain(all);
        locked.Overview.ShouldContain(how);
        locked.Settings.ShouldContain(all);
        locked.Settings.ShouldContain(how);

        setup.SetPin("123");
        setup.AllLockedOut.ShouldBeFalse();
        (await Pages()).Overview.ShouldNotContain(all);
    }

    [Fact]
    public async Task One_address_shut_out_is_named_with_how_to_let_it_in()
    {
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, pin: _pin, network: true);
        GuessFrom("10.0.0.66", 4);
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), settings: _h.Settings, access: _pin, server: setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(""));

        page.ShouldContain("Shut out for wrong PINs: 10.0.0.66");
        page.ShouldContain("Type the PIN again in Server Settings and save to let them in.");
        page.ShouldNotContain("Every phone not yet let in");
    }

    [Theory]
    [InlineData("http://evil.example")]
    [InlineData("https://192.168.1.20:5050")]
    [InlineData("http://192.168.1.20:5051")]
    [InlineData("null")]
    public void A_PIN_posted_by_a_page_of_another_site_is_refused_and_counts_against_nobody(string origin)
    {
        for (var i = 0; i < AccessPin.DayAttempts + 5; i++)
            Ask(LanGuard.PinPath, cookie: false, method: "POST", origin: origin, pin: "000").ShouldBe((403, false));
        // Not even the right one.
        Ask(LanGuard.PinPath, cookie: false, method: "POST", origin: origin, pin: "123").Status.ShouldBe(403);

        _pin.LockedOut.ShouldBeEmpty();
        _log.ShouldBeEmpty();
        // The keypad's own post, from the same address, is taken as before.
        Ask(LanGuard.PinPath, cookie: false, method: "POST", origin: "http://192.168.1.20:5050", pin: "123").Status.ShouldBe(204);
        Ask(LanGuard.PinPath, cookie: false, method: "POST", pin: "123").Status.ShouldBe(204);
    }
}
