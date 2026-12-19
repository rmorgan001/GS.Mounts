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

/// <summary>Collects the counters of one lane (spec section 7.7). Percentiles cover recent requests.</summary>
internal sealed class LaneRecorder
{
    private const int Window = 1000;

    private readonly Lock _gate = new();
    private readonly TimeSpan[] _recent = new TimeSpan[Window];
    private long _waits, _trips;
    private TimeSpan _waitTotal, _waitMaximum, _tripTotal, _tripMaximum;
    private long _timeouts, _resyncs, _retries, _late;

    public void QueueWait(TimeSpan wait)
    {
        lock (_gate)
        {
            _waits++;
            _waitTotal += wait;
            if (wait > _waitMaximum) _waitMaximum = wait;
        }
    }

    public void RoundTrip(TimeSpan trip)
    {
        lock (_gate)
        {
            _recent[_trips % Window] = trip;
            _trips++;
            _tripTotal += trip;
            if (trip > _tripMaximum) _tripMaximum = trip;
        }
    }

    /// <summary>Forgets everything counted.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_recent);
            _waits = _trips = 0;
            _waitTotal = _waitMaximum = _tripTotal = _tripMaximum = TimeSpan.Zero;
            _timeouts = _resyncs = _retries = _late = 0;
        }
    }

    public void Timeout() { lock (_gate) _timeouts++; }
    public void Resync() { lock (_gate) _resyncs++; }
    public void Retry() { lock (_gate) _retries++; }
    public void LateReply() { lock (_gate) _late++; }

    public TimeSpan? AverageRoundTrip
    {
        get { lock (_gate) return _trips == 0 ? null : _tripTotal / _trips; }
    }

    public LaneStatistics Snapshot()
    {
        lock (_gate)
        {
            var count = (int)Math.Min(_trips, Window);
            var sorted = _recent[..count];
            Array.Sort(sorted);
            return new LaneStatistics(
                _waits == 0 ? TimeSpan.Zero : _waitTotal / _waits,
                _waitMaximum,
                _trips == 0 ? TimeSpan.Zero : _tripTotal / _trips,
                count == 0 ? TimeSpan.Zero : sorted[(int)Math.Ceiling(count * 0.95) - 1],
                _tripMaximum,
                _timeouts, _resyncs, _retries, _late);
        }
    }
}
