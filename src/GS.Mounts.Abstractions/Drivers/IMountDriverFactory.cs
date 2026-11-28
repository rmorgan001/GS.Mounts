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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>What a slot needs to talk to its mount.</summary>
/// <param name="Driver">Protocol knowledge.</param>
/// <param name="Transport">The connection, not yet open.</param>
/// <param name="WireTime">Time a number of bytes takes to reach the mount.</param>
/// <param name="ControllerDelay">Time the controller takes to read its position.</param>
public sealed record MountDevice(
    IMountDriver Driver, ITransport Transport, Func<int, TimeSpan> WireTime, TimeSpan ControllerDelay);

/// <summary>Creates the driver and transport of one kind of mount.</summary>
public interface IMountDriverFactory
{
    /// <summary>The identifier slots save.</summary>
    string DriverId { get; }

    /// <summary>The settings a setup page offers for this driver.</summary>
    IDriverSettingsDescriptor Settings { get; }

    /// <summary>Throws <see cref="ArgumentException"/> if the driver's saved settings cannot be used.</summary>
    void Validate(SlotSettings slot);

    /// <summary>Creates a driver and transport for a connection to a slot's mount.</summary>
    MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter);
}
