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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GS.Mounts.Infrastructure.Pulse;

/// <summary>
/// Times the guide pulses of one axis on its own thread (spec section 8). One pulse is pending or active
/// at a time.
/// </summary>
public sealed class PulseWorker : IDisposable
{
    /// <summary>Longest pulse accepted.</summary>
    public const int MaximumMilliseconds = 30_000;

    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);

    private sealed class Job(double rate, int milliseconds, int backlash, long received, long locked, long queued)
    {
        public long Received { get; } = received;
        public long Locked { get; } = locked;
        public long Queued { get; } = queued;
        public long Woke { get; set; }
        public long Sent { get; set; }
        public int Backlash { get; } = backlash;
        public double Rate { get; } = rate;
        public int Milliseconds { get; } = milliseconds;
        public CancellationTokenSource Cancel { get; } = new();
        public ManualResetEventSlim Started { get; } = new();
        public Exception? StartFailure { get; set; }
        public PulseEnd End { get; set; } = PulseEnd.Restore;
    }

    private readonly Axis _axis;
    private readonly IAxisMountDriver _driver;
    private readonly IMountLink _link;
    private readonly IMountClock _clock;
    private readonly IHighResolutionWaiter _waiter;
    private readonly Func<int, TimeSpan> _wireTime;
    private readonly Func<double> _desiredTrackingRate;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _ready = new(false);
    private readonly Thread _thread;
    private Job? _job;
    private bool _stopping;

    /// <summary>Starts the worker thread.</summary>
    /// <param name="axis">Axis served.</param>
    /// <param name="driver">Builds and submits the commands.</param>
    /// <param name="link">Receives the reservation for the restore.</param>
    /// <param name="clock">Clock.</param>
    /// <param name="waiter">Precise waits.</param>
    /// <param name="wireTime">Time a number of bytes takes to reach the mount.</param>
    /// <param name="desiredTrackingRate">The tracking rate wanted now, read when the pulse ends.</param>
    /// <param name="logger">Log for faults.</param>
    public PulseWorker(
        Axis axis, IAxisMountDriver driver, IMountLink link, IMountClock clock, IHighResolutionWaiter waiter,
        Func<int, TimeSpan> wireTime, Func<double> desiredTrackingRate, ILogger? logger = null)
    {
        _axis = axis;
        _driver = driver;
        _link = link;
        _clock = clock;
        _waiter = waiter;
        _wireTime = wireTime;
        _desiredTrackingRate = desiredTrackingRate;
        _logger = logger ?? NullLogger.Instance;
        _thread = new Thread(Run) { IsBackground = true, Name = $"Pulse-{axis}", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Raised on the pulse thread when a pulse could not be ended and the axis was stopped.</summary>
    public event EventHandler<string>? Faulted;

    /// <summary>A pulse is pending or active.</summary>
    public bool IsPulsing
    {
        get { lock (_gate) return _job is not null; }
    }

    /// <summary>Set while no pulse is pending or active.</summary>
    public ManualResetEventSlim Idle { get; } = new(true);

    /// <summary>
    /// Raised on the pulse thread when a pulse has finished, after <see cref="LastPulse"/> is set. A handler
    /// must not block.
    /// </summary>
    public event EventHandler<PulseRecord>? Completed;

    /// <summary>
    /// Raised on the pulse thread before a pulse's start command is sent, so that the log has it ahead of what it
    /// sends. A handler must not block.
    /// </summary>
    public event EventHandler<PulseRecord>? Starting;

    /// <summary>The most recent finished pulse.</summary>
    public PulseRecord? LastPulse { get; private set; }

    /// <summary>
    /// Starts a pulse and returns once the mount has taken the start command, so that
    /// <see cref="IsPulsing"/> is true for the caller.
    /// </summary>
    /// <exception cref="InvalidOperationException">A pulse is already running, or the worker has stopped.</exception>
    /// <exception cref="MountException">The start command failed.</exception>
    /// <param name="guideRateDegreesPerSecond">Signed rate added to tracking.</param>
    /// <param name="milliseconds">How long the pulse lasts, backlash included.</param>
    /// <param name="backlashMilliseconds">The part of that added to take up backlash.</param>
    /// <param name="receivedTicks">When the request arrived, by the clock; 0 if not known.</param>
    /// <param name="lockedTicks">When the lock was held, by the clock; 0 if not known.</param>
    public void Pulse(
        double guideRateDegreesPerSecond, int milliseconds, int backlashMilliseconds = 0, long receivedTicks = 0,
        long lockedTicks = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(milliseconds, MaximumMilliseconds);

        Job job;
        lock (_gate)
        {
            if (_stopping) throw new InvalidOperationException($"The {_axis} pulse worker has stopped");
            if (_job is not null) throw new InvalidOperationException($"A pulse is already active on {_axis}");
            if (milliseconds == 0) return;
            // One reading of the clock, and nothing else, before the worker is woken.
            _job = job = new Job(
                guideRateDegreesPerSecond, milliseconds, backlashMilliseconds, receivedTicks, lockedTicks,
                _clock.GetTimestamp());
            Idle.Reset();
        }
        _ready.Set();
        if (!job.Started.Wait(ReplyTimeout))
            throw new MountException($"The {_axis} pulse did not start in time", ReplyStatus.NoReply);
        if (job.StartFailure is { } failure) throw failure;
    }

    /// <summary>Ends the active pulse early.</summary>
    public void Cancel(PulseEnd end)
    {
        lock (_gate)
        {
            if (_job is null) return;
            // A stop request outranks a restore that is already pending.
            if (end == PulseEnd.StopAxis) _job.End = end;
            _job.Cancel.Cancel();
        }
    }

    /// <summary>Stops the axis if a pulse is active, and stops the thread.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopping) return;
            _stopping = true;
        }
        Cancel(PulseEnd.StopAxis);
        _ready.Set();
        _thread.Join(ReplyTimeout + ReplyTimeout);
    }

    private void Run()
    {
        while (true)
        {
            _ready.WaitOne();
            var woke = _clock.GetTimestamp();
            Job? job;
            lock (_gate) job = _job;
            if (job is not null) job.Woke = woke;
            if (job is not null) Execute(job);
            lock (_gate)
            {
                if (_stopping && _job is null) return;
            }
        }
    }

    private void Execute(Job job)
    {
        var actual = 0.0;
        double? elapsed = null;
        var rejected = false;
        var refused = false;
        try
        {
            try
            {
                Starting?.Invoke(this,
                    new PulseRecord(_axis, job.Milliseconds, 0, job.Rate, false, job.Backlash));
            }
            catch (Exception e)
            {
                _logger.LogError(e, "A pulse record was not delivered");
            }
            if (_driver is IGoToPulse byGoTo && byGoTo.PulsesByGoTo(_axis))
            {
                var began = _clock.GetTimestamp();
                Func<CancellationToken, double> arrival;
                try
                {
                    arrival = byGoTo.StartPulseGoTo(_axis, job.Rate, job.Milliseconds);
                }
                catch (MountException e)
                {
                    rejected = refused = true;
                    Refuse(job, e.Message, e.Status);
                    return;
                }
                job.Started.Set();
                try
                {
                    actual = arrival(job.Cancel.Token);
                }
                catch (OperationCanceledException)
                {
                    rejected = true;
                }
                elapsed = _clock.GetElapsedTime(began, _clock.GetTimestamp()).TotalMilliseconds;
                // A goto leaves the axis at rest, or still going if cancelled: end it as any other pulse is ended.
                End(job, rejectedStart: false);
                return;
            }
            IReadOnlyList<MountRequest> start;
            try
            {
                start = _driver.PulseStart(_axis, job.Rate);
            }
            catch (MountException e)
            {
                rejected = refused = true;
                Refuse(job, e.Message, e.Status);
                return;
            }
            if (FirstFailure(start) is { } failure)
            {
                rejected = refused = true;
                Refuse(job, failure.Message ?? failure.Status.ToString(), failure.Status);
                return;
            }
            var startArrival = Arrival(start[0]);
            job.Sent = start[0].SendEndTicks;
            job.Started.Set();

            // Send early by the wire time, assuming the restore is the same size as the start.
            var due = startArrival + Ticks(TimeSpan.FromMilliseconds(job.Milliseconds) - _wireTime(start[0].Payload.Length));
            bool completed;
            using (_link.ReserveExpress(due))
            {
                completed = _waiter.WaitUntil(due, job.Cancel.Token);
                var restore = End(job, rejectedStart: false);
                if (restore is not null)
                    actual = _clock.GetElapsedTime(startArrival, Arrival(restore)).TotalMilliseconds;
            }
            rejected = !completed;
        }
        catch (Exception e)
        {
            rejected = true;
            job.StartFailure ??= e;
            Fault($"The {_axis} pulse failed: {e.Message}", e);
        }
        finally
        {
            var record = new PulseRecord(
                _axis, job.Milliseconds, actual, job.Rate, rejected, job.Backlash, refused, elapsed,
                job.Received, job.Locked, job.Queued, job.Woke, job.Sent);
            LastPulse = record;
            lock (_gate)
            {
                _job = null;
                Idle.Set();
            }
            job.Started.Set();
            try
            {
                Completed?.Invoke(this, record);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "A pulse record was not delivered");
            }
        }
    }

    private void Refuse(Job job, string reason, ReplyStatus status)
    {
        job.StartFailure = new MountException($"The {_axis} pulse could not start: {reason}", status);
        // The mount may have received the command even though no valid reply came back.
        End(job, rejectedStart: true);
    }

    /// <summary>Restores tracking, or stops the axis. Returns the restore request that succeeded.</summary>
    private MountRequest? End(Job job, bool rejectedStart)
    {
        if (job.End == PulseEnd.StopAxis)
        {
            _driver.Stop(_axis, instant: false);
            return null;
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // The rate wanted now, not the rate when the pulse began.
            try
            {
                var restore = _driver.PulseRestore(_axis, _desiredTrackingRate());
                if (FirstFailure(restore) is null) return restore[0];
            }
            catch (MountException e)
            {
                _logger.LogWarning(e, "The {Axis} pulse restore failed", _axis);
            }
        }
        _driver.Stop(_axis, instant: false);
        Fault($"The {_axis} pulse could not be ended{(rejectedStart ? " after a failed start" : "")}; the axis was stopped", null);
        return null;
    }

    private void Fault(string message, Exception? error)
    {
        _logger.LogError(error, "{Message}", message);
        Faulted?.Invoke(this, message);
    }

    private static MountResponse? FirstFailure(IReadOnlyList<MountRequest> requests)
    {
        // In the order sent, which need not be the order given: the first to fail says why the rest did.
        foreach (var request in requests.OrderBy(r => r.Seq))
        {
            if (!request.Done.Task.Wait(ReplyTimeout))
                return new MountResponse(request.Seq, ReplyStatus.NoReply, [], "no answer from the link");
            if (!request.Done.Task.Result.IsOk) return request.Done.Task.Result;
        }
        return null;
    }

    /// <summary>When the mount had received the whole command.</summary>
    private long Arrival(MountRequest request) => request.SendEndTicks + Ticks(_wireTime(request.Payload.Length));

    private long Ticks(TimeSpan time) => (long)(time.TotalSeconds * _clock.TimestampFrequency);
}
