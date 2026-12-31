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
namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>How many notices are held.</summary>
public static class AlertLimit
{
    /// <summary>The most held of each colour for each mount, and for the server: red (Error or Critical), amber (Warning) and Info.</summary>
    public const int Each = 99;
}

/// <summary>How serious an alert is (spec section 13.5).</summary>
public enum AlertSeverity
{
    /// <summary>Worth knowing: an advisory, a heads-up, a notification.</summary>
    Info,
    /// <summary>Degraded but working.</summary>
    Warning,
    /// <summary>Something failed.</summary>
    Error,
    /// <summary>A safety stop: a limit, a slew timed out, a pulse not restored, a stop as the process failed.</summary>
    Critical
}

/// <summary>One thing the owner should know of.</summary>
/// <param name="Id">Its number, counting up.</param>
/// <param name="Key">Names the condition: while an alert of a key is unresolved, raising it again counts it.</param>
/// <param name="Severity">How serious it is.</param>
/// <param name="Slot">The mount's slot, or null for the server.</param>
/// <param name="Category">What part of the program it concerns.</param>
/// <param name="Message">Said to the owner.</param>
/// <param name="Details">More, for support.</param>
/// <param name="FirstUtc">When it was first raised.</param>
/// <param name="LastUtc">When it was last raised.</param>
/// <param name="Count">How many times.</param>
/// <param name="Acknowledged">The owner has seen it.</param>
/// <param name="Resolved">The condition has cleared.</param>
/// <param name="ResolvedUtc">When it cleared.</param>
/// <param name="Lasting">A condition, which lasts until it is seen to end; otherwise over as it happens.</param>
/// <param name="Quiet">Makes no message, notification or tray colour: its owner has already seen it.</param>
/// <param name="HealthImpact">How it colours its mount's health, as the catalogue has it.</param>
/// <param name="AcknowledgedUtc">When it was last marked read.</param>
/// <param name="EndUnseen">Resolved only because the server closed: nobody saw it end.</param>
public sealed record Alert(
    long Id, string Key, AlertSeverity Severity, int? Slot, string Category, string Message, string? Details,
    DateTime FirstUtc, DateTime LastUtc, int Count = 1, bool Acknowledged = false, bool Resolved = false,
    DateTime? ResolvedUtc = null, bool Lasting = true, bool Quiet = false,
    HealthImpact HealthImpact = HealthImpact.None, DateTime? AcknowledgedUtc = null, bool EndUnseen = false)
{
    /// <summary>
    /// Read, but it has happened since and colours its mount: still listed as unread, and to be read again, though not
    /// counted.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ColoursAgain =>
        Acknowledged && HealthImpact != HealthImpact.None && LastUtc > AcknowledgedUtc;

    /// <summary>A condition, or an event.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AlertKind Kind => Lasting ? AlertKind.Condition : AlertKind.Event;

    /// <summary>Neither seen nor cleared.</summary>
    public bool Open => !Acknowledged && !Resolved;

    /// <summary>Not yet marked read: what the menu and the badge count.</summary>
    public bool Unread => !Acknowledged;

    /// <summary>Nothing more will come of it.</summary>
    public bool Over => Resolved || !Lasting;

    /// <summary>
    /// Something wrong now, which menu dots and the tray's picture show: a condition not yet ended, or an error that
    /// has happened. A warning that is over as it happens is only to be read.
    /// </summary>
    public bool Problem =>
        Open && !Quiet && Severity >= (Lasting ? AlertSeverity.Warning : AlertSeverity.Error);
}

/// <summary>What the owner has chosen about alerts, as the pages need it.</summary>
/// <param name="ToastWarnings">Warnings show as messages in the corner.</param>
/// <param name="OnMountPage">What shows on the pages of the mount in a slot, or null for everything.</param>
/// <param name="MarkReadOnClose">A notice closed on a page is marked read, or null for yes, as it starts.</param>
/// <param name="CloseAfterSeconds">
/// The seconds after which a message of a level goes by itself, 0 for never; null for the usual.
/// </param>
public sealed record AlertPreferences(
    Func<bool> ToastWarnings, Func<int, Settings.PageNoticeSettings>? OnMountPage = null,
    Func<bool>? MarkReadOnClose = null, Func<AlertSeverity, int>? CloseAfterSeconds = null)
{
    /// <summary>
    /// The seconds after which a message goes by itself, on every page alike, 0 for never. Asked each time, as it is
    /// changed on the settings page.
    /// </summary>
    /// <param name="severity">The message's level: information for one that something was done.</param>
    public int ClosingSeconds(AlertSeverity severity) =>
        CloseAfterSeconds?.Invoke(severity) ?? new Settings.ServerSettings().ClosesAfter(severity);

    /// <summary>
    /// Closing a notice on a page marks it read. Asked each time, as it is changed on the settings page.
    /// </summary>
    public bool ClosingReads => MarkReadOnClose?.Invoke() != false;
}

/// <summary>The alerts of this run.</summary>
public interface IAlertService
{
    /// <summary>
    /// Raises a condition. If an alert of the key is unresolved it is brought up to date and counted; otherwise a
    /// new one is made, and logged at its level.
    /// </summary>
    Alert Raise(string key, AlertSeverity severity, int? slot, string category, string message, string? details = null,
        bool lasting = true);

    /// <summary>
    /// Holds something that has happened and is over, without logging it. Counted like <see cref="Raise"/>. Information
    /// is always quiet.
    /// </summary>
    Alert Note(string key, AlertSeverity severity, int? slot, string category, string message, bool quiet = false);

    /// <summary>An action on a page was refused or failed. Never throws.</summary>
    void Failed(int? slot, string message);

    /// <summary>
    /// The user of a page has closed its message of something told with <see cref="Failed"/>: the notice that tells of
    /// it is marked read. That is the page's own report, or the alert or log line that said the same in its place; and
    /// an alert in just the words of the message, as a mount's fault is shown in its alert's words. A page of a mount
    /// marks that mount's and the server's; with no slot, every mount's. Words no notice tells of mark nothing. Never
    /// throws.
    /// </summary>
    void FailureRead(int? slot, string message);

    /// <summary>
    /// The level of the notice that tells of something a page told with <see cref="Failed"/>, matched as
    /// <see cref="FailureRead"/> matches it, so that the page can draw its message in the same colour. The worst, where
    /// more than one tells of it; null for words no notice tells of. Never throws.
    /// </summary>
    AlertSeverity? LevelOf(int? slot, string message);

    /// <summary>The condition has cleared: its alert stops counting and stays in the history.</summary>
    void Resolve(string key);

    /// <summary>The owner has seen an alert.</summary>
    void Acknowledge(long id);

    /// <summary>
    /// The owner has seen every alert, or every one of a slot (0 is the server): with <paramref name="which"/>, only
    /// those it takes.
    /// </summary>
    void AcknowledgeAll(int? slot = null, Func<Alert, bool>? which = null);

    /// <summary>Removes those that are read and over: every one's, or those of one slot (0 is the server).</summary>
    void ClearRead(int? slot = null);

    /// <summary>Saves them now, for when the process may not live to do it later.</summary>
    void Save();

    /// <summary>The highest number brought from an earlier run, or 0.</summary>
    long LastSaved { get; }

    /// <summary>The alerts, newest first.</summary>
    IReadOnlyList<Alert> All();

    /// <summary>Something changed. Raised at most four times a second, and the last change is never left untold.</summary>
    event EventHandler? Changed;
}
