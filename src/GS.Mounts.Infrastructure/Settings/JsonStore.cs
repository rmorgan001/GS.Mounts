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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>A step from an old version could not be carried out.</summary>
internal sealed class MigrationException(string message) : Exception(message);

/// <summary>What a store's file holds, once made usable.</summary>
/// <param name="Value">The content.</param>
/// <param name="Messages">What had to be changed to use it.</param>
/// <param name="Migrated">Parts of it were brought up to date, so it should be saved.</param>
/// <param name="Dropped">
/// What is left out of it and the next write will not have, a sentence for each. The file is kept before that.
/// </param>
internal sealed record StoreContent<T>(
    T Value, IReadOnlyList<string> Messages, bool Migrated = false, IReadOnlyList<string>? Dropped = null);

/// <summary>
/// One versioned JSON file: loaded and migrated at start, recovered if damaged, never overwritten when a newer
/// version wrote it, and written whole and atomically with the previous file kept. Fields this build does not know
/// stay in the file. Not safe for use by several threads: the owner serialises its calls. An owner whose readers
/// must not wait for a file that another program holds gives a lock for them: it is held while the content is read
/// for writing and while it is replaced, and not while the file is written.
/// <para>
/// Two kinds of backup are kept (spec section 14.1.2): <c>name.json.bak</c> is the file as it was before the last
/// save, and is what a damaged file is recovered from; <c>name.vN.bak</c> is the file as it was before an upgrade
/// from version N, written once for that upgrade and never by a save. The last three of those are kept.
/// </para>
/// <para>
/// A file with something in it that the content has no place for, such as a second entry for one mount, is first kept
/// as <c>name.dropped-date-time.json</c>: the next write leaves that out, and the one after takes it from the
/// <c>.bak</c>. No save replaces such a file and none is removed; until it can be made, the file is not written.
/// </para>
/// </summary>
/// <typeparam name="T">The content as the program holds it.</typeparam>
internal sealed class JsonStore<T> where T : class
{
    /// <summary>The upgrade backups kept.</summary>
    public const int KeptUpgrades = 3;

    // An antivirus or a backup holds a file for a moment: how often to try again, and how long to wait between.
    private const int Tries = 10;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    private readonly string _folder;
    private readonly bool _memoryOnly;
    private readonly Action? _upgrading;
    private readonly string? _appVersion;
    private readonly string _name;
    private readonly string _path;
    private readonly int _version;
    private readonly IReadOnlyList<ISettingsMigration> _migrations;
    private readonly Func<JsonObject, StoreContent<T>> _read;
    private readonly Func<JsonObject, T, JsonObject> _write;
    private readonly List<string> _messages = [];
    // The file as last read or written, which holds whatever this build does not understand.
    private JsonObject _root = [];
    // A backup was there and another program would not let it be read.
    private bool _blocked;
    // The name of the backup that a save replaces, if a newer version wrote it and it cannot be used: no save may.
    private string? _newerBackup;
    // The version of the backup the content came from, if it is above this build's.
    private int? _newerSource;
    // What the content leaves out of the file it came from; that file, while it is still to be kept; and its copy.
    private IReadOnlyList<string> _dropped = [];
    private string? _droppedFrom;
    private string? _keptAs;
    // The backup the content came from, and its version, if the content was brought up to date.
    private (int Version, string Path)? _olderFrom;
    private readonly Lock _reading;

    /// <summary>Loads the file, if there is one.</summary>
    /// <param name="folder">Its folder, created if needed; null reads nothing and writes nothing.</param>
    /// <param name="name">Its name without the <c>.json</c>.</param>
    /// <param name="version">The schema version this build writes.</param>
    /// <param name="migrations">The steps from older versions.</param>
    /// <param name="empty">The content when there is no usable file.</param>
    /// <param name="read">Makes content of a file's object, which is at the current version or newer.</param>
    /// <param name="write">Lays content over a file's object, giving the object to write.</param>
    /// <param name="upgrading">Called before an upgrade changes anything.</param>
    /// <param name="memoryOnly">The files are read and never created, changed or moved.</param>
    /// <param name="reading">The owner's lock for those who read <see cref="Value"/> while a save may be writing.</param>
    /// <param name="appVersion">The running version, written in the file as <c>appVersion</c>; null for none.</param>
    public JsonStore(
        string? folder, string name, int version, IReadOnlyList<ISettingsMigration> migrations, T empty,
        Func<JsonObject, StoreContent<T>> read, Func<JsonObject, T, JsonObject> write, Action? upgrading = null,
        bool memoryOnly = false, Lock? reading = null, string? appVersion = null)
    {
        _appVersion = appVersion;
        _reading = reading ?? new Lock();
        _folder = folder ?? "";
        _memoryOnly = memoryOnly || folder is null;
        _upgrading = upgrading;
        IsReadOnly = _memoryOnly;
        _name = name;
        _path = Path.Combine(_folder, name + ".json");
        _version = version;
        _migrations = migrations;
        _read = read;
        _write = write;
        Value = empty;
        if (folder is null) return;
        try
        {
            if (!_memoryOnly) Directory.CreateDirectory(folder);
            Load();
            SayDropped();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failed = true;
            Abandon($"{_name}.json could not be read, so defaults are used and changes won't be saved. {e.Message}");
        }
    }

    public T Value { get; private set; }

    /// <summary>What the user should know about the file, or null.</summary>
    public string? Warning { get; private set; }

    /// <summary>The warning is of something that failed: a damaged file, an unreadable one or a failed upgrade.</summary>
    public bool Failed { get; private set; }

    /// <summary>Changes are kept in memory only.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>The content came from a backup, so it may be older than what was last saved.</summary>
    public bool Recovered { get; private set; }

    /// <summary>A newer version wrote the file, so it is never written and says only what that version last saved.</summary>
    public bool Newer { get; private set; }

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> Messages => _messages;

    /// <summary>Writes new content and then holds it.</summary>
    /// <exception cref="SettingsException">It could not be written; nothing has changed.</exception>
    public void Save(T next)
    {
        if (!IsReadOnly) Write(next);
        lock (_reading) Value = next;
    }

    /// <summary>Holds content that must not be trusted as the file has it, says why, and saves it if it can.</summary>
    public void Correct(T next, string warning)
    {
        Value = next;
        Warning = Warning is null ? warning : $"{Warning} {warning}";
        _messages.Add(warning);
        if (IsReadOnly) return;
        try
        {
            Write(next);
        }
        catch (SettingsException e)
        {
            _messages.Add(e.Message);
        }
    }

    /// <summary>Tries again for about a second while another program holds a file.</summary>
    /// <param name="action">What is tried.</param>
    /// <param name="wait">Waits before it is tried again. A test can let go of a held file here instead.</param>
    internal static TResult Patiently<TResult>(Func<TResult> action, Action? wait = null)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Tries)
            {
                if (wait is null) Thread.Sleep(Between);
                else wait();
            }
        }
    }

    private void Write(T next)
    {
        JsonObject file;
        // The content is read here and nowhere below: the wait for a held file is outside the readers' lock.
        lock (_reading)
        {
            file = _write((JsonObject)_root.DeepClone(), next);
            file["schemaVersion"] = _version;
            if (_appVersion is not null) file["appVersion"] = _appVersion;
        }
        try
        {
            KeepDropped();
            var temporary = _path + ".tmp";
            WriteThrough(temporary, file);
            Patiently(() =>
            {
                // Looked at each time: a swap that half failed can leave no file to replace.
                if (File.Exists(_path)) File.Replace(temporary, _path, _path + ".bak");
                else File.Move(temporary, _path);
                return true;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"{_name}.json could not be written: {e.Message}");
        }
        _root = file;
    }

    /// <summary>Writes an object to a new file, returning once it is on the disk.</summary>
    internal static void WriteThrough(string path, JsonObject file)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            file.WriteTo(writer);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Keeps a copy of a file as it is, byte for byte and with its time, returning once it is on the disk. It takes its
    /// place whole: a copy already kept under that name is there until then, and stays if this fails.
    /// </summary>
    /// <param name="from">The file, which is only read.</param>
    /// <param name="kept">The full path of the copy, in the same folder.</param>
    /// <exception cref="IOException">It could not be kept.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    internal static void KeepWhole(string from, string kept)
    {
        var keeping = kept + ".tmp";
        try
        {
            // The bytes, not File.Copy: that leaves them unflushed, and takes a read-only mark with them.
            var bytes = Patiently(() => File.ReadAllBytes(from));
            var written = File.GetLastWriteTimeUtc(from);
            using (var stream = new FileStream(keeping, FileMode.Create, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush();
                File.SetLastWriteTimeUtc(stream.SafeFileHandle, written);
                stream.Flush(flushToDisk: true);
            }
            Patiently(() =>
            {
                // Windows renames over no read-only file.
                FolderMirror.MakeWritable(new FileInfo(kept));
                File.Move(keeping, kept, overwrite: true);
                return true;
            });
        }
        finally
        {
            Discard(keeping);
        }
    }

    // Gone already when the write succeeded. A failure here must not hide the one that is being reported.
    internal static void Discard(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            // With a backup beside it this is not a new installation: the file has been lost.
            if (File.Exists(_path + ".bak")) UseBackup($"{_name}.json was missing", save: true);
            return;
        }
        var text = Patiently(() => File.ReadAllText(_path));
        JsonObject root;
        int version;
        try
        {
            (root, version) = Parse(text);
        }
        catch (Exception e)
        {
            if (NewerVersion(text) is { } wrote)
            {
                // Whatever is wrong with it, the version that wrote it has its own way with that.
                Failed = true;
                _messages.Add($"{_name}.json cannot be read: {e.Message}");
                LeaveNewer(wrote, useBackup: true);
            }
            else Recover(e.Message);
            return;
        }

        if (version > _version)
        {
            var usable = true;
            try
            {
                Adopt(root, version, _path);
            }
            catch (Exception e) when (e is MigrationException or JsonException)
            {
                usable = false;
                Failed = true;
                _messages.Add(e.Message);
            }
            LeaveNewer(version, useBackup: !usable);
            return;
        }
        try
        {
            var older = version < _version;
            var unkept = older ? KeepBeforeUpgrade(version, _path) : null;
            var migrated = Adopt(root, version, _path);
            if (_memoryOnly || !(migrated || LacksThisVersion())) return;
            // A driver's own settings can be brought up to date within a version of the file.
            if (migrated && !older) unkept = KeepBeforeUpgrade(version, _path);
            if (unkept is null)
            {
                TrySave();
                return;
            }
            Failed = true;
            Abandon($"{_name}.json is of an older format, and it is copied before it is brought up to date. {unkept} "
                    + $"{_name}.json itself is untouched. Its contents are used, and changes won't be saved in this "
                    + "run.");
        }
        catch (JsonException e)
        {
            Recover(e.Message);
        }
        catch (MigrationException e)
        {
            var source = FromBackup();
            Failed = true;
            // As old as any other backup: the file itself may say something later.
            Recovered = source is not null;
            Abandon($"{_name}.json could not be brought up to date. {e.Message}. "
                    + (source is null ? "Defaults are used" : $"The contents of {source} are used")
                    + ", and changes won't be saved.");
        }
    }

    // With contents that cannot be used, those of a backup serve for this run. Taking them writes nothing.
    private void LeaveNewer(int version, bool useBackup)
    {
        Newer = true;
        var source = useBackup ? FromBackup() : null;
        Recovered = source is not null;
        Abandon($"{_name}.json was written by a newer version (schema {version}); changes won't be saved."
                + (source is null ? "" : $" It cannot be read. The contents come from {source}."));
    }

    // The schema version of a text that cannot be used as a file, if it is one above this build's; null if it is not,
    // or if the text does not come to say. Nothing else in it is judged, and no name or text in it is made.
    private int? NewerVersion(string text)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text));
        try
        {
            while (reader.Read())
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1
                    && reader.ValueSpan.SequenceEqual("schemaVersion"u8))
                    return reader.Read() && reader.TokenType == JsonTokenType.Number
                           && reader.TryGetInt32(out var version) && version > _version ? version : null;
        }
        catch (JsonException)
        {
            // Torn before it says.
        }
        return null;
    }

    // The file does not say that this version of the program wrote it last.
    private bool LacksThisVersion() =>
        _appVersion is not null
        && !(_root["appVersion"] is JsonValue value && value.TryGetValue(out string? wrote) && wrote == _appVersion);

    // Once the content is settled. What is left out is said with where it is still to be found, at each start that
    // finds it, whether or not that start writes the file.
    private void SayDropped()
    {
        if (_dropped.Count == 0) return;
        var where = "";
        if (!IsReadOnly)
        {
            try
            {
                KeepDropped();
                if (_keptAs is not null) where = $" The file as it was is kept as {_keptAs}.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                where = $" The file as it was could not be kept, and until it is no change is saved: {e.Message}";
            }
        }
        _messages.AddRange(_dropped.Select(d => d + where));
    }

    // Before the first write that leaves something out. It throws if the file cannot be kept, and is tried again then.
    private void KeepDropped()
    {
        if (_droppedFrom is not { } from) return;
        if (File.Exists(from)) _keptAs = KeptAside(from);
        _droppedFrom = null;
    }

    // The name of a copy of the file under a name of its own: the one an earlier start made, if there is one.
    private string KeptAside(string from)
    {
        var start = $"{_name}.dropped-";
        var bytes = Patiently(() => File.ReadAllBytes(from));
        foreach (var made in new DirectoryInfo(_folder).GetFiles(start + "*.json").Where(f => f.Length == bytes.Length))
        {
            try
            {
                if (Patiently(() => File.ReadAllBytes(made.FullName)).AsSpan().SequenceEqual(bytes)) return made.Name;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It cannot be compared for now: one copy too many is better than no save.
            }
        }
        var name = start + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var kept = name;
        for (var i = 2; File.Exists(Path.Combine(_folder, kept + ".json")); i++) kept = $"{name}_{i}";
        KeepWhole(from, Path.Combine(_folder, kept + ".json"));
        return kept + ".json";
    }

    // A file of an older version as it stands, kept apart from the backups saving makes. If it cannot be, says so, and
    // nothing may then be saved over it.
    private string? KeepBeforeUpgrade(int version, string from)
    {
        if (_memoryOnly) return null;
        // Of what is live: there is nothing to say of a backup that is taken for a file that is damaged or gone.
        if (from == _path) _upgrading?.Invoke();
        var kept = Path.Combine(_folder, $"{_name}.v{version}.bak");
        // It may be that copy which was recovered from.
        if (Path.GetFullPath(from).Equals(Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            KeepWhole(from, kept);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The copy, {Path.GetFileName(kept)}, could not be written or replaced: {e.Message}";
        }
        var pattern = new Regex($"^{Regex.Escape(_name)}\\.v(\\d{{1,9}})\\.bak$", RegexOptions.IgnoreCase);
        // The one just made, whatever its number, and the highest of the others.
        var old = new DirectoryInfo(_folder).GetFiles(_name + ".v*.bak")
            .Select(f => (File: f, Match: pattern.Match(f.Name)))
            .Where(f => f.Match.Success && !f.File.FullName.Equals(Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => int.Parse(f.Match.Groups[1].Value, CultureInfo.InvariantCulture))
            .Skip(KeptUpgrades - 1);
        foreach (var (file, _) in old)
        {
            try
            {
                file.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _messages.Add($"{file.Name} could not be removed: {e.Message}");
            }
        }
        return null;
    }

    /// <summary>The object and its schema version, or an explanation of why the text is not such a file.</summary>
    private static (JsonObject Root, int Version) Parse(string text)
    {
        var root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("The file does not hold an object");
        var version = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (version < 1) throw new JsonException($"Unknown schema version {version}");
        // Objects and text are examined only when read: a repeated name, or half a character, shows itself now.
        Examine(root);
        return (root, version);
    }

    // Looks into everything, which throws for an object that holds a name twice, and for text with half of a character
    // that takes two: that could be neither read nor written again.
    private static void Examine(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var property in o) Examine(property.Value);
                break;
            case JsonArray a:
                foreach (var item in a) Examine(item);
                break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                _ = v.GetValue<string>();
                break;
        }
    }

    // Takes what was parsed from a file as the content. True if it was brought up to date. Bad values are the reader's
    // to deal with. If one makes it fail all the same, that is a JsonException, as of a file that cannot be parsed: no
    // file may stop the server starting.
    private bool Adopt(JsonObject source, int version, string path)
    {
        var root = (JsonObject)source.DeepClone();
        var migrated = version < _version;
        if (migrated)
        {
            Migration.Run(root, version, _version, _migrations, $"{_name}.json");
            root["schemaVersion"] = _version;
        }
        StoreContent<T> content;
        try
        {
            content = _read(root);
        }
        catch (Exception e) when (e is not MigrationException)
        {
            throw new JsonException($"It cannot be read: {e.Message}", e);
        }
        _root = root;
        Value = content.Value;
        _messages.AddRange(content.Messages);
        _dropped = content.Dropped ?? [];
        _droppedFrom = _dropped.Count > 0 ? path : null;
        return migrated || content.Migrated;
    }

    // A damaged file is moved aside, and the newest backup that can be read takes its place.
    private void Recover(string problem)
    {
        var kept = Path.Combine(_folder, $"{_name}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        if (!_memoryOnly) File.Move(_path, kept, overwrite: true);
        // Written at once, so that the next start finds a good file.
        UseBackup($"{_name}.json was damaged{(_memoryOnly ? "" : $" and is now {Path.GetFileName(kept)}")} ({problem})",
            save: true);
    }

    // Takes a backup's contents in place of a file that is damaged or gone.
    private void UseBackup(string problem, bool save)
    {
        var source = FromBackup();
        Failed = true;
        if (source is null)
        {
            // A backup another program is holding is not to be written over by what is saved from the defaults, and nor
            // is one of a newer version. One that is held may be read at the next start, so nothing is to be moved.
            if (_blocked || _newerBackup is not null)
                Abandon($"{problem}. Its backup cannot be read, so defaults are used and changes won't be saved."
                        + (_blocked ? "" : $" To save changes again, move {_newerBackup} to another folder and restart GS.Mounts."));
            else Warn($"{problem}. Defaults are used.");
            return;
        }
        Recovered = true;
        var said = $"{problem}. The contents come from {source}.";
        // What to do is left out while another backup is held: a start that can read it may be all that is needed.
        if (_newerSource is { } wrote)
        {
            Abandon($"{said} That "
                    + (_newerBackup is { } other
                        ? $"and {other}, which cannot be read, were written by a newer version"
                        : $"was written by a newer version (schema {wrote})")
                    + ", so changes won't be saved."
                    // The newest one knows the format of both.
                    + (_blocked ? "" : " To save changes again, install the newest version of GS.Mounts that you have used."));
            return;
        }
        if (_newerBackup is { } newer)
        {
            Abandon($"{said} {newer} was written by a newer version and cannot be read. So that it is not written over, "
                    + "changes won't be saved."
                    // Beside no other file the backup used would be passed over, and as settings.json it would be taken
                    // to be up to date. In the place of the damaged one it is recovered from.
                    + (_blocked
                        ? ""
                        : $" To save changes again, move {newer} to another folder, copy {source} to a new {newer}, and "
                          + "restart GS.Mounts."));
            return;
        }
        if (save && _olderFrom is { } older && !IsReadOnly
            && KeepBeforeUpgrade(older.Version, older.Path) is { } unkept)
        {
            Abandon($"{said} That is of an older format, and it is copied before it is brought up to date. {unkept} "
                    + "Changes won't be saved in this run.");
            return;
        }
        Warn(said);
        if (save) TrySave();
    }

    // Takes the newest usable backup; returns its name, or null.
    private string? FromBackup()
    {
        // The previous save first, then the upgrade backups, newest first.
        var backups = new DirectoryInfo(_folder).GetFiles(_name + "*.bak")
            .OrderByDescending(f => f.Name.Equals(_name + ".json.bak", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(f => f.LastWriteTimeUtc);
        foreach (var backup in backups)
        {
            var text = "";
            try
            {
                text = Patiently(() => File.ReadAllText(backup.FullName));
                var (root, version) = Parse(text);
                _olderFrom = Adopt(root, version, backup.FullName) ? (version, backup.FullName) : null;
                if (version > _version) (IsReadOnly, _newerSource) = (true, version);
                return backup.Name;
            }
            catch (Exception e)
            {
                // A save writes over the previous one, and never over a copy from before an upgrade.
                if (backup.Name.Equals(_name + ".json.bak", StringComparison.OrdinalIgnoreCase)
                    && NewerVersion(text) is not null) _newerBackup = backup.Name;
                _blocked |= e is IOException or UnauthorizedAccessException;
                _messages.Add($"{backup.Name} cannot be used: {e.Message}");
            }
        }
        return null;
    }

    private void TrySave()
    {
        if (_memoryOnly) return;
        try
        {
            Save(Value);
        }
        catch (SettingsException e)
        {
            Warn(e.Message);
        }
    }

    private void Abandon(string warning)
    {
        IsReadOnly = true;
        Warn(warning);
    }

    private void Warn(string warning)
    {
        Warning = warning;
        _messages.Add(warning);
    }
}

/// <summary>Runs migration steps, one version at a time.</summary>
internal static class Migration
{
    /// <exception cref="MigrationException">A step is missing or failed.</exception>
    public static void Run(JsonObject target, int from, int to, IReadOnlyList<ISettingsMigration> steps, string what)
    {
        for (var version = from; version < to; version++)
        {
            var step = steps.FirstOrDefault(s => s.From == version)
                       ?? throw new MigrationException($"{what}: there is no step from version {version}");
            try
            {
                step.Apply(target);
            }
            catch (Exception e)
            {
                // Whatever went wrong, the original is the thing to keep.
                throw new MigrationException($"{what}: the step from version {version} failed: {e.Message}");
            }
        }
    }
}
