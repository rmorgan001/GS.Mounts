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
using GS.Mounts.Abstractions;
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
    public const int CurrentVersion = 2;

    // One lock for reading and changing, so that changes happen one at a time.
    private readonly Lock _gate = new();
    private readonly IReadOnlyList<IDriverSettingsSchema> _drivers;
    private readonly JsonStore<SettingsData> _store;
    private Func<int, bool> _isRunning = _ => false;

    /// <summary>Loads the settings in a folder, which is created if needed.</summary>
    public SettingsService(string directory, IReadOnlyList<IDriverSettingsSchema>? drivers = null)
        : this(directory, drivers ?? [], CurrentVersion, [new V1ToV2()])
    {
    }

    /// <summary>Test seam: the version to write and the steps that lead to it.</summary>
    internal SettingsService(
        string directory, IReadOnlyList<IDriverSettingsSchema> drivers, int currentVersion,
        IReadOnlyList<ISettingsMigration> steps)
    {
        _drivers = drivers;
        _store = new JsonStore<SettingsData>(
            directory, "settings", currentVersion, steps, new SettingsData(new ServerSettings(), []),
            new SettingsReader(drivers).Read, Write);
    }

    /// <inheritdoc />
    public string? Warning => _store.Warning;

    /// <inheritdoc />
    public bool IsReadOnly => _store.IsReadOnly;

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> LoadMessages => _store.Messages;

    /// <inheritdoc />
    public ServerSettings Server
    {
        get { lock (_gate) return SettingsJson.Copy(_store.Value.Server); }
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
            return _store.Value.Slots.TryGetValue(slot, out var stored)
                ? SettingsJson.Copy(stored)
                : new SlotSettings { Slot = slot };
    }

    /// <inheritdoc />
    public void UpdateSlot(int slot, SlotSettings settings)
    {
        if (settings.Slot != slot)
            throw new ArgumentException($"{SlotLabel.ChooserName(settings.Slot)}'s settings cannot be saved as {SlotLabel.ChooserName(slot)}",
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
            _store.Save(_store.Value with { Server = SettingsJson.Copy(settings) });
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
            throw new SettingsException($"Disconnect {SlotLabel.ChooserName(settings.Slot)} to change its driver or connection");
        if (saved.Park.AtPark && settings.Park.AtPark && Selected(saved.Park) != Selected(settings.Park))
            throw new SettingsException($"Unpark {SlotLabel.ChooserName(settings.Slot)} to change its park position");
        SettingsValidator.RequireFreeConnection(settings, _store.Value.Slots.Values);
        var slots = new SortedDictionary<int, SlotSettings>(_store.Value.Slots)
        {
            [settings.Slot] = SettingsJson.Copy(settings)
        };
        _store.Save(_store.Value with { Slots = slots });
    }

    // The park position in force: the chosen name, and the angles saved under it.
    private static (string? Name, ParkPosition? Position) Selected(ParkSettings park) =>
        (park.Name, park.Positions.FirstOrDefault(p => p.Name == park.Name));

    private static bool ConnectionDiffers(SlotSettings saved, SlotSettings next, IDriverSettingsSchema? driver) =>
        saved.DriverId != next.DriverId
        || saved.Transport != next.Transport
        || (driver?.Settings.Fields.Where(f => f.LockedWhileConnected).Any(f => !JsonNode.DeepEquals(
            DriverValues.At(saved.DriverSettings, f.Key), DriverValues.At(next.DriverSettings, f.Key))) ?? false);

    private static JsonObject Write(JsonObject file, SettingsData data)
    {
        var before = file["slots"] as JsonArray;
        file["server"] = SettingsJson.Merge(file["server"], SettingsJson.ToNode(data.Server));
        file["slots"] = new JsonArray([.. data.Slots.Values.Select(slot => SettingsJson.Merge(
            before?.FirstOrDefault(b => b is JsonObject && b["slot"]?.ToJsonString() == $"{slot.Slot}"),
            SettingsJson.ToNode(slot)))]);
        return file;
    }
}
