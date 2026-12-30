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
using GS.Mounts.Core.Domain;

using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// What the watchdog asks of a mount and reads from it. Nothing here may wait on a COM call: the watchdog must
/// not be held up by the client it is watching.
/// </summary>
public interface IWatchdogTarget
{
    /// <summary>The rate an axis is moving at by a client's command, in degrees a second; 0 if it is not.</summary>
    double MoveRate(Axis axis);

    /// <summary>
    /// Stops an axis, sending the stop again up to three times, and confirms by two position reads 500 ms apart.
    /// False if it still moves. Throws <see cref="MountSuspendedException"/> while the slot takes no commands.
    /// </summary>
    Task<bool> StopAxisAsync(Axis axis);

    /// <summary>Stops both axes at once, whatever they are doing.</summary>
    void StopAll();

    /// <summary>The mount is parked.</summary>
    bool Parked { get; }

    /// <summary>Tracking is on.</summary>
    bool Tracking { get; }

    /// <summary>The mount is slewing or moving on an axis.</summary>
    bool Moving { get; }

    /// <summary>
    /// A move that ends by itself is under way: a park, a GoTo, a find home or the settling after one. Not a move at a
    /// rate, which lasts until it is stopped.
    /// </summary>
    bool Finishing { get; }

    /// <summary>What has the mount in hand now, which is not for the watchdog to end.</summary>
    WatchdogHold Hold { get; }

    /// <summary>The user has saved a park position for the slot. The built-in Default is not one.</summary>
    bool HasParkPosition { get; }

    /// <summary>
    /// Parks, as a client's park would, at the named position, a saved one or the built-in Default, or for null at the
    /// one chosen for the slot. True when the park completed. A name that is neither fails, and parks nowhere else.
    /// </summary>
    Task<bool> ParkAsync(string? position);

    /// <summary>
    /// The mount was left open, with no client, for the watchdog to deal with. Closed once it has nothing to do.
    /// </summary>
    bool HeldOpen { get; }

    /// <summary>Switches tracking off.</summary>
    void StopTracking();

    /// <summary>
    /// The client's program has ended: the client is dropped, as one whose object Windows has given up. Does not wait.
    /// </summary>
    void Release(long client);

    /// <summary>
    /// Closes the mount if no client is connected to it, as the last client's disconnect would have. Does nothing
    /// when one is, or when this is no longer the open mount.
    /// </summary>
    Task CloseIfUnusedAsync();
}
