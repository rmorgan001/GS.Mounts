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

/// <summary>Reads the pipe-separated files <see cref="MountMonitor"/> writes.</summary>
public static class LogFiles
{
    private static readonly string[] Prefixes = ["GSSessionLog", "GSErrorLog", "GSMonitorLog"];

    /// <summary>The names of the logs in a folder, newest first.</summary>
    public static IReadOnlyList<string> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return
        [
            .. new DirectoryInfo(folder).GetFiles("GS*Log*.txt")
                .Where(f => Prefixes.Any(p => f.Name.StartsWith(p, StringComparison.Ordinal)))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => f.Name)
        ];
    }

    /// <summary>
    /// The entries of a log, which may still be being written. Only names that <see cref="List"/> gives are read.
    /// Lines that are not entries are left out.
    /// </summary>
    /// <exception cref="IOException">There is no such log, or it cannot be read.</exception>
    public static IReadOnlyList<MonitorEntry> Read(string folder, string name)
    {
        if (!List(folder).Contains(name)) throw new FileNotFoundException($"There is no log called {name}");
        using var stream = new FileStream(
            Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var entries = new List<MonitorEntry>();
        while (reader.ReadLine() is { } line)
            if (Parse(line) is { } entry)
                entries.Add(entry);
        return entries;
    }

    // time|index|slot|device|category|type|thread|method|message
    private static MonitorEntry? Parse(string line)
    {
        var parts = line.Split('|', 9);
        var invariant = CultureInfo.InvariantCulture;
        return parts.Length == 9
               && DateTime.TryParseExact(parts[0], "yyyy-MM-dd HH:mm:ss.ffffff", invariant,
                   DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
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
