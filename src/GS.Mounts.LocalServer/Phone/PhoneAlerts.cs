// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Diagnostics;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Hosting;

namespace GS.Mounts.LocalServer.Phone;

/// <summary>Listens to the alerts and gives each channel what the rules say it is to send.</summary>
public sealed class PhoneAlerts : IDisposable
{
    private static readonly TimeSpan ClosingWait = TimeSpan.FromSeconds(3);

    private readonly IAlertService _alerts;
    private readonly PhoneRules _rules;
    private readonly TimeProvider _time;
    private readonly ISystemEvents? _events;
    private readonly Dictionary<ChannelSet, PhoneOutbox> _outboxes;
    private readonly Lock _gate = new();
    // Releases what waits for a cooldown.
    private readonly Timer _tick;

    /// <summary>Starts listening.</summary>
    public PhoneAlerts(
        IAlertService alerts, PhoneRules rules, IReadOnlyList<IAlertSender> senders, TimeProvider time,
        ISystemEvents? events = null)
    {
        _alerts = alerts;
        _rules = rules;
        _time = time;
        _events = events;
        _outboxes = senders.ToDictionary(s => s.Channel, s => new PhoneOutbox(s, alerts, time));
        foreach (var outbox in _outboxes.Values) outbox.Start();
        alerts.Changed += OnChanged;
        if (events is not null)
        {
            events.Suspending += OnSuspending;
            events.Resumed += OnResumed;
        }
        _tick = new Timer(_ => Pass(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The last of a channel's sends.</summary>
    public PhoneStatus Status(ChannelSet channel) =>
        _outboxes.TryGetValue(channel, out var outbox) ? outbox.Status : new PhoneStatus(null, null);

    /// <summary>The channel has just got a message through: a wait asked for earlier is over.</summary>
    public void Unblock(ChannelSet channel)
    {
        if (_outboxes.TryGetValue(channel, out var outbox)) outbox.Unblock();
    }

    /// <summary>For a process about to end: sends a Critical alert, waiting at most so long.</summary>
    public void SendNow(Alert alert, TimeSpan wait)
    {
        Pass();
        Task.WhenAll(_outboxes.Values.Select(o => o.StopAsync(wait))).Wait(wait);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _alerts.Changed -= OnChanged;
        if (_events is not null)
        {
            _events.Suspending -= OnSuspending;
            _events.Resumed -= OnResumed;
        }
        _tick.Dispose();
        Pass();
        Task.WhenAll(_outboxes.Values.Select(async o =>
        {
            await o.StopAsync(ClosingWait).ConfigureAwait(false);
            await o.DisposeAsync().ConfigureAwait(false);
        })).Wait(ClosingWait + TimeSpan.FromSeconds(1));
    }

    private void OnChanged(object? sender, EventArgs e) => Pass();

    private void OnSuspending(object? sender, EventArgs e)
    {
        foreach (var outbox in _outboxes.Values) outbox.Pause();
    }

    private void OnResumed(object? sender, EventArgs e)
    {
        foreach (var outbox in _outboxes.Values) outbox.Resume();
    }

    private void Pass()
    {
        try
        {
            lock (_gate)
            {
                var alerts = _alerts.All();
                foreach (var alert in alerts.Where(a => !a.Open))
                foreach (var outbox in _outboxes.Values)
                    outbox.Over(alert.Id);
                var on = _rules.ChannelsOn();
                foreach (var (channel, outbox) in _outboxes)
                    if (!on.HasFlag(channel))
                        outbox.Drop();
                foreach (var (to, message) in _rules.Pass(alerts, _time.GetUtcNow().UtcDateTime))
                foreach (var (channel, outbox) in _outboxes)
                    if (to.HasFlag(channel))
                        outbox.Post(message);
            }
        }
        catch (Exception e)
        {
            // A phone alert must never take anything else with it.
            Trace.TraceError("Phone alerts failed: {0}", e);
        }
    }
}
