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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.State;

namespace GS.Mounts.Infrastructure.Health;

/// <summary>What is wrong with how a slot is set up, the worst of it.</summary>
public enum ConfigurationFault
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>A value was reset to its default on loading.</summary>
    ResetToDefault,
    /// <summary>There is no site.</summary>
    MissingSite,
    /// <summary>The saved serial port is not there.</summary>
    MissingAdapter,
    /// <summary>The settings cannot be used.</summary>
    Invalid
}

/// <summary>Everything a slot's health is found from, all of it already held: nothing asks the mount.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="Settings">Its settings.</param>
/// <param name="Configured">A driver is chosen.</param>
/// <param name="Connected">The mount is connected.</param>
/// <param name="LostToFault">It is not, because something failed.</param>
/// <param name="Held">The slot is taking no commands, asleep or ending.</param>
/// <param name="Clients">Connected ASCOM and API clients.</param>
/// <param name="ConnectedSinceUtc">Since when, or null.</param>
/// <param name="Link">The link's state.</param>
/// <param name="SampleAge">How old the latest position is.</param>
/// <param name="PollInterval">The interval asked for between polls now.</param>
/// <param name="StaleLimit">The age past which a position is not used.</param>
/// <param name="Polls">How polling keeps to what is asked.</param>
/// <param name="Window">The link's figures of five minutes.</param>
/// <param name="Pulses">The latest guide pulses.</param>
/// <param name="Alerts">The alerts held.</param>
/// <param name="LimitMargin">Degrees to the nearest limit in force.</param>
/// <param name="Configuration">What is wrong with the set up.</param>
/// <param name="ClockKnown">The computer's clock has a source of time.</param>
/// <param name="Context">What a driver's checks look at.</param>
/// <param name="Providers">The driver's checks.</param>
/// <param name="LimitStops">
/// Tracking is stopped, or the mount parked, at a limit that is reached: false when every limit reached has its action
/// Nothing. A move by hand is stopped at a limit whatever is chosen.
/// </param>
public sealed record HealthInputs(
    int Slot, SlotSettings Settings, bool Configured, bool Connected, bool LostToFault, bool Held, int Clients,
    DateTime? ConnectedSinceUtc, LinkState Link, TimeSpan? SampleAge, TimeSpan PollInterval, TimeSpan StaleLimit,
    PollTiming? Polls, LinkWindow? Window, IReadOnlyList<PulseEntry> Pulses, IReadOnlyList<Alert> Alerts,
    double? LimitMargin, ConfigurationFault Configuration, bool? ClockKnown, SlotContext Context,
    IReadOnlyList<IHealthCheckProvider> Providers, bool LimitStops = true);
