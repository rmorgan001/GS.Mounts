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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>Reads and saves slots for the setup page, holding the rules a connected slot adds.</summary>
public sealed class SlotSetup(SlotManager slots, ISettingsService settings, IReadOnlyList<IMountDriverFactory> drivers)
    : ISlotSetup
{
    public IReadOnlyList<DriverChoice> Drivers =>
        [.. drivers.Select(d => new DriverChoice(d.DriverId, d.DriverId, d.Settings.Fields))];

    public SlotSettings Get(int slot) => settings.GetSlot(slot);

    public bool IsConnected(int slot) => slots[slot].IsOpen;

    public void Save(SlotSettings slot)
    {
        var driver = drivers.FirstOrDefault(d => d.DriverId == slot.DriverId);
        if (slot.IsConfigured)
        {
            if (driver is null) throw new ArgumentException($"Driver {slot.DriverId} is not installed");
            CheckRanges(slot.DriverSettings, driver.Settings.Fields);
            driver.Validate(slot);
        }
        if (IsConnected(slot.Slot))
        {
            var saved = settings.GetSlot(slot.Slot);
            if (saved.DriverId != slot.DriverId || saved.Transport != slot.Transport
                || !JsonNode.DeepEquals(saved.DriverSettings, slot.DriverSettings))
                throw new InvalidOperationException(
                    $"Disconnect Mount {slot.Slot} to change its driver or connection");
        }
        settings.UpdateSlot(slot.Slot, slot);
    }

    private static void CheckRanges(JsonObject values, IReadOnlyList<DriverSettingField> fields)
    {
        foreach (var field in fields.Where(f => f.Type is SettingFieldType.Number or SettingFieldType.Integer))
        {
            JsonNode? node = values;
            foreach (var part in field.Key.Split('.')) node = (node as JsonObject)?[part];
            if (node is null) continue;
            var value = double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);
            if (value < field.Minimum || value > field.Maximum)
                throw new ArgumentException($"{field.Key} must be {field.Minimum} to {field.Maximum}");
        }
    }
}
