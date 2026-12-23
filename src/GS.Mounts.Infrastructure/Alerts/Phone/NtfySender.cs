// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Text;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Alerts.Phone;

/// <summary>Publishes to an ntfy topic.</summary>
public sealed class NtfySender(
    HttpClient http, Func<PhoneAlertSettings> settings, ISecretStore secrets, TimeProvider? time = null)
    : HttpSender(http, settings, secrets, time)
{
    // Past ntfy's 4,096 bytes a message becomes an attachment.
    private const int MostBytes = 4000;

    /// <inheritdoc />
    public override ChannelSet Channel => ChannelSet.Ntfy;

    /// <inheritdoc />
    public override Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token)
    {
        var channel = Settings.Ntfy;
        if (channel.Topic.Length == 0) return Task.FromResult(Missing("ntfy topic"));
        var who = Uri.TryCreate(channel.Server, UriKind.Absolute, out var server) ? server.Host : "the ntfy server";
        return Post(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{channel.Server.TrimEnd('/')}/{channel.Topic}")
            {
                Content = new StringContent(CutBytes(Text(alert)), Encoding.UTF8, "text/plain")
            };
            // A header holds ASCII only; ntfy reads the encoded form of RFC 2047.
            request.Headers.Add("Title", Ascii(alert.Title)
                ? alert.Title
                : $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(alert.Title))}?=");
            // A test at normal priority is heard as a real message would be.
            var (priority, tag) = alert.Event == PhoneEvent.Test ? ("3", "")
                : alert.Event == PhoneEvent.Cleared ? ("2", "white_check_mark")
                : alert.Group == AlertGroup.ParkDone ? ("2", "white_check_mark")
                : alert.Severity switch
                {
                    AlertSeverity.Critical => ("5", "rotating_light"),
                    AlertSeverity.Error => ("4", "warning"),
                    AlertSeverity.Warning => ("3", "warning"),
                    _ => ("2", "")
                };
            request.Headers.Add("Priority", priority);
            if (tag.Length > 0) request.Headers.Add("Tags", tag);
            if (Secrets.Get(SecretNames.NtfyToken) is { } bearer)
                request.Headers.Add("Authorization", "Bearer " + bearer);
            return request;
        }, who, token);
    }

    private static bool Ascii(string text) => text.All(c => c is >= ' ' and < (char)127);

    private static string CutBytes(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MostBytes) return text;
        var length = Math.Min(text.Length, MostBytes);
        while (Encoding.UTF8.GetByteCount(text.AsSpan(0, length)) > MostBytes - 3) length--;
        return text[..length] + "…";
    }
}
