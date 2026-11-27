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
using Serilog.Core;
using Serilog.Events;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>Keeps the newest events in memory for the Logs page.</summary>
public sealed class RingBufferSink(int capacity) : ILogEventSink
{
    private readonly Queue<LogEvent> _events = new(capacity);

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        lock (_events)
        {
            if (_events.Count == capacity) _events.Dequeue();
            _events.Enqueue(logEvent);
        }
    }

    /// <summary>The stored events, oldest first.</summary>
    public IReadOnlyList<LogEvent> Snapshot()
    {
        lock (_events) return [.. _events];
    }
}
