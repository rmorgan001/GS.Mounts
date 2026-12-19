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

namespace GS.Mounts.Abstractions.Link;

/// <summary>The only owner of a slot's transport (spec section 7).</summary>
public interface IMountLink
{
    /// <summary>Connection health.</summary>
    LinkState State { get; }

    /// <summary>Current counters.</summary>
    LinkStatistics Statistics { get; }

    /// <summary>Starts the counters of <see cref="Statistics"/> again from nothing. A link that keeps none ignores it.</summary>
    void ResetStatistics() { }

    /// <summary>The figures of the last five minutes, or null from a link that keeps none.</summary>
    LinkWindow? Window => null;

    /// <summary>Queues a request on its lane. Wait on <see cref="MountRequest.Done"/> for the result.</summary>
    void Submit(MountRequest request);

    /// <summary>Queues requests that the link sends one after another with nothing in between.</summary>
    void SubmitGroup(IReadOnlyList<MountRequest> requests);

    /// <summary>
    /// Announces an express send due at a clock timestamp. Until the reservation is disposed, the link
    /// starts no normal exchange expected to overrun that time (spec section 8).
    /// </summary>
    IDisposable ReserveExpress(long dueTimestamp);

    /// <summary>
    /// Crash and shutdown path: the link stops its own thread if needed, then writes the requests that
    /// <paramref name="submitStops"/> submits, within the deadline (spec section 15).
    /// </summary>
    void EmergencyShutdown(Action submitStops, TimeSpan deadline);
}
