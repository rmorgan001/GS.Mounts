// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>Why a message goes to the phone.</summary>
public enum PhoneEvent
{
    /// <summary>Something new.</summary>
    Raised,
    /// <summary>Its severity has risen.</summary>
    Worse,
    /// <summary>It is still happening.</summary>
    Repeated,
    /// <summary>A condition is over.</summary>
    Cleared,
    /// <summary>The user is trying a channel.</summary>
    Test
}

/// <summary>A message for the phone, before a channel shapes it.</summary>
/// <param name="Event">Why it is sent.</param>
/// <param name="Group">The group of the alert, or null for a test.</param>
/// <param name="Key">The alert's key.</param>
/// <param name="Severity">Its severity.</param>
/// <param name="Slot">Its mount, or null for the server.</param>
/// <param name="Mount">The mount's name.</param>
/// <param name="Title">The message's title.</param>
/// <param name="Message">What happened.</param>
/// <param name="Details">More of it.</param>
/// <param name="Count">How many times it has happened.</param>
/// <param name="FirstUtc">When first.</param>
/// <param name="LastUtc">When last.</param>
/// <param name="AlertId">The alert it tells of; 0 for none.</param>
public sealed record OutgoingAlert(
    PhoneEvent Event, AlertGroup? Group, string Key, AlertSeverity Severity, int? Slot, string? Mount, string Title,
    string Message, string? Details, int Count, DateTime FirstUtc, DateTime LastUtc, long AlertId);

/// <summary>What became of a send.</summary>
public enum SendOutcome
{
    /// <summary>The service took it.</summary>
    Sent,
    /// <summary>It may be taken later.</summary>
    Retry,
    /// <summary>It will not be taken as it is.</summary>
    Refused,
    /// <summary>No more are taken until later.</summary>
    RateLimited
}

/// <summary>The answer to a send.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Problem">Why not, in words with no secret in them.</param>
/// <param name="Receipt">What cancels a repeating message.</param>
/// <param name="NotBeforeUtc">When sending may go on, after a rate limit.</param>
/// <param name="QuotaLow">Less than a twentieth of the month's messages are left.</param>
public sealed record SendResult(
    SendOutcome Outcome, string? Problem = null, string? Receipt = null, DateTime? NotBeforeUtc = null,
    bool QuotaLow = false);

/// <summary>The last of a channel's sends.</summary>
/// <param name="LastSentUtc">When one last went.</param>
/// <param name="LastFailure">Why the last that did not.</param>
public sealed record PhoneStatus(DateTime? LastSentUtc, string? LastFailure);

/// <summary>One way of reaching the phone.</summary>
public interface IAlertSender
{
    /// <summary>Which channel it is.</summary>
    ChannelSet Channel { get; }

    /// <summary>Sends one message, giving up after ten seconds.</summary>
    Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token);

    /// <summary>Stops a repeating message.</summary>
    Task<SendResult> CancelAsync(string receipt, CancellationToken token) =>
        Task.FromResult(new SendResult(SendOutcome.Sent));
}
