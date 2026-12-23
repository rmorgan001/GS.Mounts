// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Diagnostics;
using System.Globalization;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Phone;

/// <summary>
/// One channel's messages on their way: close ones joined, failed ones tried again, and nothing that keeps a caller
/// waiting. Nothing here survives a restart.
/// </summary>
public sealed class PhoneOutbox(IAlertSender sender, IAlertService alerts, TimeProvider time) : IAsyncDisposable
{
    private const int Most = 500;

    private static readonly TimeSpan Join = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan GiveUp = TimeSpan.FromHours(1);
    private static readonly TimeSpan[] Waits =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];
    // Between tries of an alert still open after the first hour.
    private static readonly TimeSpan Seldom = TimeSpan.FromMinutes(10);
    // Older than this when it is sent, a message says when it happened.
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(2);
    // Pushover repeats an emergency for three hours at most.
    private static readonly TimeSpan CancelFor = TimeSpan.FromHours(3);
    // More than this many held by a service that refused more go as one.
    private const int Held = 3;

    private sealed class Item
    {
        public required OutgoingAlert Alert;
        public DateTime Posted;
        public DateTime Due;
        public int Tries;
        // May be merged with others of its mount.
        public bool Joins;
        // The alerts it tells of.
        public required HashSet<long> Ids;
    }

    private sealed record Stopping(string Receipt, DateTime Since, DateTime Due);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _pumping = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Item> _queue = [];
    private readonly Dictionary<long, string> _receipts = [];
    private readonly HashSet<long> _over = [];
    private readonly List<Stopping> _cancels = [];
    private DateTime _blocked;
    // The latest time seen, to notice the clock being set back.
    private DateTime _seen;
    private bool _paused;
    private Task _sending = Task.CompletedTask;
    private Task? _loop;
    private volatile PhoneStatus _status = new(null, null);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private string Name => sender.Channel.ToString().ToLowerInvariant();

    /// <summary>The last of the sends.</summary>
    public PhoneStatus Status => _status;

    /// <summary>Sends what is due from now on.</summary>
    public void Start() => _loop ??= Task.Run(async () =>
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await PumpAsync().ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Raising the channel's alert failed; the channel goes on.
                    Trace.TraceError("Phone alerts to {0} failed: {1}", Name, e.GetType().Name);
                }
                await Task.Delay(250, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
    });

    /// <summary>Takes a message. Never waits.</summary>
    public void Post(OutgoingAlert alert)
    {
        // The webhook is read by programs, one alert at a time; an emergency is acknowledged one at a time.
        var joins = sender.Channel == ChannelSet.Ntfy
                    || (sender.Channel == ChannelSet.Pushover && alert.Severity != AlertSeverity.Critical);
        lock (_gate)
        {
            var now = Clock();
            _queue.Add(new Item
            {
                Alert = alert, Posted = now, Due = joins ? now + Join : now, Joins = joins, Ids = [alert.AlertId]
            });
            Trim();
        }
    }

    /// <summary>An alert is resolved or read: a message repeating for it stops.</summary>
    public void Over(long alertId)
    {
        lock (_gate)
        {
            if (alertId <= 0 || !_over.Add(alertId)) return;
            if (_receipts.Remove(alertId, out var receipt)) Cancelling(receipt);
        }
    }

    /// <summary>The channel is known to work again: a wait asked for by the service is over.</summary>
    public void Unblock()
    {
        lock (_gate)
        {
            _blocked = default;
            Release(Clock());
        }
    }

    /// <summary>The channel is off: nothing waiting is sent.</summary>
    public void Drop()
    {
        lock (_gate) _queue.Clear();
    }

    /// <summary>The computer is going to sleep.</summary>
    public void Pause()
    {
        lock (_gate) _paused = true;
    }

    /// <summary>It has woken: what is old by now goes as one summary.</summary>
    public void Resume()
    {
        lock (_gate)
        {
            _paused = false;
            Summarise(Clock(), 1, "while asleep");
        }
    }

    /// <summary>Sends everything that is due.</summary>
    public async Task PumpAsync()
    {
        await _pumping.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            List<Stopping> cancels;
            lock (_gate)
            {
                var now = Clock();
                cancels = [.. _cancels.Where(c => c.Due <= now)];
                _cancels.RemoveAll(cancels.Contains);
            }
            foreach (var cancel in cancels) await Cancel(cancel).ConfigureAwait(false);
            while (Next() is { } next)
            {
                try
                {
                    await Send(next.Item).ConfigureAwait(false);
                }
                finally
                {
                    next.Done.TrySetResult();
                }
            }
        }
        finally
        {
            _pumping.Release();
        }
    }

    /// <summary>Sends the Critical messages that are waiting, for at most so long; the rest are dropped.</summary>
    public async Task StopAsync(TimeSpan wait)
    {
        List<Item> critical;
        Task sending;
        lock (_gate)
        {
            critical = [.. _queue.Where(i => i.Alert.Severity == AlertSeverity.Critical)];
            _queue.Clear();
            sending = _sending;
        }
        var all = Task.WhenAll([sending, .. critical.Select(Send)]);
        await Task.WhenAny(all, Task.Delay(wait)).ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await Task.WhenAny(_loop, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
    }

    // The next message due, taken from the queue. It counts as being sent from that moment, so that a crash that
    // comes now waits for it.
    private (Item Item, TaskCompletionSource Done)? Next()
    {
        lock (_gate)
        {
            if (Take() is not { } item) return null;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _sending = done.Task;
            return (item, done);
        }
    }

    // With the others it is joined with. Called under the lock.
    private Item? Take()
    {
        var now = Clock();
        if (_paused || now < _blocked) return null;
        if (_blocked != default)
        {
            _blocked = default;
            Summarise(now, Held + 1, "held back");
        }
        var item = _queue.FirstOrDefault(i => i.Due <= now && !Behind(i));
        if (item is null) return null;
        _queue.Remove(item);
        if (!item.Joins || item.Tries > 0) return item;
        var with = _queue.Where(i => i.Joins && i.Tries == 0 && i.Alert.Slot == item.Alert.Slot
                                     && i.Posted <= item.Posted + Join && !i.Ids.Overlaps(item.Ids)).ToList();
        if (with.Count == 0) return item;
        _queue.RemoveAll(with.Contains);
        with.Insert(0, item);
        var mount = item.Alert.Mount ?? "GS.Mounts";
        item.Alert = Merge(with, item.Alert.Slot, $"{mount} · {with.Count} alerts",
            m => $"{m.Title.Replace(mount + " · ", "")}: {m.Message}");
        foreach (var other in with.Skip(1)) item.Ids.UnionWith(other.Ids);
        return item;
    }

    // A message that something is over waits for the one saying that it happened.
    private bool Behind(Item item) =>
        item.Alert.Event == PhoneEvent.Cleared
        && _queue.Any(o => o.Alert.Event != PhoneEvent.Cleared && o.Ids.Overlaps(item.Ids));

    // What is old by now goes as one message, if there are enough of them.
    private void Summarise(DateTime now, int least, string why)
    {
        var old = _queue.Where(i => now - i.Posted > Stale).ToList();
        if (old.Count < least) return;
        _queue.RemoveAll(old.Contains);
        var summary = Merge(old, null, $"GS.Mounts · {old.Count} alerts {why}", m => $"{m.Title}: {m.Message}");
        _queue.Add(new Item { Alert = summary, Posted = now, Due = now, Ids = [.. old.SelectMany(i => i.Ids)] });
    }

    // A clock set back would leave every time kept here hours ahead. Called under the lock.
    private DateTime Clock()
    {
        var now = Now;
        if (_seen - now > TimeSpan.FromSeconds(1))
        {
            var back = _seen - now;
            foreach (var item in _queue) (item.Posted, item.Due) = (item.Posted - back, item.Due - back);
            for (var i = 0; i < _cancels.Count; i++)
                _cancels[i] = _cancels[i] with { Since = _cancels[i].Since - back, Due = _cancels[i].Due - back };
            if (_blocked != default) _blocked -= back;
        }
        return _seen = now;
    }

    // What is waiting after a failure is tried now.
    private void Release(DateTime now)
    {
        foreach (var item in _queue.Where(i => i.Tries > 0)) item.Due = now;
    }

    private void Cancelling(string receipt)
    {
        var now = Clock();
        _cancels.Add(new Stopping(receipt, now, now));
    }

    // One message of several, as severe as the worst.
    private static OutgoingAlert Merge(
        List<Item> items, int? slot, string title, Func<OutgoingAlert, string> line)
    {
        // A message that something is over does not stand for one that something has happened.
        var worst = items.Select(i => i.Alert).OrderBy(a => a.Event == PhoneEvent.Cleared)
            .ThenByDescending(a => a.Severity).First();
        return worst with
        {
            Slot = slot, Mount = slot is null ? null : worst.Mount, Title = title,
            Message = string.Join('\n', items.Select(i => line(i.Alert))), Details = null, Count = items.Count,
            FirstUtc = items.Min(i => i.Alert.FirstUtc), LastUtc = items.Max(i => i.Alert.LastUtc)
        };
    }

    private async Task Send(Item item)
    {
        SendResult result;
        try
        {
            result = await sender.SendAsync(Dated(item), _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            // Its text may hold an address with a token in it.
            Trace.TraceError("Phone alert to {0} failed: {1}", Name, e.GetType().Name);
            result = new SendResult(SendOutcome.Retry, $"{sender.Channel} could not be used");
        }
        item.Tries++;
        var now = Now;
        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                _status = new PhoneStatus(now, null);
                alerts.Resolve(AlertCatalog.Phone(Name));
                if (result.QuotaLow)
                    alerts.Raise(AlertCatalog.Phone("quota"), AlertSeverity.Warning, null, "Phone",
                        "Few Pushover messages are left this month");
                else if (sender.Channel == ChannelSet.Pushover) alerts.Resolve(AlertCatalog.Phone("quota"));
                lock (_gate)
                {
                    if (result.Receipt is not null)
                    {
                        if (_over.Contains(item.Alert.AlertId)) Cancelling(result.Receipt);
                        else
                        {
                            // An earlier emergency for the alert would otherwise ring on until it expires.
                            if (_receipts.TryGetValue(item.Alert.AlertId, out var earlier)) Cancelling(earlier);
                            _receipts[item.Alert.AlertId] = result.Receipt;
                        }
                    }
                    Release(Clock());
                }
                break;
            case SendOutcome.Refused:
                Failed(result, raise: true);
                break;
            case SendOutcome.RateLimited:
                Failed(result, raise: true);
                lock (_gate)
                {
                    // At least a moment ahead: a time already past would send the same message again at once, for ever.
                    _blocked = result.NotBeforeUtc is { } until && until > now + TimeSpan.FromSeconds(1)
                        ? until
                        : result.NotBeforeUtc is null ? now + TimeSpan.FromMinutes(10) : now + TimeSpan.FromSeconds(1);
                    _queue.Insert(0, item);
                }
                break;
            default:
                Failed(result, raise: item.Tries == Waits.Length + 1);
                lock (_gate)
                {
                    now = Clock();
                    if (item.Tries > Waits.Length && !Kept(item, now))
                    {
                        // Nobody is told that something is over which they were never told of.
                        _queue.RemoveAll(i => i.Alert.Event == PhoneEvent.Cleared && i.Ids.Overlaps(item.Ids));
                        break;
                    }
                    item.Due = now + (item.Tries <= Waits.Length ? Waits[item.Tries - 1]
                        : now - item.Posted < GiveUp ? Waits[^1]
                        : Seldom);
                    _queue.Add(item);
                }
                break;
        }
    }

    // Whether a message that keeps failing is still worth trying: for as long as its alert is open, unless it only
    // informs; once the alert is over, only what matters and only for an hour. Called under the lock.
    private bool Kept(Item item, DateTime now) =>
        item.Ids.All(_over.Contains)
            ? item.Alert.Severity >= AlertSeverity.Error && now - item.Posted < GiveUp
            : item.Alert.Severity >= AlertSeverity.Warning;

    // The message as it goes now: one that is late says when it happened.
    private OutgoingAlert Dated(Item item)
    {
        var now = Now;
        if (now - item.Posted <= Late) return item.Alert;
        var at = item.Alert.LastUtc.ToLocalTime();
        var when = at.ToString(now - item.Alert.LastUtc > TimeSpan.FromHours(20) ? "d MMM HH:mm" : "HH:mm",
            CultureInfo.CurrentCulture);
        return item.Alert with { Message = $"At {when}: {item.Alert.Message}" };
    }

    private void Failed(SendResult result, bool raise)
    {
        _status = _status with { LastFailure = result.Problem };
        if (!raise) return;
        alerts.Raise(AlertCatalog.Phone(Name), AlertSeverity.Warning, null, "Phone",
            $"Phone alerts by {sender.Channel} are not getting through", result.Problem);
    }

    private async Task Cancel(Stopping cancel)
    {
        SendResult result;
        try
        {
            result = await sender.CancelAsync(cancel.Receipt, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Trace.TraceError("Cancelling on {0} failed: {1}", Name, e.GetType().Name);
            result = new SendResult(SendOutcome.Retry);
        }
        if (result.Outcome is SendOutcome.Sent or SendOutcome.Refused) return;
        lock (_gate)
        {
            var now = Clock();
            if (now - cancel.Since < CancelFor) _cancels.Add(cancel with { Due = now + Waits[1] });
        }
    }

    private void Trim()
    {
        while (_queue.Count > Most)
        {
            var lowest = _queue.Min(i => i.Alert.Severity);
            _queue.Remove(_queue.First(i => i.Alert.Severity == lowest));
        }
    }
}
