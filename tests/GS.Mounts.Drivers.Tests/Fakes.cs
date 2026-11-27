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

namespace GS.Mounts.Drivers.Tests;

public sealed class FakeClock : IMountClock, IHighResolutionWaiter
{
    private readonly FakeTimeProvider _time = new();
    private readonly Lock _gate = new();

    /// <summary>The same time as a TimeProvider, for the Core classes.</summary>
    public TimeProvider Time => _time;

    public long TimestampFrequency => _time.TimestampFrequency;
    public long GetTimestamp() { lock (_gate) return _time.GetTimestamp(); }
    public TimeSpan GetElapsedTime(long start, long end) => _time.GetElapsedTime(start, end);
    public DateTime ToUtc(long timestamp) { lock (_gate) return _time.GetUtcNow().UtcDateTime; }
    public void Advance(double seconds) { lock (_gate) _time.Advance(TimeSpan.FromSeconds(seconds)); }

    public bool WaitUntil(long targetTimestamp, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            if (targetTimestamp > now) _time.Advance(_time.GetElapsedTime(now, targetTimestamp));
        }
        return true;
    }
}