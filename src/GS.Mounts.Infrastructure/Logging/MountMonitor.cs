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

/// <summary>One line that begins a session log.</summary>
public readonly record struct LogHeaderLine(MonitorDevice Device, MonitorCategory Category, string Method, string Message);

/// <summary>
/// The monitor, structured like GSServer's: errors go to the error and session logs, warnings and
/// information to the session log, and while it runs, entries passing the device, category and type
/// filters are shown live and optionally written to the monitor log. One thread does all the writing.
/// Lines are GSServer's, with the slot after the second column. That column is the entry's ID number.
/// </summary>
public sealed class MountMonitor : IMonitor, IDisposable
{
    /// <summary>Entries the live view keeps.</summary>
    public const int RecentCapacity = 2000;

    private const int QueueCapacity = 20_000;

    private readonly record struct Item(
        MonitorEntry? Entry, LinkLogEntry Link, PulseEntry? Pulse, ChartLines? Chart = null);

    private sealed record ChartLines(int Slot, string Chart, IReadOnlyList<string> Lines);

    // What the listeners are to be told of an item once it is in its files: a pulse, or an entry with its number.
    private readonly record struct Told(PulseEntry? Pulse, MonitorEntry? Entry, bool Shown);

    private readonly ConcurrentQueue<Item> _queue = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Queue<MonitorEntry> _recent = new();
    private readonly IMountClock _clock;
    // One session log, one error log and one monitor log for each mount, in the mount's own folder; slot 0 is the
    // server's.
    // The writer thread's, inside _files: closing takes the files over if the writer has not finished in its time.
    private readonly Dictionary<int, LogFile> _session = [];
    private readonly Dictionary<int, LogFile> _errors = [];
    private readonly Dictionary<int, LogFile> _monitors = [];
    private readonly Dictionary<int, LogFile> _live = [];
    private readonly string? _directory;
    private readonly string _stamp;
    // One file for each slot's chart, so that recordings do not run into each other. Inside _files, as the logs.
    private readonly Dictionary<(int Slot, string Chart), LogFile> _charts = [];
    // Held while an item is taken from the queue and written to its files, and never while a listener is called.
    // Whoever holds it and finds _takenOver clear may write.
    private readonly Lock _files = new();
    private bool _takenOver;
    private readonly Thread _writer;
    private MonitorSettings _settings;
    private long _lastId;
    private int _count;
    private int _dropped;
    private volatile bool _stopping;

    /// <summary>Deletes old logs and starts the writer. With no folder, nothing is written to disk.</summary>
    public MountMonitor(string? directory, IMountClock clock, MonitorSettings settings, int retentionDays = 7)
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
                DeleteOldLogs(directory, retentionDays);
                // Numbering goes on from the logs already there, so that an ID names one entry.
                _lastId = LogFiles.LastId(directory);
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
        _directory = directory;
        _stamp = DateTime.Now.ToString("yyyy-MM-dd-HH", CultureInfo.InvariantCulture) + ".txt";
        _writer = new Thread(Run) { IsBackground = true, Name = "LogWriter", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    /// <summary>
    /// The lines that begin each mount's session log, which say what wrote it, for the mount (0 for the server's).
    /// Set before anything is logged.
    /// </summary>
    public Func<int, IReadOnlyList<LogHeaderLine>>? SessionHeader { get; set; }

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
        // As in GSServer, detail is gathered only while someone is monitoring it or it is being written to the monitor log.
        MonitorType.Data or MonitorType.Debug => Logs(Settings, device, category, type) || Shows(Settings, device, category, type),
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

    /// <inheritdoc />
    public void Chart(int slot, string chart, IReadOnlyList<string> lines)
    {
        // The name goes into a file's name, so only the charts there are will do.
        if (chart is not ("Plot" or "Pulses") || lines.Count == 0) return;
        Enqueue(new Item(null, default, null, new ChartLines(slot, chart, [.. lines])), MonitorType.Data);
    }

    /// <summary>Queues link traffic, whose text is built later on the writer thread.</summary>
    internal void LogLink(in LinkLogEntry link, MonitorType type)
    {
        var header = new MonitorEntry(_clock.ToUtc(link.Timestamp), link.Timestamp, 0, link.Slot,
            MonitorDevice.Telescope, MonitorCategory.Mount, type, Environment.CurrentManagedThreadId, "", "");
        Enqueue(new Item(header, link, null), type);
    }

    /// <summary>
    /// How long <see cref="Dispose"/> waits for the writer to write what is queued. A limit there must be: a listener
    /// that waits for the thread doing the closing would otherwise hold the server open for good.
    /// </summary>
    internal TimeSpan StopWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long <see cref="Dispose"/> goes on once that wait has run out: for the writer to end the write it is in
    /// the middle of, and then at writing what is left itself. What is still left after that is counted in a last
    /// line.
    /// </summary>
    internal TimeSpan FinishWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Writes what is queued and stops the writer. A writer that has not finished in <see cref="StopWait"/>, held by
    /// a listener or kept from the processor, is written for: the closing thread takes the files, writes the rest
    /// without telling the listeners, and closes them.
    /// </summary>
    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        // While the server runs the writer gives way to the mount's work. Now it is what the server waits for: left
        // at its low priority on a busy computer it did not get to the queue before the wait ran out, and the last
        // lines, which say how the server closed, were lost.
        try
        {
            _writer.Priority = ThreadPriority.Normal;
        }
        catch (ThreadStateException)
        {
            // It has ended already.
        }
        _wake.Set();
        if (!_writer.Join(StopWait)) Finish();
    }

    // The writer has not written what was queued in the time it had. Left there, the lines that say how the server
    // closed were lost without a word. The closing thread writes them, for no longer than FinishWait in all, and says
    // in a last line how many it had no time for. The writer writes nothing once the files are taken.
    private void Finish()
    {
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        // The writer has the files for one item at a time, so this is soon had unless its write does not end.
        if (!_files.TryEnter(FinishWait))
        {
            System.Diagnostics.Trace.TraceError(
                "Monitor: {0} entries were not written, as the server closed with the log writer still at a write",
                Volatile.Read(ref _count));
            return;
        }

        try
        {
            _takenOver = true;
            while (System.Diagnostics.Stopwatch.GetElapsedTime(began) < FinishWait && _queue.TryDequeue(out var item))
            {
                Interlocked.Decrement(ref _count);
                Written(item);
            }

            var lost = Interlocked.Exchange(ref _dropped, 0);
            while (_queue.TryDequeue(out _)) lost++;
            if (lost > 0)
                Written(Note(
                    $"{lost} log entries were not written: the server closed before the log writer had finished"));
            foreach (var file in Files()) Guard(file.Dispose);
        }
        finally
        {
            _files.Exit();
        }
    }

    // An entry of the monitor's own, for the server's logs.
    private Item Note(string message)
    {
        var now = _clock.GetTimestamp();
        return new Item(new MonitorEntry(_clock.ToUtc(now), now, 0, 0, MonitorDevice.Server, MonitorCategory.Server,
            MonitorType.Warning, Environment.CurrentManagedThreadId, nameof(MountMonitor), message), default, null);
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
            while (true)
            {
                Told told;
                // Taken and written as one: the closing thread, if it takes the files, finds each item either
                // written or still in the queue.
                lock (_files)
                {
                    if (_takenOver) return;
                    if (!_queue.TryDequeue(out var item)) break;
                    Interlocked.Decrement(ref _count);
                    told = Written(item);
                }
                Guard(() => Tell(told));
            }
            Told dropped = default;
            lock (_files)
            {
                if (_takenOver) return;
                var count = Interlocked.Exchange(ref _dropped, 0);
                if (count > 0) dropped = Written(Note($"{count} monitor entries were dropped"));
                foreach (var file in Files()) Guard(file.Flush);
            }
            Guard(() => Tell(dropped));
            if (last) break;
            _wake.WaitOne(250);
        }
        lock (_files)
        {
            if (_takenOver) return;
            foreach (var file in Files()) Guard(file.Dispose);
        }
    }

    private List<LogFile> Files() =>
        [.. _session.Values, .. _errors.Values, .. _monitors.Values, .. _live.Values, .. _charts.Values];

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

    // Writes an item to its files, inside _files, and says what the listeners are to be told of it. A write that
    // fails ends the item there, with the listeners told of it only as far as it had got.
    private Told Written(in Item item)
    {
        Told told = default;
        try
        {
            if (item.Pulse is { } pulse) return new Told(pulse, null, false);
            if (item.Chart is { } chart)
            {
                Write(chart);
                return default;
            }
            var entry = item.Entry!;
            if (entry.Method.Length == 0) entry = MonitorLinkLog.Describe(entry, item.Link);
            // As GSServer: the message is trimmed and otherwise written as it is, columns and further lines included.
            Route(entry with { Message = entry.Message.Trim() }, ref told);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Monitor: {0}", e.Message);
        }
        return told;
    }

    // The listeners, on the writer thread and outside _files: one that waits for another thread holds up no write
    // but the writer's own next one.
    private void Tell(in Told told)
    {
        if (told.Pulse is { } pulse)
        {
            PulseAdded?.Invoke(this, pulse);
            return;
        }
        if (told.Entry is not { } entry) return;
        if (entry.Type is MonitorType.Warning or MonitorType.Error)
            Guard(() => Alerted?.Invoke(this, entry));
        if (!told.Shown) return;
        lock (_recent)
        {
            if (_recent.Count == RecentCapacity) _recent.Dequeue();
            _recent.Enqueue(entry);
        }
        EntryAdded?.Invoke(this, entry);
    }

    private void Route(MonitorEntry entry, ref Told told)
    {
        var settings = Settings;
        var error = entry.Type == MonitorType.Error;
        var session = settings.LogSession
                      && entry.Type is MonitorType.Information or MonitorType.Warning or MonitorType.Error;
        var shown = Shows(settings, entry.Device, entry.Category, entry.Type);
        // The monitor log is its own switch: it needs the ticked choices but not the live monitor.
        var logged = Logs(settings, entry.Device, entry.Category, entry.Type);
        // The live view's own file holds what the live view shows.
        var liveFile = shown && settings.LiveToFile;
        // A log begins with its header, which takes the numbers before the entry does.
        var sessionLog = session ? SessionLog(entry) : null;
        // Only what goes somewhere takes a number.
        if (error || session || shown || logged) entry = entry with { Index = ++_lastId };

        if (error) FileOf(_errors, "GSErrorLog", entry.Slot).Write(entry);
        sessionLog?.Write(entry);
        // From here a warning or an error is told of, whatever becomes of the writes that follow.
        told = new Told(null, entry, false);

        if (logged) FileOf(_monitors, "GSMonitorLog", entry.Slot).Write(entry);
        if (liveFile) FileOf(_live, "GSLiveLog", entry.Slot).Write(entry);
        told = new Told(null, entry, shown);
    }

    // The mount's file of that kind: GSSessionLog1-2026-12-02-09.txt in the mount's folder.
    private LogFile FileOf(Dictionary<int, LogFile> files, string prefix, int slot)
    {
        if (!files.TryGetValue(slot, out var file))
            files[slot] = file = new LogFile(_directory is null
                ? null
                : Path.Combine(_directory, LogFiles.FolderOf(slot), $"{prefix}{slot}-{_stamp}"));
        return file;
    }

    // The mount's session log, which says what wrote it before anything else.
    private LogFile SessionLog(MonitorEntry entry)
    {
        var known = _session.ContainsKey(entry.Slot);
        var file = FileOf(_session, "GSSessionLog", entry.Slot);
        if (known || SessionHeader is not { } header) return file;
        foreach (var line in header(entry.Slot))
            file.Write(entry with
            {
                Index = ++_lastId, Device = line.Device, Category = line.Category, Type = MonitorType.Information,
                Method = line.Method, Message = line.Message
            });
        return file;
    }

    // Named as the mount's other logs: GSPlotChartLog1-2026-12-02-09.txt in the mount's folder.
    private void Write(ChartLines chart)
    {
        if (_directory is null) return;
        var key = (chart.Slot, chart.Chart);
        if (!_charts.TryGetValue(key, out var file))
            _charts[key] = file = new LogFile(Path.Combine(_directory, LogFiles.FolderOf(chart.Slot),
                $"GS{chart.Chart}ChartLog{chart.Slot}-{_stamp}"));
        foreach (var line in chart.Lines) file.Write(line);
    }

    private static bool Ticked(MonitorSettings s, MonitorDevice device, MonitorCategory category, MonitorType type) =>
        s.Devices.Contains(device) && s.Categories.Contains(category) && s.Types.Contains(type);

    // What the live monitor shows.
    private static bool Shows(MonitorSettings s, MonitorDevice device, MonitorCategory category, MonitorType type) =>
        s.StartMonitor && Ticked(s, device, category, type);

    // What is written to the monitor log, with or without the live view.
    private static bool Logs(MonitorSettings s, MonitorDevice device, MonitorCategory category, MonitorType type) =>
        s.LogMonitor && Ticked(s, device, category, type);

    private static void DeleteOldLogs(string directory, int days)
    {
        var limit = DateTime.UtcNow.AddDays(-days);
        // GSServer's names and its measure of age. Its chart logs are GSPlotChartLog and GSPulsesChartLog.
        foreach (var name in new[]
                     { "GSSessionLog", "GSErrorLog", "GSChartingLog", "GSMonitorLog", "GSLiveLog", "GSPlotChartLog", "GSPulsesChartLog" })
        foreach (var path in Directory.GetFiles(directory, name + "*.txt", SearchOption.AllDirectories))
        {
            Guard(() =>
            {
                if (System.IO.File.GetCreationTimeUtc(path) < limit) System.IO.File.Delete(path);
            });
        }
    }

    /// <summary>One pipe-separated log file, created when first written. Used inside the monitor's _files.</summary>
    private sealed class LogFile(string? path) : IDisposable
    {
        private StreamWriter? _stream;

        public void Write(MonitorEntry e) => Write(LogFiles.Line(e));

        public void Write(string line)
        {
            if (path is null) return;
            if (_stream is null) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _stream ??= new StreamWriter(
                new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
            _stream.WriteLine(line);
        }

        public void Flush() => _stream?.Flush();

        public void Dispose() => _stream?.Dispose();
    }
}
