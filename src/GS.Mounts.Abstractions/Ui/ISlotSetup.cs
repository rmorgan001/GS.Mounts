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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>A driver a slot can use, and the settings it has of its own.</summary>
/// <param name="DriverId">Identifier saved in the slot.</param>
/// <param name="DisplayName">Name shown to users.</param>
/// <param name="Fields">The driver's own settings, in display order.</param>
/// <param name="UsesPort">The mount is reached through the slot's serial port or network address.</param>
/// <param name="NorthernDeclinationMirrored">North of the equator its declination axis counts the other way.</param>
public sealed record DriverChoice(
    string DriverId, string DisplayName, IReadOnlyList<DriverSettingField> Fields, bool UsesPort = true,
    bool NorthernDeclinationMirrored = false);

/// <summary>A serial port there is on the computer.</summary>
/// <param name="Port">Its name, such as COM3.</param>
/// <param name="Adapter">The identity of its USB adapter, when it has one that survives a change of port.</param>
public sealed record SerialPortChoice(string Port, UsbAdapter? Adapter);

/// <summary>What a setup page reads and saves.</summary>
public interface ISlotSetup
{
    /// <summary>The installed drivers.</summary>
    IReadOnlyList<DriverChoice> Drivers { get; }

    /// <summary>The serial ports there are now.</summary>
    IReadOnlyList<SerialPortChoice> SerialPorts() => [];

    /// <summary>The saved settings of a slot.</summary>
    SlotSettings Get(int slot);

    /// <summary>The slot's mount is connected, so its driver and connection cannot change.</summary>
    bool IsConnected(int slot);

    /// <summary>The firmware of the slot's mount, if it is connected and says.</summary>
    GS.Mounts.Abstractions.Drivers.MountFirmware? Firmware(int slot) => null;

    /// <summary>The keys of the driver's settings that the slot's mount is known not to support, while it is connected.</summary>
    IReadOnlyList<string> UnsupportedSettings(int slot) => [];

    /// <summary>
    /// Saves a change to a slot, made to the settings as they are at that moment, so that nothing saved meanwhile
    /// is lost. A refusal is thrown, with a message fit to show, and nothing is saved.
    /// </summary>
    void Save(int slot, Func<SlotSettings, SlotSettings> change);

    /// <summary>False when a save is held in memory only and lost when the server closes.</summary>
    bool SavesAreKept => true;

    /// <summary>Says something the setup page did, as <see cref="IMountPanel.Announce"/> does.</summary>
    void Announce(int slot, GS.Mounts.Core.Domain.MountAnnouncement what) { }
}
