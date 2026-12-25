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
using GS.Mounts.Abstractions.Timing;
using Microsoft.Extensions.Time.Testing;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary><see cref="IMountClock"/> driven by <see cref="FakeTimeProvider"/>.</summary>
public sealed class FakeClock : IMountClock
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly Lock _gate = new();
    private long _readings;

    public long TimestampFrequency => _time.TimestampFrequency;

    /// <summary>How often the time has been asked for: what a test can follow of code that asks as it works.</summary>
    public long Readings => Interlocked.Read(ref _readings);

    public long GetTimestamp()
    {
        Interlocked.Increment(ref _readings);
        lock (_gate) return _time.GetTimestamp();
    }

    public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp) =>
        _time.GetElapsedTime(startingTimestamp, endingTimestamp);

    public DateTime ToUtc(long timestamp)
    {
        lock (_gate) return _time.GetUtcNow().UtcDateTime - _time.GetElapsedTime(timestamp, _time.GetTimestamp());
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate) _time.Advance(by);
    }

    public long After(TimeSpan delay) => GetTimestamp() + (long)(delay.TotalSeconds * TimestampFrequency);
}