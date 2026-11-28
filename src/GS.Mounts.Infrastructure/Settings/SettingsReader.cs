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

/// <summary>A step from an old version could not be carried out.</summary>
internal sealed class MigrationException(string message) : Exception(message);

/// <summary>What a settings file holds, brought up to date and made usable.</summary>
internal sealed record SettingsContent(
    JsonObject Root, ServerSettings Server, SortedDictionary<int, SlotSettings> Slots, List<string> Messages,
    bool Migrated);

/// <summary>
/// Turns a parsed file into settings: migrates it, then resets whatever cannot be used to its default, saying what
/// was changed. Only a failed migration stops it.
/// </summary>
internal sealed class SettingsReader(
    IReadOnlyList<IDriverSettingsSchema> drivers, int currentVersion, IReadOnlyList<ISettingsMigration> migrations)
{
    private const string Version = "version";

    /// <summary>The object and its schema version, or an explanation of why the text is not a settings file.</summary>
    public static (JsonObject Root, int Version) Parse(string text)
    {
        var root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("The file does not hold an object");
        var version = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (version < 1) throw new JsonException($"Unknown schema version {version}");
        // Objects are examined only when read: a repeated name shows itself now, not later.
        _ = root.ToJsonString();
        return (root, version);
    }

    /// <exception cref="MigrationException">An old file could not be brought up to date.</exception>
    public SettingsContent Read(JsonObject source, int version)
    {
        var root = (JsonObject)source.DeepClone();
        var migrated = version < currentVersion;
        if (migrated)
        {
            Migrate(root, version, currentVersion, migrations, "The file");
            root["schemaVersion"] = currentVersion;
        }
        var messages = new List<string>();
        var server = Server(root, messages);
        var slots = new SortedDictionary<int, SlotSettings>();
        if (root["slots"] is { } list and not JsonArray)
            messages.Add($"slots: {SettingsJson.Show(list)} is not a list and is ignored");
        foreach (var entry in root["slots"] as JsonArray ?? [])
        {
            var number = SlotNumber(entry);
            if (number is null || slots.ContainsKey(number.Value))
            {
                messages.Add($"A slot entry is ignored: {SettingsJson.Show(entry)}");
                continue;
            }
            var node = (JsonObject)entry!.DeepClone();
            migrated |= MigrateDriver(node, number.Value);
            var slot = Slot(node, number.Value, messages);
            try
            {
                SettingsValidator.RequireFreeConnection(slot, slots.Values);
            }
            catch (SettingsException e)
            {
                messages.Add($"slot {number} transport: removed. {e.Message}");
                slot = slot with { Transport = null };
            }
            slots[number.Value] = slot;
        }
        return new SettingsContent(root, server, slots, messages, migrated);
    }

    private static int? SlotNumber(JsonNode? entry)
    {
        try
        {
            var number = (entry as JsonObject)?["slot"]?.GetValue<int>();
            return number is >= 1 and <= SlotSettings.SlotCount ? number : null;
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static void Migrate(
        JsonObject target, int from, int to, IReadOnlyList<ISettingsMigration> steps, string what)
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

    private bool MigrateDriver(JsonObject slot, int number)
    {
        if (slot["driverSettings"] is not JsonObject values || Driver(slot["driverId"]) is not { } driver) return false;
        var from = Whole(values[Version]) ?? 1;
        if (from >= driver.SettingsVersion) return false;
        Migrate(values, from, driver.SettingsVersion, driver.SettingsMigrations, $"Slot {number}'s driver settings");
        values[Version] = driver.SettingsVersion;
        return true;
    }

    private IDriverSettingsSchema? Driver(JsonNode? id) =>
        id is JsonValue value && value.TryGetValue(out string? name)
            ? drivers.FirstOrDefault(d => d.DriverId == name)
            : null;

    private static int? Whole(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out int number) ? number : null;

    private static ServerSettings Server(JsonObject root, List<string> messages)
    {
        if (root["server"] is not JsonObject node)
        {
            if (root["server"] is { } other)
                messages.Add($"server: {SettingsJson.Show(other)} is not an object; defaults are used");
            return new ServerSettings();
        }
        return Usable((JsonObject)node.DeepClone(), "server", SettingsValidator.Check, () => new ServerSettings(),
            messages);
    }

    private SlotSettings Slot(JsonObject node, int number, List<string> messages)
    {
        var name = $"slot {number}";
        if (node.ContainsKey("driverSettings") && node["driverSettings"] is not JsonObject)
        {
            messages.Add($"{name} driverSettings: {SettingsJson.Show(node["driverSettings"])} -> {{}}");
            node.Remove("driverSettings");
        }
        var slot = Usable(node, name, SettingsValidator.Check, () => new SlotSettings { Slot = number }, messages);
        return Driver(node["driverId"]) is { } driver && slot.IsConfigured
            ? DriverValues.Repair(slot, driver, name, messages)
            : slot;
    }

    // Removes whatever cannot be read or used, one value at a time, until what is left can be.
    private static T Usable<T>(
        JsonObject node, string name, Func<T, IEnumerable<SettingsProblem>> check, Func<T> defaults,
        List<string> messages) where T : class
    {
        var removed = new List<(string Path, string Old)>();
        T? result = null;
        while (result is null)
        {
            string path;
            try
            {
                var read = node.Deserialize<T>(SettingsJson.Options)!;
                if (check(read).FirstOrDefault() is not { } problem)
                {
                    result = read;
                    break;
                }
                path = problem.Path;
            }
            catch (JsonException e)
            {
                path = e.Path?.TrimStart('$', '.') ?? "";
            }
            if (!Remove(node, path, removed))
            {
                messages.Add($"{name}: cannot be read; defaults are used. It was {SettingsJson.Show(node)}");
                return defaults();
            }
        }
        var now = (JsonObject)SettingsJson.ToNode(result);
        foreach (var (path, old) in removed)
        {
            var replacement = path.EndsWith(']') ? "removed"
                : SettingsJson.Find(now, path, out _, out _, out var value) ? SettingsJson.Show(value) : "removed";
            messages.Add($"{name} {path}: {old} -> {replacement}");
        }
        return result;
    }

    // The value at a path, or the nearest thing holding it that is there.
    private static bool Remove(JsonObject node, string path, List<(string, string)> removed)
    {
        while (path.Length > 0)
        {
            if (SettingsJson.Find(node, path, out var parent, out var step, out var value))
            {
                removed.Add((path, SettingsJson.Show(value)));
                if (parent is JsonObject o) o.Remove(step);
                else ((JsonArray)parent!).RemoveAt(int.Parse(step, System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }
            var cut = path.LastIndexOfAny(['.', '[']);
            path = cut < 0 ? "" : path[..cut];
        }
        return false;
    }
}
