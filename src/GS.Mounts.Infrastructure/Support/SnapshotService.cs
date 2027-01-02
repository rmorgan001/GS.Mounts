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
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Logging;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>What a snapshot's manifest says of the computer.</summary>
/// <param name="AppVersion">This program's version.</param>
/// <param name="WindowsVersion">The Windows version.</param>
/// <param name="DotNetVersion">The .NET version.</param>
/// <param name="AscomPlatformVersion">Reads the ASCOM Platform's version; null if there is none.</param>
public sealed record SnapshotEnvironment(
    string AppVersion, string WindowsVersion, string DotNetVersion, Func<string?> AscomPlatformVersion);

/// <summary>
/// The copy of the settings and sites in the user's Documents (spec section 14.1.5), for support: the newest, in
/// <c>LatestSettings</c>. The access code's hash is never copied to it. It is complete or absent, and one that fails is
/// logged and holds nothing up. Whenever it is written, the running version's set of the live files, which is complete,
/// is written too (<see cref="VersionFolders"/>), and the dated folders that earlier versions kept beside
/// <c>LatestSettings</c> are then removed.
/// </summary>
public sealed partial class SnapshotService : IDisposable
{
    /// <summary>The start of the name of the file describing the computer, in the log folder.</summary>
    public const string EnvironmentPrefix = "GSSEnvironment";

    /// <summary>
    /// The files that account for the computer, newest first: those in the server's folder of the logs, and those
    /// an earlier version left in the log folder itself.
    /// </summary>
    public static IEnumerable<string> EnvironmentFiles(string logFolder) =>
        new[] { logFolder, Path.Combine(logFolder, "Server"), Path.Combine(logFolder, LogFiles.FolderOf(0)) }
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, EnvironmentPrefix + "*.log"))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal);

    /// <summary>How long saving must pause before a save is snapshotted.</summary>
    public static readonly TimeSpan UsualDebounce = TimeSpan.FromSeconds(5);

    // The logs a support package takes.
    private static readonly TimeSpan PackagedLogs = TimeSpan.FromDays(2);

    private static readonly string[] Files = ["settings", "sites"];

    // What GotoSide.txt gathers of each mount: lines of these two methods, and this many of the second.
    private const string SideSettings = "GotoSideSettings";
    private const string SideDecision = "GotoSideDecision";
    private const int SideDecisions = 50;

    /// <summary>How the message begins that says that each copy that could not be written now has been.</summary>
    public const string MadeGood = "Every copy of the settings is up to date again";

    private readonly string _data;
    private readonly string _root;
    private readonly SnapshotEnvironment _environment;
    private readonly TimeProvider _time;
    private readonly Action<bool, string> _log;
    private readonly TimeSpan _debounce;
    private readonly Lock _gate = new();
    private readonly Lock _timing = new();
    private ITimer? _timer;
    private bool _disposed;
    // A save has been made that no snapshot holds yet.
    private bool _waiting;
    // The last try at each of the two copies failed.
    private bool _latestFailed;
    private bool _setFailed;
    // Either had failed when that was last looked at.
    private bool _behind;
    // The dated folders that could not be removed and have been said so.
    private readonly HashSet<string> _saidKept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Snapshots of a data folder, written under a root.</summary>
    /// <param name="dataFolder">The folder of settings.json and sites.json.</param>
    /// <param name="root">GS.Mounts in the user's Documents.</param>
    /// <param name="environment">For the manifest.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    /// <param name="time">The clock.</param>
    /// <param name="debounce">How long saving must pause; the usual five seconds if not given.</param>
    /// <param name="versions">The sets kept for each version; none are written without it and the version.</param>
    /// <param name="version">The running version.</param>
    public SnapshotService(
        string dataFolder, string root, SnapshotEnvironment environment, Action<bool, string> log,
        TimeProvider? time = null, TimeSpan? debounce = null, VersionFolders? versions = null,
        BuildVersion? version = null)
    {
        Versions = versions;
        Version = version;
        _data = dataFolder;
        _root = root;
        _environment = SetContents.Forgiving(environment, log);
        _log = log;
        _time = time ?? TimeProvider.System;
        _debounce = debounce ?? UsualDebounce;
    }

    /// <summary>The sets kept for each version; null if none are kept.</summary>
    public VersionFolders? Versions { get; }

    /// <summary>The version whose set is written; null if none is.</summary>
    public BuildVersion? Version { get; }

    /// <summary>
    /// True for a message, given as a failure, that says that a copy could not be written: it holds until one that
    /// begins with <see cref="MadeGood"/>. Any other failure is of something beside the copies.
    /// </summary>
    /// <param name="message">What the log was given.</param>
    public bool IsFailedCopy(string message) =>
        message.StartsWith("Snapshot (", StringComparison.Ordinal)
        || (Version is { } running && message.StartsWith($"Settings of {running} (", StringComparison.Ordinal));

    /// <summary>The folder of the newest copy.</summary>
    public string Latest => Path.Combine(_root, "LatestSettings");

    /// <summary>The folder support packages are written to.</summary>
    public string Root => _root;

    /// <summary>Settings or sites were saved: a snapshot follows once saving has paused.</summary>
    public void Saved()
    {
        lock (_timing)
        {
            if (_disposed) return;
            _timer ??= _time.CreateTimer(_ => TakeWaiting(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _waiting = true;
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Takes a snapshot now. Returns the folder of the newest copy, or null if it could not be written, which is
    /// logged. The version's set is written whether it could or not. Never throws.
    /// </summary>
    public string? Take(string trigger)
    {
        lock (_gate)
        {
            string? made = null;
            try
            {
                // The folder's earlier name.
                Rename("Latest", Latest);
                Directory.CreateDirectory(_root);
                Tidy();
                _latestFailed = !ReplaceLatest(trigger);
                made = Latest;
                _log(false, $"Snapshot ({trigger}) written to {made}");
            }
            catch (Exception e)
            {
                _latestFailed = true;
                _log(true, $"Snapshot ({trigger}) failed: {e.Message}");
            }
            KeepVersionSet(trigger);
            SayMadeGood(trigger);
            return made;
        }
    }

    // The set is made from the live files, not from the cleared copy. What fails there is logged there.
    private void KeepVersionSet(string trigger)
    {
        if (Versions is null || Version is not { } running) return;
        if (Versions.Write(running, trigger, own: true, out _setFailed)) RemoveDatedFolders();
    }

    // Once after a failure, when neither copy is behind any more. A copy that had nothing to write is not behind.
    private void SayMadeGood(string trigger)
    {
        var behind = _latestFailed || _setFailed;
        if (_behind && !behind) _log(false, $"{MadeGood} ({trigger})");
        _behind = behind;
    }

    // Earlier versions kept dated copies in these two folders, and one run after this makes them again. Nothing else
    // there is touched: the data folder may be the root, and then the versions' folders are in the first of them.
    private void RemoveDatedFolders()
    {
        foreach (var name in new[] { VersionFolders.Name, "Snapshots" })
        {
            var parent = Path.Combine(_root, name);
            RemoveOnce(parent, () =>
            {
                if (!Directory.Exists(parent)) return;
                foreach (var folder in Directory.GetDirectories(parent))
                    RemoveOnce(folder, () =>
                    {
                        if (DatedName().IsMatch(Path.GetFileName(folder)) || IsStoppedCopy(folder))
                            Directory.Delete(folder, true);
                    });
                if (!Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            });
        }
    }

    // A dated copy that an earlier version was stopped in the middle of, before it had its name. It holds nothing but
    // the files that version put there: with anything else in it, someone has used it, and it stays.
    private static bool IsStoppedCopy(string folder) =>
        StoppedName().IsMatch(Path.GetFileName(folder))
        && new DirectoryInfo(folder).EnumerateFileSystemInfos()
            .All(e => e is FileInfo && e.Name is "settings.json" or "sites.json" or "manifest.json");

    // Said once, as this is tried at every save.
    private void RemoveOnce(string folder, Action remove)
    {
        try
        {
            remove();
        }
        catch (Exception e)
        {
            if (_saidKept.Add(folder)) _log(true, $"Error removing old copies in {folder}: {e.Message}");
        }
    }

    private void Rename(string earlierName, string folder)
    {
        var earlier = Path.Combine(_root, earlierName);
        if (Directory.Exists(earlier) && !Directory.Exists(folder))
            Attempt($"renaming the {earlierName} folder", () => Directory.Move(earlier, folder));
    }

    /// <summary>
    /// Zips the newest copy, the saved notices, the files of Gym, the last two days of logs and the newest account of
    /// the computer into the root, with GotoSide.txt where the logs tell of the side of the pier. Returns the zip's path. The copy is
    /// cleared again as it is packaged, and the logs are cleared of the ntfy topic and of any secret among the
    /// settings they begin with: either may have been written by an earlier version that left them in.
    /// </summary>
    /// <param name="logFolder">The folder of the logs.</param>
    /// <exception cref="IOException">There is nothing to package, or the zip cannot be written.</exception>
    public string Package(string logFolder)
    {
        // So that the package holds the settings as they are now; a failure leaves the last copy to be packaged.
        Take("support");
        lock (_gate)
        {
            if (!Directory.Exists(Latest)) throw new IOException("There is no copy of the settings to package");
            Directory.CreateDirectory(_root);
            var path = Unused(_root, $"GS.Mounts-Support-{_time.GetLocalNow():yyyyMMdd-HHmmss}", ".zip");
            var temporary = path + ".tmp";
            try
            {
                using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
                {
                    // The topic as it is now, and as the copy has it, which may be an older one.
                    var topics = new HashSet<string>(StringComparer.Ordinal);
                    var settings = Path.Combine(_data, "settings.json");
                    if (File.Exists(settings))
                        Attempt("reading the settings", () => Topics(JsonNode.Parse(File.ReadAllText(settings)), topics));
                    foreach (var file in Directory.GetFiles(Latest, "*.json")) AddCopy(zip, file, topics);
                    var notices = Path.Combine(_data, "notices.json");
                    if (File.Exists(notices)) Add(zip, notices, "Notices", topics);
                    // What Gym keeps of its runs, cable checks and gear maps. One that cannot be read is left out.
                    var gym = Path.Combine(_data, "Gym");
                    if (Directory.Exists(gym))
                        foreach (var file in Directory.GetFiles(gym, "*.json"))
                            Attempt($"packaging {Path.GetFileName(file)}", () => Add(zip, file, "Gym", topics));
                    var since = _time.GetUtcNow().UtcDateTime - PackagedLogs;
                    if (Directory.Exists(logFolder))
                    {
                        foreach (var file in Directory.GetFiles(logFolder, "GS*Log*.txt", SearchOption.AllDirectories))
                            if (File.GetLastWriteTimeUtc(file) >= since)
                                Add(zip, file, "Logs", topics);
                        AddSide(zip, logFolder, since, topics);
                    }
                    if (EnvironmentFiles(logFolder).FirstOrDefault() is { } computer)
                        Add(zip, computer, "Environment", topics);
                }
                File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) Attempt("removing a part package", () => File.Delete(temporary));
            }
            _log(false, $"Support package written to {path}");
            return path;
        }
    }

    /// <inheritdoc />
    private void TakeWaiting()
    {
        // The gate comes first, so that Dispose cannot find nothing waiting while a save taken up is not yet written.
        lock (_gate)
        {
            lock (_timing)
            {
                if (!_waiting) return;
                _waiting = false;
            }
            // A curve or a model may have changed though nothing in the newest copy has.
            if (NothingToGoBackFrom())
            {
                KeepVersionSet("save");
                SayMadeGood("save");
            }
            else Take("save");
        }
    }

    // True if the newest copy needs no new snapshot: nothing in it was altered, or only the server's own bookkeeping,
    // with which it is then brought up to date. If it cannot be told, a snapshot is taken.
    private bool NothingToGoBackFrom()
    {
        try
        {
            var altered = AlteredSinceLatest();
            if (altered == SetContents.Altered.Settings) return false;
            _latestFailed = altered == SetContents.Altered.Bookkeeping && !ReplaceLatest("save");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private SetContents.Altered AlteredSinceLatest()
    {
        var altered = SetContents.Altered.Nothing;
        foreach (var name in Files)
        {
            var source = Path.Combine(_data, name + ".json");
            var copy = Path.Combine(Latest, name + ".json");
            if (File.Exists(source) != File.Exists(copy)) return SetContents.Altered.Settings;
            if (!File.Exists(source)) continue;
            if (JsonNode.Parse(File.ReadAllText(source)) is not JsonObject now
                || JsonNode.Parse(File.ReadAllText(copy)) is not JsonObject before)
                return SetContents.Altered.Settings;
            // As it would be copied.
            SetContents.Strip(now);
            var found = SetContents.Compare(now, before);
            if (found == SetContents.Altered.Settings) return found;
            if (found == SetContents.Altered.Bookkeeping) altered = found;
        }
        return altered;
    }

    public void Dispose()
    {
        lock (_timing)
        {
            _disposed = true;
            _timer?.Dispose();
        }
        // A save the pause had not yet ended for is not left out.
        // One being written is finished first, as this waits for the gate.
        TakeWaiting();
    }

    // The shortest topic looked for in the text of a log: a shorter one would be found in ordinary words.
    private const int ShortestTopic = 6;

    // A log may still be being written. Its text goes line by line, cleared of what is not to leave the computer.
    private static void Add(ZipArchive zip, string file, string folder, IReadOnlyCollection<string> topics)
    {
        using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(from, Encoding.UTF8);
        using var to = zip.CreateEntry($"{folder}/{Path.GetFileName(file)}").Open();
        using var writer = new StreamWriter(to, new UTF8Encoding(false)) { NewLine = "\r\n" };
        while (reader.ReadLine() is { } line) writer.WriteLine(Cleared(line, topics));
    }

    // A setting that holds a secret is logged without its value since the log began leaving it out; a log written
    // before that has it, as time|ID|slot|device|category|type|thread|set_Name|value. The topic goes wherever it is.
    private static string Cleared(string line, IReadOnlyCollection<string> topics)
    {
        if (line.Contains("|set_", StringComparison.Ordinal) && line.Split('|', 9) is { Length: 9 } parts
            && parts[7].StartsWith("set_", StringComparison.Ordinal)
            && parts[7][4..].Split('.').Any(SettingsLines.IsSecret))
        {
            parts[8] = "";
            line = string.Join('|', parts);
        }
        foreach (var topic in topics) line = line.Replace(topic, "…", StringComparison.Ordinal);
        // A log begun by a version before 0.1.13 names the user's account in full, and any log names the user's
        // folder in the paths it gives: the account of the computer beside it in the package has both masked.
        const string user = "|User: ";
        var at = line.IndexOf(user, StringComparison.Ordinal);
        if (at >= 0) line = line[..(at + user.Length)] + NameMask.Account(line[(at + user.Length)..]);
        return NameMask.Path(line);
    }

    // Each mount's settings of the GoTo side and its last decisions, so that they need not be looked for in two days
    // of logs. Read from the session logs that are packaged: the monitor and live logs may hold a line a second time.
    private static void AddSide(ZipArchive zip, string logFolder, DateTime since, IReadOnlyCollection<string> topics)
    {
        var found = new List<string>();
        foreach (var folder in Directory.GetDirectories(logFolder, "Mount*Logs").Order(StringComparer.Ordinal))
        {
            MonitorEntry? settings = null;
            var decisions = new Queue<MonitorEntry>();
            // The hour in a log's name puts the names in the order of their dates.
            var logs = LogFiles.List(folder)
                .Where(name => name.StartsWith("GSSessionLog", StringComparison.Ordinal)
                               && File.GetLastWriteTimeUtc(Path.Combine(folder, name)) >= since)
                .Order(StringComparer.Ordinal);
            foreach (var entry in logs.SelectMany(name => LogFiles.Read(folder, name)))
                if (entry.Method == SideSettings) settings = entry;
                else if (entry.Method == SideDecision)
                {
                    decisions.Enqueue(entry);
                    if (decisions.Count > SideDecisions) decisions.Dequeue();
                }
            if (settings is null && decisions.Count == 0) continue;
            if (found.Count > 0) found.Add("");
            found.Add(Path.GetFileName(folder));
            if (settings is not null) found.Add(SideLine(settings, topics));
            found.AddRange(decisions.Select(entry => SideLine(entry, topics)));
        }
        if (found.Count == 0) return;
        using var to = zip.CreateEntry("GotoSide.txt").Open();
        using var writer = new StreamWriter(to, new UTF8Encoding(false)) { NewLine = "\r\n" };
        foreach (var line in found) writer.WriteLine(line);
    }

    // Both messages are one line. What Read added to one is what the writer had not finished writing after it.
    private static string SideLine(MonitorEntry entry, IReadOnlyCollection<string> topics) =>
        Cleared(LogFiles.Line(entry with { Message = entry.Message.Split('\n')[0] }), topics);

    // The copy may have been made by an earlier version, which left more in it, if no new one could be made.
    private void AddCopy(ZipArchive zip, string file, HashSet<string> topics)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                   ?? throw new JsonException("The file does not hold an object");
            Topics(root, topics);
            SetContents.Strip(root);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException)
        {
            // As when the copy is made: what cannot be read cannot be cleared, so it is left out.
            _log(true, $"Support package: {Path.GetFileName(file)} is left out, as it cannot be read: {e.Message}");
            return;
        }
        using var to = zip.CreateEntry($"LatestSettings/{Path.GetFileName(file)}").Open();
        using var writer = new StreamWriter(to, new UTF8Encoding(false));
        writer.Write(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // Every topic the settings hold, to be looked for in the logs.
    private static void Topics(JsonNode? node, HashSet<string> topics)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o)
                    if (name.Equals("topic", StringComparison.OrdinalIgnoreCase) && value is JsonValue text
                        && text.TryGetValue(out string? topic) && topic.Trim().Length >= ShortestTopic)
                        topics.Add(topic.Trim());
                    else Topics(value, topics);
                break;
            case JsonArray a:
                foreach (var item in a) Topics(item, topics);
                break;
        }
    }

    // False if a file had to be left out.
    private bool Fill(string folder, string trigger)
    {
        var whole = true;
        var copied = new Dictionary<string, JsonObject>();
        foreach (var name in Files)
        {
            var source = Path.Combine(_data, name + ".json");
            if (!File.Exists(source)) continue;
            JsonObject root;
            try
            {
                root = JsonNode.Parse(File.ReadAllText(source)) as JsonObject
                       ?? throw new JsonException("The file does not hold an object");
                SetContents.Strip(root);
            }
            catch (Exception e) when (e is JsonException or ArgumentException)
            {
                // A file that cannot be read cannot be cleared of the access code, so it is not copied.
                _log(true, $"Snapshot ({trigger}): {name}.json is left out, as it cannot be read: {e.Message}");
                whole = false;
                continue;
            }
            copied[name] = root;
            Write(Path.Combine(folder, name + ".json"), root);
        }
        Write(Path.Combine(folder, "manifest.json"), SetContents.Manifest(
            _environment, _time, trigger, copied.GetValueOrDefault("settings"), copied.GetValueOrDefault("sites"),
            _environment.AppVersion, sequence: null));
        return whole;
    }

    private static void Write(string path, JsonObject content) =>
        File.WriteAllText(path, content.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    // Built beside the old one and swapped in by renaming, so that Latest is never part of two copies.
    // False if a file had to be left out.
    private bool ReplaceLatest(string trigger)
    {
        var next = Path.Combine(_root, ".latest-" + Guid.NewGuid().ToString("N"));
        var old = Path.Combine(_root, ".old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(next);
        try
        {
            var whole = Fill(next, trigger);
            if (Directory.Exists(Latest)) Directory.Move(Latest, old);
            try
            {
                Directory.Move(next, Latest);
            }
            catch
            {
                // The last copy is better than none.
                if (Directory.Exists(old)) Directory.Move(old, Latest);
                throw;
            }
            return whole;
        }
        finally
        {
            foreach (var spare in new[] { next, old })
                if (Directory.Exists(spare))
                    Attempt("removing a spare folder", () => Directory.Delete(spare, true));
        }
    }

    // What a process that ended part way left behind.
    private void Tidy()
    {
        var left = Directory.GetDirectories(_root, ".latest-*").Concat(Directory.GetDirectories(_root, ".old-*"));
        foreach (var folder in left) Attempt("removing a part snapshot", () => Directory.Delete(folder, true));
    }

    // Two in one second are told apart.
    private static string Unused(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; Path.Exists(path); i++) path = Path.Combine(folder, $"{name}_{i}{extension}");
        return path;
    }

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _log(true, $"Error {what}: {e.Message}");
        }
    }

    // The whole of a name that a released version gave a copy: 2026-12-25_193243_startup, with _2 and so on for those
    // that fell in one second. A longer name is one a person gave, to a copy meant to be kept.
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{6}_(startup|save|migration|shutdown|support)"
                    + @"(_([2-9]|[1-9][0-9]+))?\z")]
    private static partial Regex DatedName();

    // The whole of the name a released version gave a copy while it wrote it: a GUID, in small letters with no dashes.
    [GeneratedRegex(@"^\.tmp-[0-9a-f]{32}\z")]
    private static partial Regex StoppedName();
}
