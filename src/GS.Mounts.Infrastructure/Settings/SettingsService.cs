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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>
/// The settings file, %ProgramData%\GreenSwampMounts\settings.json: loaded, brought up to date and checked at start,
/// held in memory, and written whole and atomically on every change (docs/specs/settings.md).
/// </summary>
public sealed class SettingsService : ISettingsService
{
    /// <summary>The web port of a new installation.</summary>
    public const int DefaultKestrelPort = 5050;

    /// <summary>The schema version this build writes.</summary>
    public const int CurrentVersion = 1;

    // One lock for reading and changing, so that changes happen one at a time.
    private readonly Lock _gate = new();
    private readonly string _folder;
    private readonly string _path;
    private readonly int _version;
    private readonly IReadOnlyList<IDriverSettingsSchema> _drivers;
    private readonly List<string> _messages = [];
    private SortedDictionary<int, SlotSettings> _slots = [];
    private ServerSettings _server = new();
    // The file as last read or written, which holds whatever this build does not understand.
    private JsonObject _root = [];
    private Func<int, bool> _isRunning = _ => false;

    /// <summary>Loads the settings in a folder, which is created if needed.</summary>
    public SettingsService(string directory, IReadOnlyList<IDriverSettingsSchema>? drivers = null)
        : this(directory, drivers ?? [], CurrentVersion, [])
    {
    }

    /// <summary>Test seam: the version to write and the steps that lead to it.</summary>
    internal SettingsService(
        string directory, IReadOnlyList<IDriverSettingsSchema> drivers, int currentVersion,
        IReadOnlyList<ISettingsMigration> steps)
    {
        _folder = directory;
        _path = Path.Combine(directory, "settings.json");
        _version = currentVersion;
        _drivers = drivers;
        try
        {
            Directory.CreateDirectory(directory);
            Load(new SettingsReader(drivers, currentVersion, steps));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Abandon($"The settings could not be read, so defaults are used and changes won't be saved. {e.Message}");
        }
    }

    /// <inheritdoc />
    public string? Warning { get; private set; }

    /// <inheritdoc />
    public bool IsReadOnly { get; private set; }

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> LoadMessages => _messages;

    /// <inheritdoc />
    public ServerSettings Server
    {
        get { lock (_gate) return SettingsJson.Copy(_server); }
    }

    /// <inheritdoc />
    public event EventHandler<int>? SlotChanged;

    /// <inheritdoc />
    public event EventHandler? ServerChanged;

    /// <inheritdoc />
    public void WatchSessions(Func<int, bool> isRunning)
    {
        lock (_gate) _isRunning = isRunning;
    }

    /// <inheritdoc />
    public SlotSettings GetSlot(int slot)
    {
        lock (_gate)
            return _slots.TryGetValue(slot, out var stored)
                ? SettingsJson.Copy(stored)
                : new SlotSettings { Slot = slot };
    }

    /// <inheritdoc />
    public void UpdateSlot(int slot, SlotSettings settings)
    {
        if (settings.Slot != slot)
            throw new ArgumentException($"Slot {settings.Slot}'s settings cannot be saved as slot {slot}",
                nameof(settings));
        lock (_gate) Store(settings);
        // Outside the lock: a listener may read, save, or wait for a thread that is saving.
        SlotChanged?.Invoke(this, slot);
    }

    /// <inheritdoc />
    public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change)
    {
        SlotSettings changed;
        lock (_gate)
        {
            changed = change(GetSlot(slot));
            if (changed.Slot != slot) throw new ArgumentException("A change cannot move a slot", nameof(change));
            Store(changed);
        }
        SlotChanged?.Invoke(this, slot);
        return changed;
    }

    /// <inheritdoc />
    public void UpdateServer(ServerSettings settings)
    {
        SettingsValidator.Validate(settings);
        lock (_gate)
        {
            var copy = SettingsJson.Copy(settings);
            Write(copy, _slots);
            _server = copy;
        }
        ServerChanged?.Invoke(this, EventArgs.Empty);
    }

    // Called with _gate held.
    private void Store(SlotSettings settings)
    {
        SettingsValidator.Validate(settings);
        var saved = GetSlot(settings.Slot);
        var driver = _drivers.FirstOrDefault(d => d.DriverId == settings.DriverId);
        if (driver is not null)
        {
            DriverValues.Require(settings, driver);
            settings = DriverValues.Stamp(settings, driver, changed: saved.DriverId != settings.DriverId);
        }
        if (_isRunning(settings.Slot) && ConnectionDiffers(saved, settings, driver))
            throw new SettingsException($"Disconnect Mount {settings.Slot} to change its driver or connection");
        SettingsValidator.RequireFreeConnection(settings, _slots.Values);
        var slots = new SortedDictionary<int, SlotSettings>(_slots) { [settings.Slot] = SettingsJson.Copy(settings) };
        Write(_server, slots);
        _slots = slots;
    }

    private static bool ConnectionDiffers(SlotSettings saved, SlotSettings next, IDriverSettingsSchema? driver) =>
        saved.DriverId != next.DriverId
        || saved.Transport != next.Transport
        || (driver?.Settings.Fields.Where(f => f.LockedWhileConnected).Any(f => !JsonNode.DeepEquals(
            DriverValues.At(saved.DriverSettings, f.Key), DriverValues.At(next.DriverSettings, f.Key))) ?? false);

    // Called with _gate held.
    private void Write(ServerSettings server, SortedDictionary<int, SlotSettings> slots)
    {
        if (IsReadOnly) return;
        var file = (JsonObject)_root.DeepClone();
        var before = file["slots"] as JsonArray;
        file["schemaVersion"] = _version;
        file["server"] = SettingsJson.Merge(file["server"], SettingsJson.ToNode(server));
        file["slots"] = new JsonArray([.. slots.Values.Select(slot => SettingsJson.Merge(
            before?.FirstOrDefault(b => b is JsonObject && b["slot"]?.ToJsonString() == $"{slot.Slot}"),
            SettingsJson.ToNode(slot)))]);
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
            throw new SettingsException($"The settings could not be written: {e.Message}");
        }
        _root = file;
    }

    // ---- Loading ----------------------------------------------------------------------------------------

    private void Load(SettingsReader reader)
    {
        if (!File.Exists(_path)) return;
        var text = File.ReadAllText(_path);
        JsonObject root;
        int version;
        try
        {
            (root, version) = SettingsReader.Parse(text);
        }
        catch (Exception e)
        {
            Recover(reader, e.Message);
            return;
        }

        if (version > _version)
        {
            Adopt(reader.Read(root, version));
            Abandon($"settings.json was written by a newer version (schema {version}); changes won't be saved.");
            return;
        }
        var original = Path.Combine(_folder, $"settings.v{version}.bak");
        try
        {
            if (version < _version) File.Copy(_path, original, overwrite: true);
            var content = reader.Read(root, version);
            Adopt(content);
            if (!content.Migrated) return;
            File.Copy(_path, original, overwrite: true);
            TryWrite();
        }
        catch (MigrationException e)
        {
            var source = FromBackup(reader);
            Abandon($"The settings could not be brought up to date. {e.Message}. "
                    + (source is null ? "Defaults are used" : $"Those in {source} are used")
                    + ", and changes won't be saved.");
        }
    }

    // A damaged file is moved aside, and the newest backup that can be read takes its place.
    private void Recover(SettingsReader reader, string problem)
    {
        var kept = Path.Combine(_folder, $"settings.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        File.Move(_path, kept, overwrite: true);
        var source = FromBackup(reader);
        Warn($"settings.json was damaged and is now {Path.GetFileName(kept)} ({problem}). "
             + (source is null ? "Defaults are used." : $"The settings come from {source}."));
        // Written now: a restart would otherwise find no file and start afresh.
        if (source is not null) TryWrite();
    }

    // Takes the newest usable backup; returns its name, or null.
    private string? FromBackup(SettingsReader reader)
    {
        var backups = new DirectoryInfo(_folder).GetFiles("settings*.bak")
            .OrderByDescending(f => f.LastWriteTimeUtc);
        foreach (var backup in backups)
        {
            try
            {
                var (root, version) = SettingsReader.Parse(File.ReadAllText(backup.FullName));
                Adopt(reader.Read(root, version));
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

    private void Adopt(SettingsContent content)
    {
        _root = content.Root;
        _server = content.Server;
        _slots = content.Slots;
        _messages.AddRange(content.Messages);
    }

    private void TryWrite()
    {
        try
        {
            Write(_server, _slots);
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
