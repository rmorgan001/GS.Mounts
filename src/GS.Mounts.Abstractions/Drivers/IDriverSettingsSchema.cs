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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>What the settings service needs to know of a driver's own settings.</summary>
public interface IDriverSettingsSchema
{
    /// <summary>The identifier slots save.</summary>
    string DriverId { get; }

    /// <summary>
    /// The driver's <see cref="DriverCapabilities.NorthernDeclinationMirrored"/>, for use while no mount
    /// is connected.
    /// </summary>
    bool NorthernDeclinationMirrored => false;

    /// <summary>The settings a setup page offers for this driver.</summary>
    IDriverSettingsDescriptor Settings { get; }

    /// <summary>Whether the mount is reached through the slot's serial port or network address.</summary>
    bool UsesPort => true;

    /// <summary>The version of the driver's settings object, saved in it as <c>version</c>.</summary>
    int SettingsVersion => 1;

    /// <summary>Steps from older versions of the driver's settings object.</summary>
    IReadOnlyList<ISettingsMigration> SettingsMigrations => [];

    /// <summary>Throws <see cref="ArgumentException"/> if the driver's saved settings cannot be used.</summary>
    void Validate(SlotSettings slot);
}
