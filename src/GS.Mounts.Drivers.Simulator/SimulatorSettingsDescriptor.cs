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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>The simulator's setup fields (spec section 9.3). A dot in a key names a field inside an object.</summary>
public sealed class SimulatorSettingsDescriptor : IDriverSettingsDescriptor
{
    /// <inheritdoc />
    public string DriverId => "Simulator";

    /// <inheritdoc />
    public IReadOnlyList<DriverSettingField> Fields { get; } = Described(
    [
        new("mountType", SettingFieldType.Choice, "SimulatorMountType",
            Choices: Enum.GetNames<AlignmentMode>()),
        new("homeSensor", SettingFieldType.Boolean, "SimulatorHomeSensor"),
        new("maximumRate", SettingFieldType.Number, "SimulatorMaximumRate", 0.1, 20),
        new("acceleration", SettingFieldType.Number, "SimulatorAcceleration", 0.1, 20),
        new("latencyMilliseconds", SettingFieldType.Number, "SimulatorLatency", 0, 150),
        new("jitterMilliseconds", SettingFieldType.Number, "SimulatorJitter", 0, 50),
        .. typeof(MountCapabilities).GetProperties()
            .Where(p => p.PropertyType == typeof(bool))
            .Select(p => new DriverSettingField(
                "capabilities." + JsonNamingPolicy.CamelCase.ConvertName(p.Name), SettingFieldType.Boolean, p.Name))
    ]);

    // Switches show what they do when nothing is saved.
    private static IReadOnlyList<DriverSettingField> Described(DriverSettingField[] fields) =>
    [
        .. fields.Select(f => f.Type == SettingFieldType.Boolean ? f with { Default = Default(f.Key) } : f)
    ];

    /// <summary>The value a field has when a slot saves none.</summary>
    public static string Default(string key)
    {
        object? value = JsonSerializer.SerializeToElement(new SimulatorSettings(), JsonSerializerOptions.Web);
        var element = (JsonElement)value;
        foreach (var part in key.Split('.')) element = element.GetProperty(part);
        return element.ToString();
    }
}
