// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>What the user chooses to hear of on the phone.</summary>
public enum AlertGroup
{
    /// <summary>
    /// A limit was reached, or is near with no flip asked for, a park failed, or a stop could not be confirmed. Sent on
    /// every channel until unticked.
    /// </summary>
    LimitHit,
    /// <summary>The mount failed to do what it was told.</summary>
    Faults,
    /// <summary>The connection to the mount.</summary>
    LinkLost,
    /// <summary>A park was completed.</summary>
    ParkDone,
    /// <summary>The supply voltage is low.</summary>
    LowVoltage,
    /// <summary>The server itself.</summary>
    Server
}

/// <summary>Which catalog keys each group holds. A key in none is never sent.</summary>
public static class AlertGroups
{
    /// <summary>Every channel.</summary>
    public const ChannelSet Every = ChannelSet.Ntfy | ChannelSet.Pushover | ChannelSet.Webhook;

    // As the alert catalog writes its patterns: {n} is a number.
    private static readonly (AlertGroup Group, string Pattern)[] Patterns =
    [
        (AlertGroup.LimitHit, "slot{n}.fault.Limit"), (AlertGroup.LimitHit, "slot{n}.fault.Park"),
        (AlertGroup.LimitHit, "slot{n}.stop.unconfirmed"), (AlertGroup.LimitHit, "slot{n}.meridian.flipOverdue"),
        (AlertGroup.Faults, "slot{n}.fault.TimedOut"), (AlertGroup.Faults, "slot{n}.fault.Pulse"),
        (AlertGroup.Faults, "slot{n}.fault.Other"), (AlertGroup.Faults, "slot{n}.motion"),
        (AlertGroup.Faults, "slot{n}.slew"), (AlertGroup.Faults, "slot{n}.park.notsaved"),
        (AlertGroup.Faults, "slot{n}.watchdog.moveaxis"), (AlertGroup.Faults, "slot{n}.watchdog.warn"),
        (AlertGroup.Faults, "slot{n}.watchdog.gone"), (AlertGroup.Faults, "slot{n}.watchdog.failed"),
        (AlertGroup.Faults, "slot{n}.watchdog.exitedtracking"),
        (AlertGroup.LinkLost, "slot{n}.link"), (AlertGroup.LinkLost, "slot{n}.fault.Link"),
        (AlertGroup.LinkLost, "slot{n}.connect"),
        (AlertGroup.ParkDone, "slot{n}.park.done"),
        (AlertGroup.LowVoltage, "slot{n}.voltage"),
        (AlertGroup.Server, "server.emergencyStop"), (AlertGroup.Server, "server.sleep"),
        (AlertGroup.Server, "server.clock")
    ];

    private static readonly (AlertGroup Group, Regex Match)[] Matches =
    [
        .. Patterns.Select(p => (p.Group, new Regex(
            "^" + Regex.Escape(p.Pattern).Replace(@"\{n}", @"\d+") + "$", RegexOptions.CultureInvariant)))
    ];

    /// <summary>The group of a key, or null.</summary>
    public static AlertGroup? Of(string key)
    {
        foreach (var (group, match) in Matches)
            if (match.IsMatch(key))
                return group;
        return null;
    }

    /// <summary>What a group is sent on until the user chooses otherwise.</summary>
    public static IReadOnlyDictionary<AlertGroup, ChannelSet> Defaults { get; } =
        Enum.GetValues<AlertGroup>().ToDictionary(
            g => g, g => g is AlertGroup.ParkDone or AlertGroup.Server ? ChannelSet.None : Every);

    /// <summary>The channels of a group.</summary>
    public static ChannelSet Channels(PhoneAlertSettings settings, AlertGroup group) =>
        settings.Groups.TryGetValue(group, out var chosen) ? chosen
        : Defaults[group];
}
