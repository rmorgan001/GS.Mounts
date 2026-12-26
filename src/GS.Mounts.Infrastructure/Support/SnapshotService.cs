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
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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
/// Copies of the settings and sites in the user's Documents (spec section 14.1.5), for support: the newest in
/// <c>LatestSettings</c> and timestamped ones in <c>BackupSettings</c>. The access code's hash is never copied. A snapshot is
/// complete or absent, and one that fails is logged and holds nothing up.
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

    /// <summary>The newest timestamped snapshots kept.</summary>
    public const int Kept = 20;

    /// <summary>How long saving must pause before a save is snapshotted.</summary>
    public static readonly TimeSpan UsualDebounce = TimeSpan.FromSeconds(5);

    // The logs a support package takes.
    private static readonly TimeSpan PackagedLogs = TimeSpan.FromDays(2);

    private static readonly string[] Files = ["settings", "sites"];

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

    /// <summary>Snapshots of a data folder, written under a root.</summary>
    /// <param name="dataFolder">The folder of settings.json and sites.json.</param>
    /// <param name="root">GS.Mounts in the user's Documents.</param>
    /// <param name="environment">For the manifest.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    /// <param name="time">The clock.</param>
    /// <param name="debounce">How long saving must pause; the usual five seconds if not given.</param>
    public SnapshotService(
        string dataFolder, string root, SnapshotEnvironment environment, Action<bool, string> log,
        TimeProvider? time = null, TimeSpan? debounce = null)
    {
        _data = dataFolder;
        _root = root;
        _environment = environment;
        _log = log;
        _time = time ?? TimeProvider.System;
        _debounce = debounce ?? UsualDebounce;
    }

    /// <summary>The folder of the newest copy.</summary>
    public string Latest => Path.Combine(_root, "LatestSettings");

    /// <summary>The folder of the timestamped copies.</summary>
    public string Snapshots => Path.Combine(_root, "BackupSettings");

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

    /// <summary>Takes a snapshot now. Returns its folder, or null if it failed, which is logged. Never throws.</summary>
    public string? Take(string trigger)
    {
        lock (_gate)
        {
            string? temporary = null;
            try
            {
                // The folders' earlier names: what was kept there is kept on.
                Rename("Snapshots", Snapshots);
                Rename("Latest", Latest);
                Directory.CreateDirectory(Snapshots);
                Tidy();
                temporary = Path.Combine(Snapshots, ".tmp-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temporary);
                Fill(temporary, trigger);
                var made = Unused(Snapshots, $"{_time.GetLocalNow():yyyy-MM-dd_HHmmss}_{trigger}", "");
                Directory.Move(temporary, made);
                temporary = null;
                Attempt("keeping the newest copy", () => ReplaceLatest(made));
                Attempt("removing old snapshots", Prune);
                _log(false, $"Snapshot ({trigger}) written to {made}");
                return made;
            }
            catch (Exception e)
            {
                _log(true, $"Snapshot ({trigger}) failed: {e.Message}");
                if (temporary is not null) Attempt("removing a part snapshot", () => Directory.Delete(temporary, true));
                return null;
            }
        }
    }

    private void Rename(string earlierName, string folder)
    {
        var earlier = Path.Combine(_root, earlierName);
        if (Directory.Exists(earlier) && !Directory.Exists(folder))
            Attempt($"renaming the {earlierName} folder", () => Directory.Move(earlier, folder));
    }

    /// <summary>
    /// Zips the newest copy, the saved notices, the last two days of logs and the newest account of the computer into
    /// the root. Returns the zip's path. The copy is cleared again as it is packaged, and the logs are cleared of the
    /// ntfy topic and of any secret among the settings they begin with: either may have been written by an earlier
    /// version that left them in.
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
                    var since = _time.GetUtcNow().UtcDateTime - PackagedLogs;
                    if (Directory.Exists(logFolder))
                        foreach (var file in Directory.GetFiles(logFolder, "GS*Log*.txt", SearchOption.AllDirectories))
                            if (File.GetLastWriteTimeUtc(file) >= since)
                                Add(zip, file, "Logs", topics);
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
        lock (_timing)
        {
            if (!_waiting) return;
            _waiting = false;
        }
        if (!NothingToGoBackFrom()) Take("save");
    }

    // What a save altered since the newest copy.
    private enum Altered
    {
        Nothing,
        Bookkeeping,
        Settings
    }

    // What the server saves in a mount's settings for itself: whether the mount is parked, and what the PEC's step
    // count counts from. They change at every park, sync and connection, and are no setting to go back to.
    private static readonly (string Part, string[] Names)[] Bookkeeping =
    [
        ("park", ["atPark"]),
        ("pec", ["lineage", "stepOffset", "lineagesEnded"])
    ];

    // Only twenty copies are kept. A save that altered nothing takes none, and a save of the server's own bookkeeping
    // brings the newest copy up to date and takes none, so that a night's parks and syncs do not push out the copies
    // from before a setting was changed. If it cannot be told, a copy is taken as before.
    private bool NothingToGoBackFrom()
    {
        lock (_gate)
        {
            string? temporary = null;
            try
            {
                var altered = AlteredSinceLatest();
                if (altered == Altered.Settings) return false;
                if (altered == Altered.Nothing) return true;
                Directory.CreateDirectory(Snapshots);
                temporary = Path.Combine(Snapshots, ".tmp-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temporary);
                Fill(temporary, "save");
                ReplaceLatest(temporary);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                          or ArgumentException or InvalidOperationException)
            {
                return false;
            }
            finally
            {
                if (temporary is not null) Attempt("removing a part snapshot", () => Directory.Delete(temporary, true));
            }
        }
    }

    private Altered AlteredSinceLatest()
    {
        var altered = Altered.Nothing;
        foreach (var name in Files)
        {
            var source = Path.Combine(_data, name + ".json");
            var copy = Path.Combine(Latest, name + ".json");
            if (File.Exists(source) != File.Exists(copy)) return Altered.Settings;
            if (!File.Exists(source)) continue;
            if (JsonNode.Parse(File.ReadAllText(source)) is not JsonObject now
                || JsonNode.Parse(File.ReadAllText(copy)) is not JsonObject before) return Altered.Settings;
            // As it would be copied.
            Strip(now);
            if (JsonNode.DeepEquals(now, before)) continue;
            WithoutBookkeeping(now);
            WithoutBookkeeping(before);
            if (!JsonNode.DeepEquals(now, before)) return Altered.Settings;
            altered = Altered.Bookkeeping;
        }
        return altered;
    }

    private static void WithoutBookkeeping(JsonObject root)
    {
        foreach (var slot in (root["slots"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var (part, names) in Bookkeeping)
                if (slot[part] is JsonObject held)
                    foreach (var name in names) held.Remove(name);
    }

    public void Dispose()
    {
        lock (_timing)
        {
            _disposed = true;
            _timer?.Dispose();
        }
        // A save the pause had not yet ended for is not left out.
        TakeWaiting();
        // One being written is finished first.
        lock (_gate)
        {
        }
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

    // The copy may have been made by an earlier version, which left more in it, if no new one could be made.
    private void AddCopy(ZipArchive zip, string file, HashSet<string> topics)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                   ?? throw new JsonException("The file does not hold an object");
            Topics(root, topics);
            Strip(root);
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

    private void Fill(string folder, string trigger)
    {
        var versions = new Dictionary<string, JsonNode?>();
        var slots = new JsonArray();
        foreach (var name in Files)
        {
            var source = Path.Combine(_data, name + ".json");
            if (!File.Exists(source)) continue;
            JsonObject root;
            try
            {
                root = JsonNode.Parse(File.ReadAllText(source)) as JsonObject
                       ?? throw new JsonException("The file does not hold an object");
                Strip(root);
            }
            catch (Exception e) when (e is JsonException or ArgumentException)
            {
                // A file that cannot be read cannot be cleared of the access code, so it is not copied.
                _log(true, $"Snapshot ({trigger}): {name}.json is left out, as it cannot be read: {e.Message}");
                continue;
            }
            versions[name] = root["schemaVersion"]?.DeepClone();
            if (name == "settings")
                foreach (var slot in (root["slots"] as JsonArray ?? []).OfType<JsonObject>())
                    slots.Add(new JsonObject
                    {
                        ["slot"] = slot["slot"]?.DeepClone(), ["driverId"] = slot["driverId"]?.DeepClone()
                    });
            Write(Path.Combine(folder, name + ".json"), root);
        }
        Write(Path.Combine(folder, "manifest.json"), new JsonObject
        {
            ["appVersion"] = _environment.AppVersion,
            ["settingsSchemaVersion"] = versions.GetValueOrDefault("settings"),
            ["sitesSchemaVersion"] = versions.GetValueOrDefault("sites"),
            ["trigger"] = trigger,
            ["createdUtc"] = _time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["windowsVersion"] = _environment.WindowsVersion,
            ["dotNetVersion"] = _environment.DotNetVersion,
            ["ascomPlatformVersion"] = Ascom(),
            ["slots"] = slots
        });
    }

    private string? Ascom()
    {
        try
        {
            return _environment.AscomPlatformVersion();
        }
        catch (Exception e)
        {
            _log(true, $"The ASCOM Platform's version could not be read: {e.Message}");
            return null;
        }
    }

    // Switched off, and without the ntfy topic, which works as a password.
    private static void Quieten(JsonObject phone)
    {
        foreach (var name in phone.Select(p => p.Key).ToList())
            if (name.Equals("on", StringComparison.OrdinalIgnoreCase)) phone[name] = false;
            else if (name.Equals("ntfy", StringComparison.OrdinalIgnoreCase) && phone[name] is JsonObject ntfy)
                foreach (var key in ntfy.Select(p => p.Key)
                             .Where(k => k.Equals("topic", StringComparison.OrdinalIgnoreCase)).ToList())
                    ntfy[key] = "";
    }

    // Wherever it is, and however its name is typed.
    private static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var name in o.Select(p => p.Key)
                             .Where(k => k.Equals("accessCodeHash", StringComparison.OrdinalIgnoreCase)).ToList())
                    o.Remove(name);
                // Run from a copy, the alerts would go to the phone of the person it was copied from.
                foreach (var phone in o.Where(p => p.Key.Equals("phoneAlerts", StringComparison.OrdinalIgnoreCase))
                             .Select(p => p.Value).OfType<JsonObject>().ToList())
                    Quieten(phone);
                foreach (var property in o) Strip(property.Value);
                break;
            case JsonArray a:
                foreach (var item in a) Strip(item);
                break;
        }
    }

    private static void Write(string path, JsonObject content) =>
        File.WriteAllText(path, content.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    // Built beside the old one and swapped in by renaming, so that Latest is never part of two copies.
    private void ReplaceLatest(string from)
    {
        var next = Path.Combine(_root, ".latest-" + Guid.NewGuid().ToString("N"));
        var old = Path.Combine(_root, ".old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(next);
        try
        {
            foreach (var file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(next, Path.GetFileName(file)));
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
        }
        finally
        {
            foreach (var spare in new[] { next, old })
                if (Directory.Exists(spare))
                    Attempt("removing a spare folder", () => Directory.Delete(spare, true));
        }
    }

    // Only folders named as snapshots are named are counted or removed.
    private void Prune()
    {
        foreach (var folder in Directory.GetDirectories(Snapshots)
                     .Where(d => SnapshotName().IsMatch(Path.GetFileName(d)))
                     .OrderByDescending(Directory.GetCreationTimeUtc)
                     .ThenByDescending(Path.GetFileName, StringComparer.Ordinal)
                     .Skip(Kept))
            Directory.Delete(folder, true);
    }

    // What a process that ended part way left behind.
    private void Tidy()
    {
        var left = Directory.GetDirectories(Snapshots, ".tmp-*")
            .Concat(Directory.GetDirectories(_root, ".latest-*"))
            .Concat(Directory.GetDirectories(_root, ".old-*"));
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

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}_\d{6}_")]
    private static partial Regex SnapshotName();
}
