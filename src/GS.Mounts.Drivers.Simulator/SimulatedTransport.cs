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
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>
/// A serial line to a <see cref="VirtualController"/> with wire delay, controller latency, jitter and
/// injected faults. A command takes effect when its last byte arrives.
/// </summary>
public sealed class SimulatedTransport(
    VirtualController controller, SimulatorSettings settings, IMountClock clock, IHighResolutionWaiter waiter,
    int? seed = null) : ITransport
{
    private readonly Lock _gate = new();
    private readonly List<(long Due, byte[] Bytes)> _incoming = [];
    private readonly Random _random = seed is { } value ? new Random(value) : new Random();
    private long _silentUntil;

    /// <inheritdoc />
    public bool IsOpen { get; private set; }

    /// <inheritdoc />
    public string Description => "Simulator";

    /// <inheritdoc />
    public string? ExclusiveKey => null;

    /// <inheritdoc />
    public int BytesToRead
    {
        get
        {
            var now = clock.GetTimestamp();
            lock (_gate) return _incoming.Where(i => i.Due <= now).Sum(i => i.Bytes.Length);
        }
    }

    /// <inheritdoc />
    public void Open() => IsOpen = true;

    /// <inheritdoc />
    public void Close()
    {
        IsOpen = false;
        lock (_gate) _incoming.Clear();
    }

    /// <inheritdoc />
    public void Write(ReadOnlySpan<byte> data)
    {
        if (!IsOpen) throw new InvalidOperationException("The simulated port is closed");
        var arrival = clock.GetTimestamp() + Ticks(settings.WireTime(data.Length));
        lock (_gate)
        {
            var faults = settings.Faults;
            if (arrival < _silentUntil) return;
            if (Happens(faults.DropPercent))
            {
                _silentUntil = arrival + Ticks(TimeSpan.FromSeconds(faults.DropSeconds));
                return;
            }
            var command = Encoding.ASCII.GetString(data).TrimEnd('\r');
            // An injected error means the command was refused, so it is not executed.
            var reply = Happens(faults.ErrorPercent) ? "!9" : controller.Execute(command, arrival);
            reply += "\r";
            if (Happens(faults.GarbagePercent)) reply = "~#?" + _random.Next(1000) + "\r";
            else if (Happens(faults.PartialPercent)) reply = reply[..Math.Min(4, reply.Length - 1)];
            else if (Happens(faults.MissingTerminatorPercent)) reply = reply[..^1];

            var jitter = (_random.NextDouble() * 2 - 1) * settings.JitterMilliseconds;
            var delay = Math.Max(0, settings.LatencyMilliseconds + jitter);
            if (Happens(faults.LatePercent)) delay += faults.LateMilliseconds;
            var bytes = Encoding.ASCII.GetBytes(reply);
            var due = arrival + Ticks(TimeSpan.FromMilliseconds(delay) + settings.WireTime(bytes.Length));
            _incoming.Add((due, bytes));
        }
    }

    /// <inheritdoc />
    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var limit = clock.GetTimestamp() + Ticks(timeout);
        long target;
        lock (_gate) target = _incoming.Count == 0 ? limit : Math.Min(limit, _incoming.Min(i => i.Due));
        waiter.WaitUntil(target, CancellationToken.None);

        var now = clock.GetTimestamp();
        var count = 0;
        lock (_gate)
        {
            foreach (var item in _incoming.Where(i => i.Due <= now).OrderBy(i => i.Due).ToArray())
            {
                var take = Math.Min(item.Bytes.Length, buffer.Length - count);
                if (take == 0) break;
                item.Bytes.AsSpan(0, take).CopyTo(buffer[count..]);
                count += take;
                var index = _incoming.IndexOf(item);
                if (take == item.Bytes.Length) _incoming.RemoveAt(index);
                else _incoming[index] = (item.Due, item.Bytes[take..]);
            }
        }
        return count;
    }

    /// <inheritdoc />
    public void DiscardInput()
    {
        var now = clock.GetTimestamp();
        lock (_gate) _incoming.RemoveAll(i => i.Due <= now);
    }

    /// <inheritdoc />
    public void Dispose() => Close();

    private bool Happens(double percent) => percent > 0 && _random.NextDouble() * 100 < percent;

    private long Ticks(TimeSpan time) => (long)(time.TotalSeconds * clock.TimestampFrequency);
}
