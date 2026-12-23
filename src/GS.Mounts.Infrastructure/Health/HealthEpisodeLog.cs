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
using GS.Mounts.Abstractions.Health;

namespace GS.Mounts.Infrastructure.Health;

/// <summary>
/// What each mount's shown colour did since the owner last cleared it: the runs of Amber or Red, each with its start,
/// worst colour and time, and the totals. Held in memory by the server and shared by every viewer; a restart starts it
/// empty. It records changes of colour and never raises an alert.
/// </summary>
/// <param name="time">The clock.</param>
public sealed class HealthEpisodeLog(TimeProvider time)
{
    /// <summary>A longer gap between ticks than this adds no time: the health was not being evaluated.</summary>
    public static readonly TimeSpan LongestTick = TimeSpan.FromSeconds(5);

    /// <summary>How many runs are listed for a slot; older ones still count in the totals.</summary>
    public const int MostListed = 100;

    private readonly Lock _lock = new();
    private readonly Dictionary<int, SlotRecord> _slots = [];

    private sealed class Run(DateTime start, OverallHealth worst)
    {
        public readonly DateTime Start = start;
        public OverallHealth Worst = worst;
        public TimeSpan Amber, Red;
    }

    private sealed class SlotRecord
    {
        public bool InRun;
        public bool ClearedMidRun;            // the run in progress was cleared: not counted again
        public int Count;
        public OverallHealth Worst = OverallHealth.Green;
        public DateTime LastStartUtc;
        public TimeSpan Amber, Red;
        public DateTime? LastTickUtc;
        public readonly List<Run> Runs = [];  // oldest first
        public Run? Current;                  // the run in progress, if it is being counted
    }

    private static bool IsRun(OverallHealth colour) => colour is OverallHealth.Amber or OverallHealth.Red;

    /// <summary>The colour shown for a slot has changed.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="shown">The colour now shown, after the wait before a mount may look better.</param>
    public void Changed(int slot, OverallHealth shown)
    {
        var now = time.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            var record = Record(slot);
            if (!IsRun(shown))
            {
                record.InRun = false;
                record.ClearedMidRun = false;
                record.Current = null;
                return;
            }

            if (!record.InRun)
            {
                record.InRun = true;
                record.LastTickUtc = now;
                if (record.ClearedMidRun)
                    return;
                record.Count++;
                record.LastStartUtc = now;
                // The worst of every episode since it was cleared: a later Amber does not take a Red away.
                if (shown > record.Worst) record.Worst = shown;
                record.Current = new Run(now, shown);
                record.Runs.Add(record.Current);
                if (record.Runs.Count > MostListed)
                    record.Runs.RemoveAt(0);
                return;
            }

            if (!record.ClearedMidRun && shown == OverallHealth.Red)
            {
                record.Worst = OverallHealth.Red;
                if (record.Current is { } run)
                    run.Worst = OverallHealth.Red;
            }
        }
    }

    /// <summary>Once a second: adds the time since the last tick to the colour shown.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="shown">The colour shown.</param>
    public void Tick(int slot, OverallHealth shown)
    {
        var now = time.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            var record = Record(slot);
            var elapsed = record.LastTickUtc is { } last ? now - last : TimeSpan.Zero;
            record.LastTickUtc = now;
            if (!record.InRun || record.ClearedMidRun || elapsed <= TimeSpan.Zero || elapsed > LongestTick)
                return;
            if (shown == OverallHealth.Amber)
            {
                record.Amber += elapsed;
                if (record.Current is { } run) run.Amber += elapsed;
            }
            else if (shown == OverallHealth.Red)
            {
                record.Red += elapsed;
                if (record.Current is { } run) run.Red += elapsed;
            }
        }
    }

    /// <summary>What happened to the slot since it was last cleared, or null if nothing did.</summary>
    /// <param name="slot">The slot.</param>
    public HealthEpisodes? Of(int slot)
    {
        lock (_lock)
        {
            if (!_slots.TryGetValue(slot, out var record) || record.Count == 0)
                return null;
            var items = record.Runs
                .Select(r => new HealthEpisode(r.Start, r.Worst, r.Amber, r.Red, ReferenceEquals(r, record.Current)))
                .Reverse().ToArray();
            return new HealthEpisodes(
                record.Count, record.Worst, record.LastStartUtc, record.Amber, record.Red, items);
        }
    }

    /// <summary>
    /// Clears one slot's record, for every viewer. A run in progress stays open but is not counted again; the next
    /// run is a new episode.
    /// </summary>
    /// <param name="slot">The slot.</param>
    public void Clear(int slot)
    {
        lock (_lock)
        {
            if (!_slots.TryGetValue(slot, out var record))
                return;
            record.Count = 0;
            record.Worst = OverallHealth.Green;
            record.Amber = record.Red = TimeSpan.Zero;
            record.Runs.Clear();
            record.Current = null;
            record.ClearedMidRun = record.InRun;
        }
    }

    private SlotRecord Record(int slot)
    {
        if (!_slots.TryGetValue(slot, out var record))
            _slots[slot] = record = new SlotRecord();
        return record;
    }
}
