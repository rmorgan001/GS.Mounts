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

/// <summary>
/// Conversion between sky positions and axis angles, ported from GSServer Axes.cs and SkyServer with the
/// simulator's axis convention. "Mount" angles are what the axes are driven to; "application" angles are the
/// form the sky formulae use. In the southern hemisphere the two conversions between them are not inverses
/// of each other: they may return the other solution for the same sky position.
/// </summary>
public sealed class AxisGeometry(GeometryOptions options)
{
    // Tolerance of the pole tests, as in GSServer, and of the axis limits (one arcsecond).
    private const double PoleEdge = 90.0000000001;
    private const double LimitTolerance = 1.0 / 3600;
    // Within this many degrees of the pole a German mount outside the flip limits has no side.
    private const double PoleTolerance = 1.0;

    private bool South => options.LatitudeDegrees < 0;

    /// <summary>
    /// Here the declination axis counts the other way from the simulator's: a German mount north of the equator
    /// that says so (as GSServer converts a Sky-Watcher's).
    /// </summary>
    public bool DeclinationMirrored =>
        options.NorthernDeclinationMirrored && options.Mode == AlignmentMode.GermanPolar && !South;

    /// <summary>The settings in use.</summary>
    public GeometryOptions Options => options;

    // For a site or limits changed while connected; whoever shares this geometry sees them.
    internal void Use(GeometryOptions next) => options = next;

    /// <summary>Application angles to mount angles.</summary>
    public AxisPosition AppToMount(AxisPosition app) => (options.Mode, South) switch
    {
        (AlignmentMode.GermanPolar, true) => new(180 - app.Axis1Degrees, app.Axis2Degrees),
        (AlignmentMode.Polar, true) => new(-app.Axis1Degrees, app.Axis2Degrees),
        _ when DeclinationMirrored => new(app.Axis1Degrees, 180 - app.Axis2Degrees),
        _ => app
    };

    /// <summary>
    /// The application angles that <see cref="AppToMount"/> turns into these: where the mount stands, whatever its
    /// hemisphere or way of counting. South of the equator <see cref="MountToApp"/> may give the other solution.
    /// </summary>
    public AxisPosition AppFromMount(AxisPosition mount) => (options.Mode, South) switch
    {
        (AlignmentMode.GermanPolar, true) => new(180 - mount.Axis1Degrees, mount.Axis2Degrees),
        (AlignmentMode.Polar, true) => new(-mount.Axis1Degrees, mount.Axis2Degrees),
        _ when DeclinationMirrored => new(mount.Axis1Degrees, 180 - mount.Axis2Degrees),
        _ => mount
    };

    /// <summary>Mount angles to application angles.</summary>
    public AxisPosition MountToApp(AxisPosition mount) => (options.Mode, South) switch
    {
        (AlignmentMode.GermanPolar, true) => new(-mount.Axis1Degrees, 180 - mount.Axis2Degrees),
        (AlignmentMode.Polar, true) => new(-mount.Axis1Degrees, mount.Axis2Degrees),
        _ when DeclinationMirrored => new(mount.Axis1Degrees, 180 - mount.Axis2Degrees),
        _ => mount
    };

    /// <summary>The other way of reaching the same position.</summary>
    public AxisPosition Alternate(AxisPosition position)
    {
        var (x, y) = (position.Axis1Degrees, position.Axis2Degrees);
        return options.Mode == AlignmentMode.AltAz
            ? new(x > 0 ? x - 360 : x + 360, y)
            : new(x > 90 ? x - 180 : x + 180, 180 - y);
    }

    /// <summary>
    /// The first mount solution for an hour angle and declination, before any choice between solutions.
    /// </summary>
    public AxisPosition PrimaryFromHourAngle(double hourAngleHours, double declinationDegrees)
    {
        if (options.Mode == AlignmentMode.AltAz)
            return PrimaryFromHorizontal(CoordinateTransforms.ToHorizontal(
                hourAngleHours, declinationDegrees, options.LatitudeDegrees));

        var x = Angles.Normalize360(hourAngleHours * 15);
        var y = South ? -declinationDegrees : declinationDegrees;
        if (x > 180)
        {
            // Reach the eastern half of the sky through the pole.
            x += 180;
            y = 180 - y;
        }
        return AppToMount(new(Angles.Normalize360(x), Range270(y)));
    }

    /// <summary>The first mount solution for a horizontal position.</summary>
    public AxisPosition PrimaryFromHorizontal(HorizontalCoordinates position)
    {
        if (options.Mode == AlignmentMode.AltAz)
            return new(Range180(position.AzimuthDegrees), position.AltitudeDegrees);

        var (hourAngle, declination) = CoordinateTransforms.ToHourAngle(position, options.LatitudeDegrees);
        return PrimaryFromHourAngle(hourAngle, declination);
    }

    /// <summary>The equatorial position that application angles point at.</summary>
    public EquatorialCoordinates ToEquatorial(AxisPosition app, double localSiderealHours)
    {
        if (options.Mode == AlignmentMode.AltAz)
        {
            var (hourAngle, declination) = CoordinateTransforms.ToHourAngle(
                ToHorizontal(app), options.LatitudeDegrees);
            return new(Angles.Normalize24(localSiderealHours - hourAngle), declination);
        }
        var (angle, dec) = Unfold(app);
        return new(Angles.Normalize24(localSiderealHours - angle / 15), dec);
    }

    /// <summary>The horizontal position that application angles point at.</summary>
    public HorizontalCoordinates ToHorizontal(AxisPosition app)
    {
        if (options.Mode == AlignmentMode.AltAz)
            return new(Angles.Normalize360(app.Axis1Degrees), app.Axis2Degrees);

        var (angle, dec) = Unfold(app);
        return CoordinateTransforms.ToHorizontal(angle / 15, dec, options.LatitudeDegrees);
    }

    /// <summary>The pointing state of application angles.</summary>
    public PierSide SideOfPier(AxisPosition app)
    {
        if (options.Mode == AlignmentMode.AltAz)
            return app.Axis1Degrees >= 0 ? PierSide.East : PierSide.West;

        // A whole turn on is the same place: 355° is 5° short of the equator, not beyond the pole.
        var axis2 = app.Axis2Degrees;
        if (axis2 >= 270) axis2 -= 360;
        else if (axis2 <= -270) axis2 += 360;
        var beforePole = axis2 is < PoleEdge and > -PoleEdge;
        var flipped = options.Mode == AlignmentMode.GermanPolar && South;
        return beforePole != flipped ? PierSide.East : PierSide.West;
    }

    /// <summary>
    /// True when the telescope points through the pole: an equatorial mount whose declination axis is beyond 90°. The
    /// pointing model's flipped orientation. Never true for an altazimuth mount.
    /// </summary>
    public bool IsThroughPole(AxisPosition app) =>
        options.Mode != AlignmentMode.AltAz && Math.Abs(Range180(app.Axis2Degrees)) > PoleEdge;

    /// <summary>True when mount angles lie where the mount may take either solution.</summary>
    public bool IsWithinFlipLimits(AxisPosition mount)
    {
        var x = Math.Abs(mount.Axis1Degrees);
        return options.Mode switch
        {
            AlignmentMode.AltAz => x <= options.AxisLimitXDegrees && x >= 360 - options.AxisLimitXDegrees,
            AlignmentMode.Polar => x >= 180 - options.AxisLimitXDegrees && x <= options.AxisLimitXDegrees,
            _ => IsWithinHourAngleLimits(mount.Axis1Degrees)
        };
    }

    // The limit to name for a mount that IsWithinFlipLimits refuses: the one it was compared with there. For a German
    // mount that is the limit the flipped mount would be past, so more than 90 degrees from the meridian it is the one
    // opposite to the side of the sky. With axis 1 at 90 degrees, the usual home, both are equally far and the side
    // named is arbitrary: the refusal is right all the same, and no setting would allow the flip.
    internal LimitKind FlipLimit(AxisPosition mount) =>
        options.Mode != AlignmentMode.GermanPolar ? LimitKind.Axis1
        : WestOfMeridian(mount.Axis1Degrees) >= 0 ? LimitKind.HourAngleWest
        : LimitKind.HourAngleEast;

    private bool IsWithinHourAngleLimits(double axis1Degrees)
    {
        var west = WestOfMeridian(axis1Degrees);
        return west >= 0
            ? west < options.HourAngleLimitWestDegrees
            : -west < options.HourAngleLimitEastDegrees;
    }

    // Axis 1 of a German mount is on the meridian at 0 and 180 degrees. Its signed distance from the nearer
    // of those is the same for both solutions, and positive towards the west (reversed in the south).
    private double WestOfMeridian(double axis1Degrees)
    {
        var west = Angles.Normalize360(axis1Degrees + 90) % 180 - 90;
        return South ? -west : west;
    }

    // How far axis 1 of a German mount has raised the counterweight past an hour angle limit, negative while short of
    // it. Counted from axis 1 itself: the hour angle pointed at wraps at lower culmination, where the mount does not.
    internal double PastHourAngleLimit(double axis1Degrees)
    {
        // Counterweight down from 0 to 180.
        var x = Angles.Normalize360(axis1Degrees + 90) - 90;
        var (below, above) = South
            ? (options.HourAngleLimitWestDegrees, options.HourAngleLimitEastDegrees)
            : (options.HourAngleLimitEastDegrees, options.HourAngleLimitWestDegrees);
        return Math.Max(-x - below, x - 180 - above);
    }

    /// <summary>
    /// The degrees axis 1 of a German mount may still turn, tracking, before it reaches the limit ahead of it, which
    /// is the western one; negative once past it.
    /// </summary>
    /// <param name="axis1Degrees">Axis 1 as it stands.</param>
    /// <param name="allowance">How far past the limit tracking is allowed.</param>
    public double DegreesAheadToHourAngleLimit(double axis1Degrees, double allowance)
    {
        var x = Angles.Normalize360(axis1Degrees + 90) - 90;
        var end = options.HourAngleLimitWestDegrees + allowance;
        // Tracking turns the axis one way in the north and the other in the south.
        return South ? x + end : 180 + end - x;
    }

    /// <summary>
    /// A German mount that has tracked, counterweight up, to its western hour angle limit or past it, and is still
    /// short of the end of what tracking is allowed there. Never true with the counterweight down.
    /// </summary>
    /// <param name="mount">Mount angles.</param>
    /// <param name="allowanceDegrees">How far past the limit tracking is allowed.</param>
    public bool IsPastWestLimitWithin(AxisPosition mount, double allowanceDegrees) =>
        options.Mode == AlignmentMode.GermanPolar
        && DegreesAheadToHourAngleLimit(mount.Axis1Degrees, 0) <= 0
        && DegreesAheadToHourAngleLimit(mount.Axis1Degrees, allowanceDegrees) > 0;

    // The degrees a German mount's axis 1 is short of each hour angle limit, negative once past it.
    internal (double East, double West) HourAngleHeadroom(double axis1Degrees)
    {
        var x = Angles.Normalize360(axis1Degrees + 90) - 90;
        return South
            ? (180 + options.HourAngleLimitEastDegrees - x, x + options.HourAngleLimitWestDegrees)
            : (x + options.HourAngleLimitEastDegrees, 180 + options.HourAngleLimitWestDegrees - x);
    }

    // The way axis 1 of a German mount turns to go further past an hour angle limit: +1 as its angle grows, -1 as it
    // falls. The western limit is at the top of the axis's travel in the north and at the bottom of it in the south.
    internal int Axis1IntoHourAngleLimit(bool west) => west != South ? 1 : -1;

    /// <summary>True when mount angles are within the travel of a fork mount.</summary>
    public bool IsWithinAxisLimits(AxisPosition mount) =>
        Math.Abs(mount.Axis1Degrees) <= options.AxisLimitXDegrees + LimitTolerance
        && mount.Axis2Degrees >= options.LowerLimitYDegrees
        && mount.Axis2Degrees <= options.UpperLimitYDegrees;

    // The axis of a fork or altazimuth mount that is outside its travel as IsWithinAxisLimits judges it: the one
    // further past, axis 1 if they are equal, and null within it. Always null for a German mount, whose axes have none.
    internal LimitKind? AxisPassed(AxisPosition mount)
    {
        if (options.Mode == AlignmentMode.GermanPolar || IsWithinAxisLimits(mount)) return null;
        var (axis1, axis2) = LimitExcess.PastTravel(options, mount);
        // Axis 1 has a tolerance there: within that, it is not the reason.
        return axis2 > (axis1 > LimitTolerance ? axis1 : 0) ? LimitKind.Axis2 : LimitKind.Axis1;
    }

    // The same of one axis alone, whatever the other has passed.
    internal LimitKind? AxisPassed(AxisPosition mount, Axis axis) => AxisPassed(axis == Axis.Axis1
        ? mount with { Axis2Degrees = options.LowerLimitYDegrees }
        : mount with { Axis1Degrees = 0 });

    // Why a target has no solution within the travel of a fork: the axis that stops the ordinary way to it or, where
    // that way is open, as when a flip is refused, the one that stops the way through the pole. Null for a German mount.
    internal LimitKind? OutOfReach(AxisPosition primary)
    {
        if (options.Mode != AlignmentMode.Polar) return AxisPassed(primary);
        var (normal, throughPole) = ForkSolutions(primary);
        return AxisPassed(normal) ?? AxisPassed(throughPole);
    }

    /// <summary>
    /// The mount angles a slew should go to. Where there is a choice, a German mount keeps its side of the pier,
    /// taking the normal (counterweight down) side from the pole, and the others take the nearer solution. A
    /// forced flip takes the German mount's other side, or the farther solution. Null when a fork mount has no
    /// solution within its limits, or a forced flip has no second solution to go to.
    /// </summary>
    /// <remarks>The mount's setting for the side is not looked at: see <see cref="Decide"/>.</remarks>
    public AxisPosition? SlewTarget(AxisPosition primary, AxisPosition current, bool forceFlip = false) =>
        Decide(primary, current, new GotoSideChoice(GotoSide.KeepCurrent), forceFlip)?.Target;

    /// <summary>
    /// The mount angles a slew should go to, with the reason for the side. Only a German mount has the choice made as
    /// asked; the others take the solution <see cref="SlewTarget"/> tells of, and have none when it is null. A guard in
    /// the choice changes the side where the one chosen has too little tracking ahead and the other has enough, except
    /// for a forced flip.
    /// </summary>
    /// <param name="primary">The target's first solution.</param>
    /// <param name="current">Where the mount stands.</param>
    /// <param name="choice">How the side is to be chosen; by the mount's setting and with no guard if not given.</param>
    /// <param name="forceFlip">Take the other side, where there is one.</param>
    public SideDecision? Decide(
        AxisPosition primary, AxisPosition current, GotoSideChoice choice = default, bool forceFlip = false)
    {
        if (options.Mode == AlignmentMode.GermanPolar) return GermanDecision(primary, current, choice, forceFlip);
        var target = options.Mode == AlignmentMode.Polar
            ? ForkTarget(primary, current, forceFlip)
            : AltAzTarget(primary, current, forceFlip);
        return target is { } mount
            ? new(mount, SideReason.OutsideLimits, mount, null, null, false, false, 0, null, false)
            : null;
    }

    // A German mount's counterweight is down, or level, from axis 1 at 0 to 180.
    internal bool IsCounterweightUp(AxisPosition mount) =>
        options.Mode == AlignmentMode.GermanPolar
        && Angles.Normalize360(mount.Axis1Degrees + 90) - 90 is < 0 or > 180;

    // The German solution on the pier side of one already chosen, whatever the flip limits now say of it. Where the
    // sides cannot tell the solutions apart, and for other mounts, the choice is a slew's.
    internal AxisPosition? SameSide(AxisPosition primary, AxisPosition chosen, AxisPosition current)
    {
        if (options.Mode != AlignmentMode.GermanPolar) return SlewTarget(primary, current);
        var other = Alternate(primary);
        var side = SideOfPier(MountToApp(primary));
        if (side == SideOfPier(MountToApp(other))) return SlewTarget(primary, current);
        return SideOfPier(MountToApp(chosen)) == side ? primary : other;
    }

    /// <summary>The pier side a slew to this target would end on, were the mount to keep its side.</summary>
    /// <remarks>
    /// The mount's setting for the side is not looked at, and <see cref="PointingLayer"/> does not use this: it asks
    /// <see cref="DestinationDecision"/>.
    /// </remarks>
    public PierSide DestinationSideOfPier(double hourAngleHours, double declinationDegrees, AxisPosition current)
    {
        if (options.Mode == AlignmentMode.AltAz) return PierSide.Unknown;
        var decision = DestinationDecision(
            hourAngleHours, declinationDegrees, current, new GotoSideChoice(GotoSide.KeepCurrent));
        return decision is null ? PierSide.Unknown : SideOfPier(MountToApp(decision.Target));
    }

    /// <summary>Where a slew to this target would end and why; null when it cannot be reached.</summary>
    public SideDecision? DestinationDecision(
        double hourAngleHours, double declinationDegrees, AxisPosition current, GotoSideChoice choice) =>
        Decide(PrimaryFromHourAngle(hourAngleHours, declinationDegrees), current, choice);

    // A choice exists only when both solutions are inside the flip limits. The primary is the normal side.
    private SideDecision GermanDecision(
        AxisPosition primary, AxisPosition current, GotoSideChoice choice, bool forceFlip)
    {
        var allowance = choice.Guard?.AllowanceDegrees ?? 0;
        var currentApp = MountToApp(current);
        // On the sky: by axis 1 a long move in declination would be small, and a short one near the pole long.
        var skyMove = SpiralSearch.Separation(ToEquatorial(currentApp, 0), ToEquatorial(MountToApp(primary), 0));
        var smallMove = skyMove < options.KeepSideMaxMoveDegrees;
        var only = new SideDecision(primary, SideReason.OutsideLimits, primary, null, skyMove, smallMove, false,
            DegreesAheadToHourAngleLimit(primary.Axis1Degrees, allowance), null, false);

        if (!IsWithinFlipLimits(primary)) return only;
        var other = Alternate(primary);
        if (!IsWithinFlipLimits(other)) return only;

        var otherSide = SideOfPier(MountToApp(other));
        // A target at the pole has no other side.
        if (otherSide == SideOfPier(MountToApp(primary))) return only with { Reason = SideReason.TargetAtPole };

        var otherIsPresentSide = otherSide == SideOfPier(currentApp);
        var atPole = StandsAtPole(current);
        // The order matters: a flip that is asked for comes first, and Shortest move passes over the rule for the pole.
        var (useOther, reason) = (choice.Rule ?? options.GotoSideNearMeridian) switch
        {
            _ when forceFlip => (!otherIsPresentSide, SideReason.ForcedFlip),
            GotoSide.Shortest => (IsNearerOnAxis1(other, primary, current), SideReason.Shortest),
            _ when atPole => (false, SideReason.AtPole),
            GotoSide.KeepCurrent => (otherIsPresentSide, SideReason.KeepCurrent),
            GotoSide.NormalKeepSmall when otherIsPresentSide && smallMove => (true, SideReason.SmallMove),
            _ => (false, SideReason.Normal)
        };
        var aheadOther = DegreesAheadToHourAngleLimit(other.Axis1Degrees, allowance);
        // A flip that is asked for is made whatever lies ahead. Where neither side has enough, the one chosen stands.
        var (aheadChosen, aheadRival) = useOther
            ? (aheadOther, only.AheadNormalDegrees)
            : (only.AheadNormalDegrees, aheadOther);
        var guarded = !forceFlip && choice.Guard is { DegreesWanted: var wanted }
                                 && aheadChosen < wanted && aheadRival >= wanted;
        if (guarded) (useOther, reason) = (!useOther, SideReason.Guard);
        return only with
        {
            Target = useOther ? other : primary,
            Reason = reason,
            OtherSide = other,
            PoleRule = reason == SideReason.AtPole,
            AheadOtherDegrees = aheadOther,
            Guarded = guarded
        };
    }

    // At home or the pole. Inside the flip limits the mount has slewed to a target near the pole, so has a side.
    private bool StandsAtPole(AxisPosition mount) => IsNearPole(MountToApp(mount)) && !IsWithinFlipLimits(mount);

    /// <summary>
    /// A German mount going from one place to the other changes its side of the pier. At home or the pole it has none to
    /// change, and a target at the pole has the same from both.
    /// </summary>
    internal bool TurnsOver(AxisPosition from, AxisPosition to)
    {
        if (options.Mode != AlignmentMode.GermanPolar || StandsAtPole(from)) return false;
        var side = SideOfPier(MountToApp(to));
        return side != SideOfPier(MountToApp(Alternate(to))) && side != SideOfPier(MountToApp(from));
    }

    // The axis turns through the angles between, so they are compared as they stand, not round the circle.
    private static bool IsNearerOnAxis1(AxisPosition a, AxisPosition b, AxisPosition current) =>
        Math.Abs(a.Axis1Degrees - current.Axis1Degrees) < Math.Abs(b.Axis1Degrees - current.Axis1Degrees);

    private static bool IsNearPole(AxisPosition app) =>
        Math.Abs(Math.Abs(app.Axis2Degrees) - 90) < PoleTolerance;

    // A choice exists only inside the flip limits, and axis 1 decides.
    private AxisPosition AltAzTarget(AxisPosition primary, AxisPosition current, bool forceFlip)
    {
        if (!IsWithinFlipLimits(primary)) return primary;
        var other = Alternate(primary);

        var otherIsNearer = Math.Abs(other.Axis1Degrees - current.Axis1Degrees)
                            < Math.Abs(primary.Axis1Degrees - current.Axis1Degrees);
        return otherIsNearer != forceFlip ? other : primary;
    }

    // The two ways a fork reaches a target, whether or not they are within its travel.
    private (AxisPosition Normal, AxisPosition ThroughPole) ForkSolutions(AxisPosition primary)
    {
        var app = MountToApp(primary);
        var second = AppToMount(Alternate(app));
        second = second with { Axis1Degrees = Range180(second.Axis1Degrees) };
        var primaryThroughPole = Math.Abs(Range180(app.Axis2Degrees)) > PoleEdge;
        return primaryThroughPole ? (second, primary) : (primary, second);
    }

    private AxisPosition? ForkTarget(AxisPosition primary, AxisPosition current, bool forceFlip)
    {
        var (normal, throughPole) = ForkSolutions(primary);
        AxisPosition? a = IsWithinAxisLimits(normal) ? normal : null;
        AxisPosition? b = IsWithinAxisLimits(throughPole) ? throughPole : null;
        if (a is null || b is null)
            return forceFlip ? null : a ?? b; // with one solution there is nothing to flip to

        double Distance(AxisPosition p) => Math.Max(
            Math.Abs(p.Axis1Degrees - current.Axis1Degrees), Math.Abs(p.Axis2Degrees - current.Axis2Degrees));
        var nearest = Distance(a.Value) <= Distance(b.Value) ? a : b;
        return forceFlip ? (nearest == a ? b : a) : nearest;
    }

    /// <summary>Application angles of an equatorial mount as an hour angle in degrees and a declination.</summary>
    private (double HourAngleDegrees, double DeclinationDegrees) Unfold(AxisPosition app)
    {
        var (x, y) = (app.Axis1Degrees, app.Axis2Degrees);
        // Bring axis 2 into [-90, 270) so that the through-pole test below is complete.
        y = Range270(y);
        if (y > 90)
        {
            x += 180;
            y = 180 - y;
        }
        return (Angles.Normalize360(x), South ? -y : y);
    }

    private static double Range180(double degrees)
    {
        var wrapped = Angles.Normalize360(degrees);
        return wrapped > 180 ? wrapped - 360 : wrapped;
    }

    private static double Range270(double degrees) => Angles.Normalize360(degrees + 90) - 90;
}
