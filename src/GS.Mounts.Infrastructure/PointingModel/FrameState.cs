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
namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// The saved state of a raw frame (spec section 3.1): everything needed to carry on counting after a restart. Counts are steps,
/// one entry per axis, axis 1 first. Written atomically to the slot's frame.json.
/// </summary>
public sealed record FrameState
{
    /// <summary>The schema of this file.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The frame's id.</summary>
    public Guid FrameId { get; init; }

    /// <summary>Why the frame began: first, connect, newSetup, powerLoss, geometry, uncertain.</summary>
    public string StartReason { get; init; } = "first";

    /// <summary>When the frame began.</summary>
    public DateTimeOffset StartedUtc { get; init; }

    /// <summary>Whether the reference is known to be continuous.</summary>
    public FrameIntegrity Integrity { get; init; }

    /// <summary>
    /// For a frame begun by hand, the one before it as it stood then, so that it can be undone into it. It holds no
    /// frame of its own: only one step can be taken back.
    /// </summary>
    public FrameState? Previous { get; init; }

    /// <summary>Raw count: the unwrapped count with every counter write taken out, so a sync does not move it.</summary>
    public long[] Raw { get; init; } = [0, 0];

    /// <summary>Sum of the changes every counter write has made (spec: O). The unwrapped count is Raw + Offset.</summary>
    public long[] Offset { get; init; } = [0, 0];

    /// <summary>The controller count last seen.</summary>
    public long[] LastCount { get; init; } = [0, 0];

    /// <summary>The count the geometry maps to its zero angle (spec: R).</summary>
    public long[] Reference { get; init; } = [0, 0];

    /// <summary>Steps per revolution when the frame began.</summary>
    public long[] StepsPerRevolution { get; init; } = [0, 0];

    /// <summary>The count modulus the unwrapping used.</summary>
    public long[] Modulus { get; init; } = [0, 0];

    /// <summary>
    /// Set only while the mount is parked or disconnected in an orderly way, and cleared before connect returns (spec 10.3), so
    /// that a killed process leaves it clear.
    /// </summary>
    public bool CleanExit { get; init; }
}
