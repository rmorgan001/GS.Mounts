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

    /// <summary>
    /// Replaces a slot's settings. Refused, with nothing changed, if a value is impossible or if it would change
    /// the driver or connection of a slot whose mount is connected.
    /// </summary>
    /// <exception cref="SettingsException">The settings cannot be accepted or written.</exception>
    void UpdateSlot(int slot, SlotSettings settings);

    /// <summary>Changes a slot's settings as one step, so that no other change is lost between.</summary>
    /// <returns>The settings saved.</returns>
    SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change);

    /// <summary>Replaces the server's settings.</summary>
    /// <exception cref="SettingsException">The settings cannot be accepted or written.</exception>
    void UpdateServer(ServerSettings settings);

    /// <summary>Changes the server settings in one step, so that a change made at the same moment is not lost.</summary>
    /// <exception cref="SettingsException">They would not be usable, or cannot be written.</exception>
    ServerSettings UpdateServer(Func<ServerSettings, ServerSettings> change)
    {
        var next = change(Server);
        UpdateServer(next);
        return next;
    }

    /// <summary>What the user should know about the file as it was read, or null.</summary>
    string? Warning { get; }

    /// <summary>The warning is of something that failed, not only of something limited.</summary>
    bool WarningIsError => false;

    /// <summary>Changes are kept only until the server closes: the file is not this build's to write.</summary>
    bool IsReadOnly { get; }

    /// <summary>The slots with a value reset to its default on loading, until each is next saved.</summary>
    IReadOnlyCollection<int> ResetSlots => [];

    /// <summary>Says which slots have a mount connected or connecting.</summary>
    void WatchSessions(Func<int, bool> isRunning);
}
