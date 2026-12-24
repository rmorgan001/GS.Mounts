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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the review of the hand control of 2026-12-23 found, findings 4 and 6 to 11.</summary>
public sealed class HandControlReviewTests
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

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 21, 0, 0, TimeSpan.Zero));
    private readonly AccessPin _pin;

    public HandControlReviewTests()
    {
        _pin = new AccessPin(new Secrets(), _time);
        _pin.Set("123");
    }

    // ---- 7: a web page of another name, pointed at this computer -----------------------------------------------

    private bool Reaches(string path, string host)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Path = path;
        context.Request.Method = "GET";
        context.Request.Host = new HostString(host);
        context.Response.Body = new MemoryStream();
        var reached = false;
        new LanGuard(_pin, () => true, _ => true).Check(context, () =>
        {
            reached = true;
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        return reached;
    }

    [Theory]
    [InlineData("localhost:5050")]
    [InlineData("127.0.0.1:5050")]
    [InlineData("[::1]:5050")]
    [InlineData("192.168.1.10:5050")]
    public void This_computer_by_its_own_names_is_still_not_asked_for_a_PIN(string host)
    {
        Reaches("/settings", host).ShouldBeTrue(host);
        Reaches("/settings", Environment.MachineName + ":5050").ShouldBeTrue();
        PhoneAccess.FromRequest(IPAddress.Loopback, new HostString(host).Host).ShouldBe(false);
    }

    [Theory]
    [InlineData("evil.example:5050")]
    [InlineData("rebind.attacker.net")]
    public void This_computer_asking_under_a_strange_name_is_treated_as_the_network(string host)
    {
        Reaches("/settings", host).ShouldBeFalse();
        Reaches("/_blazor", host).ShouldBeFalse();
        PhoneAccess.FromRequest(IPAddress.Loopback, new HostString(host).Host).ShouldBe(true);
    }

    // ---- 8: a new PIN lets go of the phones already in ----------------------------------------------------------

    [Fact]
    public void A_page_open_since_before_the_PIN_changed_is_no_longer_let_in()
    {
        var phone = new CircuitOrigin { FromNetwork = true, Pin = _pin, PinStamp = _pin.Stamp };
        var here = new CircuitOrigin { FromNetwork = false, Pin = _pin, PinStamp = _pin.Stamp };
        phone.Revoked.ShouldBeFalse();

        _pin.Set("456");

        phone.Revoked.ShouldBeTrue();
        here.Revoked.ShouldBeFalse();
    }

    [Theory]
    [InlineData("HcMount.razor")]
    [InlineData("HcActions.razor")]
    [InlineData("HcGauges.razor")]
    [InlineData("HcSettings.razor")]
    public void Every_phone_page_looks_at_whether_it_is_still_let_in(string page) =>
        Page(page).ShouldContain("!Origin.Revoked && PhoneAccess.MountAllowed(");

    // ---- 9: many addresses, each a few tries --------------------------------------------------------------------

    [Fact]
    public void A_hundred_wrong_PINs_in_a_day_shut_the_door_however_slowly_they_come()
    {
        var results = new List<PinResult>();
        for (var i = 0; i < 101; i++)
        {
            // Never five from one address, never fifty within five minutes.
            if (i % 40 == 0 && i > 0) _time.Advance(TimeSpan.FromMinutes(6));
            results.Add(_pin.Enter($"10.0.{i / 250}.{i % 250}", "000"));
        }

        results.Count(r => r == PinResult.Wrong).ShouldBe(99);
        _time.Advance(TimeSpan.FromHours(1));
        _pin.Enter("10.9.9.9", "123").ShouldBe(PinResult.LockedOut);
        _time.Advance(TimeSpan.FromHours(24));
        _pin.Enter("10.9.9.9", "123").ShouldBe(PinResult.Ok);
    }

    [Fact]
    public void A_new_PIN_opens_the_door_again()
    {
        for (var i = 0; i < 100; i++)
        {
            if (i % 40 == 0 && i > 0) _time.Advance(TimeSpan.FromMinutes(6));
            _pin.Enter($"10.1.0.{i}", "000");
        }
        _pin.Set("456");

        _pin.Enter("10.9.9.9", "456").ShouldBe(PinResult.Ok);
    }

    // ---- 4, 6, 10, 11: the pages themselves ----------------------------------------------------------------------

    [Fact]
    public void The_pad_waits_for_the_chosen_rate_before_it_can_be_pressed()
    {
        var page = Page("HcMount.razor");

        page.ShouldContain("var padBlocked = !_ready || !connected || slewing || parked;");
        var rate = page.IndexOf("SetRate();\n", page.IndexOf("gs-hc-rate-n-", StringComparison.Ordinal), StringComparison.Ordinal);
        page.IndexOf("_ready = true;", StringComparison.Ordinal).ShouldBeGreaterThan(rate);
    }

    [Fact]
    public void At_a_limit_it_is_the_button_that_would_go_further_that_greys_however_the_buttons_are_turned()
    {
        var page = Page("HcMount.razor");

        // Which button it is, is decided and tested apart from the page (HandControlLimitTests, HandStatusTests): here only
        // that each button asks with its own sign and is greyed by its own answer.
        page.ShouldContain("var westGreyed = HandStatus.PadBlocked(1, _reverseEw, _view.FlipEastWest, state.Headroom);");
        page.ShouldContain("var eastGreyed = HandStatus.PadBlocked(-1, _reverseEw, _view.FlipEastWest, state.Headroom);");
        page.ShouldContain("data-axis=\"1\" data-sign=\"1\" disabled=\"@(padBlocked || westGreyed)\">W<");
        page.ShouldContain("data-axis=\"1\" data-sign=\"-1\" disabled=\"@(padBlocked || eastGreyed)\">E<");
    }

    [Fact]
    public void Stop_is_never_greyed_and_no_sheet_hides_it()
    {
        var hand = Page("HcMount.razor");
        System.Text.RegularExpressions.Regex.Match(hand, "class=\"hc-stop\"[^>]*>").Value.ShouldNotContain("disabled");

        // Over a sheet or a question there is a second Stop on top, on the main page as on the Actions page; on the main
        // page it too stops as it is touched.
        hand.ShouldContain("@if (_picking || _confirm != PhoneAction.None || _notice is not null || _askRotate && polar)");
        var over = System.Text.RegularExpressions.Regex.Match(hand, "class=\"hc-stop hc-stop-over\"[^>]*>").Value;
        over.ShouldContain("data-hc-now=\"StopNow\"");
        over.ShouldNotContain("disabled");
        // Every sheet of the main page is one of those four.
        System.Text.RegularExpressions.Regex.Matches(hand, "class=\"hc-sheet").Count.ShouldBe(4);
        Page("HcActions.razor").ShouldContain("class=\"hc-stop hc-stop-over\"");
        Web("handcontrol.css").ShouldContain(".hc-stop.hc-stop-over { position:fixed;");
    }

    [Fact]
    public void Losing_the_server_is_told_on_every_page_that_moves_the_mount_and_says_what_it_means()
    {
        var script = Web("handcontrol.js");
        script.ShouldContain("watch: function (reference)");
        // A ping with no answer is as good as a failed one.
        script.ShouldContain("if (Date.now() - asked <= PING_WAIT) return;");
        // It is then given up and another is sent, and a late answer to it is not taken for the new one's.
        script.ShouldContain("var mine = ++pingNumber;");
        script.ShouldContain("if (mine !== pingNumber) return;");
        // Nothing stays held while the server is not known to be there.
        script.ShouldContain("if (lost && held.size > 0) releaseAll(false);");
        var actions = Page("HcActions.razor");
        actions.ShouldContain("gsmHc.watch");
        actions.ShouldContain("public bool Ping()");

        var words = Text("GS.Mounts.Localization", "Strings.resx");
        words.ShouldContain("Disconnected. Moves by hand stop; a slew, park or tracking carries on.");
    }

    private static string Text(params string[] path)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine([root, "src", .. path])).Replace("\r\n", "\n");
    }

    private static string Page(string name) => Text("GS.Mounts.WebUI", "Pages", name);

    private static string Web(string name) => Text("GS.Mounts.WebUI", "wwwroot", name);
}
