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
namespace GS.Mounts.Abstractions.Link;

/// <summary>
/// What a driver gives its link so that a failing line can be sure of the mount: how to ask whether it is at rest,
/// and whether it is still the mount it was. The requests are made on the link thread, which sends them itself.
/// </summary>
public interface IStopSafety
{
    /// <summary>Questions whose answers say whether every axis is at rest.</summary>
    IReadOnlyList<MountRequest> BuildRestCheck();

    /// <summary>The answers, all of them good, say that no axis is running.</summary>
    bool IsAtRest(IReadOnlyList<MountResponse> responses);

    /// <summary>Questions to ask of a mount over a line just reopened.</summary>
    IReadOnlyList<MountRequest> BuildMountCheck();

    /// <summary>Why the mount can no longer be trusted to be where it was, or null.</summary>
    string? MountLost(IReadOnlyList<MountResponse> responses);
}
