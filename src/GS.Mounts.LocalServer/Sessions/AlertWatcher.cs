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
using System.Globalization;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// Raises the alerts for conditions that last, as they begin, and resolves them as they end; and resolves a mount's
/// fault alerts once the fault is cleared. Looks once a second.
/// </summary>
public sealed class AlertWatcher : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private sealed record Condition(AlertSeverity Severity, int? Slot, string Category, string Message);

    private readonly SlotManager _slots;
    private readonly ISettingsService _settings;
    private readonly ISiteManager? _sites;
    private readonly Abstractions.Health.IClockSync? _clock;
    private readonly IAlertService _alerts;
    private readonly Lock _gate = new();
    private Dictionary<string, Condition> _present = [];
    private Timer? _timer;

    public AlertWatcher(
        SlotManager slots, ISettingsService settings, ISiteManager? sites, IAlertService alerts,
        Abstractions.Health.IClockSync? clock = null)
    {
        _clock = clock;
        (_slots, _settings, _sites, _alerts) = (slots, settings, sites, alerts);
    }

    /// <summary>The key of a mount's fault of a kind.</summary>
    public static string FaultKey(int slot, string kind) => AlertCatalog.Fault(slot, kind);

    /// <summary>Begins looking.</summary>
    public AlertWatcher Start()
    {
        _timer = new Timer(_ => Look(), null, TimeSpan.Zero, Every);
        return this;
    }

    /// <summary>Looks once.</summary>
    public void Look()
    {
        // A look still running is not joined by another.
        if (!_gate.TryEnter()) return;
        try
        {
            var now = new Dictionary<string, Condition>();
            Server(now);
            foreach (var session in _slots.Sessions)
            {
                try
                {
                    Slot(session, now);
                }
                catch (Exception e)
                {
                    // A mount closing under the look is looked at again next time.
                    System.Diagnostics.Trace.TraceWarning("Looking for alerts: {0}", e.Message);
                }
            }
            foreach (var (key, condition) in now)
                if (!_present.TryGetValue(key, out var before) || before != condition)
                    _alerts.Raise(key, condition.Severity, condition.Slot, condition.Category, condition.Message);
            foreach (var key in _present.Keys.Where(k => !now.ContainsKey(k)))
                _alerts.Resolve(key);
            _present = now;
        }
        finally
        {
            _gate.Exit();
        }
    }

    public void Dispose() => _timer?.Dispose();

    private void Server(Dictionary<string, Condition> now)
    {
        if (_settings.Warning is { } settings)
            now[AlertCatalog.SettingsFile] = new(
                _settings.WarningIsError ? AlertSeverity.Error : AlertSeverity.Warning, null, "Settings", settings);
        if (_clock?.SourceKnown == false)
            now[AlertCatalog.ServerClock] = new(
                AlertSeverity.Warning, null, "Server", "The computer's clock has no source of time");
        if (_sites?.Warning is { } sites)
            now[AlertCatalog.SitesFile] = new(
                _sites.WarningIsError ? AlertSeverity.Error : AlertSeverity.Warning, null, "Settings", sites);
    }

    // A mount's fault alerts clear only when it is seen to have recovered: once the mount has no fault and is at rest
    // where it was told to be, tracking or parked. A park a limit starts is therefore watched to its end. The link's
    // own fault is no different where it left a tracking mount stopped, but that the link must be answering too: a
    // nudge from the hand control, which clears the mount's fault, does not set it tracking again. A mount that was
    // not tracking when the link's fault came lost nothing by it, and has no tracking or park to wait for.
    private void ResolveFaults(int slot, ActiveMount mount)
    {
        if (mount.Layer.Fault is not null || mount.Layer.Slewing) return;
        var atRest = mount.Layer.Tracking || mount.Layer.AtPark;
        var link = FaultKey(slot, nameof(FaultKind.Link));
        var linkOver = mount.Link.State == LinkState.Connected && (atRest || !mount.Layer.FaultStoppedTracking);
        if (!atRest && !linkOver) return;
        var prefix = AlertCatalog.FaultPrefix(slot);
        foreach (var alert in _alerts.All().Where(a => a.Slot == slot && !a.Resolved
                                                       && a.Key.StartsWith(prefix, StringComparison.Ordinal)))
            if (alert.Key == link ? linkOver : atRest)
                _alerts.Resolve(alert.Key);
    }

    private void Slot(MountSession session, Dictionary<string, Condition> now)
    {
        var slot = session.Slot;
        var name = SlotLabel.ChooserName(slot);
        var saved = _settings.GetSlot(slot);
        if (_sites is not null && saved.Site is { Mode: SiteMode.Linked } site && _sites.Resolve(site) is null)
            now[AlertCatalog.SiteMissing(slot)] = new(AlertSeverity.Warning, slot, "Settings",
                $"{name}'s site no longer exists; choose a site in its setup.");
        // Its words change once it has been judged: what is then said is raised, also to a user who has read the first.
        if (session.SitePushes.Standing is { } push)
        {
            var (key, severity) = push.LinkedTo is null
                ? (AlertCatalog.SiteChanged(slot), AlertSeverity.Warning)
                : (AlertCatalog.SiteMatched(slot), AlertSeverity.Info);
            now[key] = new(severity, slot, "Settings", push.Message(slot));
        }

        var phd = session.Phd.Read();
        if (phd.Link == PhdLink.Failed)
            now[AlertCatalog.Phd(slot)] = new(AlertSeverity.Warning, slot, "PHD2", phd.Message ?? "PHD2 is not connected");

        var mount = session.ActiveOrNull;
        // A slew that failed is over once the mount is gone, or has since done as asked.
        if (mount is null || (mount.Layer.LastError is null && !mount.Layer.Slewing))
            _alerts.Resolve(AlertCatalog.Slew(slot));
        // Disconnecting clears nothing of a safety stop: the mount may not have stopped.
        if (mount is null) return;
        ResolveFaults(slot, mount);

        var (first, second) = mount.Speeds.Latest;
        var wrong = new[] { (Axis: first, Name: "right ascension"), (Axis: second, Name: "declination") }
            .Where(a => a.Axis.Wrong)
            .Select(a => a.Axis.Motion == AxisMotion.Unexpected
                ? $"the {a.Name} axis is moving although the mount reports it should be still"
                : $"the {a.Name} axis is not turning at the tracking speed")
            .ToArray();
        if (wrong.Length > 0)
            now[AlertCatalog.Motion(slot)] = new(AlertSeverity.Error, slot, "Mount",
                $"{name}: {string.Join(", and ", wrong)}.");

        // The controller's own report outlasts the dip, and so does the alert, until the supply is read as good again.
        if (mount.Supply is { Low: true } supply)
            now[AlertCatalog.Voltage(slot)] = new(AlertSeverity.Warning, slot, "Mount", supply.ReportedLow
                ? $"{name} has reported a low supply voltage; it may stall or reset."
                : $"{name}'s supply voltage is low; it may stall or reset.");

        AxisPosition? at = null;
        try
        {
            var snapshot = mount.State.Read();
            at = new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees);
        }
        catch (PositionStaleException)
        {
            now[AlertCatalog.Stale(slot)] = new(AlertSeverity.Warning, slot, "Link",
                "The position is out of date: the connection to the mount is poor");
        }

        FlipOverdue(slot, mount.Layer, at, now);

        if (mount.Snap?.Read() is not { } snap) return;
        foreach (var (port, status) in new[] { (1, snap.Port1), (2, snap.Port2) })
            if (status.Error is { } error)
                // A dither that failed leaves its sequence running.
                now[AlertCatalog.Snap(slot, port)] = new(
                    status.Running ? AlertSeverity.Warning : AlertSeverity.Error, slot, "Snap",
                    $"Snap port {port}: {error}");
    }

    // Raised once, and kept in the words it began with: with the minutes brought up to date it would be told anew each
    // minute, also to a user who has read it. With no position, the layer answers by what the mount is doing.
    private void FlipOverdue(int slot, PointingLayer layer, AxisPosition? at, Dictionary<string, Condition> now)
    {
        var key = AlertCatalog.FlipOverdue(slot);
        if (_present.TryGetValue(key, out var told) && layer.FlipStaysOverdue(at))
            now[key] = told;
        else if (at is { } there && layer.FlipOverdueMinutes(there) is { } left)
        {
            // Rounded up: some time is left, so it is never 0. A margin of 10 minutes still gives 10, as less is left.
            var minutes = Math.Ceiling(left);
            now[key] = new(AlertSeverity.Warning, slot, "Mount", string.Create(
                CultureInfo.InvariantCulture, $"Meridian limit in {minutes:0} min — no flip requested"));
        }
    }
}
