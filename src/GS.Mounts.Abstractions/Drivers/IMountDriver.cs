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
using GS.Mounts.Core.Actuators;

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>Protocol knowledge for one kind of mount. A driver never holds a transport (spec section 9.1).</summary>
public interface IMountDriver : IMountActuator, IAsyncDisposable
{
    /// <summary>Identity.</summary>
    MountMetadata Metadata { get; }

    /// <summary>Supported features.</summary>
    DriverCapabilities Capabilities { get; }

    /// <summary>The driver-specific API object, if any.</summary>
    object? Extension { get; }

    /// <summary>Gives the driver its link, slot settings and clock.</summary>
    void Attach(IMountLink link, SlotSettings settings, IMountClock clock);

    /// <summary>Reads versions and resolutions through the link.</summary>
    void Initialize(CancellationToken cancellationToken);

    /// <summary>Every request needed to measure both axes once.</summary>
    IReadOnlyList<MountRequest> BuildPoll();

    /// <summary>Turns the replies of one poll cycle into axis samples.</summary>
    PollResult ParsePoll(IReadOnlyList<MountResponse> responses);
}

/// <summary>A driver of mounts with commands that must not reach them even as a user's raw command.</summary>
public interface IRawCommandGuard
{
    /// <summary>Why the text must not be sent, or null if it may be. Reads nothing through the link.</summary>
    string? Refusal(string payload);
}
