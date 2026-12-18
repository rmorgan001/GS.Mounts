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
using System.Globalization;
using System.Text;
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>The pipe-separated files <see cref="MountMonitor"/> writes and reads back.</summary>
public static class LogFiles
{
    /// <summary>GSServer's time, local to the computer.</summary>
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff";

    // Enough of a log's end to hold its last entry, whatever came after it.
    private const int Tail = 256 * 1024;

    private static readonly string[] Prefixes = ["GSSessionLog", "GSErrorLog", "GSLiveLog", "GSMonitorLog"];

    /// <summary>
    /// GSServer's line with the slot added: time|ID|slot|device|category|type|thread|method|message.
    /// </summary>
    public static string Line(MonitorEntry e) => string.Create(CultureInfo.InvariantCulture,
        $"{e.Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}|{e.Index:00000}|{e.Slot}|{e.Device}|{e.Category}|{e.Type}|{e.Thread}|{e.Method}|{e.Message}");

    /// <summary>The folder of a mount's logs, inside the log folder: Mount1Logs, or ServerLogs for slot 0.</summary>
    public static string FolderOf(int slot) => slot == 0 ? "ServerLogs" : "Mount" + slot.ToString(CultureInfo.InvariantCulture) + "Logs";

    // The log folder and the folder of each mount, the logs of earlier versions being in the first.
    private static IEnumerable<FileInfo> Files(string folder) => !Directory.Exists(folder)
        ? []
        : new DirectoryInfo(folder).GetFiles("GS*Log*.txt", SearchOption.AllDirectories)
            .Where(f => f.Directory!.FullName == new DirectoryInfo(folder).FullName
                        || f.Directory.Parent?.FullName == new DirectoryInfo(folder).FullName);

    /// <summary>The names of the logs in a folder and the mounts' folders in it, newest first.</summary>
    public static IReadOnlyList<string> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return
        [
            .. Files(folder)
                .Where(f => Prefixes.Any(p => f.Name.StartsWith(p, StringComparison.Ordinal)))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => f.Name)
                .Distinct(StringComparer.Ordinal)
        ];
    }

    /// <summary>The largest ID number in the folder's logs, or 0. A log that cannot be read is passed over.</summary>
    public static long LastId(string folder)
    {
        long last = 0;
        foreach (var name in List(folder))
        {
            try
            {
                using var stream = Open(folder, name);
                var skipped = stream.Length > Tail;
                if (skipped) stream.Seek(-Tail, SeekOrigin.End);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                // The seek will have landed inside a line.
                if (skipped) reader.ReadLine();
                while (reader.ReadLine() is { } line)
                    if (Parse(line) is { } entry)
                        last = Math.Max(last, entry.Index);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("{0} could not be read: {1}", name, e.Message);
            }
        }
        return last;
    }

    /// <summary>
    /// The entries of a log, which may still be being written. Only names that <see cref="List"/> gives are read.
    /// A line that does not begin an entry continues the message of the one before it.
    /// </summary>
    /// <exception cref="IOException">There is no such log, or it cannot be read.</exception>
    public static IReadOnlyList<MonitorEntry> Read(string folder, string name)
    {
        if (!List(folder).Contains(name)) throw new FileNotFoundException($"There is no log called {name}");
        using var stream = Open(folder, name);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var entries = new List<MonitorEntry>();
        StringBuilder? message = null;
        void Finish()
        {
            if (message is null) return;
            entries[^1] = entries[^1] with { Message = message.ToString() };
            message = null;
        }
        while (reader.ReadLine() is { } line)
        {
            if (Parse(line) is { } entry)
            {
                Finish();
                entries.Add(entry);
            }
            else if (entries.Count > 0)
            {
                (message ??= new StringBuilder(entries[^1].Message)).Append('\n').Append(line);
            }
        }
        Finish();
        return entries;
    }

    private static FileStream Open(string folder, string name) => new(
        Files(folder).First(f => f.Name == name).FullName,
        FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // The message is last, so that it may hold further columns.
    private static MonitorEntry? Parse(string line)
    {
        var parts = line.Split('|', 9);
        var invariant = CultureInfo.InvariantCulture;
        return parts.Length == 9
               && DateTime.TryParseExact(parts[0], TimeFormat, invariant,
                   DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var utc)
               && long.TryParse(parts[1], invariant, out var index)
               && int.TryParse(parts[2], invariant, out var slot)
               && Enum.TryParse<MonitorDevice>(parts[3], out var device)
               && Enum.TryParse<MonitorCategory>(parts[4], out var category)
               && Enum.TryParse<MonitorType>(parts[5], out var type)
               && int.TryParse(parts[6], invariant, out var thread)
            ? new MonitorEntry(utc, 0, index, slot, device, category, type, thread, parts[7], parts[8])
            : null;
    }
}
