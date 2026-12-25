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
    // A service that says "too many" is left alone for at least this long, twice as long each time it says so again.
    private static readonly TimeSpan LeastBlock = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MostBlock = TimeSpan.FromHours(1);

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
        // How many messages it stands for.
        public int Told = 1;
        // Made of what waited too long, a line for each with its time.
        public bool Summary;
        // The messages it was joined from, each with its own time.
        public List<OutgoingAlert>? Parts;
    }

    private sealed record Stopping(string Receipt, DateTime Since, DateTime Due);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _pumping = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Item> _queue = [];
    private readonly Dictionary<long, string> _receipts = [];
    // The alerts that are over, and when each ended.
    private readonly Dictionary<long, DateTime> _over = [];
    // The alerts that something got through about.
    private readonly HashSet<long> _told = [];
    // Those whose message was refused or given up, and nothing got through about: no "cleared" goes for them.
    private readonly HashSet<long> _untold = [];
    private readonly List<Stopping> _cancels = [];
    private DateTime _blocked;
    // How many times in a row the service has said "too many".
    private int _limited;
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
            // Nobody is told that something is over which they were never told of.
            if (alert.Event == PhoneEvent.Cleared && _untold.Contains(alert.AlertId)) return;
            // More news of an alert whose message is still waiting takes its place: one alert, one message.
            if (alert.AlertId > 0 && alert.Event != PhoneEvent.Cleared
                && _queue.FirstOrDefault(i => i.Alert.Event != PhoneEvent.Cleared && i.Ids.Count == 1
                                              && i.Ids.Contains(alert.AlertId)) is { } waiting)
            {
                // Worse news does not wait for the old message's next try, and is joined or not as it would be new.
                if (alert.Severity > waiting.Alert.Severity)
                {
                    var due = joins && waiting.Tries == 0 ? now + Join : now;
                    (waiting.Due, waiting.Joins) = (due < waiting.Due ? due : waiting.Due, joins);
                }
                // Still the first that is heard of it, if the one waiting was.
                waiting.Alert = waiting.Alert.Event == PhoneEvent.Raised ? alert with { Event = PhoneEvent.Raised } : alert;
                return;
            }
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
            if (alertId <= 0 || !_over.TryAdd(alertId, Clock())) return;
            if (_receipts.Remove(alertId, out var receipt)) Cancelling(receipt);
        }
    }

    /// <summary>The channel is known to work again: a wait asked for by the service is over.</summary>
    public void Unblock()
    {
        lock (_gate)
        {
            _blocked = default;
            _limited = 0;
            Release(Clock());
        }
    }

    /// <summary>The channel is off: nothing waiting is sent.</summary>
    public void Drop()
    {
        lock (_gate)
        {
            // What was never told of gets no "cleared" once the channel is on again.
            foreach (var item in _queue.ToList()) Untold(item);
            _queue.Clear();
        }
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
            var now = Clock();
            Summarise(now, i => now - i.Posted > Stale, 1, "while asleep");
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
        await Task.WhenAny(InOrder(), Task.Delay(wait)).ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        return;

        // What happened goes first, all at once; that something is over goes after it, and only if it got through.
        async Task InOrder()
        {
            await Task.WhenAll([sending, .. critical.Where(i => i.Alert.Event != PhoneEvent.Cleared).Select(Send)])
                .ConfigureAwait(false);
            foreach (var cleared in critical.Where(i => i.Alert.Event == PhoneEvent.Cleared))
            {
                lock (_gate)
                {
                    // One that failed is back in the queue; one that was refused is noted.
                    if (Behind(cleared) || cleared.Ids.Overlaps(_untold)) continue;
                }
                await Send(cleared).ConfigureAwait(false);
            }
        }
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
            // All that the hold kept back, whether or not it was ever tried.
            Summarise(now, _ => true, Held + 1, "held back");
        }
        var item = _queue.FirstOrDefault(i => i.Due <= now && !Behind(i));
        if (item is null) return null;
        _queue.Remove(item);
        if (!item.Joins || item.Tries > 0) return item;
        // A "cleared" that waits for its own alert is not taken along ahead of it.
        var with = _queue.Where(i => i.Joins && i.Tries == 0 && i.Alert.Slot == item.Alert.Slot
                                     && i.Posted <= item.Posted + Join && !i.Ids.Overlaps(item.Ids) && !Behind(i))
            .ToList();
        if (with.Count == 0) return item;
        _queue.RemoveAll(with.Contains);
        with.Insert(0, item);
        var mount = item.Alert.Mount ?? "GS.Mounts";
        item.Parts = [.. with.Select(i => i.Alert)];
        item.Alert = Merge(with, item.Alert.Slot, $"{mount} · {with.Count} alerts",
            i => $"{i.Alert.Title.Replace(mount + " · ", "")}: {i.Alert.Message}");
        foreach (var other in with.Skip(1)) item.Ids.UnionWith(other.Ids);
        item.Told = with.Count;
        return item;
    }

    // A message that something is over waits for the one saying that it happened.
    private bool Behind(Item item) =>
        item.Alert.Event == PhoneEvent.Cleared
        && _queue.Any(o => o.Alert.Event != PhoneEvent.Cleared && o.Ids.Overlaps(item.Ids));

    // Those of the waiting messages go as one, if there are enough of them. Called under the lock.
    private void Summarise(DateTime now, Func<Item, bool> which, int least, string why)
    {
        var old = _queue.Where(which).OrderBy(i => i.Posted).ToList();
        // A "cleared" comes after its alert, though that is in a summary made since.
        foreach (var cleared in old.Where(i => i.Alert.Event == PhoneEvent.Cleared).ToList())
        {
            var alert = old.FindLastIndex(i => i.Alert.Event != PhoneEvent.Cleared && i.Ids.Overlaps(cleared.Ids));
            if (alert < old.IndexOf(cleared)) continue;
            old.Remove(cleared);
            old.Insert(alert, cleared);
        }
        // Of an alert told of more than once, the newest word only; that it is over is still said, after it.
        var told = old.Where((item, at) => item.Alert.Event == PhoneEvent.Cleared || !old.Skip(at + 1).Any(later =>
            later.Alert.Event != PhoneEvent.Cleared && later.Ids.IsSupersetOf(item.Ids))).ToList();
        if (told.Count < least) return;
        _queue.RemoveAll(old.Contains);
        // A summary that did not get through is in it line by line, and counts for as many as it told of. A joined
        // message is in it alert by alert.
        var count = told.Sum(i => i.Told);
        var summary = Merge(told, null, $"GS.Mounts · {count} alerts {why}", i => i.Summary ? i.Alert.Message
            : string.Join('\n', (i.Parts ?? [i.Alert]).Select(a => $"At {When(a, now)}: {a.Title}: {a.Message}")));
        _queue.Add(new Item
        {
            Alert = summary with { Count = count }, Posted = now, Due = now, Ids = [.. old.SelectMany(i => i.Ids)],
            Told = count, Summary = true
        });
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
            foreach (var id in _over.Keys.ToList()) _over[id] -= back;
        }
        return _seen = now;
    }

    // What is waiting after a failure is tried now: as one message if much has piled up, as after sleep. What waits
    // with it and was never tried is counted too: a "cleared" that waited for its alert is in the summary after it.
    // A message that gets through with nothing failed before it, itself included, releases nothing.
    private void Release(DateTime now, bool late = false)
    {
        if (!late && !_queue.Any(i => i.Tries > 0)) return;
        Summarise(now, _ => true, Held + 1, "delayed");
        foreach (var item in _queue.Where(i => i.Tries > 0)) item.Due = now;
    }

    private void Cancelling(string receipt)
    {
        var now = Clock();
        _cancels.Add(new Stopping(receipt, now, now));
    }

    // One message of several, as severe as the worst.
    private static OutgoingAlert Merge(
        List<Item> items, int? slot, string title, Func<Item, string> line)
    {
        // A message that something is over does not stand for one that something has happened.
        var worst = items.Select(i => i.Alert).OrderBy(a => a.Event == PhoneEvent.Cleared)
            .ThenByDescending(a => a.Severity).First();
        return worst with
        {
            Slot = slot, Mount = slot is null ? null : worst.Mount, Title = title,
            Message = string.Join('\n', items.Select(line)), Details = null, Count = items.Count,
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
                        if (_over.ContainsKey(item.Alert.AlertId)) Cancelling(result.Receipt);
                        else
                        {
                            // An earlier emergency for the alert would otherwise ring on until it expires.
                            if (_receipts.TryGetValue(item.Alert.AlertId, out var earlier)) Cancelling(earlier);
                            _receipts[item.Alert.AlertId] = result.Receipt;
                        }
                    }
                    if (item.Alert.Event != PhoneEvent.Cleared)
                    {
                        _told.UnionWith(item.Ids);
                        _untold.ExceptWith(item.Ids);
                    }
                    _limited = 0;
                    Release(Clock(), late: item.Tries > 1);
                }
                break;
            case SendOutcome.Refused:
                Failed(result, raise: true);
                lock (_gate) Untold(item);
                break;
            case SendOutcome.RateLimited:
                Failed(result, raise: true);
                lock (_gate)
                {
                    // Never sooner than a minute, and twice as long each time in a row, up to an hour: a time already
                    // past, or one that the service does not keep to, would send the same message again and again.
                    var least = now + TimeSpan.FromTicks(Math.Min(
                        MostBlock.Ticks, LeastBlock.Ticks << Math.Min(_limited++, 10)));
                    var until = result.NotBeforeUtc ?? now + TimeSpan.FromMinutes(10);
                    _blocked = until > least ? until : least;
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
                        Untold(item);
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

    // A message that will not be sent: nobody is told that something is over which they were never told of, whether
    // that word is waiting now or comes later. Called under the lock.
    private void Untold(Item item)
    {
        if (item.Alert.Event == PhoneEvent.Cleared) return;
        var never = item.Ids.Where(id => id > 0 && !_told.Contains(id)).ToHashSet();
        _untold.UnionWith(never);
        _queue.RemoveAll(i => i.Alert.Event == PhoneEvent.Cleared && i.Ids.Overlaps(never));
    }

    // Whether a message that keeps failing is still worth trying: for as long as its alert is open, unless it only
    // informs; once the alert is over, only what matters and only for an hour after it. Called under the lock.
    private bool Kept(Item item, DateTime now) =>
        item.Ids.All(_over.ContainsKey)
            ? item.Alert.Severity >= AlertSeverity.Error && now - item.Ids.Max(id => _over[id]) < GiveUp
            : item.Alert.Severity >= AlertSeverity.Warning;

    // The message as it goes now: one that is late says when it happened. A summary says so line by line.
    private OutgoingAlert Dated(Item item)
    {
        var now = Now;
        if (item.Summary || now - item.Posted <= Late) return item.Alert;
        return item.Alert with { Message = $"At {When(item.Alert, now)}: {item.Alert.Message}" };
    }

    // When it happened, by this computer's clock; with the day, if that is not plain.
    private static string When(OutgoingAlert alert, DateTime now) =>
        alert.LastUtc.ToLocalTime().ToString(
            now - alert.LastUtc > TimeSpan.FromHours(20) ? "d MMM HH:mm" : "HH:mm", CultureInfo.CurrentCulture);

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
            var dropped = _queue.First(i => i.Alert.Severity == lowest);
            _queue.Remove(dropped);
            // As with a channel switched off: no "cleared" later for what was never told of.
            Untold(dropped);
        }
    }
}
