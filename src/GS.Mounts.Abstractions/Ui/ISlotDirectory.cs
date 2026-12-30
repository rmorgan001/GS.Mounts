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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>One slot at a glance (spec section 13.1).</summary>
/// <param name="Slot">Slot number.</param>
/// <param name="DisplayName">Name given to the slot.</param>
/// <param name="DriverId">Driver, or null if the slot is not configured.</param>
/// <param name="Port">Serial port or network address, if the mount has one.</param>
/// <param name="Link">Connection health.</param>
/// <param name="Clients">Connected ASCOM and API clients.</param>
/// <param name="PollsPerSecond">Polls achieved, or null when not connected.</param>
/// <param name="Fault">The present fault, if any.</param>
/// <param name="ControlMode">Who may command the slot.</param>
/// <param name="Health">The slot's health.</param>
/// <param name="OpenAlerts">Alerts of the slot still open, warnings and worse.</param>
/// <param name="PollAchievedMs">The time from one poll to the next, or null.</param>
/// <param name="PollTargetMs">The time asked for, or null.</param>
/// <param name="PollStatus">What the poll rate check says.</param>
/// <param name="ComClients">Connected ASCOM and API clients, the pages' own not counted.</param>
/// <param name="Episodes">What the slot's health did since it was last cleared, or null if nothing did.</param>
/// <param name="Pointing">The slot's pointing model as the card reads it, or null while there is none running.</param>
/// <param name="Watchdog">What the client watchdog is doing, or null for nothing to say.</param>
public sealed record SlotOverview(
    int Slot, string DisplayName, string? DriverId, string? Port, LinkState Link, int Clients,
    double? PollsPerSecond, string? Fault, ControlMode ControlMode, MountHealth? Health = null, int OpenAlerts = 0,
    double? PollAchievedMs = null, double? PollTargetMs = null, HealthStatus PollStatus = HealthStatus.Unknown,
    int ComClients = 0, HealthEpisodes? Episodes = null, PointingModelState? Pointing = null,
    WatchdogLine? Watchdog = null);

/// <summary>One slot's health with the changes of the last hour.</summary>
/// <param name="Current">The health now.</param>
/// <param name="History">The changes of colour, oldest first.</param>
public sealed record MountHealthDetail(
    MountHealth Current, IReadOnlyList<(DateTime Utc, OverallHealth Overall)> History);

/// <summary>What the user interface knows of the slots. Reading it causes no hardware traffic.</summary>
public interface ISlotDirectory
{
    /// <summary>Every slot.</summary>
    IReadOnlyList<SlotOverview> Overview();

    /// <summary>What the user should know about the settings file, or null.</summary>
    string? Warning { get; }

    /// <summary>The dashboard of one slot, numbered from 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no such slot.</exception>
    IMountPanel Panel(int slot);

    /// <summary>
    /// The same dashboard for the phone hand control, which connects to the mount as a client of its own: connecting or
    /// disconnecting there leaves the desktop's connection as it was, and the other way round. Directories with no such
    /// distinction give the ordinary panel.
    /// </summary>
    IMountPanel PhonePanel(int slot) => Panel(slot);

    /// <summary>
    /// The ordinary dashboard for the gamepad, on the desktop's connection: only the log tells the two apart.
    /// Directories with no such distinction give the ordinary panel.
    /// </summary>
    IMountPanel GamepadPanel(int slot) => Panel(slot);

    /// <summary>One slot's health, numbered from 1.</summary>
    MountHealthDetail Health(int slot) => throw new NotSupportedException("Health is not known here");

    /// <summary>Clears one slot's record of what its health did, for every viewer. Directories with no record do nothing.</summary>
    void ClearEpisodes(int slot) { }

    /// <summary>STOP ALL: an emergency stop on every slot.</summary>
    void StopAll();
}
