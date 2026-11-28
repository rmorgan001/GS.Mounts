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
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>
/// The one owner of settings.json (spec section 14.1). Writes are atomic and serialised, and callers only
/// ever hold copies.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    /// <summary>Web port used until one is chosen.</summary>
    public const int DefaultKestrelPort = 5050;

    private const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly int _version;
    private readonly SortedDictionary<int, SlotSettings> _slots = [];
    private ServerSettings _server = new() { KestrelPort = DefaultKestrelPort };

    /// <summary>Loads the settings in a folder, which is created if needed.</summary>
    public SettingsService(string directory)
        : this(directory, SchemaVersion, new Dictionary<int, Action<JsonObject>>())
    {
    }

    /// <summary>Test seam: migrations are keyed by the version they upgrade from.</summary>
    internal SettingsService(string directory, int currentVersion, IReadOnlyDictionary<int, Action<JsonObject>> migrations)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.json");
        _version = currentVersion;
        Load(migrations);
    }

    /// <summary>Why some or all of the file could not be used, or null.</summary>
    public string? Warning { get; private set; }

    public bool IsReadOnly => false;

    public IReadOnlyList<string> LoadMessages => [];

    public void WatchSessions(Func<int, bool> isRunning) { }

    /// <inheritdoc />
    public ServerSettings Server
    {
        get { lock (_gate) return Copy(_server); }
    }

    /// <inheritdoc />
    public event EventHandler<int>? SlotChanged;

    /// <inheritdoc />
    public event EventHandler? ServerChanged;

    /// <inheritdoc />
    public SlotSettings GetSlot(int slot)
    {
        lock (_gate)
            return _slots.TryGetValue(slot, out var stored) ? Copy(stored) : new SlotSettings { Slot = slot };
    }

    /// <inheritdoc />
    public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change)
    {
        var changed = change(GetSlot(slot));
        UpdateSlot(slot, changed);
        return changed;
    }

    public void UpdateSlot(int slot, SlotSettings settings)
    {
        SettingsValidator.Validate(settings);
        lock (_gate)
        {
            SettingsValidator.RequireFreeConnection(settings, _slots.Values);
            var slots = new SortedDictionary<int, SlotSettings>(_slots) { [settings.Slot] = Copy(settings) };
            Write(_server, slots.Values);
            _slots[settings.Slot] = slots[settings.Slot];
        }
        SlotChanged?.Invoke(this, settings.Slot);
    }

    /// <inheritdoc />
    public void UpdateServer(ServerSettings settings)
    {
        SettingsValidator.Validate(settings);
        lock (_gate)
        {
            var copy = Copy(settings);
            Write(copy, _slots.Values);
            _server = copy;
        }
        ServerChanged?.Invoke(this, EventArgs.Empty);
    }

    private static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    private void Write(ServerSettings server, IEnumerable<SlotSettings> slots)
    {
        var file = new JsonObject
        {
            ["schemaVersion"] = _version,
            ["server"] = JsonSerializer.SerializeToNode(server, Options),
            ["slots"] = JsonSerializer.SerializeToNode(slots.ToArray(), Options)
        };
        var temporary = _path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        {
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                file.WriteTo(writer);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(_path)) File.Replace(temporary, _path, null);
        else File.Move(temporary, _path);
    }

    private void Load(IReadOnlyDictionary<int, Action<JsonObject>> migrations)
    {
        if (!File.Exists(_path)) return;
        var problems = new List<string>();
        try
        {
            var file = JsonNode.Parse(File.ReadAllText(_path)) as JsonObject
                       ?? throw new JsonException("The file does not hold an object");
            var version = file["schemaVersion"]?.GetValue<int>() ?? 0;
            if (version > _version)
                throw new SettingsException(
                    $"{_path} was written by a newer version (schema {version}); it has not been changed");
            for (; version < _version; version++)
            {
                if (!migrations.TryGetValue(version, out var migrate))
                    throw new JsonException($"Unknown schema version {version}");
                migrate(file);
            }
            if (version < 1) throw new JsonException($"Unknown schema version {version}");
            LoadServer(file["server"], problems);
            foreach (var node in file["slots"]?.AsArray() ?? [])
                LoadSlot(node, problems);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            problems.Add(e.Message);
        }
        if (problems.Count == 0) return;

        // Keep the original before anything can overwrite it.
        var kept = $"{_path}.invalid-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        File.Copy(_path, kept);
        Warning = $"Some settings could not be read and defaults are used. The file was copied to {kept}. "
                      + string.Join("; ", problems);
    }

    private void LoadServer(JsonNode? node, List<string> problems)
    {
        if (node is null) return;
        try
        {
            var server = node.Deserialize<ServerSettings>(Options)!;
            SettingsValidator.Validate(server);
            _server = server;
        }
        catch (Exception e) when (e is JsonException or SettingsException or ArgumentException)
        {
            problems.Add("Server: " + e.Message);
        }
    }

    private void LoadSlot(JsonNode? node, List<string> problems)
    {
        try
        {
            var slot = node.Deserialize<SlotSettings>(Options) ?? throw new JsonException("Empty slot");
            SettingsValidator.Validate(slot);
            SettingsValidator.RequireFreeConnection(slot, _slots.Values);
            _slots[slot.Slot] = slot;
        }
        catch (Exception e) when (e is JsonException or SettingsException or ArgumentException)
        {
            problems.Add("Slot: " + e.Message);
        }
    }
}
