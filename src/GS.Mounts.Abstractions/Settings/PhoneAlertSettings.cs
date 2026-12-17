// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>The channels a group of alerts is sent on.</summary>
[Flags]
public enum ChannelSet
{
    /// <summary>None.</summary>
    None = 0,
    /// <summary>ntfy.</summary>
    Ntfy = 1,
    /// <summary>Pushover.</summary>
    Pushover = 2,
    /// <summary>The webhook.</summary>
    Webhook = 4
}

/// <summary>The shape of a webhook's body.</summary>
public enum WebhookFormat
{
    /// <summary>GS.Mounts' own JSON.</summary>
    GsMounts,
    /// <summary>Discord's.</summary>
    Discord,
    /// <summary>Slack's, and what reads it.</summary>
    Slack
}

/// <summary>The ntfy channel; its access token is a secret.</summary>
/// <param name="On">Messages are sent.</param>
/// <param name="Server">The server's address.</param>
/// <param name="Topic">The topic published to.</param>
public sealed record NtfyChannel(bool On = false, string Server = "https://ntfy.sh", string Topic = "");

/// <summary>The Pushover channel; its token and key are secrets.</summary>
/// <param name="On">Messages are sent.</param>
/// <param name="Device">One device, or null for all.</param>
/// <param name="Emergency">A Critical alert repeats until acknowledged on the phone.</param>
/// <param name="RetrySeconds">How often an emergency repeats.</param>
/// <param name="ExpireSeconds">When an emergency stops repeating.</param>
public sealed record PushoverChannel(
    bool On = false, string? Device = null, bool Emergency = true, int RetrySeconds = 60, int ExpireSeconds = 1800);

/// <summary>The webhook channel; its address, signing secret and headers' values are secrets.</summary>
public sealed record WebhookChannel
{
    /// <summary>Messages are sent.</summary>
    public bool On { get; init; }

    /// <summary>The body's shape.</summary>
    public WebhookFormat Format { get; init; } = WebhookFormat.GsMounts;

    /// <summary>The names of the extra headers.</summary>
    public IReadOnlyList<string> HeaderNames { get; init; } = [];
}

/// <summary>Alerts sent to the user's phone.</summary>
public sealed record PhoneAlertSettings
{
    /// <summary>The master switch.</summary>
    public bool On { get; init; }

    /// <summary>ntfy.</summary>
    public NtfyChannel Ntfy { get; init; } = new();

    /// <summary>Pushover.</summary>
    public PushoverChannel Pushover { get; init; } = new();

    /// <summary>The webhook.</summary>
    public WebhookChannel Webhook { get; init; } = new();

    /// <summary>The channels of each group; a group not listed has its default.</summary>
    public IReadOnlyDictionary<AlertGroup, ChannelSet> Groups { get; init; } = AlertGroups.Defaults;

    /// <summary>How long after an alert is sent its repeats wait.</summary>
    public int CooldownMinutes { get; init; } = 10;

    /// <summary>A message is sent when a condition that was sent clears.</summary>
    public bool SendCleared { get; init; } = true;

    /// <summary>The channels that are on.</summary>
    public ChannelSet ChannelsOn() =>
        (Ntfy.On ? ChannelSet.Ntfy : 0) | (Pushover.On ? ChannelSet.Pushover : 0)
        | (Webhook.On ? ChannelSet.Webhook : 0);
}

/// <summary>Where a phone alert may be sent.</summary>
public static class PhoneUrl
{
    /// <summary>Null if the address may be used: HTTPS, or HTTP on the local network. The text never holds it.</summary>
    public static string? Problem(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return "The address must begin with https:// or, on the local network, http://";
        return uri.Scheme == "https" || Local(uri)
            ? null
            : "Plain http is allowed only on the local network; use https";
    }

    private static bool Local(Uri uri)
    {
        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
            return !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
               || (b[0] == 169 && b[1] == 254);
    }
}

/// <summary>The names secrets are kept under.</summary>
public static class SecretNames
{
    /// <summary>ntfy's access token.</summary>
    public const string NtfyToken = "ntfy.token";
    /// <summary>Pushover's application token.</summary>
    public const string PushoverApp = "pushover.appToken";
    /// <summary>Pushover's user or group key.</summary>
    public const string PushoverUser = "pushover.userKey";
    /// <summary>The webhook's address, which for Discord and Slack is itself a password.</summary>
    public const string WebhookUrl = "webhook.url";
    /// <summary>What the webhook's body is signed with.</summary>
    public const string WebhookSecret = "webhook.secret";
    /// <summary>The value of one of the webhook's extra headers.</summary>
    public static string Header(string name) => "webhook.header." + name;

    /// <summary>The three digits that let a phone on the network use the hand control pages.</summary>
    public const string AccessPin = "access.pin";
    /// <summary>What the hand control's cookies are signed with; made again when the PIN changes.</summary>
    public const string AccessKey = "access.key";
    /// <summary>The password of the user's own certificate file for the secure pages.</summary>
    public const string CertificatePassword = "tls.certificate.password";
}

/// <summary>Passwords and tokens, kept apart from the settings.</summary>
public interface ISecretStore
{
    /// <summary>A secret, or null.</summary>
    string? Get(string name);

    /// <summary>Keeps a secret; null or empty removes it.</summary>
    void Set(string name, string? value);

    /// <summary>The names that have a secret.</summary>
    IReadOnlyCollection<string> Names { get; }

    /// <summary>Why the saved secrets cannot be read, or null.</summary>
    string? Problem { get; }
}
