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

/// <summary>
/// What the review of the hand control of 2026-12-23 found, findings 4 and 6 to 11: the guard and the PIN here, and what
/// the pages do in <see cref="HandControlPageTests"/>, where they are run. The page's script and its styles cannot be run
/// here, so the last tests read them.
/// </summary>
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

    // ---- 4, 6: the script and the styles, which are read and not run ---------------------------------------------

    // Layers of the phone's pages, by the number each is given in the styles.
    private static int Layer(string selector)
    {
        var rule = Web("handcontrol.css").Split('\n').Last(line => line.StartsWith(selector + " {", StringComparison.Ordinal));
        return int.Parse(System.Text.RegularExpressions.Regex.Match(rule, @"z-index:(\d+)").Groups[1].Value);
    }

    [Fact]
    public void The_Stop_over_a_sheet_floats_above_every_sheet_and_question_and_the_offer_of_tracking_off()
    {
        Web("handcontrol.css").ShouldContain(".hc-stop.hc-stop-over { position:fixed;");
        var stop = Layer(".hc-stop.hc-stop-over");

        foreach (var under in new[] { ".hc-sheet", ".hc-sheet.hc-form", ".hc-sheet[role=alertdialog]", ".hc-sheet.hc-ask", ".hc-emergency" })
            stop.ShouldBeGreaterThan(Layer(under), under);
    }

    [Fact]
    public void That_the_server_is_lost_is_told_above_every_sheet_and_under_the_Stop_alone()
    {
        var lost = Layer("#hc-lost");

        foreach (var under in new[] { ".hc-sheet", ".hc-sheet.hc-form", ".hc-sheet[role=alertdialog]", ".hc-sheet.hc-ask", ".hc-emergency", ".hc-mounts-list", ".hc-view-menu" })
            lost.ShouldBeGreaterThan(Layer(under), under);
        lost.ShouldBeLessThan(Layer(".hc-stop.hc-stop-over"));
        // Its words keep clear of the Stop that floats over its corner.
        Web("handcontrol.css").ShouldContain("#hc-lost:has(~ .hc-stop-over) { padding-right:");
    }

    // A phone keeps its own banner while Blazor reconnects, and its ping is only given up after some seconds.
    [Fact]
    public void The_script_acts_at_once_on_Blazor_reporting_the_connection_lost() =>
        Web("handcontrol.js").ShouldContain("addEventListener('components-reconnect-state-changed'");

    [Fact]
    public void The_script_finds_a_lost_server_by_a_ping_that_is_given_up_and_sent_again()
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
        // A page with no pad has its Stop bound by the watch, to act as it is touched.
        var watch = script[script.IndexOf("watch: function (reference)", StringComparison.Ordinal)..];
        watch[..watch.IndexOf("dispose:", StringComparison.Ordinal)].ShouldContain("bindActions(document);");

        var words = Text("GS.Mounts.Localization", "Strings.resx");
        words.ShouldContain("Disconnected. Moves by hand stop; a slew, park or tracking carries on.");
    }

    private static string Text(params string[] path)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine([root, "src", .. path])).Replace("\r\n", "\n");
    }

    private static string Web(string name) => Text("GS.Mounts.WebUI", "wwwroot", name);
}
