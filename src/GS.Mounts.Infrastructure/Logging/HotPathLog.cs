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
using System.Collections.Concurrent;
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Infrastructure.Link;
using Microsoft.Extensions.Logging;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// Takes records from link and pulse threads without blocking them and writes them on its own thread
/// (spec section 14.2). If the writer falls far behind, records are dropped and counted.
/// </summary>
public sealed class HotPathLog : ILinkLog, IDisposable
{
    private const int Capacity = 20_000;

    private readonly ConcurrentQueue<LinkLogEntry> _queue = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ILogger _logger;
    private readonly IMountClock _clock;
    private readonly bool _logPolls;
    private readonly Thread _writer;
    private int _count;
    private int _dropped;
    private volatile bool _stopping;

    /// <summary>Starts the writer thread.</summary>
    public HotPathLog(ILoggerFactory factory, IMountClock clock, bool logPolls)
    {
        _logger = factory.CreateLogger(typeof(MountLink).FullName!);
        _clock = clock;
        _logPolls = logPolls;
        _writer = new Thread(Run) { IsBackground = true, Name = "LogWriter", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    /// <inheritdoc />
    public void Add(in LinkLogEntry entry)
    {
        var routinePoll = entry is { Kind: RequestKind.Poll, Event: LinkEvent.Sent }
                          or { Kind: RequestKind.Poll, Event: LinkEvent.Completed, Status: ReplyStatus.Ok };
        if (_stopping || (routinePoll && !_logPolls)) return;
        if (Interlocked.Increment(ref _count) > Capacity)
        {
            Interlocked.Decrement(ref _count);
            Interlocked.Increment(ref _dropped);
            return;
        }
        _queue.Enqueue(entry);
        _wake.Set();
    }

    /// <summary>Writes what is queued and stops the writer.</summary>
    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        _wake.Set();
        _writer.Join(TimeSpan.FromSeconds(5));
    }

    private void Run()
    {
        while (true)
        {
            // Read the flag before draining, so that nothing queued before Dispose is lost.
            var last = _stopping;
            while (_queue.TryDequeue(out var entry))
            {
                Interlocked.Decrement(ref _count);
                Write(entry);
            }
            var dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0) _logger.LogWarning("{Dropped} link records were dropped", dropped);
            if (last) return;
            _wake.WaitOne(100);
        }
    }

    private void Write(in LinkLogEntry entry)
    {
        var level = entry.Event switch
        {
            LinkEvent.ReopenFailed => LogLevel.Error,
            LinkEvent.LateReply or LinkEvent.Drained or LinkEvent.LaneSlow or LinkEvent.ListenerFailed => LogLevel.Warning,
            LinkEvent.LaneRecovered => LogLevel.Information,
            LinkEvent.Completed when entry.Status != ReplyStatus.Ok => LogLevel.Warning,
            _ => LogLevel.Debug
        };
        if (!_logger.IsEnabled(level)) return;
        _logger.Log(level,
            "{Utc} slot {Slot} #{Seq} {Event} {Kind} {Status} {Elapsed} ms qpc {Qpc} [{Hex}] {Ascii}",
            _clock.ToUtc(entry.Timestamp).ToString("HH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture),
            entry.Slot, entry.Seq, entry.Event, entry.Kind, entry.Status,
            entry.Elapsed.TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            entry.Timestamp, Hex(entry.Bytes), Ascii(entry.Bytes));
    }

    private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace('-', ' ');

    private static string Ascii(byte[] bytes)
    {
        var text = new StringBuilder(bytes.Length);
        foreach (var b in bytes) text.Append(b is >= 32 and < 127 ? (char)b : '.');
        return text.ToString();
    }
}
