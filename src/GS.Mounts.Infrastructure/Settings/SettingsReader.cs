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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>The settings as the program holds them.</summary>
internal sealed record SettingsData(ServerSettings Server, SortedDictionary<int, SlotSettings> Slots);

/// <summary>
/// Turns a settings file's object into settings: resets whatever cannot be used to its default, saying what was
/// changed, and brings drivers' own settings up to date. Only a failed migration stops it.
/// </summary>
/// <param name="drivers">The installed drivers' settings.</param>
/// <param name="check">For a test: what is wrong with a slot, in place of the usual check.</param>
internal sealed class SettingsReader(
    IReadOnlyList<IDriverSettingsSchema> drivers, Func<SlotSettings, IEnumerable<SettingsProblem>>? check = null)
{
    private const string Version = "version";

    /// <exception cref="MigrationException">A driver's old settings could not be brought up to date.</exception>
    public StoreContent<SettingsData> Read(JsonObject root)
    {
        var migrated = false;
        var messages = new List<string>();
        // These have no place in the settings, so a save would leave them out of the file.
        var dropped = new List<string>();
        var server = Server(root, messages);
        var slots = new SortedDictionary<int, SlotSettings>();
        if (root["slots"] is { } list and not JsonArray)
            dropped.Add($"The mounts in settings.json are not a list and are left out: {SettingsJson.Show(list)}.");
        foreach (var entry in root["slots"] as JsonArray ?? [])
        {
            var number = SlotNumber(entry);
            if (number is null || slots.ContainsKey(number.Value))
            {
                var why = number is { } used
                    ? $"an earlier one is for {SlotLabel.ChooserName(used)} too"
                    : $"its slot is not a number from 1 to {SlotSettings.SlotCount}";
                dropped.Add($"A mount entry in settings.json is left out, as {why}: {SettingsJson.Show(entry)}.");
                continue;
            }
            // In place, so that the file written carries the driver's settings as they now are.
            migrated |= MigrateDriver((JsonObject)entry!, number.Value);
            var node = (JsonObject)entry!.DeepClone();
            var slot = Slot(node, number.Value, messages, dropped);
            slots[number.Value] = slot;
        }
        return new StoreContent<SettingsData>(new SettingsData(server, slots), messages, migrated, dropped);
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

    /// <summary>Brings the driver's settings in a slot's object up to date. True if anything changed.</summary>
    /// <exception cref="MigrationException">They could not be brought up to date.</exception>
    public bool MigrateDriver(JsonObject slot, int number)
    {
        if (slot["driverSettings"] is not JsonObject values || Driver(slot["driverId"]) is not { } driver) return false;
        // A version there never was is taken as the first: no step leads from it, and the whole file would be given up.
        var from = Math.Max(1, Whole(values[Version]) ?? 1);
        if (from >= driver.SettingsVersion) return false;
        Migration.Run(values, from, driver.SettingsVersion, driver.SettingsMigrations, $"{SlotLabel.ChooserName(number)}'s driver settings");
        values[Version] = driver.SettingsVersion;
        return true;
    }

    private IDriverSettingsSchema? Driver(JsonNode? id) =>
        id is JsonValue value && value.TryGetValue(out string? name)
            ? drivers.FirstOrDefault(d => d.DriverId == name)
            : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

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

    private SlotSettings Slot(JsonObject node, int number, List<string> messages, List<string> dropped)
    {
        var name = $"{SlotLabel.ChooserName(number)}";
        if (node.ContainsKey("driverSettings") && node["driverSettings"] is not JsonObject)
        {
            messages.Add($"{name} driverSettings: {SettingsJson.Show(node["driverSettings"])} -> {{}}");
            node.Remove("driverSettings");
        }
        var parkedAt = (node["park"] as JsonObject)?["name"];
        // The position parked at, as the file has it; reading takes out of the file's object what it cannot use.
        JsonNode? Saved() =>
            Text(parkedAt) is { } at && (node["park"] as JsonObject)?["positions"] is JsonArray positions
                ? positions.FirstOrDefault(p => Text((p as JsonObject)?["name"]) == at)
                : null;
        var was = Saved()?.DeepClone();
        var savedDefault = HoldsSavedDefault(node);
        var slot = Usable(node, name,
            s => (check ?? SettingsValidator.Check)(s).Concat(NamingNoSavedDefault(s, savedDefault)),
            () => new SlotSettings { Slot = number }, messages, dropped);
        // Parked at a position that reading has taken away or changed (a number it could not read is dropped alone,
        // which leaves other angles): connecting would write the mount type's default park position, or the changed
        // one, into a mount that stands somewhere else.
        if (slot.Park.AtPark && (parkedAt is not null && slot.Park.Name is null
                                 || was is not null && !JsonNode.DeepEquals(was, Saved())))
        {
            var gone = slot.Park.Positions.All(p => p.Name != slot.Park.Name);
            messages.Add($"{name} is no longer taken to be parked: the park position it was parked at, "
                         + $"{SettingsJson.Show(parkedAt)}, could not be read and is "
                         + (gone ? "gone" : "not as it was saved")
                         + ". Check where the mount stands before moving it.");
            slot = slot with { Park = slot.Park with { AtPark = false } };
        }
        // Allowed, but parking would go to the mount type's own position with nothing said. Default is that position.
        if (slot.Park is { Name: { } chosen, Positions.Count: > 0 } park && !DefaultPark.Is(chosen)
            && park.Positions.All(p => p.Name != chosen))
            messages.Add($"The chosen park position of {name}, {chosen}, is not a saved one: it parks at its mount "
                         + "type's default until another is chosen");
        if (Driver(node["driverId"]) is { } driver && slot.IsConfigured)
            slot = DriverValues.Repair(slot, driver, name, messages);
        // Last: whether the mount is parked was judged above by the names as the file has them.
        return Settled(slot, name, messages);
    }

    // The file has a position saved under the built-in one's name, before reading takes out what it cannot use.
    private static bool HoldsSavedDefault(JsonObject node) =>
        ((node["park"] as JsonObject)?["positions"] as JsonArray ?? [])
        .Any(p => DefaultPark.Is(Text((p as JsonObject)?["name"])));

    /// <summary>
    /// A limit or the watchdog that names Default, in settings that hold a saved position of that name, and names none
    /// of those positions by its exact spelling. Such settings are from before the name was the built-in one's, when a
    /// limit that named no position only stopped: it must not start to slew the mount there by itself. To be asked
    /// before <see cref="DefaultPark.Settle"/>, which would take the name as the built-in one's. In settings with no
    /// such position the name is the built-in one's.
    /// </summary>
    /// <param name="slot">The slot, in which a file may have left null what is not to be null.</param>
    /// <param name="savedDefault">
    /// Whether the settings held such a position; null to go by the slot, if nothing has been taken out of it.
    /// </param>
    public static IEnumerable<SettingsProblem> NamingNoSavedDefault(SlotSettings slot, bool? savedDefault = null)
    {
        var positions = slot.Park?.Positions ?? [];
        if (!(savedDefault ?? positions.Any(p => DefaultPark.Is(p?.Name)))) yield break;
        bool Lost(string? name) => DefaultPark.Is(name) && positions.All(p => p?.Name != name);
        // As the validator says it of any other name.
        if (slot.LimitActions is { Meridian: LimitAction.Park, MeridianPark: var meridian } && Lost(meridian))
            yield return new("limitActions.meridianPark",
                $"The meridian limit parks at {meridian}, which is not a saved park position");
        if (slot.LimitActions is { Horizon: LimitAction.Park, HorizonPark: var horizon } && Lost(horizon))
            yield return new("limitActions.horizonPark",
                $"The horizon limit parks at {horizon}, which is not a saved park position");
        if (slot.Watchdog is { ParkName: var parkName } && Lost(parkName))
            yield return new("watchdog.parkName",
                $"The watchdog parks at {parkName}, which is not a saved park position");
    }

    // The slot with no saved position under the built-in one's name, saying what each is called now.
    private static SlotSettings Settled(SlotSettings slot, string name, List<string> messages)
    {
        var settled = DefaultPark.Settle(slot);
        foreach (var (was, now) in slot.Park.Positions.Zip(settled.Park.Positions))
        {
            // Not begun with the mount's name, which would mark the mount as reset (SettingsService.ResetSlots).
            if (now.Name != was.Name)
                messages.Add($"The saved park position {was.Name} of {name} is now called {now.Name}: "
                             + $"{DefaultPark.Name} is the name of the built-in park position. Its angles are "
                             + "unchanged");
        }
        return settled;
    }

    // Removes whatever cannot be read or used, one value at a time, until what is left can be. That the whole is reset
    // is said in a list of its own, if there is one.
    private static T Usable<T>(
        JsonObject node, string name, Func<T, IEnumerable<SettingsProblem>> check, Func<T> defaults,
        List<string> messages, List<string>? whole = null) where T : class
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
            catch (NullReferenceException)
            {
                // A null where the check expected a value that it has no way to name: what is left is defaults.
                path = "";
            }
            if (!Remove(node, path, removed))
            {
                (whole ?? messages).Add(
                    $"{name}: cannot be read; defaults are used. It was {SettingsJson.Show(node)}.");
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
