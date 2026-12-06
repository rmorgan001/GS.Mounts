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
/// <param name="Transport">
/// The connection, not yet open; or null for a mount reached through the slot's serial port or network address, which
/// the host opens from the slot's transport settings (a driver does not reference the serial or network libraries).
/// </param>
/// <param name="WireTime">Time a number of bytes takes to reach the mount.</param>
/// <param name="ControllerDelay">Time the controller takes to read its position.</param>
/// <param name="ReplyWaitFloor">
/// The least a read may be waited for once the mount's speed is known, or null to wait as long as each request asks.
/// </param>
public sealed record MountDevice(
    IMountDriver Driver, ITransport? Transport, Func<int, TimeSpan> WireTime, TimeSpan ControllerDelay,
    TimeSpan? ReplyWaitFloor = null);

/// <summary>Creates the driver and transport of one kind of mount.</summary>
public interface IMountDriverFactory : IDriverSettingsSchema
{
    /// <summary>Creates a driver and transport for a connection to a slot's mount.</summary>
    MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter);

    /// <summary>
    /// The mount is switched on afresh at each connection and stands at home, parked or not when it was left: a
    /// simulated mount. A saved parked state is dropped at connecting.
    /// </summary>
    bool StartsAtHome => false;
}
