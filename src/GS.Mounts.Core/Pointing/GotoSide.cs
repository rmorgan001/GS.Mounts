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

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// How a German equatorial mount chooses its side of the pier for a target it can reach from both, near the meridian.
/// </summary>
public enum GotoSide
{
    /// <summary>The side the mount is on.</summary>
    KeepCurrent,

    /// <summary>The normal side, with the counterweight down.</summary>
    Normal,

    /// <summary>The normal side, but a small move across the sky stays on the side the mount is on.</summary>
    NormalKeepSmall,

    /// <summary>The side that turns axis 1 the least.</summary>
    Shortest
}

/// <summary>Why a target is reached on the side it is.</summary>
public enum SideReason
{
    /// <summary>No choice: the target is outside the hour angle limits, or the mount is not a German one.</summary>
    OutsideLimits,

    /// <summary>A flip was asked for.</summary>
    ForcedFlip,

    /// <summary>The mount stands at the pole, where it has no side, and takes the normal one.</summary>
    AtPole,

    /// <summary>The target is at the pole and has no other side.</summary>
    TargetAtPole,

    /// <summary>The side the mount was on is kept.</summary>
    KeepCurrent,

    /// <summary>The normal side is asked for.</summary>
    Normal,

    /// <summary>The move is small, so the mount stays with its counterweight up.</summary>
    SmallMove,

    /// <summary>The side that turns axis 1 the least.</summary>
    Shortest,

    /// <summary>The side chosen would have reached the tracking limit too soon.</summary>
    Guard
}

/// <summary>What is wanted of a side before the tracking limit.</summary>
/// <param name="DegreesWanted">The degrees of tracking there should be ahead.</param>
/// <param name="AllowanceDegrees">How far past the western hour angle limit tracking is allowed.</param>
public readonly record struct TrackingGuard(double DegreesWanted, double AllowanceDegrees);

/// <summary>How a caller wants the side chosen.</summary>
/// <param name="Rule">The rule to use; null for the mount's setting.</param>
/// <param name="Guard">What is wanted before the tracking limit; null for no guard.</param>
public readonly record struct GotoSideChoice(GotoSide? Rule = null, TrackingGuard? Guard = null);

/// <summary>Where a slew is to go, and why there.</summary>
/// <param name="Target">The mount angles to go to.</param>
/// <param name="Reason">Why that side.</param>
/// <param name="NormalSide">The solution with the counterweight down; for other mounts, the target.</param>
/// <param name="OtherSide">The solution with the counterweight up; null when there is one solution.</param>
/// <param name="SkyMoveDegrees">How far the target is across the sky; null for other mounts.</param>
/// <param name="SmallMove">That distance is under the one set for a small move, whether or not it decided.</param>
/// <param name="PoleRule">The mount stands at the pole, and that decided the side.</param>
/// <param name="AheadNormalDegrees">
/// The degrees of tracking from the normal side to the western limit, with the guard's allowance; 0 for other mounts,
/// which have no such limit.
/// </param>
/// <param name="AheadOtherDegrees">The same from the other side; null when there is one solution.</param>
/// <param name="Guarded">The guard changed the side.</param>
public sealed record SideDecision(
    AxisPosition Target, SideReason Reason, AxisPosition NormalSide, AxisPosition? OtherSide, double? SkyMoveDegrees,
    bool SmallMove, bool PoleRule, double AheadNormalDegrees, double? AheadOtherDegrees, bool Guarded);
