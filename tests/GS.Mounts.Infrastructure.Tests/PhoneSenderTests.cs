// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts.Phone;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What each phone channel sends (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneSenderTests
{
    private static readonly DateTime When = new(2026, 12, 17, 7, 14, 2, DateTimeKind.Utc);

    private sealed class Stub : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string Body = "";
        public Func<HttpResponseMessage> Answer = () => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":1}""")
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Request = request;
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
            return Answer();
        }

        public string Header(string name) =>
            Request!.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";

        public Dictionary<string, string> Form => Body.Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
    }

    private readonly Stub _http = new();
    private readonly DpapiSecretStore _secrets = new(null);
    private PhoneAlertSettings _settings = new()
    {
        Ntfy = new NtfyChannel(true, "https://ntfy.sh", "obs"),
        Pushover = new PushoverChannel(true, RetrySeconds: 90, ExpireSeconds: 600),
        Webhook = new WebhookChannel { On = true }
    };

    public PhoneSenderTests()
    {
        _secrets.Set(SecretNames.PushoverApp, "app-token-123");
        _secrets.Set(SecretNames.PushoverUser, "user-key-456");
        _secrets.Set(SecretNames.WebhookUrl, "https://discord.test/api/webhooks/1/SECRETPART");
    }

    private NtfySender Ntfy => new(new HttpClient(_http), () => _settings, _secrets);
    private PushoverSender Pushover => new(new HttpClient(_http), () => _settings, _secrets);
    private WebhookSender Webhook => new(new HttpClient(_http), () => _settings, _secrets);

    private static OutgoingAlert Alert(
        AlertSeverity severity = AlertSeverity.Critical, PhoneEvent what = PhoneEvent.Raised,
        string title = "GS Mount 1 · Limit hit", string message = "Horizon limit: both axes stopped",
        string? details = null, AlertGroup? group = AlertGroup.LimitHit) =>
        new(what, group, "slot1.fault.Limit", severity, 1, "GS Mount 1", title, message, details, 1, When, When, 7);

    private static string Decoded(string header) => header.StartsWith("=?UTF-8?B?", StringComparison.Ordinal)
        ? Encoding.UTF8.GetString(Convert.FromBase64String(header[10..^2]))
        : header;

    [Fact]
    public async Task Ntfy_request_has_url_title_priority_tags_and_bearer()
    {
        _secrets.Set(SecretNames.NtfyToken, "tk_abc");

        (await Ntfy.SendAsync(Alert(), default)).Outcome.ShouldBe(SendOutcome.Sent);

        _http.Request!.RequestUri!.AbsoluteUri.ShouldBe("https://ntfy.sh/obs");
        Decoded(_http.Header("Title")).ShouldBe("GS Mount 1 · Limit hit");
        _http.Header("Priority").ShouldBe("5");
        _http.Header("Tags").ShouldBe("rotating_light");
        _http.Header("Authorization").ShouldBe("Bearer tk_abc");
        _http.Body.ShouldBe("Horizon limit: both axes stopped");

        await Ntfy.SendAsync(Alert(AlertSeverity.Critical, PhoneEvent.Cleared), default);
        _http.Header("Priority").ShouldBe("2");
        _http.Header("Tags").ShouldBe("white_check_mark");
        await Ntfy.SendAsync(Alert(AlertSeverity.Error), default);
        (_http.Header("Priority"), _http.Header("Tags")).ShouldBe(("4", "warning"));
    }

    [Fact]
    public async Task Ntfy_body_is_cut_under_4096_bytes()
    {
        await Ntfy.SendAsync(Alert(details: new string('é', 5000)), default);

        Encoding.UTF8.GetByteCount(_http.Body).ShouldBeLessThan(4096);
        _http.Body.ShouldStartWith("Horizon limit");
    }

    [Fact]
    public async Task Pushover_critical_is_priority_2_with_retry_and_expire()
    {
        _http.Answer = () => new(HttpStatusCode.OK) { Content = new StringContent("""{"status":1,"receipt":"r1"}""") };

        var result = await Pushover.SendAsync(Alert(), default);

        result.Receipt.ShouldBe("r1");
        _http.Request!.RequestUri!.AbsoluteUri.ShouldBe("https://api.pushover.net/1/messages.json");
        var form = _http.Form;
        (form["token"], form["user"]).ShouldBe(("app-token-123", "user-key-456"));
        (form["priority"], form["retry"], form["expire"]).ShouldBe(("2", "90", "600"));
        form["title"].ShouldBe("GS Mount 1 · Limit hit");
        form["timestamp"].ShouldBe(new DateTimeOffset(When).ToUnixTimeSeconds().ToString());
    }

    [Theory]
    [InlineData(AlertSeverity.Error, PhoneEvent.Raised, true, "1")]
    [InlineData(AlertSeverity.Warning, PhoneEvent.Raised, true, "0")]
    [InlineData(AlertSeverity.Info, PhoneEvent.Raised, true, "-1")]
    [InlineData(AlertSeverity.Critical, PhoneEvent.Cleared, true, "-1")]
    [InlineData(AlertSeverity.Critical, PhoneEvent.Raised, false, "1")]
    public async Task Pushover_priorities_follow_severity(
        AlertSeverity severity, PhoneEvent what, bool emergency, string priority)
    {
        _settings = _settings with { Pushover = _settings.Pushover with { Emergency = emergency } };

        await Pushover.SendAsync(Alert(severity, what), default);

        _http.Form["priority"].ShouldBe(priority);
        _http.Form.ContainsKey("retry").ShouldBeFalse();
    }

    [Fact]
    public async Task Pushover_cuts_title_to_250_and_message_to_1024()
    {
        await Pushover.SendAsync(Alert(title: new string('t', 400), details: new string('d', 3000)), default);

        _http.Form["title"].Length.ShouldBe(250);
        _http.Form["message"].Length.ShouldBe(1024);
    }

    [Fact]
    public async Task Pushover_cancel_posts_the_receipt()
    {
        await Pushover.CancelAsync("r1", default);

        _http.Request!.RequestUri!.AbsoluteUri.ShouldBe("https://api.pushover.net/1/receipts/r1/cancel.json");
        _http.Form["token"].ShouldBe("app-token-123");
    }

    [Theory]
    [InlineData("499", true)]
    [InlineData("500", false)]
    public async Task Pushover_quota_below_5_percent_is_flagged(string remaining, bool low)
    {
        _http.Answer = () =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"status":1}""") };
            answer.Headers.Add("X-Limit-App-Limit", "10000");
            answer.Headers.Add("X-Limit-App-Remaining", remaining);
            return answer;
        };

        (await Pushover.SendAsync(Alert(), default)).QuotaLow.ShouldBe(low);
    }

    [Theory]
    [InlineData(PhoneEvent.Raised, "raised")]
    [InlineData(PhoneEvent.Worse, "worse")]
    [InlineData(PhoneEvent.Repeated, "repeated")]
    [InlineData(PhoneEvent.Cleared, "cleared")]
    public async Task Webhook_body_has_the_shape_of_the_spec(PhoneEvent what, string name)
    {
        await Webhook.SendAsync(Alert(what: what, details: "more"), default);

        var body = JsonDocument.Parse(_http.Body).RootElement;
        body.EnumerateObject().Select(p => p.Name).ShouldBe(
            ["version", "event", "group", "key", "severity", "slot", "mount", "title", "message", "details", "count",
                "firstUtc", "lastUtc", "server"]);
        body.GetProperty("version").GetInt32().ShouldBe(1);
        body.GetProperty("event").GetString().ShouldBe(name);
        body.GetProperty("group").GetString().ShouldBe("LimitHit");
        body.GetProperty("severity").GetString().ShouldBe("Critical");
        body.GetProperty("firstUtc").GetString().ShouldBe("2026-12-17T07:14:02Z");
        body.GetProperty("server").GetString().ShouldBe(Environment.MachineName);
    }

    [Fact]
    public async Task Webhook_signature_verifies()
    {
        _secrets.Set(SecretNames.WebhookSecret, "s3cret");

        await Webhook.SendAsync(Alert(), default);

        var expected = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes("s3cret"), Encoding.UTF8.GetBytes(_http.Body)));
        _http.Header("X-GSMounts-Signature").ShouldBe("sha256=" + expected);
    }

    [Theory]
    [InlineData(WebhookFormat.Discord, "content")]
    [InlineData(WebhookFormat.Slack, "text")]
    public async Task Discord_sends_content_and_Slack_sends_text(WebhookFormat format, string field)
    {
        _settings = _settings with { Webhook = _settings.Webhook with { Format = format } };

        await Webhook.SendAsync(Alert(), default);

        var body = JsonDocument.Parse(_http.Body).RootElement;
        body.EnumerateObject().ShouldHaveSingleItem().Name.ShouldBe(field);
        body.GetProperty(field).GetString().ShouldBe("GS Mount 1 · Limit hit\nHorizon limit: both axes stopped");
    }

    [Fact]
    public async Task Extra_headers_are_sent()
    {
        _settings = _settings with { Webhook = _settings.Webhook with { HeaderNames = ["X-Api-Key"] } };
        (await Webhook.SendAsync(Alert(), default)).Outcome.ShouldBe(SendOutcome.Refused, "its value is missing");
        _secrets.Set(SecretNames.Header("X-Api-Key"), "k1");

        await Webhook.SendAsync(Alert(), default);

        _http.Header("X-Api-Key").ShouldBe("k1");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, SendOutcome.Retry)]
    [InlineData(HttpStatusCode.RequestTimeout, SendOutcome.Retry)]
    [InlineData(HttpStatusCode.BadRequest, SendOutcome.Refused)]
    [InlineData(HttpStatusCode.TooManyRequests, SendOutcome.RateLimited)]
    public async Task Status_codes_map_to_outcomes(HttpStatusCode status, SendOutcome outcome)
    {
        _http.Answer = () => new(status);

        var result = await Pushover.SendAsync(Alert(), default);

        result.Outcome.ShouldBe(outcome);
        result.Problem.ShouldNotBeNullOrEmpty();
        (result.NotBeforeUtc is not null).ShouldBe(outcome == SendOutcome.RateLimited);
    }

    [Fact]
    public async Task A_missing_secret_is_refused_and_named()
    {
        _secrets.Set(SecretNames.PushoverUser, null);

        var result = await Pushover.SendAsync(Alert(), default);

        result.Outcome.ShouldBe(SendOutcome.Refused);
        result.Problem!.ShouldContain("user key");
        _http.Request.ShouldBeNull();
    }

    [Fact]
    public async Task No_problem_text_holds_a_secret()
    {
        _http.Answer = () => new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"errors":["user-key-456 is invalid for app-token-123"]}""")
        };
        (await Pushover.SendAsync(Alert(), default)).Problem!.ShouldNotContain("user-key-456");

        _http.Answer = () => throw new HttpRequestException("could not reach https://discord.test/api/webhooks/1/SECRETPART");
        var failed = await Webhook.SendAsync(Alert(), default);

        failed.Outcome.ShouldBe(SendOutcome.Retry);
        failed.Problem!.ShouldNotContain("SECRETPART");
    }
}
