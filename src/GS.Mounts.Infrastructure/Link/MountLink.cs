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
using System.Collections.Concurrent;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>
/// The command pipeline of one slot (spec section 7): one thread owns the transport, serves two
/// first-in, first-out lanes, runs one exchange at a time and checks every reply.
/// </summary>
public sealed class MountLink : IMountLink, IDisposable
{
    private const string SerialFault = "serial fault: the link is recovering";

    private readonly int _slot;
    private readonly ITransport _transport;
    private readonly IMountClock _clock;
    private readonly ILinkLog _log;
    private readonly TransportClaims _claims;
    private readonly MountLinkOptions _options;
    private readonly ReplyReader _reader;
    private readonly ConcurrentQueue<MountRequest[]> _express = new();
    private readonly ConcurrentQueue<MountRequest[]> _normal = new();
    private readonly LaneRecorder _expressStatistics = new();
    private readonly LaneRecorder _normalStatistics = new();
    private readonly LinkWindowRecorder _window;
    private readonly List<Reservation> _reservations = [];
    private readonly AutoResetEvent _wake = new(false);
    // Serialises "is the link accepting work" with queuing, so nothing is queued after the final drain.
    private readonly Lock _intake = new();
    private readonly byte[] _drainBuffer = new byte[256];

    private Thread? _thread;
    private IDisposable? _claim;
    private volatile bool _stopping;
    private volatile bool _emergency;
    private volatile LinkState _state = LinkState.Disconnected;
    private int _failures;
    // When each recent recovery began, for the limit on how often a line may be reopened.
    private readonly Queue<long> _recoveries = new();
    // The mount has said it is at rest since the recovery under way began. Link thread only.
    private bool _atRest;
    // Link thread only.
    private readonly LatencyBook _latency = new();
    private long _summarisedAt;
    // Set except while the link is recovering.
    private readonly ManualResetEventSlim _recovered = new(true);
    private bool _expressSlow, _normalSlow;
    // The request that last had no reply in time. GivenUp: the wait was ended for a stop, which says nothing of the
    // line. Owed: how many of its attempts have had no reply yet; what comes late while any is owed is its reply.
    private (long Seq, RequestKind Kind, long Ticks, bool GivenUp, int Owed) _lastTimedOut;
    // The requests whose lost reply, drained line and late reply the five-minute window has counted. Health reads a
    // failed request there once, whatever its attempts (mount-health.md); the lanes' own totals count every attempt.
    // Used on the link thread alone.
    private long _timeoutCounted, _resyncCounted, _lateCounted;
    // Set from a failed exchange until one comes through with nothing behind its reply. Link thread only.
    private bool _suspect;

    /// <summary>Creates a link. Nothing is opened until <see cref="Start"/>.</summary>
    public MountLink(
        int slot, ITransport transport, IMountClock clock, ILinkLog log, TransportClaims claims,
        MountLinkOptions? options = null)
    {
        _slot = slot;
        _transport = transport;
        _clock = clock;
        _log = log;
        _claims = claims;
        _options = options ?? new MountLinkOptions();
        _window = new LinkWindowRecorder(clock.GetTimestamp, clock.TimestampFrequency);
        _reader = new ReplyReader(transport, clock, _options.MaximumDataLength);
    }

    /// <summary>Raised on the link thread, or the starting thread, when <see cref="State"/> changes.</summary>
    public event EventHandler<LinkState>? StateChanged;

    /// <summary>
    /// Raised on the link thread with true when the line is given up but the mount has not confirmed that it is at
    /// rest, and with false when it then does.
    /// </summary>
    public event EventHandler<bool>? StopConfirmationChanged;

    /// <inheritdoc />
    public LinkState State => _state;

    /// <inheritdoc />
    public LinkStatistics Statistics => new(_expressStatistics.Snapshot(), _normalStatistics.Snapshot());

    /// <inheritdoc />
    public void ResetStatistics()
    {
        _expressStatistics.Reset();
        _normalStatistics.Reset();
    }

    /// <inheritdoc />
    public LinkWindow? Window => _window.Snapshot(_options.InitialRoundTrip);

    /// <summary>Claims and opens the transport and starts the link thread.</summary>
    public void Start()
    {
        if (_thread is not null) throw new InvalidOperationException("The link has already started");
        if (_transport.ExclusiveKey is { } key) _claim = _claims.Claim(key, _slot);
        try
        {
            _transport.Open();
        }
        catch
        {
            _claim?.Dispose();
            _claim = null;
            throw;
        }
        SetState(LinkState.Connected);
        _summarisedAt = _clock.GetTimestamp();
        _thread = new Thread(Run) { IsBackground = true, Name = $"Link-{_slot}", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <inheritdoc />
    public void Submit(MountRequest request) => SubmitGroup([request]);

    /// <inheritdoc />
    public void SubmitGroup(IReadOnlyList<MountRequest> requests)
    {
        if (requests.Count == 0) return;
        var lane = requests[0].Lane;
        if (requests.Any(r => r.Lane != lane))
            throw new ArgumentException("A group must use one lane", nameof(requests));

        var group = requests.ToArray();
        foreach (var request in group) request.QueuedTicks = _clock.GetTimestamp();

        if (_emergency)
        {
            foreach (var request in group)
            {
                if (request.Kind == RequestKind.Stop) WriteEmergency(request);
                else Fail(request, "link shut down");
            }
            return;
        }
        var refusal = "not connected";
        lock (_intake)
        {
            if (!_stopping && _state != LinkState.Disconnected)
            {
                // While recovering only stops and questions are taken: anything else would move the mount after it
                // was stopped. A question waits its turn, so its answer shows that the stops have gone.
                if (_state != LinkState.SerialFault
                    || group.All(r => r.Kind is RequestKind.Stop or RequestKind.Query))
                {
                    (lane == Lane.Express ? _express : _normal).Enqueue(group);
                    _wake.Set();
                    return;
                }
                refusal = SerialFault;
            }
        }
        foreach (var request in group) Fail(request, refusal);
    }

    /// <inheritdoc />
    public IDisposable ReserveExpress(long dueTimestamp)
    {
        var reservation = new Reservation(this, dueTimestamp);
        lock (_reservations) _reservations.Add(reservation);
        return reservation;
    }

    /// <inheritdoc />
    public void EmergencyShutdown(Action submitStops, TimeSpan deadline)
    {
        lock (_intake) _stopping = true;
        _wake.Set();
        // If the thread is stuck in the transport past half the deadline, the stops are written anyway:
        // a garbled line is a lesser risk than a mount left moving.
        if (_thread is not null && _thread != Thread.CurrentThread) _thread.Join(deadline / 2);
        FailQueued("link shut down");
        _emergency = true;
        try
        {
            submitStops();
        }
        finally
        {
            SetState(LinkState.Disconnected);
        }
    }

    /// <summary>Stops the thread, fails queued requests and closes the transport.</summary>
    public void Dispose()
    {
        // A mount being stopped over a line being reopened is not abandoned half way.
        if (_thread != Thread.CurrentThread) _recovered.Wait(_options.LongestRecovery);
        lock (_intake) _stopping = true;
        _wake.Set();
        if (_thread is not null && _thread != Thread.CurrentThread) _thread.Join(TimeSpan.FromSeconds(5));
        FailQueued("link closed");
        if (_thread is null || !_thread.IsAlive) Summarise();
        if (_transport.IsOpen) _transport.Close();
        _claim?.Dispose();
        _claim = null;
        SetState(LinkState.Disconnected);
    }

    private void Run()
    {
        while (!_stopping)
        {
            if (_options.SummaryInterval is { } often && _clock.GetElapsedTime(_summarisedAt, _clock.GetTimestamp()) >= often)
                Summarise();
            if (_express.TryDequeue(out var group) || TryTakeNormal(out group))
            {
                Process(group);
                if (_failures >= _options.FaultAfter && !_stopping) Recover();
                continue;
            }
            // A held normal request is re-examined every millisecond; otherwise wait for work.
            _wake.WaitOne(_normal.IsEmpty ? 100 : 1);
        }
    }

    private bool TryTakeNormal(out MountRequest[] group)
    {
        group = [];
        if (!_normal.TryPeek(out var next)) return false;
        var expected = (_normalStatistics.AverageRoundTrip * 1.5 ?? _options.InitialRoundTrip) * next.Length;
        var now = _clock.GetTimestamp();
        lock (_reservations)
        {
            _reservations.RemoveAll(r => _clock.GetElapsedTime(r.Due, now) > _options.ReservationExpiry);
            if (_reservations.Exists(r => _clock.GetElapsedTime(now, r.Due) < expected)) return false;
        }
        return _normal.TryDequeue(out group!);
    }

    private void Process(MountRequest[] group)
    {
        var started = _clock.GetTimestamp();
        var answered = 0;
        for (var i = 0; i < group.Length; i++)
        {
            if (_stopping)
            {
                for (; i < group.Length; i++) Fail(group[i], "link shut down");
                return;
            }
            if (Execute(group[i], first: i == 0))
            {
                // What a pulse may have to wait for.
                if (++answered == group.Length && group[0].Kind == RequestKind.Poll)
                    _window.Poll(_clock.GetElapsedTime(started, _clock.GetTimestamp()));
                continue;
            }
            for (i++; i < group.Length; i++) Fail(group[i], "abandoned after an earlier failure in its group");
        }
    }

    /// <summary>Runs one request, with its retries. True when the mount gave a valid answer.</summary>
    private bool Execute(MountRequest request, bool first, bool once = false)
    {
        var statistics = Recorder(request.Lane);
        var wait = _clock.GetElapsedTime(request.QueuedTicks, _clock.GetTimestamp());
        statistics.QueueWait(wait);
        // How soon pulses go: the first command of each. The rest of a group waits on the group's own exchanges, and
        // stops sent together wait on one another.
        _window.Request(request.Lane, first && request.Kind == RequestKind.Pulse ? wait : null);
        ReportLaneHealth(request, wait);
        var retries = request.Kind is RequestKind.Query or RequestKind.Set or RequestKind.Stop
            ? request.Retry.MaxRetries
            : 0;

        if (once) retries = 0;

        var sentAgain = false;
        for (var attempt = 0; ; attempt++)
        {
            // A second try is given all the time asked: the first may have been given too little.
            var response = Exchange(request, statistics, learnt: attempt == 0, out var secondReply, out var abandoned);
            if (abandoned)
            {
                // A question is asked again after the stop; a poll is simply missed. Neither says the line is poor.
                if (request.Kind == RequestKind.Query)
                {
                    (request.Lane == Lane.Express ? _express : _normal).Enqueue([request]);
                    return true;
                }
                request.CompleteTicks = _clock.GetTimestamp();
                request.Done.TrySetResult(response);
                return false;
            }
            // The line is clear now, so what may be retried is asked once more without using up an attempt.
            if (secondReply && !sentAgain && !_stopping && !StopWaiting(request)
                && request.Kind is RequestKind.Query or RequestKind.Set)
            {
                sentAgain = true;
                attempt--;
                statistics.Retry();
                continue;
            }
            var answered = response.Status is ReplyStatus.Ok or ReplyStatus.DeviceError;
            // A refused stop is not an answer to settle for: it is asked again.
            var refusedStop = request.Kind == RequestKind.Stop && response.Status == ReplyStatus.DeviceError;
            // A stop that is waiting does not wait for another try of what has had no answer: a line that has gone
            // silent would hold it for every attempt.
            if ((answered && !refusedStop) || attempt >= retries || _stopping || StopWaiting(request))
            {
                // A flagged reply is usable, but the line still needed recovery.
                request.CompleteTicks = _clock.GetTimestamp();
                var trip = _clock.GetElapsedTime(request.SendStartTicks, request.CompleteTicks);
                if (answered)
                {
                    statistics.RoundTrip(trip);
                    _window.RoundTrip(trip);
                }
                CountFailure(answered);
                _log.Add(new LinkLogEntry(_slot, LinkEvent.Completed, request.Seq, request.Kind, response.Status,
                    request.CompleteTicks, trip, response.Data, request.Payload));
                request.Done.TrySetResult(response);
                return answered;
            }
            statistics.Retry();
        }
    }

    private MountResponse Exchange(MountRequest request, LaneRecorder statistics, bool learnt, out bool secondReply,
        out bool abandoned)
    {
        secondReply = false;
        abandoned = false;
        try
        {
            DrainLateReply(statistics);
            request.FirstByteTicks = 0;
            request.SendStartTicks = _clock.GetTimestamp();
            _log.Add(new LinkLogEntry(_slot, LinkEvent.Sent, request.Seq, request.Kind, ReplyStatus.Ok,
                request.SendStartTicks, TimeSpan.Zero, request.Payload));
            _transport.Write(request.Payload);
            request.SendEndTicks = _clock.GetTimestamp();

            // Only a read is given up for a stop: it can be asked again, and tells nothing that a stop depends on.
            var wait = learnt && _options.ReplyWaitFloor is { } floor && LatencyBook.IsRead(request)
                ? _latency.Wait(request, floor)
                : request.FirstByteTimeout;
            var reply = _reader.Read(request, wait,
                request.Kind is RequestKind.Query or RequestKind.Poll && _state != LinkState.SerialFault
                    ? () => StopOverdue(request)
                    : null);
            if (reply.Abandoned)
            {
                abandoned = true;
                // Its reply may yet come.
                _suspect = true;
                _lastTimedOut = (request.Seq, request.Kind, request.SendEndTicks, true, Owed(request));
                return new MountResponse(request.Seq, ReplyStatus.NoReply, reply.Raw, "given up for a stop");
            }
            if (reply.Status == ReplyStatus.Ok && LatencyBook.IsRead(request) && request.FirstByteTicks > request.SendEndTicks)
                _latency.Add(request, _clock.GetElapsedTime(request.SendEndTicks, request.FirstByteTicks));
            if (reply.Status is ReplyStatus.NoReply or ReplyStatus.Partial)
            {
                statistics.Timeout();
                if (FirstOf(ref _timeoutCounted, request.Seq)) _window.Timeout();
                _lastTimedOut = (request.Seq, request.Kind, request.SendEndTicks, false, Owed(request));
            }
            if (reply.Status is not (ReplyStatus.Ok or ReplyStatus.DeviceError) || reply.Flagged)
            {
                _suspect = true;
                statistics.Resync();
                if (FirstOf(ref _resyncCounted, request.Seq)) _window.Resync();
                Drain(Min(request.GapTimeout * 2, _options.MaximumQuiet));
            }
            // Pulses and stops are not held up; the line stays suspect until another request has checked it.
            else if (_suspect && request.Kind is not (RequestKind.Pulse or RequestKind.Stop))
            {
                var extra = Drain(_options.SecondReplyWait);
                secondReply = Array.Exists(extra, b => b != 0);
                if (secondReply) return RefuseSecondReply(request, statistics, [.. reply.Raw, .. extra]);
                _suspect = false;
            }
            var data = reply.Status is ReplyStatus.Ok or ReplyStatus.DeviceError ? reply.Data : reply.Raw;
            return new MountResponse(request.Seq, reply.Status, data) { Flagged = reply.Flagged };
        }
        catch (Exception e)
        {
            // Transports and their drivers throw many types; none may end the link thread.
            _suspect = true;
            statistics.Resync();
            if (FirstOf(ref _resyncCounted, request.Seq)) _window.Resync();
            return new MountResponse(request.Seq, ReplyStatus.NoReply, [], e.Message);
        }
    }

    // A stop is in the express lane and the request in hand is not one: its next attempt is not to be made first.
    private bool StopWaiting(MountRequest request) =>
        request.Kind != RequestKind.Stop && !_express.IsEmpty && _express.Any(group => group[0].Kind == RequestKind.Stop);

    private bool StopOverdue(MountRequest waiting) =>
        !_express.IsEmpty
        && _clock.GetElapsedTime(waiting.SendEndTicks, _clock.GetTimestamp()) >= _options.PreemptAfter
        && _express.Any(group => group[0].Kind == RequestKind.Stop);

    // A reply that is followed by another answered an earlier command: which of the two is this command's cannot be
    // told from either, so neither is passed on.
    private MountResponse RefuseSecondReply(MountRequest request, LaneRecorder statistics, byte[] bytes)
    {
        var now = _clock.GetTimestamp();
        statistics.Resync();
        statistics.LateReply();
        // The reply that came first was late for the request that last had none, where one is still owed: it is
        // counted for that request, once, as a drained one is, and not again for the command it came in front of.
        // The reply to a read given up for a stop was not late by the line's doing.
        var late = _lastTimedOut.Seq != 0 ? _lastTimedOut.Seq : request.Seq;
        if (!_lastTimedOut.GivenUp && FirstOf(ref _lateCounted, late))
        {
            _window.Resync();
            _window.LateReply();
        }
        _log.Add(new LinkLogEntry(_slot, LinkEvent.LateReply, request.Seq, request.Kind, ReplyStatus.Overrun, now,
            _clock.GetElapsedTime(request.SendStartTicks, now), bytes));
        LateReplyCame();
        return new MountResponse(request.Seq, ReplyStatus.Overrun, bytes, "a second reply followed");
    }

    private void DrainLateReply(LaneRecorder statistics)
    {
        if (_transport.BytesToRead <= 0) return;
        var bytes = Drain(TimeSpan.Zero);
        var now = _clock.GetTimestamp();
        var (seq, kind, ticks, givenUp, _) = _lastTimedOut;
        statistics.Resync();
        // Bytes nobody asked for are counted each time. A late reply is counted once for its request, and not at all
        // when the wait for it was given up for a stop.
        var counted = seq == 0 || (!givenUp && FirstOf(ref _lateCounted, seq));
        if (counted) _window.Resync();
        if (seq != 0)
        {
            _latency.Clear();
            statistics.LateReply();
            if (counted) _window.LateReply();
        }
        _log.Add(new LinkLogEntry(_slot, seq == 0 ? LinkEvent.Drained : LinkEvent.LateReply, seq, kind,
            ReplyStatus.NoReply, now, seq == 0 ? TimeSpan.Zero : _clock.GetElapsedTime(ticks, now), bytes));
        LateReplyCame();
    }

    // One more attempt of this request has had no reply. Another request's are waited for no longer.
    private int Owed(MountRequest request) => _lastTimedOut.Seq == request.Seq ? _lastTimedOut.Owed + 1 : 1;

    // One of the replies owed has come. A request tried twice may have another on its way: the request is remembered
    // until none is owed, so that the next is known for its reply too. After that, what comes is nobody's.
    private void LateReplyCame()
    {
        if (--_lastTimedOut.Owed <= 0) _lastTimedOut = default;
    }

    // True the first time a request is counted for something; its later attempts are the same failure.
    private static bool FirstOf(ref long counted, long seq)
    {
        if (counted == seq) return false;
        counted = seq;
        return true;
    }

    /// <summary>Reads and discards until the line has been silent for <paramref name="quiet"/>.</summary>
    private byte[] Drain(TimeSpan quiet)
    {
        var discarded = new List<byte>();
        var start = _clock.GetTimestamp();
        while (_clock.GetElapsedTime(start, _clock.GetTimestamp()) < _options.MaximumDrain)
        {
            if (quiet == TimeSpan.Zero && _transport.BytesToRead <= 0) break;
            var count = _transport.Read(_drainBuffer, quiet);
            if (count == 0) break;
            discarded.AddRange(_drainBuffer.AsSpan(0, count));
        }
        return [.. discarded];
    }

    private void CountFailure(bool answered)
    {
        if (answered)
        {
            _failures = 0;
            if (_state == LinkState.Degraded) SetState(LinkState.Connected);
            return;
        }
        _failures++;
        if (_state == LinkState.Connected && _failures >= _options.DegradedAfter) SetState(LinkState.Degraded);
    }

    /// <summary>Logs a change between a healthy and a slow lane (spec section 7.7).</summary>
    private void ReportLaneHealth(MountRequest request, TimeSpan wait)
    {
        var express = request.Lane == Lane.Express;
        var slow = (express ? _express : _normal).Count > 10 || wait > TimeSpan.FromMilliseconds(100);
        ref var current = ref express ? ref _expressSlow : ref _normalSlow;
        if (slow == current) return;
        current = slow;
        _log.Add(new LinkLogEntry(_slot, slow ? LinkEvent.LaneSlow : LinkEvent.LaneRecovered, request.Seq,
            request.Kind, ReplyStatus.Ok, _clock.GetTimestamp(), wait, []));
    }

    /// <summary>
    /// Stops the mount, reopens the transport, stops it again and resumes (spec section 7.6). A mount that does
    /// not confirm the second stop is given up: it cannot be said to be at rest.
    /// </summary>
    private void Recover()
    {
        _recovered.Reset();
        try
        {
            RecoverLine();
        }
        finally
        {
            _recovered.Set();
        }
    }

    private void Summarise()
    {
        _summarisedAt = _clock.GetTimestamp();
        if (_options.SummaryInterval is null) return;
        var reads = _latency.Summary();
        var extra = _options.SummaryExtra?.Invoke();
        if (string.IsNullOrEmpty(extra)) extra = null;
        if (reads is null && extra is null) return;
        // The extra starts with a bar that joins it to the reads; with no reads it begins the line.
        var summary = reads is null ? extra![1..] : reads + extra;
        _log.Add(new LinkLogEntry(_slot, LinkEvent.Summary, 0, RequestKind.Query, ReplyStatus.Ok, _summarisedAt,
            TimeSpan.Zero, System.Text.Encoding.UTF8.GetBytes(summary)));
    }

    private void RecoverLine()
    {
        Summarise();
        _atRest = false;
        SetState(LinkState.SerialFault);
        // Waits for a submission that saw the old state: after this nothing but a stop is queued.
        lock (_intake) { }
        try
        {
            var tooMany = TooManyRecoveries();
            // What was waiting was meant for a mount not yet stopped; questions go on waiting.
            for (var left = _normal.Count; left > 0 && _normal.TryDequeue(out var waiting); left--)
            {
                if (waiting.All(r => r.Kind == RequestKind.Query)) _normal.Enqueue(waiting);
                else foreach (var request in waiting) Fail(request, SerialFault);
            }
            // These go over the faulty line, so a failure here does not stop the reopen.
            if (_options.Safety is null) SendStops();
            else StopOnTheLine();
            // A line that keeps failing is not reopened again, but the mount was still sent its stops above.
            if (tooMany) throw new IOException(
                $"the link failed {_options.MaximumRecoveries} times within {_options.RecoveryWindow.TotalMinutes:0.#} minutes");
            ReopenAndStop();
            CheckMount();
            _failures = 0;
            SetState(LinkState.Connected);
        }
        catch (Exception e)
        {
            // Any failure here, whatever its type, must end in a disconnected slot rather than a dead thread.
            // Before the mount is given up, one last try to stop it, over whatever line there is.
            var failed = _clock.GetTimestamp();
            LastStop();
            var why = e.Message;
            // The stop may be confirmed long after: what failed then, such as a port that was not there, may be well by
            // now, and is not to be read as so still.
            if (_options.Safety is not null && !_atRest && StopUntilConfirmed(e.Message))
                why = $"{e.Message}, {_clock.GetElapsedTime(failed, _clock.GetTimestamp()).TotalSeconds:0} s ago. " +
                      "The mount has answered since and confirmed that it has stopped";
            // Said why before it is said to be given up, so that whoever sees that can read this.
            _log.Add(new LinkLogEntry(_slot, LinkEvent.ReopenFailed, 0, RequestKind.Stop, ReplyStatus.NoReply,
                _clock.GetTimestamp(), TimeSpan.Zero,
                System.Text.Encoding.UTF8.GetBytes($"Gave up the connection: {why}")));
            lock (_intake) SetState(LinkState.Disconnected);
            FailQueued("not connected: " + e.Message);
            _claim?.Dispose();
            _claim = null;
        }
    }

    // The last attempt to stop the mount before it is given up: the driver's stops are written without waiting for
    // answers, over the line as it is, reopened first if it is closed. Nothing here may throw.
    private void LastStop()
    {
        try
        {
            if (!_transport.IsOpen)
            {
                try { _transport.Open(); }
                catch (Exception) { /* the stops are still tried, and fail one by one below */ }
            }
            _options.EmergencyStop?.Invoke();
            while (_express.TryDequeue(out var group))
            {
                foreach (var request in group)
                {
                    if (request.Kind == RequestKind.Stop) WriteEmergency(request);
                    else Fail(request, SerialFault);
                }
            }
        }
        catch (Exception e)
        {
            _log.Add(new LinkLogEntry(_slot, LinkEvent.ReopenFailed, 0, RequestKind.Stop, ReplyStatus.NoReply,
                _clock.GetTimestamp(), TimeSpan.Zero, System.Text.Encoding.UTF8.GetBytes("last stop failed: " + e.Message)));
        }
    }

    // Counts this recovery; true when the line has been recovered too often lately to be trusted again.
    private bool TooManyRecoveries()
    {
        var now = _clock.GetTimestamp();
        while (_recoveries.Count > 0 && _clock.GetElapsedTime(_recoveries.Peek(), now) > _options.RecoveryWindow)
            _recoveries.Dequeue();
        _recoveries.Enqueue(now);
        return _recoveries.Count > _options.MaximumRecoveries;
    }

    // Reopens the transport and has the mount confirm its stops, trying again after a wait that doubles. Each failed
    // attempt is logged; the last one's failure is thrown, and the caller gives the mount up.
    private void ReopenAndStop()
    {
        var wait = _options.ReopenDelay;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (_transport.IsOpen) _transport.Close();
                _transport.Open();
                _failures = 0;
                if (!StoppedOnTheNewLine()) throw new IOException("the mount did not confirm that it stopped");
                return;
            }
            catch (Exception e) when (attempt < _options.ReopenAttempts && !_stopping)
            {
                _log.Add(new LinkLogEntry(_slot, LinkEvent.ReopenAttempt, 0, RequestKind.Stop, ReplyStatus.NoReply,
                    _clock.GetTimestamp(), TimeSpan.Zero,
                    System.Text.Encoding.UTF8.GetBytes($"attempt {attempt} of {_options.ReopenAttempts}: {e.Message}")));
                Thread.Sleep(wait);
                wait *= 2;
            }
        }
    }

    private bool StoppedOnTheNewLine()
    {
        if (_options.Safety is null) return SendStops();
        if (StopRound("reopened line")) return true;
        Thread.Sleep(_options.SafeStopDelays.Count > 1 ? _options.SafeStopDelays[1] : TimeSpan.Zero);
        return StopRound("reopened line");
    }

    // Rounds of stops over the line that failed, which may still carry a command even when no reply comes back whole.
    private void StopOnTheLine()
    {
        foreach (var delay in _options.SafeStopDelays)
        {
            if (_stopping) return;
            Thread.Sleep(delay);
            if (StopRound("failed line")) return;
        }
    }

    // One round: every stop once, then whether the mount says it is at rest. The rounds are the retries.
    private bool StopRound(string where)
    {
        var accepted = SendStops(once: true);
        var rest = Ask(_options.Safety!.BuildRestCheck(), once: true) is { } answers && Judged(answers);
        _atRest |= rest;
        _log.Add(new LinkLogEntry(_slot, LinkEvent.SafeStop, 0, RequestKind.Stop, ReplyStatus.Ok,
            _clock.GetTimestamp(), TimeSpan.Zero,
            System.Text.Encoding.UTF8.GetBytes($"{where}|accepted:{accepted}|at rest:{rest}")));
        return rest;

        bool Judged(MountResponse[] answers)
        {
            try
            {
                return _options.Safety!.IsAtRest(answers);
            }
            catch (Exception)
            {
                // An answer that cannot be read says nothing of rest.
                return false;
            }
        }
    }

    // The answers to every question, or null if one went unanswered.
    private MountResponse[]? Ask(IReadOnlyList<MountRequest> questions, bool once = false)
    {
        var answers = new MountResponse[questions.Count];
        for (var i = 0; i < questions.Count; i++)
        {
            questions[i].QueuedTicks = _clock.GetTimestamp();
            Execute(questions[i], first: true, once);
            answers[i] = questions[i].Done.Task.Result;
            if (!answers[i].IsOk) return null;
        }
        return answers;
    }

    // A mount that was switched off and on is at rest, but no longer where it was said to be.
    private void CheckMount()
    {
        if (_options.Safety is not { } safety) return;
        var answers = Ask(safety.BuildMountCheck())
                      ?? throw new IOException("the mount did not answer over the reopened line");
        if (safety.MountLost(answers) is { } why) throw new IOException(why);
    }

    // A mount that may be moving is not left: the line is opened and the stops sent, again and again, until it says
    // it is at rest or the link is closed. Only stops are taken meanwhile. True if it said so.
    private bool StopUntilConfirmed(string why)
    {
        _log.Add(new LinkLogEntry(_slot, LinkEvent.StopUnconfirmed, 0, RequestKind.Stop, ReplyStatus.NoReply,
            _clock.GetTimestamp(), TimeSpan.Zero,
            System.Text.Encoding.UTF8.GetBytes("the mount may still be moving: " + why)));
        TellOfStop(unconfirmed: true);
        // Closing the link ends this, and need not wait for it.
        _recovered.Set();
        var last = _clock.GetTimestamp();
        while (!_stopping)
        {
            RefuseAllButStops();
            if (_clock.GetElapsedTime(last, _clock.GetTimestamp()) >= _options.UnconfirmedStopInterval)
            {
                try
                {
                    if (!_transport.IsOpen) _transport.Open();
                    if (StopRound("unconfirmed"))
                    {
                        TellOfStop(unconfirmed: false);
                        return true;
                    }
                    _transport.Close();
                }
                catch (Exception e)
                {
                    System.Diagnostics.Trace.TraceWarning("Trying to stop the mount of slot {0}: {1}", _slot, e.Message);
                }
                last = _clock.GetTimestamp();
            }
            _wake.WaitOne(10);
        }
        return false;
    }

    private void RefuseAllButStops()
    {
        while (_normal.TryDequeue(out var group))
            foreach (var request in group) Fail(request, SerialFault);
        for (var left = _express.Count; left > 0 && _express.TryDequeue(out var group); left--)
        {
            if (group.All(r => r.Kind == RequestKind.Stop)) _express.Enqueue(group);
            else foreach (var request in group) Fail(request, SerialFault);
        }
    }

    private void TellOfStop(bool unconfirmed)
    {
        try
        {
            StopConfirmationChanged?.Invoke(this, unconfirmed);
        }
        catch (Exception e)
        {
            _log.Add(new LinkLogEntry(_slot, LinkEvent.ListenerFailed, 0, RequestKind.Stop, ReplyStatus.Ok,
                _clock.GetTimestamp(), TimeSpan.Zero, System.Text.Encoding.UTF8.GetBytes(e.Message)));
        }
    }

    // Asks the driver for its stops and runs them. True if the mount accepted every one.
    private bool SendStops(bool once = false)
    {
        _options.EmergencyStop?.Invoke();
        // A driver that should have sent stops and sent none has stopped nothing.
        var stopped = _options.EmergencyStop is null || !_express.IsEmpty;
        while (_express.TryDequeue(out var group))
        {
            foreach (var request in group)
            {
                if (request.Kind != RequestKind.Stop) Fail(request, SerialFault);
                else stopped &= Execute(request, first: true, once) && request.Done.Task.Result.IsOk;
            }
        }
        return stopped;
    }

    private void WriteEmergency(MountRequest request)
    {
        try
        {
            request.SendStartTicks = _clock.GetTimestamp();
            _transport.Write(request.Payload);
            request.SendEndTicks = _clock.GetTimestamp();
            _log.Add(new LinkLogEntry(_slot, LinkEvent.Sent, request.Seq, request.Kind, ReplyStatus.Ok,
                request.SendStartTicks, TimeSpan.Zero, request.Payload));
            // No reply is read: the process is ending.
            request.Done.TrySetResult(new MountResponse(request.Seq, ReplyStatus.NoReply, [], "sent during shutdown"));
        }
        catch (Exception e)
        {
            // One failed stop must not prevent the next.
            Fail(request, e.Message);
        }
    }

    private void FailQueued(string reason)
    {
        while (_express.TryDequeue(out var group) || _normal.TryDequeue(out group))
            foreach (var request in group) Fail(request, reason);
    }

    private void Fail(MountRequest request, string reason)
    {
        request.CompleteTicks = _clock.GetTimestamp();
        request.Done.TrySetResult(new MountResponse(request.Seq, ReplyStatus.NoReply, [], reason));
    }

    private void SetState(LinkState state)
    {
        if (_state == state) return;
        _state = state;
        foreach (EventHandler<LinkState> listener in StateChanged?.GetInvocationList() ?? [])
        {
            try
            {
                listener(this, state);
            }
            catch (Exception e)
            {
                // A listener's fault is its own; the link keeps running.
                _log.Add(new LinkLogEntry(_slot, LinkEvent.ListenerFailed, 0, RequestKind.Query, ReplyStatus.Ok,
                    _clock.GetTimestamp(), TimeSpan.Zero, System.Text.Encoding.UTF8.GetBytes(e.Message)));
            }
        }
    }

    private LaneRecorder Recorder(Lane lane) => lane == Lane.Express ? _expressStatistics : _normalStatistics;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private sealed class Reservation(MountLink link, long due) : IDisposable
    {
        public long Due { get; } = due;

        public void Dispose()
        {
            lock (link._reservations) link._reservations.Remove(this);
            link._wake.Set();
        }
    }
}
