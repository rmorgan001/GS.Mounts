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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Transports;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>Reads and saves slots for the setup page. The settings service holds the rules.</summary>
public sealed class SlotSetup(
    SlotManager slots, ISettingsService settings, IReadOnlyList<IMountDriverFactory> drivers,
    Func<IReadOnlyList<SerialPortChoice>>? ports = null, IMonitor? monitor = null) : ISlotSetup
{
    public IReadOnlyList<SerialPortChoice> SerialPorts() => (ports ?? UsbPorts.Present)();

    public IReadOnlyList<DriverChoice> Drivers =>
        [.. drivers.Select(d => new DriverChoice(d.DriverId, d.DriverId, d.Settings.Fields, d.UsesPort, d.NorthernDeclinationMirrored))];

    public SlotSettings Get(int slot) => settings.GetSlot(slot);

    public bool IsConnected(int slot) => slots[slot].IsRunning;

    public MountFirmware? Firmware(int slot) => (slots[slot].ActiveOrNull?.Driver as IFirmwareReport)?.Firmware;

    public IReadOnlyList<string> UnsupportedSettings(int slot) =>
        (slots[slot].ActiveOrNull?.Driver as IUnsupportedSettings)?.UnsupportedSettings ?? [];

    public void Announce(int slot, MountAnnouncement what) => slots[slot].Announce(what);

    public bool SavesAreKept => !settings.IsReadOnly;

    public void Save(int slot, Func<SlotSettings, SlotSettings> change)
    {
        SlotSettings? before = null, after = null;
        settings.UpdateSlot(slot, latest =>
        {
            var next = change(latest);
            // The setup page offers only installed drivers; a file may name others, which the service keeps.
            if (next.IsConfigured && drivers.All(d => d.DriverId != next.DriverId))
                throw new SettingsException($"Driver {next.DriverId} is not installed");
            ParkGuard.RequireStill(slots[slot], latest.Park, next.Park);
            // The drift alignment works its star out from the site: it is not changed under a stage, whichever page asks.
            if (next.Site != latest.Site && slots[slot].DriftRunning)
                throw new SettingsException("The site cannot be changed while a drift alignment runs: stop it first");
            (before, after) = (latest, next);
            return next;
        });
        // After it is saved, and only for what changed: the names of the settings, never their values.
        if (before is not null && after is not null && UiLog.Changed(before, after) is { Length: > 0 } changed)
            UiLog.Write(monitor, slot, "SaveSlotSettings", changed);
    }
}
