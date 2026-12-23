// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Globalization;
using System.Text.Json;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Alerts.Phone;

/// <summary>Sends through Pushover, whose emergency priority repeats until it is acknowledged.</summary>
public sealed class PushoverSender(
    HttpClient http, Func<PhoneAlertSettings> settings, ISecretStore secrets, TimeProvider? time = null)
    : HttpSender(http, settings, secrets, time)
{
    private const string Api = "https://api.pushover.net/1/";
    private const string Who = "Pushover";

    /// <inheritdoc />
    public override ChannelSet Channel => ChannelSet.Pushover;

    /// <inheritdoc />
    public override Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token)
    {
        if (Secrets.Get(SecretNames.PushoverApp) is not { } app)
            return Task.FromResult(Missing("Pushover application token"));
        if (Secrets.Get(SecretNames.PushoverUser) is not { } user)
            return Task.FromResult(Missing("Pushover user key"));
        var channel = Settings.Pushover;
        var priority = alert.Event == PhoneEvent.Cleared ? -1 : alert.Severity switch
        {
            AlertSeverity.Critical => channel.Emergency && alert.Event != PhoneEvent.Test ? 2 : 1,
            AlertSeverity.Error => 1,
            AlertSeverity.Warning => 0,
            _ => -1
        };
        // A test goes at normal priority.
        if (alert.Event == PhoneEvent.Test) priority = 0;
        var form = new Dictionary<string, string>
        {
            ["token"] = app, ["user"] = user, ["title"] = Cut(alert.Title, 250), ["message"] = Cut(Text(alert), 1024),
            ["priority"] = Number(priority),
            ["timestamp"] = new DateTimeOffset(DateTime.SpecifyKind(alert.LastUtc, DateTimeKind.Utc))
                .ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
        };
        if (priority == 2)
            (form["retry"], form["expire"]) = (Number(channel.RetrySeconds), Number(channel.ExpireSeconds));
        if (!string.IsNullOrWhiteSpace(channel.Device)) form["device"] = channel.Device.Trim();
        return Post(() => Request("messages.json", form), Who, token, Read,
            async (answer, limit) => Said(await answer.Content.ReadAsStringAsync(limit).ConfigureAwait(false),
                app, user));
    }

    /// <inheritdoc />
    public override Task<SendResult> CancelAsync(string receipt, CancellationToken token) =>
        Secrets.Get(SecretNames.PushoverApp) is { } app
            ? Post(() => Request($"receipts/{Uri.EscapeDataString(receipt)}/cancel.json",
                new Dictionary<string, string> { ["token"] = app }), Who, token)
            : Task.FromResult(new SendResult(SendOutcome.Refused, "The Pushover application token is missing"));

    private static HttpRequestMessage Request(string path, Dictionary<string, string> form) =>
        new(HttpMethod.Post, Api + path) { Content = new FormUrlEncodedContent(form) };

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static async Task<SendResult> Read(HttpResponseMessage answer, CancellationToken token)
    {
        string? receipt = null;
        try
        {
            using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            if (body.RootElement.TryGetProperty("receipt", out var value)) receipt = value.GetString();
        }
        catch (JsonException)
        {
            // Taken, whatever it said.
        }
        int? Header(string name) => answer.Headers.TryGetValues(name, out var values)
                                    && int.TryParse(values.First(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                                        out var n)
            ? n
            : null;
        var low = Header("X-Limit-App-Limit") is { } most && Header("X-Limit-App-Remaining") is { } left
                  && left < most / 20;
        return new(SendOutcome.Sent, Receipt: receipt, QuotaLow: low);
    }

    // Pushover's own words, with nothing secret that they may repeat.
    private static string? Said(string body, params string[] secret)
    {
        try
        {
            using var read = JsonDocument.Parse(body);
            if (!read.RootElement.TryGetProperty("errors", out var errors)) return null;
            var said = string.Join("; ", errors.EnumerateArray().Select(e => e.GetString()));
            foreach (var value in secret) said = said.Replace(value, "…", StringComparison.Ordinal);
            return said.Length == 0 ? null : Cut(said, 200);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
