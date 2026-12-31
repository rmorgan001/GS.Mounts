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
using System.Text.RegularExpressions;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>How an alert colours its mount's health.</summary>
public enum HealthImpact
{
    /// <summary>Not at all.</summary>
    None,
    /// <summary>Amber.</summary>
    Amber,
    /// <summary>Red.</summary>
    Red
}

/// <summary>Whether an alert lasts or is over as it happens.</summary>
public enum AlertKind
{
    /// <summary>Lasts until it is seen to end.</summary>
    Condition,
    /// <summary>Over as it happens.</summary>
    Event
}

/// <summary>What the program knows of the alerts of one key.</summary>
/// <param name="Pattern">The key; <c>{n}</c> stands for a number and a final <c>*</c> for anything.</param>
/// <param name="Severity">The usual severity.</param>
/// <param name="Kind">Condition or event.</param>
/// <param name="Impact">How it colours the mount.</param>
/// <param name="UntilAcknowledged">An event that colours until it is read or has ended, rather than for a while.</param>
public sealed record AlertDefinition(
    string Pattern, AlertSeverity Severity, AlertKind Kind, HealthImpact Impact, bool UntilAcknowledged = false);

/// <summary>
/// Every alert key, defined once. Alerts for what a health check measures colour nothing, so that no problem counts
/// twice.
/// </summary>
public static class AlertCatalog
{
    private const AlertKind Condition = AlertKind.Condition;
    private const AlertKind Event = AlertKind.Event;
    private const HealthImpact None = HealthImpact.None;
    private const HealthImpact Amber = HealthImpact.Amber;
    private const HealthImpact Red = HealthImpact.Red;

    /// <summary>The definitions.</summary>
    public static IReadOnlyList<AlertDefinition> All { get; } =
    [
        new("slot{n}.fault.Limit", AlertSeverity.Critical, Condition, Red),
        new("slot{n}.fault.Park", AlertSeverity.Critical, Condition, Red),
        new("slot{n}.fault.TimedOut", AlertSeverity.Critical, Condition, Red),
        new("slot{n}.fault.Pulse", AlertSeverity.Critical, Condition, Red),
        new("slot{n}.fault.Other", AlertSeverity.Critical, Condition, Red),
        // The link check colours the fault while the link is down; this colours what it leaves behind, a mount that
        // was stopped and stands until it is tracking again or parked.
        new("slot{n}.fault.Link", AlertSeverity.Error, Condition, Amber),
        // No health check looks at these, so the alert colours the dot itself.
        new("slot{n}.voltage", AlertSeverity.Warning, Condition, Amber),
        new("slot{n}.motion", AlertSeverity.Error, Condition, Amber),
        new("slot{n}.stop.unconfirmed", AlertSeverity.Critical, Condition, Red),
        new("slot{n}.park.notsaved", AlertSeverity.Error, Condition, Amber),
        new("slot{n}.park.forgotten", AlertSeverity.Warning, Event, Amber),
        // The client watchdog (docs/specs/client-watchdog.md).
        new("slot{n}.watchdog.moveaxis", AlertSeverity.Critical, Event, Amber),
        new("slot{n}.watchdog.warn", AlertSeverity.Warning, Condition, Amber),
        new("slot{n}.watchdog.gone", AlertSeverity.Critical, Event, Amber),
        new("slot{n}.watchdog.failed", AlertSeverity.Critical, Event, Red),
        new("slot{n}.watchdog.exited", AlertSeverity.Info, Event, None),
        new("slot{n}.watchdog.exitedtracking", AlertSeverity.Warning, Event, Amber),
        new("slot{n}.slew", AlertSeverity.Error, Event, Amber),
        new("slot{n}.pulse.rejected", AlertSeverity.Warning, Event, Amber),
        new("slot{n}.device.errors", AlertSeverity.Warning, Event, Amber),
        new("slot{n}.site.changed", AlertSeverity.Warning, Event, Amber, UntilAcknowledged: true),
        new("slot{n}.phd", AlertSeverity.Warning, Condition, Amber),
        new("slot{n}.snap{n}", AlertSeverity.Warning, Condition, Amber),
        // Measured by a check of their own.
        new("slot{n}.link", AlertSeverity.Error, Condition, None),
        new("slot{n}.link.degraded", AlertSeverity.Warning, Condition, None),
        // What the fault left behind, a mount that stands, is coloured by the fault itself.
        new("slot{n}.link.recovered", AlertSeverity.Warning, Event, None),
        new("slot{n}.link.errors", AlertSeverity.Warning, Event, None),
        new("slot{n}.connect", AlertSeverity.Error, Condition, None),
        new("slot{n}.stale", AlertSeverity.Warning, Condition, None),
        new("slot{n}.meridian.flipOverdue", AlertSeverity.Warning, Condition, None),
        new("slot{n}.pollrate", AlertSeverity.Warning, Condition, None),
        new("slot{n}.adapter", AlertSeverity.Warning, Condition, None),
        new("slot{n}.site.missing", AlertSeverity.Warning, Condition, None),
        new("slot{n}.site.none", AlertSeverity.Warning, Event, None),
        new("slot{n}.pointingmodel.files", AlertSeverity.Warning, Event, None),
        new("slot{n}.pointingmodel.lost", AlertSeverity.Warning, Event, None),
        new("slot{n}.pec.files", AlertSeverity.Warning, Event, None),
        // Only to be read.
        new("slot{n}.site.hemisphere", AlertSeverity.Warning, Event, None),
        new("slot{n}.site.matched", AlertSeverity.Info, Event, None),
        new("slot{n}.autohome", AlertSeverity.Info, Event, None),
        new("slot{n}.woke", AlertSeverity.Info, Event, None),
        new("slot{n}.park.done", AlertSeverity.Info, Event, None),
        // A phone alert channel that cannot send. Never sent to the phone itself.
        new("server.phone.*", AlertSeverity.Warning, Condition, None),
        new("voice.{n}", AlertSeverity.Warning, Event, None),
        new("page.*", AlertSeverity.Warning, Event, None),
        // Logged errors of what the link check, or a snap port's own alert, already shows.
        new("log.{n}.ReopenFailed.*", AlertSeverity.Error, Event, None),
        new("log.{n}.Log.Snap *", AlertSeverity.Error, Event, None),
        // An error logged of a mount.
        new("log.*", AlertSeverity.Error, Event, Amber),
        // The server's own colour no mount.
        new("server.clock", AlertSeverity.Warning, Condition, None),
        new("server.sleep", AlertSeverity.Warning, Condition, None),
        new("server.woke", AlertSeverity.Info, Event, None),
        new("server.emergencyStop", AlertSeverity.Warning, Event, None),
        new("server.logs", AlertSeverity.Error, Event, None),
        new("server.notices", AlertSeverity.Warning, Event, None),
        new("server.environment", AlertSeverity.Warning, Event, None),
        new("server.throttling", AlertSeverity.Warning, Condition, None),
        new("server.ui", AlertSeverity.Error, Condition, None),
        new("server.tray", AlertSeverity.Warning, Condition, None),
        new("server.supportData", AlertSeverity.Warning, Condition, None),
        new("server.supportData.invalid", AlertSeverity.Error, Condition, None),
        new("server.simulateAll", AlertSeverity.Warning, Condition, None),
        new("server.monitorLog", AlertSeverity.Warning, Condition, None),
        new("server.liveViewFile", AlertSeverity.Warning, Condition, None),
        new("support.snapshot", AlertSeverity.Warning, Condition, None),
        new("settings.file", AlertSeverity.Warning, Condition, None),
        new("sites.file", AlertSeverity.Warning, Condition, None),
        new("settings.load.{n}", AlertSeverity.Warning, Event, None),
        new("sites.load.{n}", AlertSeverity.Warning, Event, None),
        // Lasts until the user has read it, when its own watcher ends it.
        new("settings.version.changed", AlertSeverity.Warning, Condition, None),
        // Made on request, to try how notices show and close: nothing has gone wrong.
        new("test.{n}", AlertSeverity.Error, Event, None)
    ];

    private static readonly (Regex Match, AlertDefinition Definition)[] Matches =
    [
        .. All.Select(d => (new Regex(
            "^" + Regex.Escape(d.Pattern).Replace(@"\{n}", @"\d+").Replace(@"\*", ".*") + "$",
            RegexOptions.Singleline | RegexOptions.CultureInvariant), d))
    ];

    /// <summary>The definition of a key, or null if it has none.</summary>
    public static AlertDefinition? Find(string key) =>
        Matches.FirstOrDefault(m => m.Match.IsMatch(key)).Definition;

    /// <summary>The start of every key of a mount's faults.</summary>
    /// <summary>The key: fault prefix.</summary>
    public static string FaultPrefix(int slot) => $"slot{slot}.fault.";

    /// <summary>The key: fault.</summary>
    public static string Fault(int slot, string kind) => FaultPrefix(slot) + kind;
    /// <summary>The key: slew.</summary>
    public static string Slew(int slot) => $"slot{slot}.slew";
    /// <summary>The key: pulse rejected.</summary>
    public static string PulseRejected(int slot) => $"slot{slot}.pulse.rejected";
    /// <summary>The key: site changed.</summary>
    public static string SiteChanged(int slot) => $"slot{slot}.site.changed";
    /// <summary>The key: a client changed the site to one that is saved, which the mount now uses.</summary>
    public static string SiteMatched(int slot) => $"slot{slot}.site.matched";
    /// <summary>The key: site missing.</summary>
    public static string SiteMissing(int slot) => $"slot{slot}.site.missing";
    /// <summary>The key: the pointing model's files could not be written.</summary>
    public static string PointingModelFiles(int slot) => $"slot{slot}.pointingmodel.files";
    /// <summary>The key: syncs or a change to a pointing model are lost. Nothing but reading it ends it.</summary>
    public static string PointingModelLost(int slot) => $"slot{slot}.pointingmodel.lost";
    /// <summary>The key: PEC curve files that this build cannot use are left as they are.</summary>
    public static string PecFiles(int slot) => $"slot{slot}.pec.files";
    /// <summary>The key: site none.</summary>
    public static string SiteNone(int slot) => $"slot{slot}.site.none";
    /// <summary>The key: site hemisphere.</summary>
    public static string SiteHemisphere(int slot) => $"slot{slot}.site.hemisphere";
    /// <summary>The key: phd.</summary>
    public static string Phd(int slot) => $"slot{slot}.phd";
    /// <summary>The key: snap.</summary>
    public static string Snap(int slot, int port) => $"slot{slot}.snap{port}";
    /// <summary>The key: link.</summary>
    public static string Link(int slot) => $"slot{slot}.link";
    /// <summary>The key: link degraded.</summary>
    public static string LinkDegraded(int slot) => $"slot{slot}.link.degraded";
    /// <summary>The key: the connection is open again after a serial fault, and the mount was stopped.</summary>
    public static string LinkRecovered(int slot) => $"slot{slot}.link.recovered";
    /// <summary>The key: a mount not confirmed at rest.</summary>
    public static string StopUnconfirmed(int slot) => $"slot{slot}.stop.unconfirmed";
    /// <summary>The key: connect.</summary>
    public static string Connect(int slot) => $"slot{slot}.connect";
    /// <summary>The key: an axis not doing what the mount says.</summary>
    public static string Motion(int slot) => $"slot{slot}.motion";
    /// <summary>The key: supply voltage.</summary>
    public static string Voltage(int slot) => $"slot{slot}.voltage";
    /// <summary>The key: the meridian limit is near and nothing has asked for a flip.</summary>
    public static string FlipOverdue(int slot) => $"slot{slot}.meridian.flipOverdue";
    /// <summary>The key: stale.</summary>
    public static string Stale(int slot) => $"slot{slot}.stale";
    /// <summary>The key: auto home.</summary>
    public static string AutoHome(int slot) => $"slot{slot}.autohome";
    /// <summary>The key: woke.</summary>
    public static string Woke(int slot) => $"slot{slot}.woke";
    /// <summary>The key: voice.</summary>
    public static string Voice(int slot) => $"voice.{slot}";
    /// <summary>A park of a slot was completed.</summary>
    public static string ParkDone(int slot) => $"slot{slot}.park.done";
    /// <summary>The key: whether a mount is parked could not be written to the settings.</summary>
    public static string ParkNotSaved(int slot) => $"slot{slot}.park.notsaved";
    /// <summary>The key: a slot given another mount is no longer marked parked.</summary>
    public static string ParkForgotten(int slot) => $"slot{slot}.park.forgotten";
    /// <summary>The key: the watchdog stopped a MoveAxis whose client had gone quiet.</summary>
    public static string WatchdogMoveAxis(int slot) => $"slot{slot}.watchdog.moveaxis";
    /// <summary>The key: the watchdog is about to act on a mount with no client.</summary>
    public static string WatchdogWarn(int slot) => $"slot{slot}.watchdog.warn";
    /// <summary>The key: the watchdog acted on a mount with no client.</summary>
    public static string WatchdogGone(int slot) => $"slot{slot}.watchdog.gone";
    /// <summary>The key: a stop or park by the watchdog did not complete.</summary>
    public static string WatchdogFailed(int slot) => $"slot{slot}.watchdog.failed";
    /// <summary>The key: a client's program has exited.</summary>
    public static string WatchdogExited(int slot) => $"slot{slot}.watchdog.exited";
    /// <summary>The key: a client's program exited and left the mount tracking or moving.</summary>
    public static string WatchdogExitedTracking(int slot) => $"slot{slot}.watchdog.exitedtracking";
    /// <summary>A phone alert channel cannot send, or is near its allowance.</summary>
    public static string Phone(string name) => $"server.phone.{name}";

    /// <summary>The start of the key of a failure a page reported.</summary>
    public const string PagePrefix = "page.";

    /// <summary>The key: page.</summary>
    public static string Page(int? slot, string message) => $"{PagePrefix}{slot}.{message}";
    /// <summary>The key: log.</summary>
    public static string Log(int slot, string method, string message) => $"log.{slot}.{method}.{message}";
    /// <summary>The key: load.</summary>
    public static string Load(string file, int number) => $"{file}.load.{number}";

    /// <summary>The key: server clock.</summary>
    public static string ServerClock => "server.clock";
    /// <summary>The key: server sleep.</summary>
    public static string ServerSleep => "server.sleep";
    /// <summary>The key: server woke.</summary>
    public static string ServerWoke => "server.woke";
    /// <summary>The key: emergency stop.</summary>
    public static string EmergencyStop => "server.emergencyStop";
    /// <summary>The key: server logs.</summary>
    public static string ServerLogs => "server.logs";
    /// <summary>The key: server notices.</summary>
    public static string ServerNotices => "server.notices";
    /// <summary>The key: server environment.</summary>
    public static string ServerEnvironment => "server.environment";
    /// <summary>The key: server throttling.</summary>
    public static string ServerThrottling => "server.throttling";
    /// <summary>The key: server ui.</summary>
    public static string ServerUi => "server.ui";
    /// <summary>The key: server tray.</summary>
    public static string ServerTray => "server.tray";
    /// <summary>The key: support data.</summary>
    public static string SupportData => "server.supportData";
    /// <summary>The key: support data invalid.</summary>
    public static string SupportDataInvalid => "server.supportData.invalid";
    /// <summary>The key: simulate all.</summary>
    public static string SimulateAll => "server.simulateAll";
    /// <summary>The key: the monitor log is on.</summary>
    public static string MonitorLog => "server.monitorLog";
    /// <summary>The key: the live view's file is on.</summary>
    public static string LiveViewFile => "server.liveViewFile";
    /// <summary>The key: support snapshot.</summary>
    public static string SupportSnapshot => "support.snapshot";
    /// <summary>The key: settings file.</summary>
    public static string SettingsFile => "settings.file";
    /// <summary>The key: sites file.</summary>
    public static string SitesFile => "sites.file";
    /// <summary>The key: what a change of version did to the settings.</summary>
    public static string SettingsVersionChange => "settings.version.changed";
    /// <summary>The key: a notice made on request, to try how notices show and close.</summary>
    public static string Test(int number) => $"test.{number}";
}
