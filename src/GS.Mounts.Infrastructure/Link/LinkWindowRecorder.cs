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
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>The figures of the last five minutes, held a second at a time.</summary>
/// <param name="timestamp">The clock's present timestamp.</param>
/// <param name="frequency">Its timestamps in a second.</param>
public sealed class LinkWindowRecorder(Func<long> timestamp, long frequency)
{
    private const int Seconds = 300;

    private sealed class Second(long number)
    {
        public long Number { get; } = number;
        public List<TimeSpan> Trips { get; } = [];
        public TimeSpan? ExpressWait;
        public TimeSpan? Poll;
        public long Requests, Timeouts, Resyncs, Late;
    }

    private readonly Lock _gate = new();
    // Oldest first.
    private readonly Queue<Second> _seconds = new();
    private Second? _latest;

    /// <summary>A request is about to be sent.</summary>
    /// <param name="lane">Its lane.</param>
    /// <param name="wait">How long it waited for its turn, or null if it did not wait for the lane.</param>
    public void Request(Lane lane, TimeSpan? wait)
    {
        lock (_gate)
        {
            var second = Now();
            second.Requests++;
            // A request that did not wait for the lane says nothing of how soon pulses go, and leaves what is held.
            if (lane == Lane.Express && wait is { } waited && !(second.ExpressWait >= waited))
                second.ExpressWait = waited;
        }
    }

    /// <summary>A whole poll was answered, having taken so long.</summary>
    public void Poll(TimeSpan time)
    {
        lock (_gate)
        {
            var second = Now();
            if (!(second.Poll >= time)) second.Poll = time;
        }
    }

    /// <summary>A request was answered.</summary>
    public void RoundTrip(TimeSpan trip)
    {
        lock (_gate) Now().Trips.Add(trip);
    }

    /// <summary>No reply came in time.</summary>
    public void Timeout()
    {
        lock (_gate) Now().Timeouts++;
    }

    /// <summary>The line was drained.</summary>
    public void Resync()
    {
        lock (_gate) Now().Resyncs++;
    }

    /// <summary>A reply came after its request had failed.</summary>
    public void LateReply()
    {
        lock (_gate) Now().Late++;
    }

    /// <summary>The figures now.</summary>
    /// <param name="expectedRoundTrip">The round trip expected of the transport.</param>
    public LinkWindow Snapshot(TimeSpan expectedRoundTrip)
    {
        var trips = new List<TimeSpan>();
        TimeSpan? wait = null, poll = null;
        long requests = 0, timeouts = 0, resyncs = 0, late = 0;
        lock (_gate)
        {
            Drop(timestamp() / frequency);
            foreach (var second in _seconds)
            {
                trips.AddRange(second.Trips);
                if (second.ExpressWait is { } waited && !(wait >= waited)) wait = waited;
                if (second.Poll is { } took && !(poll >= took)) poll = took;
                requests += second.Requests;
                timeouts += second.Timeouts;
                resyncs += second.Resyncs;
                late += second.Late;
            }
        }
        // Sorted outside the lock, which the link thread takes for every request.
        trips.Sort();
        TimeSpan? percentile = null, average = null;
        if (trips.Count > 0)
        {
            percentile = trips[(int)Math.Ceiling(trips.Count * 0.95) - 1];
            average = TimeSpan.FromTicks((long)trips.Average(t => t.Ticks));
        }
        return new LinkWindow(
            percentile, average, wait, requests, timeouts, resyncs, late, expectedRoundTrip) { LongestPoll = poll };
    }

    // Called with _gate held.
    private Second Now()
    {
        var number = timestamp() / frequency;
        if (_latest is { } latest && latest.Number >= number) return latest;
        Drop(number);
        _latest = new Second(number);
        _seconds.Enqueue(_latest);
        return _latest;
    }

    private void Drop(long now)
    {
        while (_seconds.TryPeek(out var oldest) && now - oldest.Number >= Seconds) _seconds.Dequeue();
        if (_seconds.Count == 0) _latest = null;
    }
}
