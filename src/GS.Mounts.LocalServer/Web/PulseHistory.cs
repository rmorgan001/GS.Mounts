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
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The latest guide pulses of each slot, for the dashboard's chart.</summary>
public sealed class PulseHistory
{
    public const int Kept = 100;

    private readonly Dictionary<int, Queue<PulseEntry>> _slots = [];

    /// <summary>Called on a pulse thread, so it does no more than queue.</summary>
    public void Add(PulseEntry pulse)
    {
        lock (_slots)
        {
            if (!_slots.TryGetValue(pulse.Slot, out var queue)) _slots[pulse.Slot] = queue = new Queue<PulseEntry>();
            queue.Enqueue(pulse);
            if (queue.Count > Kept) queue.Dequeue();
        }
    }

    public IReadOnlyList<PulseEntry> Of(int slot)
    {
        lock (_slots) return _slots.TryGetValue(slot, out var queue) ? [.. queue] : [];
    }
}
