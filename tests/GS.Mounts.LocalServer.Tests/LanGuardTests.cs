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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a phone on the network may reach, and what it must show first.</summary>
public sealed class LanGuardTests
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

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 21, 0, 0, TimeSpan.Zero));
    private readonly AccessPin _pin;
    private bool _lan = true;
    private readonly HashSet<int> _phones = [1, 2, 3, 4, 5, 6];

    public LanGuardTests()
    {
        _pin = new AccessPin(new Secrets(), _time);
        _pin.Set("123");
    }

    private (HttpContext Context, bool Reached) Run(
        string path, string address = "192.168.1.20", string method = "GET", string? cookie = null, string? pin = null,
        bool https = false, int? httpsPort = null, string host = "192.168.1.20:5050", string? query = null,
        string? origin = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Request.Path = path;
        context.Request.Method = method;
        context.Request.IsHttps = https;
        context.Request.Host = new HostString(host);
        if (query is not null) context.Request.QueryString = new QueryString(query);
        if (origin is not null) context.Request.Headers.Origin = origin;
        context.Response.Body = new MemoryStream();
        if (cookie is not null) context.Request.Headers.Cookie = $"{AccessPin.CookieName}={cookie}";
        if (pin is not null)
        {
            var body = Encoding.UTF8.GetBytes("pin=" + pin);
            context.Request.ContentType = "application/x-www-form-urlencoded";
            context.Request.Body = new MemoryStream(body);
            context.Request.ContentLength = body.Length;
        }
        var reached = false;
        new LanGuard(_pin, () => _lan, _phones.Contains, () => httpsPort).Check(context, () =>
        {
            reached = true;
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        return (context, reached);
    }

    private static string Body(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void This_computer_is_never_asked_for_a_PIN(string address)
    {
        foreach (var path in new[] { "/", "/hc", "/hc/2", "/_blazor", "/settings" })
            Run(path, address).Reached.ShouldBeTrue(path);
    }

    [Fact]
    public void An_address_that_is_this_computer_mapped_into_IPv6_is_this_computer()
    {
        Run("/", "::ffff:127.0.0.1").Reached.ShouldBeTrue();
    }

    [Theory]
    [InlineData("/hc")]
    [InlineData("/hc/1")]
    [InlineData("/hc/")]
    public void A_phone_without_the_cookie_is_shown_the_PIN_keypad_not_the_page(string path)
    {
        var (context, reached) = Run(path);

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(200);
        context.Response.ContentType.ShouldStartWith("text/html");
        Body(context).ShouldContain("/hc/pin");
    }

    [Theory]
    [InlineData("/_blazor")]
    [InlineData("/_blazor/negotiate")]
    public void A_phone_without_the_cookie_gets_no_circuit(string path)
    {
        var (context, reached) = Run(path, method: "POST");

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(401);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/settings")]
    [InlineData("/slot/1")]
    [InlineData("/hcx")]
    [InlineData("/hc/../settings")]
    public void A_phone_with_the_cookie_still_reaches_only_the_hand_control(string path)
    {
        var (context, reached) = Run(path, cookie: _pin.Cookie());

        reached.ShouldBeFalse(path);
        context.Response.StatusCode.ShouldBe(404);
    }

    [Theory]
    [InlineData("/hc")]
    [InlineData("/hc/3")]
    [InlineData("/_blazor")]
    [InlineData("/_blazor/negotiate")]
    [InlineData("/_framework/blazor.web.js")]
    public void A_phone_with_the_cookie_reaches_the_hand_control_and_its_circuit(string path)
    {
        Run(path, cookie: _pin.Cookie()).Reached.ShouldBeTrue(path);
    }

    [Fact]
    public void A_mount_that_is_off_for_phones_is_not_there_even_with_the_cookie()
    {
        _phones.Remove(2);

        var (off, reachedOff) = Run("/hc/2", cookie: _pin.Cookie());
        var (on, reachedOn) = Run("/hc/1", cookie: _pin.Cookie());

        reachedOff.ShouldBeFalse();
        off.Response.StatusCode.ShouldBe(404);
        reachedOn.ShouldBeTrue();
        // This computer is not asked.
        Run("/hc/2", "127.0.0.1").Reached.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_that_is_off_is_not_told_apart_from_one_that_is_on_to_a_phone_without_the_cookie()
    {
        _phones.Remove(2);

        Body(Run("/hc/2").Context).ShouldBe(Body(Run("/hc/1").Context));
    }

    [Fact]
    public void A_mounts_actions_page_is_there_for_a_phone_while_the_mount_is_on_and_not_when_it_is_off()
    {
        Run("/hc/1/actions", cookie: _pin.Cookie()).Reached.ShouldBeTrue();
        Run("/hc/1/settings", cookie: _pin.Cookie()).Reached.ShouldBeTrue();
        Run("/hc/1/gauges", cookie: _pin.Cookie()).Reached.ShouldBeTrue();

        _phones.Remove(1);

        var (context, reached) = Run("/hc/1/actions", cookie: _pin.Cookie());
        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(404);
    }

    [Theory]
    [InlineData("/hc/0")]
    [InlineData("/hc/7")]
    [InlineData("/hc/abc")]
    [InlineData("/hc/1/extra")]
    [InlineData("/hc/1/actionsx")]
    [InlineData("/hc/1/gaugesx")]
    [InlineData("/hc/1/settingsx")]
    [InlineData("/hc/1/actions/settings")]
    [InlineData("/hc/1/settings/actions")]
    [InlineData("/hc/12/actions")]
    [InlineData("/hc//actions")]
    [InlineData("/hc/-1")]
    public void A_mount_number_that_is_not_one_is_not_there_for_a_phone(string path)
    {
        var (context, reached) = Run(path, cookie: _pin.Cookie());

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(404);
    }

    [Fact]
    public void The_pages_scripts_and_styles_need_no_PIN_because_they_hold_nothing()
    {
        Run("/_framework/blazor.web.js").Reached.ShouldBeTrue();
        Run("/_content/GS.Mounts.WebUI/app.css").Reached.ShouldBeTrue();
        Run("/_content/GS.Mounts.WebUI/handcontrol.js").Reached.ShouldBeTrue();
        Run("/_content/GS.Mounts.WebUI/fonts/barlow-400-latin.woff2").Reached.ShouldBeTrue();
        // Where they are kept says what they are, not how a name ends (HandControlGuardTests walks every route).
        Run("/css/site.css").Reached.ShouldBeFalse();
        Run("/hc.js").Reached.ShouldBeFalse();
    }

    [Fact]
    public void A_cookie_of_another_PIN_is_the_same_as_none()
    {
        var old = _pin.Cookie();
        _pin.Set("456");

        Run("/hc", cookie: old).Reached.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_is_served_to_the_network_while_it_is_off()
    {
        _lan = false;

        var (context, reached) = Run("/hc", cookie: _pin.Cookie());

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(403);
    }

    [Fact]
    public void The_right_PIN_is_answered_with_a_cookie_that_script_cannot_read()
    {
        var (context, reached) = Run("/hc/pin", method: "POST", pin: "123");

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(204);
        var set = context.Response.Headers.SetCookie.ToString();
        set.ShouldContain(AccessPin.CookieName + "=");
        set.ShouldContain("httponly", Case.Insensitive);
        set.ShouldContain("samesite=strict", Case.Insensitive);
        set.ShouldContain("max-age=2592000");
        set.ShouldNotContain("secure", Case.Insensitive);
    }

    [Fact]
    public void The_cookie_is_secure_when_the_page_is_over_HTTPS()
    {
        var (context, _) = Run("/hc/pin", method: "POST", pin: "123", https: true);

        context.Response.Headers.SetCookie.ToString().ShouldContain("secure", Case.Insensitive);
    }

    [Fact]
    public void The_cookie_it_gives_is_the_one_it_accepts()
    {
        var (context, _) = Run("/hc/pin", method: "POST", pin: "123");
        var value = context.Response.Headers.SetCookie.ToString().Split('=', 2)[1].Split(';')[0];

        Run("/hc", cookie: value).Reached.ShouldBeTrue();
    }

    [Fact]
    public void A_wrong_PIN_is_refused_and_five_shut_the_address_out()
    {
        for (var i = 0; i < 4; i++) Run("/hc/pin", method: "POST", pin: "000").Context.Response.StatusCode.ShouldBe(401);

        Run("/hc/pin", method: "POST", pin: "000").Context.Response.StatusCode.ShouldBe(429);
        var (context, _) = Run("/hc/pin", method: "POST", pin: "123");
        context.Response.StatusCode.ShouldBe(429);
        context.Response.Headers.SetCookie.ToString().ShouldBeEmpty();
        Run("/hc/pin", "192.168.1.21", "POST", pin: "123").Context.Response.StatusCode.ShouldBe(204);
    }

    // A page of another site that has given its own name this server's address (DNS rebinding) posts from a page
    // whose origin is the very name it asks for, so the origin tells nothing: the name does.
    [Theory]
    [InlineData("192.168.1.77")]
    [InlineData("127.0.0.1")]
    public void A_PIN_posted_under_a_name_that_is_not_this_computers_is_not_taken_and_is_counted_against_nobody(string address)
    {
        const string Name = "evil.example:5050", Page = "http://evil.example:5050";

        // More guesses than shut an address out, and then the right PIN: none of them is looked at.
        for (var i = 0; i < AccessPin.Attempts + 1; i++)
            Run("/hc/pin", address, "POST", pin: "000", host: Name, origin: Page).Context.Response.StatusCode.ShouldBe(403);
        var (right, _) = Run("/hc/pin", address, "POST", pin: "123", host: Name, origin: Page);

        right.Response.StatusCode.ShouldBe(403);
        right.Response.Headers.SetCookie.ToString().ShouldBeEmpty();
        _pin.LockedOut.ShouldBeEmpty();
        // The device the page was open on is not shut out: at the server's own address its PIN is taken.
        if (address != "127.0.0.1")
            Run("/hc/pin", address, "POST", pin: "123", origin: "http://192.168.1.20:5050").Context.Response.StatusCode.ShouldBe(204);
    }

    [Fact]
    public void A_PIN_posted_under_another_name_by_no_page_at_all_is_not_taken_either()
    {
        for (var i = 0; i < AccessPin.Attempts + 1; i++)
            Run("/hc/pin", method: "POST", pin: "000", host: "evil.example:5050").Context.Response.StatusCode.ShouldBe(403);

        _pin.LockedOut.ShouldBeEmpty();
    }

    // The ways a phone is given the address: the number in the link and the QR code, and the computer's own names.
    [Theory]
    [InlineData("192.168.1.20", false)]
    [InlineData("192.168.1.20", true)]
    [InlineData("{computer}", false)]
    [InlineData("{computer}", true)]
    [InlineData("{computer}.local", false)]
    [InlineData("{computer}.local", true)]
    [InlineData("{computer}.local.", false)]
    [InlineData("{host}", false)]
    [InlineData("{host}.local", true)]
    public void A_PIN_posted_under_the_address_or_a_name_of_this_computer_is_taken_over_plain_and_secure_pages(
        string name, bool https)
    {
        name = name.Replace("{computer}", Environment.MachineName.ToLowerInvariant()).Replace("{host}", Dns.GetHostName());
        var host = $"{name}:{(https ? 5443 : 5050)}";

        var (context, _) = Run("/hc/pin", "192.168.1.77", "POST", pin: "123", https: https, httpsPort: 5443, host: host,
            origin: $"{(https ? "https" : "http")}://{host}");

        context.Response.StatusCode.ShouldBe(204, host);
        context.Response.Headers.SetCookie.ToString().ShouldContain(AccessPin.CookieName + "=");
    }

    [Fact]
    public void The_keypad_tells_a_phone_whose_PIN_was_not_taken_under_the_name_it_used()
    {
        var page = Body(Run("/hc", host: "observatory.lan:5050").Context);

        page.ShouldContain("r.status===403");
    }

    [Fact]
    public void The_PIN_is_taken_only_by_POST_and_only_from_the_network()
    {
        Run("/hc/pin", method: "GET").Context.Response.StatusCode.ShouldBe(404);
        Run("/hc/pin", "127.0.0.1", "POST", pin: "000").Reached.ShouldBeTrue();
    }

    [Fact]
    public void A_PIN_that_is_not_there_or_is_too_long_is_wrong_and_does_not_throw()
    {
        var (context, _) = Run("/hc/pin", method: "POST");
        context.Response.StatusCode.ShouldBe(401);
        Run("/hc/pin", method: "POST", pin: new string('9', 5000)).Context.Response.StatusCode.ShouldBe(401);
    }

    [Fact]
    public void While_no_PIN_is_set_the_network_is_shut_out_of_the_hand_control()
    {
        _pin.Set(null);

        var (context, reached) = Run("/hc", cookie: "1.2");

        reached.ShouldBeFalse();
        Body(context).ShouldContain("PIN");
        Run("/hc/pin", method: "POST", pin: "123").Context.Response.StatusCode.ShouldBe(401);
    }

    [Fact]
    public void The_authority_certificate_is_given_to_a_phone_without_the_PIN_and_only_by_GET()
    {
        var get = Run("/ca.crt");
        var post = Run("/ca.crt", method: "POST");

        get.Reached.ShouldBeTrue();
        post.Reached.ShouldBeFalse();
        post.Context.Response.StatusCode.ShouldBe(404);
    }

    [Theory]
    [InlineData("/ca.crt/extra")]
    [InlineData("/other.crt")]
    [InlineData("/CA.CRT.html")]
    public void No_other_certificate_path_is_there(string path)
    {
        Run(path).Reached.ShouldBeFalse();
    }

    // ---- From plain to secure ---------------------------------------------------------------------------

    [Theory]
    [InlineData("/hc", "https://192.168.1.20:5443/hc")]
    [InlineData("/hc/1", "https://192.168.1.20:5443/hc/1")]
    public void With_the_secure_pages_on_a_phone_that_asks_the_plain_ones_is_sent_to_them(string path, string expected)
    {
        var (context, reached) = Run(path, httpsPort: 5443);

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(307);
        context.Response.Headers.Location.ToString().ShouldBe(expected);
    }

    [Fact]
    public void The_query_goes_with_it()
    {
        var (context, _) = Run("/hc", httpsPort: 5443, query: "?choose");

        context.Response.Headers.Location.ToString().ShouldBe("https://192.168.1.20:5443/hc?choose");
    }

    [Fact]
    public void A_phone_that_asks_by_name_is_sent_to_the_same_name()
    {
        var (context, _) = Run("/hc/1", httpsPort: 5443, host: "observatory-pc.local:5050");

        context.Response.Headers.Location.ToString().ShouldBe("https://observatory-pc.local:5443/hc/1");
    }

    [Fact]
    public void A_phone_that_asks_the_secure_pages_is_not_sent_anywhere()
    {
        var (context, reached) = Run("/hc/1", https: true, httpsPort: 5443, cookie: _pin.Cookie());

        reached.ShouldBeTrue();
        context.Response.StatusCode.ShouldNotBe(307);
    }

    [Theory]
    [InlineData("/ca.crt")]
    [InlineData("/hc.webmanifest")]
    [InlineData("/_content/GS.Mounts.WebUI/handcontrol.js")]
    public void What_a_new_phone_needs_before_it_trusts_the_server_stays_on_the_plain_pages(string path)
    {
        var (context, reached) = Run(path, httpsPort: 5443);

        reached.ShouldBeTrue();
        context.Response.StatusCode.ShouldNotBe(307);
    }

    [Fact]
    public void Without_secure_pages_nothing_is_redirected()
    {
        var (context, _) = Run("/hc/1", cookie: _pin.Cookie());

        context.Response.StatusCode.ShouldNotBe(307);
    }

    [Fact]
    public void This_computer_is_never_sent_to_the_secure_pages()
    {
        var (context, reached) = Run("/hc/1", address: "127.0.0.1", httpsPort: 5443, host: "127.0.0.1:5050");

        reached.ShouldBeTrue();
        context.Response.StatusCode.ShouldNotBe(307);
    }
}
