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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>The single owner of the settings file. Writes are atomic and serialised.</summary>
public interface ISettingsService
{
    /// <summary>Server settings.</summary>
    ServerSettings Server { get; }

    /// <summary>Raised with the slot number after a slot is saved.</summary>
    event EventHandler<int>? SlotChanged;

    /// <summary>Raised after the server settings are saved.</summary>
    event EventHandler? ServerChanged;

    /// <summary>Settings of one slot.</summary>
    SlotSettings GetSlot(int slot);

    /// <summary>Saves one slot.</summary>
    void SaveSlot(SlotSettings settings);

    /// <summary>Saves the server settings.</summary>
    void SaveServer(ServerSettings settings);
}
