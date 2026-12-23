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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>The checks of a driver's own settings, from its descriptor and then the driver itself.</summary>
internal static class DriverValues
{
    /// <summary>The value at a dotted key, or null.</summary>
    public static JsonNode? At(JsonObject values, string key)
    {
        JsonNode? node = values;
        foreach (var part in key.Split('.')) node = (node as JsonObject)?[part];
        return node;
    }

    private static string? Problem(DriverSettingField field, JsonNode? node)
    {
        if (node is null) return null;
        var value = node as JsonValue;
        switch (field.Type)
        {
            case SettingFieldType.Boolean:
                return value?.TryGetValue(out bool _) == true ? null : $"{field.Key} must be true or false";
            case SettingFieldType.Integer:
            case SettingFieldType.Number:
                if (value is null || !double.TryParse(node.ToJsonString(),
                        System.Globalization.CultureInfo.InvariantCulture, out var number))
                    return $"{field.Key} must be a number";
                if (field.Type == SettingFieldType.Integer && number != Math.Floor(number))
                    return $"{field.Key} must be a whole number";
                return number < field.Minimum || number > field.Maximum
                    ? $"{field.Key} must be {field.Minimum} to {field.Maximum}"
                    : null;
            case SettingFieldType.Choice:
                return field.Choices?.Contains(node.ToString(), StringComparer.OrdinalIgnoreCase) != false
                    ? null
                    : $"{field.Key} must be one of {string.Join(", ", field.Choices)}";
            default:
                return null;
        }
    }

    /// <exception cref="SettingsException">The driver cannot use the slot's settings.</exception>
    public static void Require(SlotSettings slot, IDriverSettingsSchema driver)
    {
        foreach (var field in driver.Settings.Fields)
            if (Problem(field, At(slot.DriverSettings, field.Key)) is { } problem)
                throw new SettingsException(problem);
        try
        {
            driver.Validate(slot);
        }
        catch (ArgumentException e)
        {
            throw new SettingsException(e.Message);
        }
    }

    /// <summary>The slot with each unusable driver value removed, which leaves the driver's default.</summary>
    public static SlotSettings Repair(
        SlotSettings slot, IDriverSettingsSchema driver, string name, List<string> messages)
    {
        var values = (JsonObject)slot.DriverSettings.DeepClone();
        foreach (var field in driver.Settings.Fields)
        {
            var node = At(values, field.Key);
            if (Problem(field, node) is not { } problem) continue;
            messages.Add($"{name} driverSettings.{field.Key}: {SettingsJson.Show(node)} -> default. {problem}");
            ((JsonObject)node!.Parent!).Remove(node.GetPropertyName());
        }
        var repaired = Stamp(slot with { DriverSettings = values }, driver, changed: false);
        if (Refusal(repaired, driver) is null) return repaired;
        // Some value has no field of its own to be checked by. Taken one at a time, the mount type first, only those the
        // driver refuses are lost.
        var kept = slot with { DriverSettings = [] };
        foreach (var (key, value) in values.OrderByDescending(v => v.Key is "mountType" or "version"))
        {
            var next = (JsonObject)kept.DriverSettings.DeepClone();
            next[key] = value?.DeepClone();
            if (Refusal(slot with { DriverSettings = next }, driver) is { } refused)
                messages.Add($"{name} driverSettings.{key}: {SettingsJson.Show(value)} -> default. {refused}");
            else kept = kept with { DriverSettings = next };
        }
        return Stamp(kept, driver, changed: false);
    }

    private static string? Refusal(SlotSettings slot, IDriverSettingsSchema driver)
    {
        try
        {
            driver.Validate(slot);
            return null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    /// <summary>Puts the driver's version in its settings. A newer one stays, unless the driver has changed.</summary>
    public static SlotSettings Stamp(SlotSettings slot, IDriverSettingsSchema driver, bool changed)
    {
        var values = (JsonObject)slot.DriverSettings.DeepClone();
        var saved = values["version"] is JsonValue value && value.TryGetValue(out int number) ? number : 0;
        values["version"] = changed ? driver.SettingsVersion : Math.Max(saved, driver.SettingsVersion);
        return slot with { DriverSettings = values };
    }
}
