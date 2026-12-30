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

/// <summary>How far, in degrees, a position is past each limit; zero within it.</summary>
/// <param name="HourAngle">Past the hour angle limit of a German mount.</param>
/// <param name="Horizon">Past the horizon limit.</param>
/// <param name="Axis1">Axis 1 of a fork or altazimuth mount past its own travel, whatever the other has done.</param>
/// <param name="Axis2">Axis 2 of one, likewise.</param>
/// <param name="HourAngleKind">Which hour angle limit <paramref name="HourAngle"/> is of: the nearer.</param>
internal readonly record struct LimitExcess(
    double HourAngle, double Horizon, double Axis1, double Axis2, LimitKind HourAngleKind)
{
    // Rounding in the conversions must not count as passing a limit.
    private const double Tolerance = 1.0 / 3600;

    /// <summary>
    /// The axis of a fork or altazimuth mount that is past its travel: the one further past, axis 1 if they are equal,
    /// and null if neither is.
    /// </summary>
    public LimitKind? AxisKind => Axis2 > Axis1 ? LimitKind.Axis2 : Axis1 > 0 ? LimitKind.Axis1 : null;

    /// <summary>The limit that is further passed now than before, or null. Each axis is held to its own.</summary>
    public LimitKind? WorseThan(LimitExcess before) =>
        HourAngle > before.HourAngle ? HourAngleKind
        : Horizon > before.Horizon ? LimitKind.Horizon
        : GrownSince(before).AxisKind;

    /// <summary>The limit passed already that is passed further after, or null. One not yet passed does not count.</summary>
    public LimitKind? PassedFurther(LimitExcess after) =>
        HourAngle > 0 && after.HourAngle > HourAngle ? HourAngleKind
        : Horizon > 0 && after.Horizon > Horizon ? LimitKind.Horizon
        : Axis1 > 0 && after.Axis1 > Axis1 ? LimitKind.Axis1
        : Axis2 > 0 && after.Axis2 > Axis2 ? LimitKind.Axis2
        : null;

    // Only what has grown since before; the rest counts as nothing.
    public LimitExcess GrownSince(LimitExcess before) => this with
    {
        HourAngle = HourAngle > before.HourAngle ? HourAngle : 0,
        Horizon = Horizon > before.Horizon ? Horizon : 0,
        Axis1 = Axis1 > before.Axis1 ? Axis1 : 0,
        Axis2 = Axis2 > before.Axis2 ? Axis2 : 0
    };

    /// <summary>Measures a position against the limits.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="mount">Mount angles.</param>
    /// <param name="minimumAltitudeDegrees">Horizon limit, if any.</param>
    /// <param name="tracking">
    /// Tracking, not moving by command: a German mount then ignores the horizon on the west side of the pier,
    /// where the sky it follows is rising (as GSServer).
    /// </param>
    public static LimitExcess Measure(
        AxisGeometry geometry, AxisPosition mount, double? minimumAltitudeDegrees, bool tracking)
    {
        var (hourAngle, horizon, axis) = Past(geometry, mount, minimumAltitudeDegrees, tracking);
        // The axes of a German mount have no travel of their own.
        var (axis1, axis2) = axis is null ? (0.0, 0.0) : PastTravel(geometry.Options, mount);
        static double Beyond(double? value) => value > Tolerance ? value.Value : 0;
        var (east, west) = geometry.HourAngleHeadroom(mount.Axis1Degrees);
        return new(Beyond(hourAngle), Beyond(horizon), Beyond(axis1), Beyond(axis2),
            west < east ? LimitKind.HourAngleWest : LimitKind.HourAngleEast);
    }

    /// <summary>
    /// The fewest degrees left to any limit that applies, zero or less once it is reached; null if none applies.
    /// The arguments are those of <see cref="Measure"/>.
    /// </summary>
    public static double? Margin(
        AxisGeometry geometry, AxisPosition mount, double? minimumAltitudeDegrees, bool tracking, double allowance = 0)
    {
        var (hourAngle, horizon, axis) = Past(geometry, mount, minimumAltitudeDegrees, tracking);
        return new[] { allowance - hourAngle, -horizon, -axis }.Min();
    }

    /// <summary>
    /// Which limits are reached, as <see cref="Margin"/> counts them: the meridian's (the hour angle limit with its
    /// allowance used up, or an axis limit) and the horizon's. The two have their own choice of what is done there.
    /// </summary>
    public static (bool Meridian, bool Horizon) Reached(
        AxisGeometry geometry, AxisPosition mount, double? minimumAltitudeDegrees, bool tracking, double allowance = 0)
    {
        var (hourAngle, horizon, axis) = Past(geometry, mount, minimumAltitudeDegrees, tracking);
        // A limit that does not apply is null, and is not reached.
        return (hourAngle >= allowance || axis >= 0, horizon >= 0);
    }

    /// <summary>
    /// The limit nearest a mount, of those that apply, and how far off it is; null if none applies. The arguments are
    /// those of <see cref="Measure"/>.
    /// </summary>
    /// <param name="geometry">The mount's shape and limits.</param>
    /// <param name="mount">Where its axes stand.</param>
    /// <param name="minimumAltitudeDegrees">The horizon limit, or null for none.</param>
    /// <param name="tracking">The mount is tracking.</param>
    /// <param name="allowance">How far past an hour angle limit a tracking mount may go before anything is done.</param>
    public static (LimitKind Kind, double Degrees)? Nearest(
        AxisGeometry geometry, AxisPosition mount, double? minimumAltitudeDegrees, bool tracking, double allowance)
    {
        var (hourAngle, horizon, _) = Past(geometry, mount, minimumAltitudeDegrees, tracking);
        var options = geometry.Options;
        var limits = new List<(LimitKind Kind, double Degrees)>();
        if (horizon is { } below) limits.Add((LimitKind.Horizon, -below));
        if (hourAngle is not null)
        {
            var (east, west) = geometry.HourAngleHeadroom(mount.Axis1Degrees);
            limits.Add((LimitKind.HourAngleEast, east + allowance));
            limits.Add((LimitKind.HourAngleWest, west + allowance));
        }
        else
        {
            limits.Add((LimitKind.Axis1, options.AxisLimitXDegrees - Math.Abs(mount.Axis1Degrees)));
            limits.Add((LimitKind.Axis2, Math.Min(mount.Axis2Degrees - options.LowerLimitYDegrees,
                options.UpperLimitYDegrees - mount.Axis2Degrees)));
        }

        return limits.Count == 0 ? null : limits.MinBy(l => l.Degrees);
    }

    /// <summary>
    /// How far, in degrees, a position is past the setting of one limit; negative while short of it.
    /// </summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="at">Mount angles.</param>
    /// <param name="kind">A limit that the mount has.</param>
    /// <param name="minimumAltitudeDegrees">The horizon limit; asked for only if that is the limit.</param>
    public static double PastBy(
        AxisGeometry geometry, AxisPosition at, LimitKind kind, double? minimumAltitudeDegrees) => kind switch
    {
        LimitKind.Horizon => minimumAltitudeDegrees!.Value
                             - geometry.ToHorizontal(geometry.MountToApp(at)).AltitudeDegrees,
        LimitKind.HourAngleEast => -geometry.HourAngleHeadroom(at.Axis1Degrees).East,
        LimitKind.HourAngleWest => -geometry.HourAngleHeadroom(at.Axis1Degrees).West,
        LimitKind.Axis1 => PastTravel(geometry.Options, at).Axis1,
        LimitKind.Axis2 => PastTravel(geometry.Options, at).Axis2,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown limit")
    };

    // How far past each limit, negative while short of it, or null where the limit does not apply.
    private static (double? HourAngle, double? Horizon, double? Axis) Past(
        AxisGeometry geometry, AxisPosition mount, double? minimumAltitudeDegrees, bool tracking)
    {
        var options = geometry.Options;
        var app = geometry.MountToApp(mount);
        var german = options.Mode == AlignmentMode.GermanPolar;
        double? hourAngle = null, horizon = null, axis = null;

        if (german)
        {
            hourAngle = geometry.PastHourAngleLimit(mount.Axis1Degrees);
        }
        else
        {
            var (axis1, axis2) = PastTravel(options, mount);
            axis = Math.Max(axis1, axis2);
        }

        if (minimumAltitudeDegrees is { } minimum
            && !(tracking && german && geometry.SideOfPier(app) == PierSide.West))
            horizon = minimum - geometry.ToHorizontal(app).AltitudeDegrees;

        return (hourAngle, horizon, axis);
    }

    // How far each axis of a fork or altazimuth mount is past its travel, negative while within it.
    internal static (double Axis1, double Axis2) PastTravel(GeometryOptions options, AxisPosition mount) =>
        (Math.Abs(mount.Axis1Degrees) - options.AxisLimitXDegrees,
            Math.Max(options.LowerLimitYDegrees - mount.Axis2Degrees,
                mount.Axis2Degrees - options.UpperLimitYDegrees));
}
