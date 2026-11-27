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
using System.Diagnostics;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Infrastructure.Timing;

/// <summary>
/// The performance counter as a clock (spec section 6). UTC is derived from the counter through an anchor
/// that is refreshed every second, so durations never depend on the system clock.
/// </summary>
public sealed class MountClock : TimeProvider, IMountClock, IDisposable
{
    private sealed record Anchor(DateTime Utc, long Qpc);

    private Anchor _anchor = new(DateTime.UtcNow, Stopwatch.GetTimestamp());
    private readonly Timer _reAnchor;

    /// <summary>Creates the clock and starts re-anchoring.</summary>
    public MountClock() => _reAnchor = new Timer(_ => ReAnchor(), null, 1000, 1000);

    /// <inheritdoc cref="IMountClock.GetTimestamp" />
    public override long GetTimestamp() => Stopwatch.GetTimestamp();

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => new(ToUtc(GetTimestamp()), TimeSpan.Zero);

    /// <inheritdoc />
    public DateTime ToUtc(long timestamp)
    {
        var anchor = Volatile.Read(ref _anchor);
        return anchor.Utc.AddTicks(
            (long)((timestamp - anchor.Qpc) * (TimeSpan.TicksPerSecond / (double)Stopwatch.Frequency)));
    }

    internal void ReAnchor() => Volatile.Write(ref _anchor, new(DateTime.UtcNow, Stopwatch.GetTimestamp()));

    /// <inheritdoc />
    public void Dispose() => _reAnchor.Dispose();
}
