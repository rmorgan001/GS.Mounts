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
public sealed record DriverChoice(string DriverId, string DisplayName, IReadOnlyList<DriverSettingField> Fields);

/// <summary>What a setup page reads and saves.</summary>
public interface ISlotSetup
{
    /// <summary>The installed drivers.</summary>
    IReadOnlyList<DriverChoice> Drivers { get; }

    /// <summary>The saved settings of a slot.</summary>
    SlotSettings Get(int slot);

    /// <summary>The slot's mount is connected, so its driver and connection cannot change.</summary>
    bool IsConnected(int slot);

    /// <summary>
    /// Saves a change to a slot, made to the settings as they are at that moment, so that nothing saved meanwhile
    /// is lost. A refusal is thrown, with a message fit to show, and nothing is saved.
    /// </summary>
    void Save(int slot, Func<SlotSettings, SlotSettings> change);

    /// <summary>Says something the setup page did, as <see cref="IMountPanel.Announce"/> does.</summary>
    void Announce(int slot, GS.Mounts.Core.Domain.MountAnnouncement what) { }
}
