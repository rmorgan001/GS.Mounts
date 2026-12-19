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
using System.Text;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Infrastructure.Pulse;

/// <summary>The figures of one span of the pulse path, in milliseconds.</summary>
public sealed record SpanFigures(double P50, double P95, double P99, double Max);

/// <summary>How far pulses were from the length asked for, in milliseconds.</summary>
public sealed record AccuracyFigures(double P95, double Max);

/// <summary>What the recorder knows of one axis.</summary>
/// <param name="Count">Pulses that ran.</param>
/// <param name="Refused">Pulses that were refused or left out: counted, not timed.</param>
/// <param name="LockWait">From the request arriving to the layer holding its lock; null with no sample.</param>
/// <param name="Wake">From the job being queued to the worker thread waking; null where there is no worker.</param>
/// <param name="Dispatch">From the request arriving to the start command leaving; null where nothing was sent.</param>
/// <param name="Accuracy">How far the pulses were from their length; null with no sample.</param>
public sealed record AxisPulseTimings(
    int Count, int Refused, SpanFigures? LockWait, SpanFigures? Wake, SpanFigures? Dispatch, AccuracyFigures? Accuracy)
{
    /// <summary>An axis nothing has happened on.</summary>
    public static AxisPulseTimings None { get; } = new(0, 0, null, null, null, null);
}

/// <summary>The pulse timings of a slot.</summary>
public sealed record PulseTimings(AxisPulseTimings Ra, AxisPulseTimings Dec);

/// <summary>
/// Keeps how long each guide pulse took to get from the request to the mount, for each axis of one slot: the wait for
/// the pointing layer's lock, the worker's wake, and the whole way to the start command. Only the last
/// <see cref="Kept"/> pulses of the last <see cref="Window"/> are held, so the memory stays flat.
/// </summary>
public sealed class PulseTimingRecorder(IMountClock clock, int kept = PulseTimingRecorder.Kept, TimeSpan? window = null)
{
    /// <summary>Pulses held for each axis.</summary>
    public const int Kept = 1000;

    private readonly Lock _gate = new();
    private readonly Queue<Sample>[] _samples = [new(), new()];

    /// <summary>How far back the pulses held go.</summary>
    public TimeSpan Window { get; } = window ?? TimeSpan.FromMinutes(5);

    private readonly struct Sample(long at, bool refused, double? lockWait, double? wake, double? dispatch, double? accuracy)
    {
        public long At { get; } = at;
        public bool Refused { get; } = refused;
        public double? LockWait { get; } = lockWait;
        public double? Wake { get; } = wake;
        public double? Dispatch { get; } = dispatch;
        public double? Accuracy { get; } = accuracy;
    }

    /// <summary>Takes a finished pulse from a worker.</summary>
    public void Add(PulseRecord pulse)
    {
        var refused = pulse.Refused;
        double? lockWait = null, wake = null, dispatch = null, accuracy = null;
        if (!refused)
        {
            lockWait = Span(pulse.ReceivedTicks, pulse.LockedTicks);
            wake = Span(pulse.QueuedTicks, pulse.WokeTicks);
            dispatch = Span(pulse.ReceivedTicks, pulse.SentTicks);
            if (!pulse.Rejected) accuracy = Math.Abs(pulse.ActualMilliseconds - pulse.RequestedMilliseconds);
        }
        Keep(pulse.Axis, new Sample(clock.GetTimestamp(), refused, lockWait, wake, dispatch, accuracy));
    }

    /// <summary>Takes a pulse that went to no worker.</summary>
    public void Add(UntimedPulse pulse) => Keep(pulse.Axis, pulse.Kind == UntimedPulseKind.Refused
        ? new Sample(clock.GetTimestamp(), true, null, null, null, null)
        // An altazimuth pulse moves a target: only the wait for the lock means anything.
        : new Sample(clock.GetTimestamp(), false, Span(pulse.ReceivedTicks, pulse.LockedTicks), null, null, null));

    /// <summary>Forgets every pulse.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _samples[0].Clear();
            _samples[1].Clear();
        }
    }

    /// <summary>The figures of both axes now.</summary>
    public PulseTimings Snapshot()
    {
        lock (_gate)
        {
            Trim(_samples[0]);
            Trim(_samples[1]);
            return new PulseTimings(Of(_samples[0]), Of(_samples[1]));
        }
    }

    /// <summary>The figures as the once-a-minute summary line has them, or null before any pulse.</summary>
    public string? Summary()
    {
        var timings = Snapshot();
        var text = new StringBuilder();
        foreach (var (name, axis) in new[] { ("ra", timings.Ra), ("dec", timings.Dec) })
        {
            if (axis.Count == 0 && axis.Refused == 0) continue;
            text.Append(CultureInfo.InvariantCulture, $"|{name}");
            if (axis.LockWait is { } l) text.Append(CultureInfo.InvariantCulture, $"|lock p99={l.P99:F1} max={l.Max:F1}");
            if (axis.Wake is { } w) text.Append(CultureInfo.InvariantCulture, $"|wake p99={w.P99:F1} max={w.Max:F1}");
            if (axis.Dispatch is { } d) text.Append(CultureInfo.InvariantCulture, $"|dispatch p99={d.P99:F1} max={d.Max:F1}");
            if (axis.Refused > 0) text.Append(CultureInfo.InvariantCulture, $"|refused={axis.Refused}");
        }
        return text.Length == 0 ? null : "|pulse" + text;
    }

    private double? Span(long from, long to) =>
        from > 0 && to >= from ? clock.GetElapsedTime(from, to).TotalMilliseconds : null;

    private void Keep(Axis axis, Sample sample)
    {
        lock (_gate)
        {
            var queue = _samples[axis == Axis.Axis1 ? 0 : 1];
            queue.Enqueue(sample);
            while (queue.Count > kept) queue.Dequeue();
        }
    }

    // Takes off what is older than the window.
    private void Trim(Queue<Sample> queue)
    {
        var now = clock.GetTimestamp();
        while (queue.TryPeek(out var oldest) && clock.GetElapsedTime(oldest.At, now) > Window) queue.Dequeue();
    }

    private static AxisPulseTimings Of(Queue<Sample> queue)
    {
        var ran = queue.Where(s => !s.Refused).ToList();
        return new AxisPulseTimings(
            ran.Count, queue.Count - ran.Count,
            Figures(ran.Select(s => s.LockWait)), Figures(ran.Select(s => s.Wake)), Figures(ran.Select(s => s.Dispatch)),
            Accuracy(ran.Select(s => s.Accuracy)));
    }

    private static SpanFigures? Figures(IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToArray();
        return sorted.Length == 0
            ? null
            : new SpanFigures(Percentile(sorted, 50), Percentile(sorted, 95), Percentile(sorted, 99), sorted[^1]);
    }

    private static AccuracyFigures? Accuracy(IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToArray();
        return sorted.Length == 0 ? null : new AccuracyFigures(Percentile(sorted, 95), sorted[^1]);
    }

    // The smallest value that at least that share of them are at or below.
    private static double Percentile(double[] sorted, int percent) =>
        sorted[Math.Max(0, (int)Math.Ceiling(percent / 100.0 * sorted.Length) - 1)];
}
