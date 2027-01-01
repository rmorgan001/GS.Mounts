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
using System.Globalization;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Infrastructure.Diagnostics;

/// <summary>What the server process is using, read at one moment.</summary>
/// <param name="CpuTime">Processor time used since the process started.</param>
/// <param name="WorkingSetBytes">Physical memory held.</param>
/// <param name="PrivateBytes">Private memory held.</param>
/// <param name="Threads">Threads in the process.</param>
/// <param name="Handles">Handles the process holds.</param>
/// <param name="LastGcPause">The longest pause of the latest garbage collection.</param>
/// <param name="TotalGcPause">All time the process has been paused for collections.</param>
/// <param name="Gen2Collections">Generation 2 collections so far.</param>
/// <param name="PendingWorkItems">Work waiting for a thread pool thread.</param>
/// <param name="GcIndex">Which collection <paramref name="LastGcPause"/> belongs to, so that one is not counted twice.</param>
public readonly record struct ProcessReading(
    TimeSpan CpuTime, long WorkingSetBytes, long PrivateBytes, int Threads, int Handles, TimeSpan LastGcPause,
    TimeSpan TotalGcPause, int Gen2Collections, long PendingWorkItems, long GcIndex = 0);

/// <summary>What the server process has done since the figures were last reset.</summary>
/// <param name="CpuPercent">Processor use, as a share of all cores, averaged since reset.</param>
/// <param name="WorkingSetMb">Physical memory held now.</param>
/// <param name="PrivateMb">Private memory held now.</param>
/// <param name="GcPauseMsMax">The longest collection pause seen since reset.</param>
/// <param name="GcPauseMsTotal">Time paused for collections since reset.</param>
/// <param name="Gen2Collections">Generation 2 collections since reset.</param>
/// <param name="ThreadPoolQueueLength">The most work seen waiting for the thread pool since reset.</param>
/// <param name="Threads">Threads now.</param>
/// <param name="Handles">Handles now.</param>
/// <param name="UptimeSeconds">Seconds since the server started; a reset does not change it.</param>
public sealed record ProcessFigures(
    double CpuPercent, double WorkingSetMb, double PrivateMb, double GcPauseMsMax, double GcPauseMsTotal,
    int Gen2Collections, long ThreadPoolQueueLength, int Threads, int Handles, double UptimeSeconds);

/// <summary>
/// Watches the server process once a second, on a thread of below normal priority so that it never competes with a
/// guide pulse, and writes a figures line once a minute. One for the server, not one for each slot.
/// </summary>
public sealed class ProcessSampler : IDisposable
{
    private const double MegabyteBytes = 1024 * 1024;

    private readonly IMountClock _clock;
    private readonly Func<ProcessReading> _read;
    private readonly int _cores;
    private readonly Action<string>? _summary;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _summaryEvery;
    private readonly Lock _gate = new();
    private readonly ManualResetEventSlim _stop = new();
    private readonly long _startedAt;
    private Thread? _thread;

    private long _resetAt;
    private TimeSpan _cpuAtReset;
    private TimeSpan _gcPauseAtReset;
    private int _gen2AtReset;
    private double _gcPauseMax;
    private long _queueMax;
    private long _gcIndexSeen;
    private ProcessReading _latest;
    private long _summarisedAt;

    /// <summary>Takes readings from the given source.</summary>
    /// <param name="clock">The time.</param>
    /// <param name="read">Reads the process; <see cref="Read"/> does for the real one.</param>
    /// <param name="cores">Logical cores the computer has.</param>
    /// <param name="summary">Told the summary line once each <paramref name="summaryEvery"/>; null writes none.</param>
    /// <param name="interval">How often to sample; a second if null.</param>
    /// <param name="summaryEvery">How often to write the line; a minute if null.</param>
    public ProcessSampler(
        IMountClock clock, Func<ProcessReading> read, int cores, Action<string>? summary = null,
        TimeSpan? interval = null, TimeSpan? summaryEvery = null)
    {
        _clock = clock;
        _read = read;
        _cores = Math.Max(1, cores);
        _summary = summary;
        _interval = interval ?? TimeSpan.FromSeconds(1);
        _summaryEvery = summaryEvery ?? TimeSpan.FromMinutes(1);
        _startedAt = _resetAt = _summarisedAt = clock.GetTimestamp();
        _latest = read();
        _cpuAtReset = _latest.CpuTime;
        _gcPauseAtReset = _latest.TotalGcPause;
        _gen2AtReset = _latest.Gen2Collections;
        _queueMax = _latest.PendingWorkItems;
        _gcIndexSeen = _latest.GcIndex;
    }

    /// <summary>Reads the running process.</summary>
    public static ProcessReading Read()
    {
        using var process = Process.GetCurrentProcess();
        var info = GC.GetGCMemoryInfo();
        var longest = TimeSpan.Zero;
        foreach (var pause in info.PauseDurations) if (pause > longest) longest = pause;
        return new ProcessReading(
            process.TotalProcessorTime, process.WorkingSet64, process.PrivateMemorySize64, process.Threads.Count,
            process.HandleCount, longest, GC.GetTotalPauseDuration(), GC.CollectionCount(2),
            ThreadPool.PendingWorkItemCount, info.Index);
    }

    /// <summary>Starts sampling on its own thread.</summary>
    public ProcessSampler Start()
    {
        _thread = new Thread(Run)
        {
            IsBackground = true, Name = "ProcessSampler", Priority = ThreadPriority.BelowNormal
        };
        _thread.Start();
        return this;
    }

    /// <summary>Takes one reading and, if a minute has passed, writes the line.</summary>
    public void Sample()
    {
        var reading = _read();
        string? line = null;
        lock (_gate)
        {
            _latest = reading;
            // A collection is counted once, however many samples see it as the latest.
            if (reading.GcIndex > _gcIndexSeen)
            {
                _gcIndexSeen = reading.GcIndex;
                var pause = reading.LastGcPause.TotalMilliseconds;
                if (pause > _gcPauseMax) _gcPauseMax = pause;
            }
            if (reading.PendingWorkItems > _queueMax) _queueMax = reading.PendingWorkItems;
            var now = _clock.GetTimestamp();
            if (_summary is not null && _clock.GetElapsedTime(_summarisedAt, now) >= _summaryEvery)
            {
                _summarisedAt = now;
                line = SummaryLine();
            }
        }
        if (line is not null) _summary!(line);
    }

    /// <summary>Starts the figures again from now. The uptime goes on.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _resetAt = _clock.GetTimestamp();
            _cpuAtReset = _latest.CpuTime;
            _gcPauseAtReset = _latest.TotalGcPause;
            _gen2AtReset = _latest.Gen2Collections;
            _gcPauseMax = 0;
            _queueMax = _latest.PendingWorkItems;
            _gcIndexSeen = _latest.GcIndex;
        }
    }

    /// <summary>The figures now.</summary>
    public ProcessFigures Snapshot()
    {
        lock (_gate) return Figures();
    }

    /// <summary>The summary line's process part, without its leading <c>Summary</c>.</summary>
    public string Summary()
    {
        lock (_gate) return SummaryLine();
    }

    /// <summary>Stops sampling.</summary>
    public void Dispose()
    {
        _stop.Set();
        // A thread still in a sample comes back to wait on it: it is left for that thread, which is a background one.
        if (_thread?.Join(TimeSpan.FromSeconds(2)) ?? true) _stop.Dispose();
    }

    private void Run()
    {
        while (!_stop.Wait(_interval))
        {
            try
            {
                Sample();
            }
            catch (Exception)
            {
                // A reading that fails is skipped: watching must never hurt the server.
            }
        }
    }

    // Called with _gate held.
    private ProcessFigures Figures()
    {
        var now = _clock.GetTimestamp();
        var wall = _clock.GetElapsedTime(_resetAt, now).TotalSeconds;
        var cpu = wall > 0 ? (_latest.CpuTime - _cpuAtReset).TotalSeconds / wall / _cores * 100 : 0;
        return new ProcessFigures(
            Math.Max(0, cpu), _latest.WorkingSetBytes / MegabyteBytes, _latest.PrivateBytes / MegabyteBytes,
            _gcPauseMax, (_latest.TotalGcPause - _gcPauseAtReset).TotalMilliseconds,
            _latest.Gen2Collections - _gen2AtReset, _queueMax, _latest.Threads, _latest.Handles,
            _clock.GetElapsedTime(_startedAt, now).TotalSeconds);
    }

    private string SummaryLine()
    {
        var f = Figures();
        return string.Create(CultureInfo.InvariantCulture,
            $"process|cpu={f.CpuPercent:F1}%|ws={f.WorkingSetMb:F0}MB|gcPauseMax={f.GcPauseMsMax:F1}ms|tpQueueMax={f.ThreadPoolQueueLength}|threads={f.Threads}|handles={f.Handles}");
    }
}
