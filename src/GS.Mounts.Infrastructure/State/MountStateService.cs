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
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Infrastructure.State;

/// <summary>How a slot is polled.</summary>
public sealed record MountStateOptions
{
    /// <summary>Interval while slewing, guiding or moving an axis.</summary>
    public TimeSpan ActiveInterval { get; init; }

    /// <summary>Interval while idle or tracking.</summary>
    public TimeSpan IdleInterval { get; init; }

    /// <summary>Time a number of bytes takes to reach the mount.</summary>
    public required Func<int, TimeSpan> WireTime { get; init; }

    /// <summary>Time the controller takes to read its position.</summary>
    public TimeSpan ControllerDelay { get; init; }

    /// <summary>
    /// How far, in degrees, a position read may be beyond where the axes could have moved before it is held.
    /// </summary>
    public double PositionJumpAllowanceDegrees { get; init; } = 0.5;
}

/// <summary>How the latest polls compare with what was asked.</summary>
/// <param name="AchievedMs">The mean time from one poll to the next; never less than asked.</param>
/// <param name="TargetMs">The mean time asked for.</param>
public sealed record PollTiming(double AchievedMs, double TargetMs);

/// <summary>
/// One slot's state: polls the mount on a thread of its own, hands each position to the pointing layer, and
/// publishes an immutable snapshot that is read without touching the hardware (spec section 10).
/// </summary>
public sealed class MountStateService : IMountStateService, IDisposable
{
    private const int RatePolls = 20;
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShortestStale = TimeSpan.FromSeconds(2);
    // Samples closer together than this say nothing about the rate.
    private static readonly TimeSpan ShortestRateBase = TimeSpan.FromMilliseconds(5);

    // The most any mount is taken to be able to turn at, where its driver claims less, and the allowance over what it
    // claims or is asked for.
    private const double LeastFastest = 5; // degrees a second
    private const double RateAllowance = 1.5;
    // How long after a motion ends the axes may still be moving faster than what is now asked of them.
    private static readonly TimeSpan RunOn = TimeSpan.FromSeconds(2);
    private const int FreshReads = 4;

    private sealed record Sample(AxisSample Axis1, AxisSample Axis2, long Ticks, double UncertaintyMs, long SentTicks)
    {
        public PositionQuality Quality { get; init; }

        // The two axes were read too far apart to be one position.
        public bool Apart { get; init; }

        public AxisPosition Position => new(Axis1.Degrees, Axis2.Degrees);
    }

    private readonly IAxisMountDriver _driver;
    private readonly IMountLink _link;
    private readonly IMountClock _clock;
    private readonly IHighResolutionWaiter _waiter;
    private readonly ICelestialTransform _celestial;
    private volatile MountStateOptions _options;
    private readonly Lock _parse = new();
    private readonly Lock _publish = new();
    private readonly CancellationTokenSource _stop = new();

    private PointingLayer? _layer;
    private AxisGeometry? _geometry;
    private Sample? _sample;
    private PositionQuality _quality;
    private volatile MountSnapshot? _current;
    private readonly Lock _judging = new();
    private readonly PositionFilter _filter = new();
    private readonly long _origin;
    private long _redefinedAt;
    // The last good position a poll gave, and whether its loss has already stopped the mount.
    private long _goodAt;
    private bool _lost;
    private long _version;
    private Thread? _thread;
    // When the latest polls were sent, for the rate achieved.
    private readonly Queue<long> _polls = new();
    // Beside each, the interval asked for as it was made.
    private readonly Queue<TimeSpan> _asked = new();

    /// <summary>Creates the service. <see cref="Attach"/> the pointing layer before polling.</summary>
    public MountStateService(
        IAxisMountDriver driver, IMountLink link, IMountClock clock, IHighResolutionWaiter waiter,
        ICelestialTransform celestial, MountStateOptions options)
    {
        _driver = driver;
        _link = link;
        _clock = clock;
        _waiter = waiter;
        _celestial = celestial;
        _options = options;
        _origin = clock.GetTimestamp();
    }

    /// <inheritdoc />
    /// <exception cref="PositionStaleException">The mount has not been polled yet.</exception>
    public MountSnapshot Current => _current ?? throw new PositionStaleException();

    /// <inheritdoc />
    public event EventHandler<MountSnapshot>? Changed;

    /// <summary>
    /// The mount's position jumped further than its rate could have taken it, and enough reads agree it is there now, with no
    /// counter write that went through the pointing layer to explain it (a write there resets the check): the rate test of the
    /// pointing model (spec section 3.1). Raised on the polling thread, with the position the mount is at.
    /// </summary>
    public event EventHandler<AxisPosition>? PositionJumped;

    /// <summary>
    /// A good position the mount reported, measured after the last time the counters were redefined: the pointing model unwraps the
    /// counters across their rollover from these. Raised on the polling thread.
    /// </summary>
    public event EventHandler<AxisPosition>? PositionRead;

    private PointingLayer Layer => _layer ?? throw new InvalidOperationException("No pointing layer is attached");

    /// <summary>
    /// Gives the service the layer it serves. The layer reads positions through
    /// <see cref="ReadFreshPosition"/>, so it is created after the service.
    /// </summary>
    public void Attach(PointingLayer layer) => _layer = layer;

    /// <summary>Takes up a changed position jump allowance.</summary>
    public void SetPositionJumpAllowance(double degrees) =>
        _options = _options with { PositionJumpAllowanceDegrees = degrees };

    /// <summary>Changes how often the mount is polled, from the next poll on.</summary>
    public void SetIntervals(TimeSpan active, TimeSpan idle) =>
        _options = _options with { ActiveInterval = active, IdleInterval = idle };

    /// <summary>Time to leave between the starts of polls, as things stand.</summary>
    public TimeSpan NextInterval =>
        _link.State != LinkState.Degraded && (Layer.Slewing || Layer.IsPulseGuiding)
            ? _options.ActiveInterval
            : _options.IdleInterval;

    /// <summary>Polls a second over the latest few, or null before there are enough or after polling stops.</summary>
    public double? PollsPerSecond
    {
        get
        {
            lock (_polls)
            {
                if (_polls.Count < 2) return null;
                var span = _clock.GetElapsedTime(_polls.Peek(), _polls.Last());
                var quiet = _clock.GetElapsedTime(_polls.Last(), _clock.GetTimestamp());
                return span > TimeSpan.Zero && quiet < ShortestStale ? (_polls.Count - 1) / span.TotalSeconds : null;
            }
        }
    }

    /// <summary>
    /// How the latest polls kept to the intervals asked of them, or null before there are enough or after polling
    /// stops. A change between idle and moving is no shortfall: each gap is held against its own interval.
    /// </summary>
    public PollTiming? Timing
    {
        get
        {
            lock (_polls)
            {
                if (_polls.Count < RatePolls
                    || _clock.GetElapsedTime(_polls.Last(), _clock.GetTimestamp()) >= ShortestStale) return null;
                var (sent, asked) = (_polls.ToArray(), _asked.ToArray());
                double achieved = 0, target = 0;
                for (var i = 0; i + 1 < sent.Length; i++)
                {
                    var wanted = asked[i].TotalMilliseconds;
                    // A poll sooner than asked, as after a command, makes up for none that was late.
                    achieved += Math.Max(wanted, _clock.GetElapsedTime(sent[i], sent[i + 1]).TotalMilliseconds);
                    target += wanted;
                }
                return new PollTiming(achieved / (sent.Length - 1), target / (sent.Length - 1));
            }
        }
    }

    /// <summary>How old the latest position is, or null before there is one.</summary>
    public TimeSpan? SampleAge =>
        _current is { } snapshot ? _clock.GetElapsedTime(snapshot.SampleTicks, _clock.GetTimestamp()) : null;

    /// <summary>
    /// The interval a position's age is to be judged by: the longer of that asked for as it was polled and that asked
    /// for now. The next poll was timed before a motion began, so the position may fairly be as old as the former.
    /// </summary>
    public TimeSpan SampleInterval
    {
        get
        {
            var now = NextInterval;
            lock (_polls) return _asked.Count > 0 && _asked.Last() > now ? _asked.Last() : now;
        }
    }

    /// <summary>The age past which a position is no longer used.</summary>
    public TimeSpan StaleLimit =>
        NextInterval * 5 > ShortestStale ? NextInterval * 5 : ShortestStale;

    /// <summary>Starts the poll thread.</summary>
    public void Start()
    {
        if (_thread is not null) throw new InvalidOperationException("Polling has already started");
        _thread = new Thread(Run) { IsBackground = true, Name = "Poll" };
        _thread.Start();
    }

    /// <summary>One poll: measure, let the pointing layer act on it, publish. False if the mount did not answer.</summary>
    public bool PollOnce() => PollOnce(out _);

    // The interval to leave before the next poll is read once, after the pointing layer has acted on this one, and
    // is both what the poll thread waits and what the gap is held against. A poll that finds a slew over is followed
    // by the idle interval: noted before the layer had acted, its gap was held against the moving one, and the end
    // of every slew counted as a poll late.
    private bool PollOnce(out TimeSpan interval)
    {
        var sample = TryMeasure();
        if (sample is not null)
        {
            try
            {
                if (sample.Quality == PositionQuality.Good)
                {
                    Layer.Update(sample.Position, sample.SentTicks);
                    // One measured before the counters were redefined would be taken for motion by the one who unwraps them.
                    if (!Layer.RedefiningPositions && sample.SentTicks >= Layer.PositionsChangedTimestamp) PositionRead?.Invoke(this, sample.Position);
                }
                else Layer.UpdateWithoutPosition();
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Updating the pointing layer: {0}", e.Message);
            }
        }
        interval = NextInterval;
        if (sample is not null)
            lock (_polls)
            {
                _polls.Enqueue(sample.SentTicks);
                _asked.Enqueue(interval);
                if (_polls.Count > RatePolls)
                {
                    _polls.Dequeue();
                    _asked.Dequeue();
                }
            }
        WatchForLoss(sample);
        Publish(sample);
        return sample is not null;
    }

    // A mount in motion whose position is not known cannot be kept within its limits: after the age past which a
    // position is no longer used, it is stopped. A tracking mount is left to the link until the link is in trouble.
    private void WatchForLoss(Sample? sample)
    {
        var now = _clock.GetTimestamp();
        if (sample is { Quality: PositionQuality.Good } || _goodAt == 0)
        {
            (_goodAt, _lost) = (now, false);
            return;
        }
        var layer = Layer;
        if (_lost || !(layer.Slewing || (layer.Tracking && _link.State == LinkState.Degraded))) return;
        var without = _clock.GetElapsedTime(_goodAt, now);
        if (without <= StaleLimit) return;
        _lost = true;
        // Away from this thread: ending a motion waits for it, and it may be waiting for the link.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                layer.ReportFault(
                    $"There was no good position for {without.TotalSeconds:0.#} seconds while the mount was moving; it was stopped");
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Stopping for a lost position: {0}", e.Message);
            }
        });
    }

    /// <summary>Measures and publishes at once, so that the effect of a command can be read straight after it.</summary>
    public void Refresh() => Publish(TryMeasure());

    /// <summary>
    /// Asks the mount where it is now. For the pointing layer, which must not act on a position measured before
    /// its last command.
    /// </summary>
    /// <exception cref="MountException">The mount did not answer.</exception>
    public AxisPosition ReadFreshPosition()
    {
        for (var read = 0; read < FreshReads; read++)
        {
            var sample = TryMeasure() ?? throw new MountException("The mount did not report its position", ReplyStatus.NoReply);
            if (sample.Quality != PositionQuality.Held) return sample.Position;
        }
        throw new MountException("The positions the mount reports cannot be right", ReplyStatus.BadChars);
    }

    // A read and what it is worth. The first after the counters are redefined is read again at once, to be borne out.
    private Sample? TryMeasure()
    {
        for (var read = 1; ; read++)
        {
            if (TrySample() is not { } sample) return null;
            var verdict = Judge(sample);
            // Read while the counters were being written: of no use, and nothing wrong with the mount.
            if (verdict is null) return sample with { Quality = PositionQuality.Held };
            if (verdict == PositionVerdict.Unconfirmed && read < FreshReads) continue;
            if (verdict == PositionVerdict.ConfirmedJump)
            {
                System.Diagnostics.Trace.TraceWarning("The position jumped and stayed: {0}", sample.Position);
                try
                {
                    PositionJumped?.Invoke(this, sample.Position);
                }
                catch (Exception e)
                {
                    System.Diagnostics.Trace.TraceError("Telling of a jump in the position: {0}", e.Message);
                }
            }
            if (verdict == PositionVerdict.Rejected)
                System.Diagnostics.Trace.TraceWarning("Position rejected: {0}", sample.Position);
            return sample with
            {
                Quality = verdict is PositionVerdict.Rejected or PositionVerdict.Unconfirmed ? PositionQuality.Held
                    : sample.Apart ? PositionQuality.Degraded
                    : PositionQuality.Good
            };
        }
    }

    private PositionVerdict? Judge(Sample sample)
    {
        lock (_judging)
        {
            var layer = Layer;
            // Asked before the time of the last change: the change is marked before the writing is said to be over.
            if (layer.RedefiningPositions) return null;
            var redefined = layer.PositionsChangedTimestamp;
            if (redefined != _redefinedAt)
            {
                _filter.Reset();
                _redefinedAt = redefined;
            }
            // Measured before the counters were redefined: it is of no use to anyone, and the layer knows.
            if (sample.SentTicks < redefined) return PositionVerdict.Accepted;

            var fastest = Math.Max(_driver.Capabilities.Speed?.MaximumDegreesPerSecond ?? 0, LeastFastest) * RateAllowance;
            var settled = layer.SettledTimestamp;
            var free = layer.Slewing || (settled != 0 && _clock.GetElapsedTime(settled, sample.SentTicks) < RunOn);
            double Expected(Axis axis) => free ? fastest : Math.Abs(layer.DesiredRate(axis)) * RateAllowance;
            _filter.AllowanceDegrees = _options.PositionJumpAllowanceDegrees;
            return _filter.Check(sample.Position, _clock.GetElapsedTime(_origin, sample.Ticks),
                Expected(Axis.Axis1), Expected(Axis.Axis2), fastest);
        }
    }

    /// <summary>
    /// The state to report now: the latest snapshot, or the position projected forward from it if it is older
    /// than a poll interval.
    /// </summary>
    /// <exception cref="PositionStaleException">The latest sample is too old to project from.</exception>
    public MountSnapshot Read()
    {
        var snapshot = Current;
        var now = _clock.GetTimestamp();
        var age = _clock.GetElapsedTime(snapshot.SampleTicks, now);
        var interval = NextInterval;
        if (age > StaleLimit) throw new PositionStaleException();
        if (age <= interval) return snapshot;

        AxisSample Forward(AxisSample axis) =>
            axis with { Degrees = axis.Degrees + axis.RateDegreesPerSecond * age.TotalSeconds };
        var (axis1, axis2) = (Forward(snapshot.Axis1), Forward(snapshot.Axis2));
        return Placed(snapshot with { Axis1 = axis1, Axis2 = axis2, SampleTicks = now });
    }

    /// <summary>Stops polling.</summary>
    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _thread?.Join(ReplyTimeout + ReplyTimeout);
    }

    private void Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            var start = _clock.GetTimestamp();
            try
            {
                PollOnce(out var interval);
                // A target minimum: a slow poll is followed at once, and missed turns are not made up.
                var next = start + (long)(interval.TotalSeconds * _clock.TimestampFrequency);
                _waiter.WaitUntil(next, _stop.Token);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Polling: {0}", e.Message);
                _stop.Token.WaitHandle.WaitOne(_options.IdleInterval);
            }
        }
    }

    private Sample? TrySample()
    {
        try
        {
            var requests = _driver.BuildPoll();
            var paired = _driver.PositionsArePaired(requests);
            if (paired) _link.SubmitGroup([requests[0], requests[1]]);
            foreach (var request in requests.Skip(paired ? 2 : 0)) _link.Submit(request);
            var responses = new MountResponse[requests.Count];
            for (var i = 0; i < requests.Count; i++)
            {
                if (!requests[i].Done.Task.Wait(ReplyTimeout)) return null;
                responses[i] = requests[i].Done.Task.Result;
                if (!responses[i].IsOk) return null;
            }
            PollResult result;
            lock (_parse) result = _driver.ParsePoll(responses);

            // The first request asks for a position; the mount measured it when it had read the command.
            var first = requests[0];
            var delay = _options.WireTime(first.Payload.Length) + _options.ControllerDelay;
            var ticks = first.SendEndTicks + (long)(delay.TotalSeconds * _clock.TimestampFrequency);
            var uncertainty = first.FirstByteTicks > first.SendEndTicks
                ? _clock.GetElapsedTime(first.SendEndTicks, first.FirstByteTicks).TotalMilliseconds
                : 0;
            return new Sample(result.Axis1, result.Axis2, ticks, uncertainty, first.SendStartTicks)
            {
                Apart = paired && PairedRead.IsApart(requests[0], requests[1], _clock)
            };
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A poll failed: {0}", e.Message);
            return null;
        }
    }

    // Publishes a new sample, or the present state of the layer and link around the last one.
    private void Publish(Sample? sample)
    {
        MountSnapshot snapshot;
        lock (_publish)
        {
            // A sample overtaken by a newer one is dropped.
            if (sample is not null && (_sample is null || sample.SentTicks >= _sample.SentTicks))
            {
                _quality = sample.Quality;
                // A read that cannot be right replaces nothing; the last good one goes on ageing.
                if (sample.Quality != PositionQuality.Held) _sample = WithRates(sample, _sample);
            }
            if (_sample is null) return;
            snapshot = Compose(_sample, ++_version);
            _current = snapshot;
        }
        Changed?.Invoke(this, snapshot);
    }

    // Rates come from the times the mount measured, not the times the replies were read.
    private Sample WithRates(Sample sample, Sample? previous)
    {
        if (previous is null) return Rated(sample, 0, 0);
        // Across a sync the difference is the counters being redefined, not the axes turning. When this read was sent says
        // nothing of which side of the sync it is on: one sent before the counters were marked as changed may have been
        // answered after they were written. So no speed is taken from a read of before the change.
        if (previous.SentTicks < Layer.PositionsChangedTimestamp) return Rated(sample, 0, 0);
        var between = _clock.GetElapsedTime(previous.Ticks, sample.Ticks);
        if (between < ShortestRateBase)
            return Rated(sample, previous.Axis1.RateDegreesPerSecond, previous.Axis2.RateDegreesPerSecond);
        return Rated(sample,
            (sample.Axis1.Degrees - previous.Axis1.Degrees) / between.TotalSeconds,
            (sample.Axis2.Degrees - previous.Axis2.Degrees) / between.TotalSeconds);
    }

    private static Sample Rated(Sample sample, double rate1, double rate2) => sample with
    {
        Axis1 = sample.Axis1 with { RateDegreesPerSecond = rate1 },
        Axis2 = sample.Axis2 with { RateDegreesPerSecond = rate2 }
    };

    private MountSnapshot Compose(Sample sample, long version)
    {
        var layer = Layer;
        // Slewing is read before parked: a park is marked done before it stops counting as a slew.
        var slewing = layer.Slewing;
        // The slew and its kind are taken together, so that neither is ever seen without the other.
        var motion = slewing ? layer.Motions : default;
        var slew = slewing
            ? motion.State != SlewState.None ? motion.State : SlewState.Park
            // The motion has ended, but this position was measured before it did.
            : sample.SentTicks < layer.SettledTimestamp ? SlewState.Settling : SlewState.None;
        return Placed(new MountSnapshot(
            version, sample.Ticks, sample.UncertaintyMs, default, sample.Axis1, sample.Axis2, default, default, 0,
            PierSide.Unknown, layer.Tracking, layer.TrackingRate, layer.RightAscensionRate, layer.DeclinationRate,
            slew, layer.AtPark, false, layer.IsPulsing(Axis.Axis1), layer.IsPulsing(Axis.Axis2), _link.State,
            layer.Fault, _quality, motion.Flip, motion.AutoHome));
    }

    // Everything that follows from the axis angles and the time.
    private MountSnapshot Placed(MountSnapshot snapshot)
    {
        var pointing = Layer.Options;
        // The site and limits can change while connected. Readers on other threads come through here too, so the one
        // geometry taken is used throughout.
        var geometry = _geometry;
        if (geometry is null || geometry.Options != pointing.Geometry)
            _geometry = geometry = new AxisGeometry(pointing.Geometry);
        var utc = _clock.ToUtc(snapshot.SampleTicks);
        var sidereal = SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), pointing.Site.LongitudeDegrees);
        var position = new AxisPosition(snapshot.Axis1.Degrees, snapshot.Axis2.Degrees);
        var app = geometry.MountToApp(position);
        var equatorial = geometry.ToEquatorial(app, sidereal);
        if (pointing.EquatorialSystem == EquatorialSystem.J2000)
            equatorial = _celestial.TopocentricToJ2000(equatorial, pointing.Site, utc, pointing.Refraction);
        return snapshot with
        {
            SampleUtc = utc,
            RaDec = equatorial,
            AltAz = geometry.ToHorizontal(app),
            SiderealTimeHours = sidereal,
            SideOfPier = Layer.SideOfPierAt(position),
            AtHome = Layer.IsAtHome(position)
        };
    }
}
