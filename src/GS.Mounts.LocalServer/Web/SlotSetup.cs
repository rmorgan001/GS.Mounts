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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>Reads and saves slots for the setup page. The settings service holds the rules.</summary>
public sealed class SlotSetup(SlotManager slots, ISettingsService settings, IReadOnlyList<IMountDriverFactory> drivers)
    : ISlotSetup
{
    public IReadOnlyList<DriverChoice> Drivers =>
        [.. drivers.Select(d => new DriverChoice(d.DriverId, d.DriverId, d.Settings.Fields))];

    public SlotSettings Get(int slot) => settings.GetSlot(slot);

    public bool IsConnected(int slot) => slots[slot].IsRunning;

    public void Save(SlotSettings slot)
    {
        // The setup page offers only installed drivers; a file may name others, which the service keeps.
        if (slot.IsConfigured && drivers.All(d => d.DriverId != slot.DriverId))
            throw new SettingsException($"Driver {slot.DriverId} is not installed");
        ParkGuard.RequireStill(slots[slot.Slot], settings.GetSlot(slot.Slot).Park, slot.Park);
        settings.UpdateSlot(slot.Slot, slot);
    }
}
