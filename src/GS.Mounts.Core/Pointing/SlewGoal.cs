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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>What a slew was given to go to, and what that was worked out from.</summary>
/// <param name="Decision">Where, and why there.</param>
/// <param name="Utc">The moment it was worked out for.</param>
/// <param name="From">The mount angles then.</param>
internal sealed record SlewChoice(SideDecision Decision, DateTime Utc, AxisPosition From);

/// <summary>Where a slew is going: the mount angles wanted at a given moment.</summary>
public sealed class SlewGoal
{
    private readonly Func<DateTime, AxisPosition, AxisPosition?> _first;
    private readonly Func<DateTime, AxisPosition, AxisPosition?> _later;

    private SlewGoal(
        Func<DateTime, AxisPosition, AxisPosition?> first, Func<DateTime, AxisPosition, AxisPosition?> later)
    {
        _first = first;
        _later = later;
    }

    /// <summary>
    /// Where the slew is to go and why there: its first choice, as it was last worked out. Null before then, when the
    /// target cannot be reached, and for fixed axes. Corrections leave it alone.
    /// </summary>
    public SideDecision? Decision => Choice?.Decision;

    /// <summary>The same, with what it was worked out from.</summary>
    internal SlewChoice? Choice { get; private set; }

    /// <summary>
    /// The limit that is why the last answer was null. Null once an answer is given, and for fixed axes.
    /// </summary>
    internal LimitKind? Refused { get; private set; }

    internal AxisPosition? At(DateTime utc, AxisPosition current, bool first) =>
        first ? _first(utc, current) : _later(utc, current);

    /// <summary>A goal computed from the time and present position; null means it cannot be reached.</summary>
    public static SlewGoal FromFunction(Func<DateTime, AxisPosition, AxisPosition?> target) => new(target, target);

    /// <summary>Fixed mount angles, as for park and home.</summary>
    public static SlewGoal Axes(AxisPosition mount) => FromFunction((_, _) => mount);

    /// <summary>One axis to a mount angle, with the other held where it comes to rest.</summary>
    internal static SlewGoal OneAxis(Axis axis, double degrees)
    {
        AxisPosition? Target(DateTime utc, AxisPosition current) => axis == Axis.Axis1
            ? current with { Axis1Degrees = degrees }
            : current with { Axis2Degrees = degrees };
        return new(Target, Target) { FromRest = true };
    }

    /// <summary>The target is to be worked out again once both axes are at rest.</summary>
    internal bool FromRest { get; private init; }

    /// <summary>A fixed altitude and azimuth.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="target">Where to point.</param>
    /// <param name="forceFlip">Flip, where there are two solutions. See <see cref="AxisGeometry.SlewTarget"/>.</param>
    /// <param name="choice">
    /// How a German mount's side is chosen; null to keep its side, with no guard. A guard given is used, but a slew to
    /// altitude and azimuth is to have none (docs/specs/goto-side.md), as it ends with tracking off: the pointing layer
    /// gives none.
    /// </param>
    public static SlewGoal Horizontal(
        AxisGeometry geometry, HorizontalCoordinates target, bool forceFlip, GotoSideChoice? choice = null) =>
        ChosenOnce(geometry, _ => geometry.PrimaryFromHorizontal(target), _ => true, forceFlip, choice);

    /// <summary>A position on the sky, which moves across the mount as time passes.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="target">Topocentric coordinates.</param>
    /// <param name="localSiderealHours">Local sidereal time of an instant.</param>
    /// <param name="minimumAltitudeDegrees">Horizon limit, if any.</param>
    /// <param name="forceFlip">Flip, where there are two solutions. See <see cref="AxisGeometry.SlewTarget"/>.</param>
    /// <param name="choice">How a German mount's side is chosen; null to keep its side, with no guard.</param>
    public static SlewGoal Equatorial(
        AxisGeometry geometry, EquatorialCoordinates target, Func<DateTime, double> localSiderealHours,
        double? minimumAltitudeDegrees, bool forceFlip, GotoSideChoice? choice = null)
    {
        double HourAngle(DateTime utc) =>
            SiderealTime.HourAngleHours(localSiderealHours(utc), target.RightAscensionHours);

        // A correction is never refused for the horizon: the target was accepted when the slew began.
        bool AboveHorizonLimit(DateTime utc) =>
            minimumAltitudeDegrees is not { } minimum
            || !Limits.IsBelowHorizonLimit(CoordinateTransforms.ToHorizontal(
                HourAngle(utc), target.DeclinationDegrees, geometry.Options.LatitudeDegrees), minimum);

        return ChosenOnce(
            geometry, utc => geometry.PrimaryFromHourAngle(HourAngle(utc), target.DeclinationDegrees),
            AboveHorizonLimit, forceFlip, choice);
    }

    // A German mount's side of the pier is chosen once. A correction that chose again could turn into a meridian flip
    // when the target drifts past a flip limit (the tracking limit deals with that drift), or undo a flip that ends
    // near the pole, where a small error in landing puts the mount on the other side. The other mounts choose again
    // from where they are.
    private static SlewGoal ChosenOnce(
        AxisGeometry geometry, Func<DateTime, AxisPosition> primary, Func<DateTime, bool> accepted, bool forceFlip,
        GotoSideChoice? choice)
    {
        var rule = choice ?? new GotoSideChoice(GotoSide.KeepCurrent);
        SlewGoal goal = null!;
        goal = new SlewGoal(
            (utc, current) =>
            {
                var above = accepted(utc);
                var wanted = primary(utc);
                var decision = above ? geometry.Decide(wanted, current, rule, forceFlip) : null;
                goal.Choice = decision is null ? null : new SlewChoice(decision, utc, current);
                goal.Refused = decision is not null ? null : above ? geometry.OutOfReach(wanted) : LimitKind.Horizon;
                return decision?.Target;
            },
            (utc, current) =>
            {
                var wanted = primary(utc);
                var target = goal.Decision is { } first
                    ? geometry.SameSide(wanted, first.Target, current)
                    : geometry.SlewTarget(wanted, current);
                goal.Refused = target is null ? geometry.OutOfReach(wanted) : null;
                return target;
            });
        return goal;
    }
}
