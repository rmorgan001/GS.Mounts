// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Globalization;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Phone;

/// <summary>A message and the channels it goes to.</summary>
public sealed record PhoneSend(ChannelSet To, OutgoingAlert Alert);

/// <summary>
/// Which alerts go to the phone, and when: something new or worse once, a repeat after the cooldown, and a condition
/// once more when it clears. It reads the alerts and a clock it is given, and sends nothing itself.
/// </summary>
/// <param name="settings">The settings as they stand.</param>
/// <param name="connected">Whether a slot's mount is connected.</param>
/// <param name="groupTitle">A group's name, for the title.</param>
/// <param name="after">The last alert of the last run; it and those before are history.</param>
/// <param name="tracking">Whether a slot's mount is tracking; left out, every mount is taken to be.</param>
public sealed class PhoneRules(
    Func<PhoneAlertSettings> settings, Func<int, bool> connected, Func<AlertGroup, string> groupTitle, long after,
    Func<int, bool>? tracking = null)
{
    private sealed class State
    {
        public int Count;
        public AlertSeverity Severity;
        // News waiting for the cooldown to end.
        public bool Held;
        // What was sent of it, if anything.
        public ChannelSet SentTo;
        public AlertSeverity SentSeverity;
        public bool Cleared;
    }

    private readonly Dictionary<long, State> _alerts = [];
    private readonly Dictionary<string, DateTime> _sent = [];
    // When a key was last sent without waiting, for the cap on a fault that keeps coming back.
    private readonly Dictionary<string, List<DateTime>> _immediate = [];

    // Sent at once, whatever the cooldown, no more than this often per cooldown.
    private const int Immediate = 3;

    // The latest time seen, to notice the clock being set back.
    private DateTime _seen;

    // Where a file is, with the names of the folders, which may hold spaces; in quotes or not.
    private static readonly Regex Paths = new(
        """(?<q>['"])(?:[A-Za-z]:\\|\\\\)[^'"]*\k<q>|(?:\b[A-Za-z]:|\\)(?:\\[^\\'"\r\n:]*(?=\\))*\\[^\s\\'"]*""",
        RegexOptions.CultureInvariant);

    /// <summary>The settings in a run that only stages a mount's doings, which sends no alert.</summary>
    public static PhoneAlertSettings Staged(PhoneAlertSettings settings, bool staged) =>
        staged ? settings with { On = false } : settings;

    /// <summary>The channels anything may be sent on now.</summary>
    public ChannelSet ChannelsOn()
    {
        var now = settings();
        return now.On ? now.ChannelsOn() : ChannelSet.None;
    }

    /// <summary>What is to be sent now. Called on every change and as time passes.</summary>
    public IReadOnlyList<PhoneSend> Pass(IReadOnlyList<Alert> alerts, DateTime nowUtc)
    {
        var now = settings();
        var sends = new List<PhoneSend>();
        SetBack(nowUtc);
        foreach (var alert in alerts.OrderBy(a => a.Id))
        {
            if (alert.Id <= after || AlertGroups.Of(alert.Key) is not { } group) continue;
            if (alert.Quiet && group != AlertGroup.ParkDone) continue;

            var known = _alerts.TryGetValue(alert.Id, out var state);
            state ??= _alerts[alert.Id] = new State();
            var worse = known && alert.Severity > state.Severity;
            var news = !known || worse || alert.Count > state.Count;
            (state.Count, state.Severity) = (alert.Count, alert.Severity);

            if (!now.On)
            {
                state.Held = false;
                continue;
            }
            if (alert.Resolved)
            {
                state.Held = false;
                Clear(sends, now, alert, group, state);
                continue;
            }
            // Read, it needs no telling.
            if (alert.Acknowledged)
            {
                state.Held = false;
                continue;
            }
            if (news) state.Held = true;
            if (!state.Held) continue;
            // A Critical alert that is new, or has just become one, does not wait; nor does another program gone and
            // the mount left going. Only so many in a cooldown.
            var atOnce = alert.Severity == AlertSeverity.Critical ? !known || worse : news && ProgramGone(alert);
            var urgent = atOnce && Recent(alert.Key, now, nowUtc) < Immediate;
            if (!urgent && _sent.TryGetValue(alert.Key, out var last)
                && nowUtc - last < TimeSpan.FromMinutes(now.CooldownMinutes)) continue;
            var before = sends.Count;
            Send(sends, now, alert, group, state, nowUtc);
            if (urgent && sends.Count > before) _immediate.TryAdd(alert.Key, []);
            if (urgent && sends.Count > before) _immediate[alert.Key].Add(nowUtc);
        }
        // Forgotten with the alert.
        var held = alerts.Select(a => a.Id).ToHashSet();
        foreach (var id in _alerts.Keys.Where(id => !held.Contains(id)).ToList()) _alerts.Remove(id);
        return sends;
    }

    // A clock set back would leave the cooldowns running for as long as it was set back.
    private void SetBack(DateTime nowUtc)
    {
        if (_seen - nowUtc > TimeSpan.FromSeconds(1))
        {
            var back = _seen - nowUtc;
            foreach (var key in _sent.Keys.ToList()) _sent[key] -= back;
            foreach (var times in _immediate.Values)
                for (var i = 0; i < times.Count; i++)
                    times[i] -= back;
        }
        _seen = nowUtc;
    }

    // How many times the key has been sent at once within the cooldown.
    private int Recent(string key, PhoneAlertSettings now, DateTime nowUtc)
    {
        if (!_immediate.TryGetValue(key, out var times)) return 0;
        times.RemoveAll(t => nowUtc - t >= TimeSpan.FromMinutes(now.CooldownMinutes));
        return times.Count;
    }

    private void Send(
        List<PhoneSend> sends, PhoneAlertSettings now, Alert alert, AlertGroup group, State state, DateTime nowUtc)
    {
        state.Held = false;
        var to = now.ChannelsOn();
        // A Critical alert ignores the groups, but Limit hit is the group the user may switch off, Critical or not.
        if (alert.Severity != AlertSeverity.Critical || group == AlertGroup.LimitHit) to &= AlertGroups.Channels(now, group);
        if (to == ChannelSet.None) return;
        // A park completed again is a new park, not the same one going on.
        var before = state.SentTo != ChannelSet.None && group != AlertGroup.ParkDone;
        var what = !before ? PhoneEvent.Raised
            : alert.Severity > state.SentSeverity ? PhoneEvent.Worse
            : PhoneEvent.Repeated;
        var message = what == PhoneEvent.Repeated ? Counted(alert, nowUtc) : alert.Message;
        sends.Add(new PhoneSend(to, Message(what, alert, group, message)));
        (state.SentTo, state.SentSeverity, state.Cleared) = (to, alert.Severity, false);
        _sent[alert.Key] = nowUtc;
    }

    private static bool ProgramGone(Alert alert) =>
        alert.Slot is { } slot && alert.Key == AlertCatalog.WatchdogExitedTracking(slot);

    // Only what lasts can still be happening: an event was over as it happened.
    private static string Counted(Alert alert, DateTime nowUtc)
    {
        var first = alert.FirstUtc.ToLocalTime();
        var since = first.ToString(
            first.Date == nowUtc.ToLocalTime().Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.CurrentCulture);
        var going = alert.Lasting ? "still happening, " : "";
        return $"{alert.Message} ({going}{alert.Count} times since {since})";
    }

    private void Clear(List<PhoneSend> sends, PhoneAlertSettings now, Alert alert, AlertGroup group, State state)
    {
        if (state.SentTo == ChannelSet.None || state.Cleared || !alert.Lasting) return;
        // Once, whether or not it is sent.
        state.Cleared = true;
        // A mount gone takes its alerts with it: that is not a cure.
        if (!now.SendCleared || (alert.Slot is { } slot && !connected(slot))) return;
        // Nor is a mount that no longer tracks out of danger of the meridian limit: it may stand stopped at it. Turned
        // over, or with its limits switched off, it still tracks.
        if (alert.Slot is { } stopped && alert.Key == AlertCatalog.FlipOverdue(stopped)
                                      && tracking?.Invoke(stopped) == false) return;
        var to = state.SentTo & now.ChannelsOn();
        if (to == ChannelSet.None) return;
        var lasted = (alert.ResolvedUtc ?? alert.LastUtc) - alert.FirstUtc;
        var after = lasted.TotalMinutes >= 1 ? $"{lasted.TotalMinutes:0} min" : $"{lasted.TotalSeconds:0} s";
        sends.Add(new PhoneSend(to, Message(PhoneEvent.Cleared, alert, group, $"Cleared after {after}: {alert.Message}")));
    }

    private OutgoingAlert Message(PhoneEvent what, Alert alert, AlertGroup group, string message)
    {
        var mount = alert.Slot is { } slot ? SlotLabel.ChooserName(slot) : null;
        return new OutgoingAlert(
            what, group, alert.Key, alert.Severity, alert.Slot, mount,
            mount is null ? groupTitle(group) : $"{mount} · {groupTitle(group)}", Paths.Replace(message, "…"),
            alert.Details is null ? null : Paths.Replace(alert.Details, "…"),
            alert.Count, alert.FirstUtc, alert.LastUtc, alert.Id);
    }
}
