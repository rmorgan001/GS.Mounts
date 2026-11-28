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
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Infrastructure.Link;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// The monitor, structured like GSServer's: errors go to the error and session logs, warnings and
/// information to the session log, and while it runs, entries passing the device, category and type
/// filters are shown live and optionally written to the monitor log. One thread does all the writing.
/// </summary>
public sealed class MountMonitor : IMonitor, IDisposable
{
    /// <summary>Entries the live view keeps.</summary>
    public const int RecentCapacity = 2000;

    private const int QueueCapacity = 20_000;
    private const int RetentionDays = 7;

    private readonly record struct Item(MonitorEntry? Entry, LinkLogEntry Link, PulseEntry? Pulse);

    private readonly ConcurrentQueue<Item> _queue = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Queue<MonitorEntry> _recent = new();
    private readonly IMountClock _clock;
    private readonly LogFile _session;
    private readonly LogFile _errors;
    private readonly LogFile _monitor;
    private readonly Thread _writer;
    private MonitorSettings _settings;
    private long _viewIndex;
    private int _count;
    private int _dropped;
    private volatile bool _stopping;

    /// <summary>Deletes old logs and starts the writer. With no folder, nothing is written to disk.</summary>
    public MountMonitor(string? directory, IMountClock clock, MonitorSettings settings)
    {
        if (directory is not null)
        {
            try
            {
                Directory.CreateDirectory(directory);
                // Shows that the folder can be written to, which creating one that exists does not.
                var probe = Path.Combine(directory, ".write-" + Guid.NewGuid().ToString("N"));
                System.IO.File.WriteAllBytes(probe, []);
                System.IO.File.Delete(probe);
                DeleteOldLogs(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                          or NotSupportedException or System.Security.SecurityException)
            {
                // The server serves its mounts without logs rather than not at all.
                Unusable = $"No logs are written: the log folder {directory} cannot be used. {e.Message}";
                directory = null;
            }
        }
        _clock = clock;
        _settings = settings;
        var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd-HH", CultureInfo.InvariantCulture) + ".txt";
        string? File(string name) => directory is null ? null : Path.Combine(directory, name + stamp);
        _session = new LogFile(File("GSSessionLog"));
        _errors = new LogFile(File("GSErrorLog"));
        _monitor = new LogFile(File("GSMonitorLog"));
        _writer = new Thread(Run) { IsBackground = true, Name = "LogWriter", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    /// <summary>Why no logs are written although a folder was given, or null.</summary>
    public string? Unusable { get; }

    /// <summary>Raised on the writer thread for each entry the running monitor shows.</summary>
    public event EventHandler<MonitorEntry>? EntryAdded;

    /// <summary>Raised on the writer thread for every warning and error.</summary>
    public event EventHandler<MonitorEntry>? Alerted;

    /// <summary>Raised on the writer thread for every pulse.</summary>
    public event EventHandler<PulseEntry>? PulseAdded;

    internal MonitorSettings Settings => Volatile.Read(ref _settings);

    /// <summary>The live monitor is switched on.</summary>
    public bool IsRunning => Settings.StartMonitor;

    /// <summary>Changes the switches while running.</summary>
    public void Apply(MonitorSettings settings) => Volatile.Write(ref _settings, settings);

    /// <summary>The newest entries the running monitor has shown, oldest first.</summary>
    public IReadOnlyList<MonitorEntry> Recent()
    {
        lock (_recent) return [.. _recent];
    }

    /// <inheritdoc />
    public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => type switch
    {
        // As in GSServer, detail is gathered only while someone is monitoring it.
        MonitorType.Data or MonitorType.Debug => Shows(Settings, device, category, type),
        _ => true
    };

    /// <inheritdoc />
    public void Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
        [CallerMemberName] string method = "")
    {
        if (!Wants(device, category, type)) return;
        var now = _clock.GetTimestamp();
        Enqueue(new Item(new MonitorEntry(_clock.ToUtc(now), now, 0, slot, device, category, type,
            Environment.CurrentManagedThreadId, method.Trim(), message), default, null), type);
    }

    /// <inheritdoc />
    public void Pulse(PulseEntry pulse) => Enqueue(new Item(null, default, pulse), MonitorType.Data);

    /// <summary>Queues link traffic, whose text is built later on the writer thread.</summary>
    internal void LogLink(in LinkLogEntry link, MonitorType type)
    {
        var header = new MonitorEntry(_clock.ToUtc(link.Timestamp), link.Timestamp, 0, link.Slot,
            MonitorDevice.Telescope, MonitorCategory.Mount, type, Environment.CurrentManagedThreadId, "", "");
        Enqueue(new Item(header, link, null), type);
    }

    /// <summary>Writes what is queued and stops the writer.</summary>
    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        _wake.Set();
        _writer.Join(TimeSpan.FromSeconds(5));
    }

    private void Enqueue(in Item item, MonitorType type)
    {
        if (_stopping) return;
        // A writer far behind costs detail, never errors.
        if (Interlocked.Increment(ref _count) > QueueCapacity && type != MonitorType.Error)
        {
            Interlocked.Decrement(ref _count);
            Interlocked.Increment(ref _dropped);
            return;
        }
        _queue.Enqueue(item);
        _wake.Set();
    }

    private void Run()
    {
        while (true)
        {
            // Read the flag before draining, so that nothing queued before Dispose is lost.
            var last = _stopping;
            while (_queue.TryDequeue(out var item))
            {
                Interlocked.Decrement(ref _count);
                Guard(() => Process(item));
            }
            var dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0)
            {
                var now = _clock.GetTimestamp();
                Guard(() => Route(new MonitorEntry(_clock.ToUtc(now), now, 0, 0, MonitorDevice.Server,
                    MonitorCategory.Server, MonitorType.Warning, Environment.CurrentManagedThreadId,
                    nameof(MountMonitor), $"{dropped} monitor entries were dropped")));
            }
            foreach (var file in new[] { _session, _errors, _monitor }) Guard(file.Flush);
            if (last) break;
            _wake.WaitOne(250);
        }
        foreach (var file in new[] { _session, _errors, _monitor }) Guard(file.Dispose);
    }

    // A full disk or a faulty listener must not end the writer; there is nowhere left to report it.
    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Monitor: {0}", e.Message);
        }
    }

    private void Process(in Item item)
    {
        if (item.Pulse is { } pulse)
        {
            PulseAdded?.Invoke(this, pulse);
            return;
        }
        var entry = item.Entry!;
        if (entry.Method.Length == 0)
            entry = entry with { Method = item.Link.Event.ToString(), Message = Describe(item.Link) };
        Route(entry with { Message = OneColumn(entry.Message) });
    }

    private void Route(MonitorEntry entry)
    {
        var settings = Settings;
        if (entry.Type == MonitorType.Error) _errors.Write(entry);
        if (settings.LogSession
            && entry.Type is MonitorType.Information or MonitorType.Warning or MonitorType.Error)
            _session.Write(entry);
        if (entry.Type is MonitorType.Warning or MonitorType.Error)
            Guard(() => Alerted?.Invoke(this, entry));

        if (!Shows(settings, entry.Device, entry.Category, entry.Type)) return;
        var shown = entry with { Index = ++_viewIndex };
        lock (_recent)
        {
            if (_recent.Count == RecentCapacity) _recent.Dequeue();
            _recent.Enqueue(shown);
        }
        if (settings.LogMonitor) _monitor.Write(shown);
        EntryAdded?.Invoke(this, shown);
    }

    private static bool Shows(MonitorSettings s, MonitorDevice device, MonitorCategory category, MonitorType type) =>
        s.StartMonitor && s.Devices.Contains(device) && s.Categories.Contains(category) && s.Types.Contains(type);

    private static string OneColumn(string message) =>
        message.Trim().Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');

    private static string Describe(in LinkLogEntry link)
    {
        var ascii = new StringBuilder(link.Bytes.Length);
        foreach (var b in link.Bytes) ascii.Append(b is >= 32 and < 127 ? (char)b : '.');
        var hex = BitConverter.ToString(link.Bytes).Replace('-', ' ');
        return string.Create(CultureInfo.InvariantCulture,
            $"#{link.Seq} {link.Kind} {link.Status} {link.Elapsed.TotalMilliseconds:F3} ms qpc {link.Timestamp} [{hex}] {ascii}");
    }

    private static void DeleteOldLogs(string directory)
    {
        var limit = DateTime.UtcNow.AddDays(-RetentionDays);
        foreach (var name in new[] { "GSSessionLog", "GSErrorLog", "GSMonitorLog" })
        foreach (var path in Directory.GetFiles(directory, name + "*.txt"))
        {
            Guard(() =>
            {
                if (File.GetLastWriteTimeUtc(path) < limit) File.Delete(path);
            });
        }
    }

    /// <summary>One pipe-separated log file, created when first written. Used by the writer thread only.</summary>
    private sealed class LogFile(string? path) : IDisposable
    {
        private StreamWriter? _stream;
        private long _index;

        public void Write(MonitorEntry e)
        {
            if (path is null) return;
            _stream ??= new StreamWriter(
                new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
            _stream.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{e.Utc:yyyy-MM-dd HH:mm:ss.ffffff}|{++_index:00000}|{e.Slot}|{e.Device}|{e.Category}|{e.Type}|{e.Thread}|{e.Method}|{e.Message}"));
        }

        public void Flush() => _stream?.Flush();

        public void Dispose() => _stream?.Dispose();
    }
}
