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
    public const int CurrentVersion = 3;

    // Changes happen one at a time, in the order they were asked for: held for the whole of a save, the wait for a
    // file another program holds included.
    private readonly Lock _gate = new();
    // Held to read what is saved, and by a save only while it reads and replaces it, never while it writes the file: a
    // command that looks at a setting first (a client's MoveAxis or PulseGuide) is not kept waiting by a held file.
    // Taken inside _gate, never the other way round.
    private readonly Lock _read = new();
    private readonly IReadOnlyList<IDriverSettingsSchema> _drivers;
    private readonly JsonStore<SettingsData> _store;
    private Func<int, bool> _isRunning = _ => false;

    /// <summary>Loads the settings in a folder, which is created if needed.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="drivers">The installed drivers' settings.</param>
    /// <param name="upgrading">Called before an upgrade changes the file.</param>
    /// <param name="memoryOnly">The file is read and never changed; changes are held until the server closes.</param>
    /// <param name="appVersion">The running version, which the file is to say wrote it; null writes none.</param>
    public SettingsService(
        string directory, IReadOnlyList<IDriverSettingsSchema>? drivers = null, Action? upgrading = null,
        bool memoryOnly = false, string? appVersion = null)
        : this(directory, drivers ?? [], CurrentVersion, [new V1ToV2(), new V2ToV3()], upgrading, memoryOnly,
            appVersion)
    {
    }

    /// <summary>Default settings that no file is read for or written to, with what the user should know.</summary>
    public static SettingsService InMemory(IReadOnlyList<IDriverSettingsSchema>? drivers = null, string? warning = null)
        => new(null, drivers ?? [], CurrentVersion, [new V1ToV2(), new V2ToV3()]) { _notice = warning };

    private string? _notice;

    /// <summary>Changes every slot of settings held only in memory, without the checks of a save.</summary>
    /// <exception cref="InvalidOperationException">The settings are written to a file.</exception>
    public void ChangeInMemory(Func<SlotSettings, SlotSettings> change)
    {
        lock (_gate)
        {
            if (!_store.IsReadOnly) throw new InvalidOperationException("These settings are saved to a file");
            SortedDictionary<int, SlotSettings> slots;
            lock (_read)
                slots = new SortedDictionary<int, SlotSettings>(
                    _store.Value.Slots.ToDictionary(s => s.Key, s => SettingsJson.Copy(s.Value)));
            foreach (var slot in slots.Keys.ToList()) slots[slot] = change(slots[slot]);
            _store.Save(_store.Value with { Slots = slots });
        }
    }

    /// <summary>Test seam: the version to write and the steps that lead to it.</summary>
    internal SettingsService(
        string? directory, IReadOnlyList<IDriverSettingsSchema> drivers, int currentVersion,
        IReadOnlyList<ISettingsMigration> steps, Action? upgrading = null, bool memoryOnly = false,
        string? appVersion = null)
    {
        _drivers = drivers;
        _store = new JsonStore<SettingsData>(
            directory, "settings", currentVersion, steps, new SettingsData(new ServerSettings(), []),
            new SettingsReader(drivers).Read, Write, upgrading, memoryOnly, _read, appVersion);
        if (_store.Recovered || _store.Newer) ForgetOldParks();
    }

    // A file that may be older than what was last done cannot say a mount is parked: connecting would write the park
    // position into a mount that may stand somewhere else.
    private void ForgetOldParks()
    {
        var parked = _store.Value.Slots.Where(s => s.Value.Park.AtPark).Select(s => s.Key).ToList();
        if (parked.Count == 0) return;
        var slots = new SortedDictionary<int, SlotSettings>(_store.Value.Slots);
        foreach (var number in parked)
            slots[number] = slots[number] with { Park = slots[number].Park with { AtPark = false } };
        _store.Correct(_store.Value with { Slots = slots },
            "No longer taken to be parked, as the record may be out of date: "
            + string.Join(", ", parked.Select(SlotLabel.ChooserName))
            + ". Check where a mount stands before moving it.");
    }

    /// <summary>A save left a slot no longer marked parked, with why.</summary>
    public event Action<int, string>? ParkForgotten;

    /// <inheritdoc />
    public string? Warning => _notice ?? _store.Warning;

    /// <inheritdoc />
    public bool WarningIsError => _notice is not null || _store.Failed;

    /// <inheritdoc />
    public bool IsReadOnly => _store.IsReadOnly;

    /// <inheritdoc />
    public IReadOnlyCollection<int> ResetSlots
    {
        get
        {
            lock (_gate)
            {
                // Everything loading says of a slot begins with its name.
                _reset ??= [.. Enumerable.Range(1, SlotSettings.SlotCount).Where(slot => _store.Messages.Any(
                    m => m.StartsWith(SlotLabel.ChooserName(slot) + " ", StringComparison.Ordinal)
                         || m.StartsWith(SlotLabel.ChooserName(slot) + ":", StringComparison.Ordinal)))];
                return [.. _reset];
            }
        }
    }

    private HashSet<int>? _reset;

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> LoadMessages => _store.Messages;

    /// <inheritdoc />
    public ServerSettings Server
    {
        get { lock (_read) return SettingsJson.Copy(_store.Value.Server); }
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
        lock (_read)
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
        string? forgotten;
        lock (_gate) (_, forgotten) = Store(settings);
        // Outside the lock: a listener may read, save, or wait for a thread that is saving.
        Announce(slot, forgotten);
    }

    /// <inheritdoc />
    public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change) => Update(slot, change, true);

    /// <summary>
    /// Saves what the server itself notes of a slot, which nobody has seen: a slot that loading changed stays marked
    /// so (<see cref="ResetSlots"/>).
    /// </summary>
    public SlotSettings NoteSlot(int slot, Func<SlotSettings, SlotSettings> change) => Update(slot, change, false);

    private SlotSettings Update(int slot, Func<SlotSettings, SlotSettings> change, bool seen)
    {
        SlotSettings stored;
        string? forgotten;
        lock (_gate)
        {
            var changed = change(GetSlot(slot));
            if (changed.Slot != slot) throw new ArgumentException("A change cannot move a slot", nameof(change));
            (stored, forgotten) = Store(changed, seen);
        }
        Announce(slot, forgotten);
        return stored;
    }

    private void Announce(int slot, string? forgotten)
    {
        if (forgotten is not null) ParkForgotten?.Invoke(slot, forgotten);
        SlotChanged?.Invoke(this, slot);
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

    /// <inheritdoc />
    public ServerSettings UpdateServer(Func<ServerSettings, ServerSettings> change)
    {
        ServerSettings next;
        lock (_gate)
        {
            next = change(Server);
            SettingsValidator.Validate(next);
            _store.Save(_store.Value with { Server = SettingsJson.Copy(next) });
        }
        ServerChanged?.Invoke(this, EventArgs.Empty);
        return next;
    }

    // Called with _gate held. What was saved, and why it is no longer marked parked if it was.
    private (SlotSettings Saved, string? Forgotten) Store(SlotSettings settings, bool seen = true)
    {
        // A limit or the watchdog that names a saved Default in other letters names no position. Asked before Settle,
        // which would take the name for the built-in one's.
        if (SettingsReader.NamingNoSavedDefault(settings).FirstOrDefault() is { } unsaved)
            throw new SettingsException(unsaved.Message);
        // Before anything is compared with what is saved, which has no position under the built-in one's name.
        settings = DefaultPark.Settle(settings);
        var saved = GetSlot(settings.Slot);
        // Asked before the values are checked: of a parked mount, "unpark it" says more than what is wrong with them.
        var forgotten = saved.Park.AtPark && settings.Park is { AtPark: true } ? AnotherMount(saved, settings) : null;
        if (forgotten is not null) settings = settings with { Park = settings.Park with { AtPark = false } };
        if (saved.Park.AtPark && settings.Park is { AtPark: true, Positions: not null }
            && Selected(saved.Park) != Selected(settings.Park))
            throw new SettingsException($"Unpark {SlotLabel.ChooserName(settings.Slot)} to change its park position");
        SettingsValidator.Validate(settings);
        var driver = _drivers.FirstOrDefault(d => d.DriverId == settings.DriverId);
        if (driver is not null)
        {
            DriverValues.Require(settings, driver);
            settings = DriverValues.Stamp(settings, driver, changed: saved.DriverId != settings.DriverId);
        }
        if (_isRunning(settings.Slot) && ConnectionDiffers(saved, settings, driver))
            throw new SettingsException($"Disconnect {SlotLabel.ChooserName(settings.Slot)} to change its driver or connection");
        // Saved by someone, so no longer as loading left it.
        _ = ResetSlots;
        var wasReset = _reset!.Contains(settings.Slot);
        var slots = new SortedDictionary<int, SlotSettings>(_store.Value.Slots)
        {
            [settings.Slot] = SettingsJson.Copy(settings)
        };
        _store.Save(_store.Value with { Slots = slots });
        if (wasReset && seen) _reset.Remove(settings.Slot);
        return (settings, forgotten);
    }

    // A park is a place on one mount: another driver, kind of mount or device is another mount. Null if it is the same.
    private static string? AnotherMount(SlotSettings saved, SlotSettings next)
    {
        static string Type(SlotSettings slot) =>
            slot.DriverSettings?["mountType"]?.ToString().ToUpperInvariant() ?? "GERMANPOLAR";
        if (saved.DriverId != next.DriverId) return "its driver has changed";
        if (Type(saved) != Type(next)) return "its mount type has changed";
        return SameDevice(saved.Transport, next.Transport) ? null : "its connection has changed";
    }

    // The speed does not change which mount is there, nor does a new port for the same adapter. With an adapter named
    // on one side only, the port's name is all there is to go by: a port typed or imported by name and later chosen
    // from the list gains the identity of the adapter on it, and is the same mount.
    private static bool SameDevice(TransportSettings? was, TransportSettings? now)
    {
        if (was is null || now is null) return was is null && now is null;
        if (was.Kind != now.Kind) return false;
        if (was.Kind == TransportKind.Udp) return was.Udp == now.Udp;
        if (was.Usb is not null && now.Usb is not null) return was.Usb == now.Usb;
        return string.Equals(was.FallbackPort, now.FallbackPort, StringComparison.OrdinalIgnoreCase);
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
