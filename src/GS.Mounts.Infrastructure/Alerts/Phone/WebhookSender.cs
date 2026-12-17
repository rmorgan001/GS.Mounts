// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Alerts.Phone;

/// <summary>Posts JSON to an address of the user's: GS.Mounts' own shape, Discord's or Slack's.</summary>
public sealed class WebhookSender(
    HttpClient http, Func<PhoneAlertSettings> settings, ISecretStore secrets, TimeProvider? time = null)
    : HttpSender(http, settings, secrets, time)
{
    /// <inheritdoc />
    public override ChannelSet Channel => ChannelSet.Webhook;

    /// <inheritdoc />
    public override Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token)
    {
        if (Secrets.Get(SecretNames.WebhookUrl) is not { } url) return Task.FromResult(Missing("webhook address"));
        if (PhoneUrl.Problem(url) is { } problem) return Task.FromResult(new SendResult(SendOutcome.Refused, problem));
        var channel = Settings.Webhook;
        var headers = new List<(string Name, string Value)>();
        foreach (var name in channel.HeaderNames)
        {
            if (Secrets.Get(SecretNames.Header(name)) is not { } value)
                return Task.FromResult(Missing($"value of the header {name}"));
            headers.Add((name, value));
        }
        var body = JsonSerializer.SerializeToUtf8Bytes(Body(channel.Format, alert));
        return Post(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            if (Secrets.Get(SecretNames.WebhookSecret) is { } key)
                request.Headers.Add("X-GSMounts-Signature", "sha256=" + Convert.ToHexStringLower(
                    HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body)));
            foreach (var (name, value) in headers) request.Headers.Add(name, value);
            return request;
        }, "the webhook", token);
    }

    private static object Body(WebhookFormat format, OutgoingAlert alert)
    {
        var said = $"{alert.Title}\n{alert.Message}";
        return format switch
        {
            // Discord takes 2,000 characters.
            WebhookFormat.Discord => new { content = Cut(said, 2000) },
            WebhookFormat.Slack => new { text = said },
            _ => new
            {
                version = 1,
                @event = alert.Event == PhoneEvent.Test ? "raised" : alert.Event.ToString().ToLowerInvariant(),
                group = alert.Group?.ToString(), key = alert.Key, severity = alert.Severity.ToString(),
                slot = alert.Slot, mount = alert.Mount, title = alert.Title, message = alert.Message,
                details = alert.Details, count = alert.Count, firstUtc = Time(alert.FirstUtc),
                lastUtc = Time(alert.LastUtc), server = Environment.MachineName
            }
        };
    }

    private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
