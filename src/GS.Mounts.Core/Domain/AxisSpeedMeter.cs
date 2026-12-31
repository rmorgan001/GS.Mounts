/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
using GS.Mounts.Core.Astronomy;

namespace GS.Mounts.Core.Domain;

/// <summary>What an axis is doing, set against what the mount says it is doing.</summary>
public enum AxisMotion
{
    /// <summary>Still, as it should be.</summary>
    Stopped,
    /// <summary>Turning at the tracking speed.</summary>
    Tracking,
    /// <summary>A guide pulse has lately been active.</summary>
    Guiding,
    /// <summary>A slew, or a move asked for, is under way.</summary>
    Slewing,
    /// <summary>Moving when the mount says it is neither slewing nor tracking.</summary>
    Unexpected,
    /// <summary>Tracking, but not at the speed asked for.</summary>
    OffRate
}

/// <summary>One axis, measured.</summary>
/// <param name="DegreesPerSecond">How fast it turns, signed, or null before there are two readings far enough apart.</param>
/// <param name="Motion">What that means.</param>
public sealed record AxisReading(double? DegreesPerSecond, AxisMotion Motion)
{
    /// <summary>The speed as a multiple of sidereal.</summary>
    public double? Sidereal => DegreesPerSecond is { } d
        ? Math.Abs(d) * 3600 / TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal)
        : null;

    /// <summary>It is not doing what the mount says.</summary>
    public bool Wrong => Motion is AxisMotion.Unexpected or AxisMotion.OffRate;
}

/// <summary>
/// How fast each axis turns, worked out from consecutive position readings, so that it does not depend on what the
/// mount says it is doing.
/// </summary>
public sealed class AxisSpeedMeter
{
    // Speeds are averaged over this long.
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);
    // A wrong speed must last this long: a sync and a pulse's edges are over sooner.
    private static readonly TimeSpan Lasting = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PulseHold = TimeSpan.FromSeconds(3);
    // Readings further apart than this say nothing of what happened between.
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(2);
    // A sample put out again, after a poll that failed, keeps its time but for what setting the clock's anchor afresh
    // moves it by. Polls are never this close together.
    private static readonly TimeSpan SameSample = TimeSpan.FromMilliseconds(5);
    // Below this, in arcseconds a second, an axis is still; a tenth of sidereal.
    private const double Still = 1.5;
    // A tracking speed may be this much of itself out.
    private const double Tolerance = .1;
    // An axis whose speed is this much less wrong than it was is running down or up to what is asked of it.
    private const double Nearing = .1;

    private readonly Lock _gate = new();
    private readonly Queue<(DateTime At, double Axis1, double Axis2)> _readings = new();
    private readonly Judge _first = new(), _second = new();
    private (AxisReading Axis1, AxisReading Axis2) _latest =
        (new(null, AxisMotion.Stopped), new(null, AxisMotion.Stopped));

    private sealed class Judge
    {
        public DateTime? WrongSince;
        // How far out the speed was then, in arcseconds a second.
        public double WrongBy;
        public DateTime PulsedAt = DateTime.MinValue;
        // The speed last asked of the axis, in arcseconds a second: null before any, or where none can be named.
        public (bool Known, double? Speed) Asked;

        public void Reset() => (WrongSince, PulsedAt, Asked) = (null, DateTime.MinValue, default);

        // What is asked now differs from what was asked at the last reading by more than a speed may be out.
        public bool AskedAnew(double? speed)
        {
            var (known, before) = Asked;
            Asked = (true, speed);
            if (!known) return false;
            if (before is not { } was || speed is not { } now) return before.HasValue != speed.HasValue;
            return Math.Abs(now - was) > Math.Max(Math.Max(now, was) * Tolerance, Still);
        }
    }

    /// <summary>Both axes as last measured.</summary>
    public (AxisReading Axis1, AxisReading Axis2) Latest
    {
        get
        {
            lock (_gate) return _latest;
        }
    }

    private DateTime? _droppedAt;

    /// <summary>When a reading was last less than good, or null if none has been.</summary>
    public DateTime? DroppedAt
    {
        get
        {
            lock (_gate) return _droppedAt;
        }
    }

    /// <summary>Takes a reading.</summary>
    /// <param name="s">The mount as read.</param>
    /// <param name="trackingArcseconds">The speed of its tracking rate, in arcseconds of hour angle a second.</param>
    /// <param name="altAz">Both axes of an altazimuth mount track, at speeds that follow the target.</param>
    public void Add(MountSnapshot s, double trackingArcseconds, bool altAz)
    {
        lock (_gate)
        {
            if (s.Quality != PositionQuality.Good)
            {
                _droppedAt = s.SampleUtc;
                return;
            }

            var at = s.SampleUtc;
            if (_readings.Count > 0 && (at - _readings.Last().At).Duration() < SameSample) return;
            if (_readings.Count > 0 && (at < _readings.Last().At || at - _readings.Last().At > Gap))
            {
                _readings.Clear();
                _first.Reset();
                _second.Reset();
            }
            _readings.Enqueue((at, s.Axis1.Degrees, s.Axis2.Degrees));
            // The oldest kept is the latest that is still a whole window old.
            while (_readings.Count > 2 && at - _readings.ElementAt(1).At >= Window) _readings.Dequeue();

            var from = _readings.Peek();
            var seconds = (at - from.At).TotalSeconds;
            double? speed1 = null, speed2 = null;
            if (seconds >= Window.TotalSeconds * .9)
            {
                speed1 = Math.IEEERemainder(s.Axis1.Degrees - from.Axis1, 360) / seconds;
                speed2 = Math.IEEERemainder(s.Axis2.Degrees - from.Axis2, 360) / seconds;
            }

            // A positive right ascension rate slows the hour angle.
            var expected1 = Math.Abs(trackingArcseconds
                                     - s.RaRateOffset * TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal));
            _latest = (Read(_first, s, speed1, s.IsPulseGuidingRa, altAz ? null : expected1, at),
                Read(_second, s, speed2, s.IsPulseGuidingDec, altAz ? null : Math.Abs(s.DecRateOffset), at));
        }
    }

    private static AxisReading Read(
        Judge judge, MountSnapshot s, double? speed, bool pulsing, double? expected, DateTime at)
    {
        if (pulsing) judge.PulsedAt = at;
        var arcseconds = speed is { } d ? Math.Abs(d) * 3600 : (double?)null;
        var moving = arcseconds > Still;
        // The speed is measured over a window, which spans a change of what is asked until the change is a window
        // old: a rate taken off, tracking switched off and tracking switched on again, each within a second of the
        // last, would otherwise read as one wrong speed that lasted. A wrong speed that has not yet lasted is
        // therefore counted from the change. One that has lasted is a fault whatever is asked next.
        if (judge.AskedAnew(s.Tracking ? expected : 0) && !(at - judge.WrongSince >= Lasting))
            judge.WrongSince = null;

        if (s.Slew != SlewState.None) return Right(AxisMotion.Slewing);
        if (at - judge.PulsedAt < PulseHold) return Right(AxisMotion.Guiding);

        var meant = !s.Tracking ? AxisMotion.Stopped
            : expected is { } e && e <= Still ? AxisMotion.Stopped
            : AxisMotion.Tracking;
        if (arcseconds is not { } measured) return Right(meant);

        var wrong = !s.Tracking ? moving ? AxisMotion.Unexpected : (AxisMotion?)null
            : expected is not { } want ? null
            : Math.Abs(measured - want) <= Math.Max(want * Tolerance, Still) ? null
            : want <= Still ? AxisMotion.Unexpected
            : AxisMotion.OffRate;
        if (wrong is not { } what) return Right(meant);

        // A mount says it is not slewing as soon as it is told to stop. From three degrees a second the axis takes a
        // second or two to run down, and the window spans that for one more: longer than a wrong speed has to last.
        // So the time is counted from when the speed is no longer coming nearer to what is asked. One that has lasted
        // is a fault until it is right.
        var by = Math.Abs(measured - (s.Tracking ? expected ?? 0 : 0));
        if (judge.WrongSince is not { } since || (at - since < Lasting && by <= judge.WrongBy * (1 - Nearing)))
            (judge.WrongSince, judge.WrongBy) = (at, by);
        return new AxisReading(speed, at - judge.WrongSince >= Lasting ? what : meant);

        AxisReading Right(AxisMotion motion)
        {
            judge.WrongSince = null;
            return new AxisReading(speed, motion);
        }
    }
}
