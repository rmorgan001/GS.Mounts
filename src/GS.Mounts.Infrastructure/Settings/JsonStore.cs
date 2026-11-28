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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>A step from an old version could not be carried out.</summary>
internal sealed class MigrationException(string message) : Exception(message);

/// <summary>What a store's file holds, once made usable.</summary>
/// <param name="Value">The content.</param>
/// <param name="Messages">What had to be changed to use it.</param>
/// <param name="Migrated">Parts of it were brought up to date, so it should be saved.</param>
internal sealed record StoreContent<T>(T Value, IReadOnlyList<string> Messages, bool Migrated = false);

/// <summary>
/// One versioned JSON file: loaded and migrated at start, recovered if damaged, never overwritten when a newer
/// version wrote it, and written whole and atomically with the previous file kept. Fields this build does not know
/// stay in the file. Not safe for use by several threads: the owner serialises its calls.
/// </summary>
/// <typeparam name="T">The content as the program holds it.</typeparam>
internal sealed class JsonStore<T> where T : class
{
    private readonly string _folder;
    private readonly string _name;
    private readonly string _path;
    private readonly int _version;
    private readonly IReadOnlyList<ISettingsMigration> _migrations;
    private readonly Func<JsonObject, StoreContent<T>> _read;
    private readonly Func<JsonObject, T, JsonObject> _write;
    private readonly List<string> _messages = [];
    // The file as last read or written, which holds whatever this build does not understand.
    private JsonObject _root = [];

    /// <summary>Loads the file, if there is one.</summary>
    /// <param name="folder">Its folder, created if needed.</param>
    /// <param name="name">Its name without the <c>.json</c>.</param>
    /// <param name="version">The schema version this build writes.</param>
    /// <param name="migrations">The steps from older versions.</param>
    /// <param name="empty">The content when there is no usable file.</param>
    /// <param name="read">Makes content of a file's object, which is at the current version or newer.</param>
    /// <param name="write">Lays content over a file's object, giving the object to write.</param>
    public JsonStore(
        string folder, string name, int version, IReadOnlyList<ISettingsMigration> migrations, T empty,
        Func<JsonObject, StoreContent<T>> read, Func<JsonObject, T, JsonObject> write)
    {
        _folder = folder;
        _name = name;
        _path = Path.Combine(folder, name + ".json");
        _version = version;
        _migrations = migrations;
        _read = read;
        _write = write;
        Value = empty;
        try
        {
            Directory.CreateDirectory(folder);
            Load();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Abandon($"{_name}.json could not be read, so defaults are used and changes won't be saved. {e.Message}");
        }
    }

    public T Value { get; private set; }

    /// <summary>What the user should know about the file, or null.</summary>
    public string? Warning { get; private set; }

    /// <summary>Changes are kept in memory only.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> Messages => _messages;

    /// <summary>Writes new content and then holds it.</summary>
    /// <exception cref="SettingsException">It could not be written; nothing has changed.</exception>
    public void Save(T next)
    {
        if (!IsReadOnly) Write(next);
        Value = next;
    }

    private void Write(T next)
    {
        var file = _write((JsonObject)_root.DeepClone(), next);
        file["schemaVersion"] = _version;
        try
        {
            var temporary = _path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
            {
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                    file.WriteTo(writer);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(_path)) File.Replace(temporary, _path, _path + ".bak");
            else File.Move(temporary, _path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"{_name}.json could not be written: {e.Message}");
        }
        _root = file;
    }

    private void Load()
    {
        if (!File.Exists(_path)) return;
        var text = File.ReadAllText(_path);
        JsonObject root;
        int version;
        try
        {
            (root, version) = Parse(text);
        }
        catch (Exception e)
        {
            Recover(e.Message);
            return;
        }

        if (version > _version)
        {
            Adopt(root, version);
            Abandon($"{_name}.json was written by a newer version (schema {version}); changes won't be saved.");
            return;
        }
        var original = Path.Combine(_folder, $"{_name}.v{version}.bak");
        try
        {
            if (version < _version) File.Copy(_path, original, overwrite: true);
            if (!Adopt(root, version)) return;
            File.Copy(_path, original, overwrite: true);
            TrySave();
        }
        catch (MigrationException e)
        {
            var source = FromBackup();
            Abandon($"{_name}.json could not be brought up to date. {e.Message}. "
                    + (source is null ? "Defaults are used" : $"The contents of {source} are used")
                    + ", and changes won't be saved.");
        }
    }

    /// <summary>The object and its schema version, or an explanation of why the text is not such a file.</summary>
    private static (JsonObject Root, int Version) Parse(string text)
    {
        var root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("The file does not hold an object");
        var version = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (version < 1) throw new JsonException($"Unknown schema version {version}");
        // Objects are examined only when read: a repeated name shows itself now, not later.
        Examine(root);
        return (root, version);
    }

    // Looks into every object and array, which throws for an object that holds a name twice.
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
        }
    }

    // Takes a parsed file as the content. True if it was brought up to date.
    private bool Adopt(JsonObject source, int version)
    {
        var root = (JsonObject)source.DeepClone();
        var migrated = version < _version;
        if (migrated)
        {
            Migration.Run(root, version, _version, _migrations, $"{_name}.json");
            root["schemaVersion"] = _version;
        }
        var content = _read(root);
        _root = root;
        Value = content.Value;
        _messages.AddRange(content.Messages);
        return migrated || content.Migrated;
    }

    // A damaged file is moved aside, and the newest backup that can be read takes its place.
    private void Recover(string problem)
    {
        var kept = Path.Combine(_folder, $"{_name}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        File.Move(_path, kept, overwrite: true);
        var source = FromBackup();
        Warn($"{_name}.json was damaged and is now {Path.GetFileName(kept)} ({problem}). "
             + (source is null ? "Defaults are used." : $"The contents come from {source}."));
        // Written now: a restart would otherwise find no file and start afresh.
        if (source is not null) TrySave();
    }

    // Takes the newest usable backup; returns its name, or null.
    private string? FromBackup()
    {
        var backups = new DirectoryInfo(_folder).GetFiles(_name + "*.bak").OrderByDescending(f => f.LastWriteTimeUtc);
        foreach (var backup in backups)
        {
            try
            {
                var (root, version) = Parse(File.ReadAllText(backup.FullName));
                Adopt(root, version);
                if (version > _version) IsReadOnly = true;
                return backup.Name;
            }
            catch (Exception e)
            {
                _messages.Add($"{backup.Name} cannot be used: {e.Message}");
            }
        }
        return null;
    }

    private void TrySave()
    {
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
