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

/// <summary>How far, in degrees, a position is past each limit; zero within it.</summary>
internal readonly record struct LimitExcess(double HourAngle, double Horizon, double Axis)
{
    // Rounding in the conversions must not count as passing a limit.
    private const double Tolerance = 1.0 / 3600;

    /// <summary>The limit passed, for a fault message, or null.</summary>
    public string? Passed => HourAngle > 0 ? "hour angle" : Horizon > 0 ? "horizon" : Axis > 0 ? "axis" : null;

    /// <summary>The limit that is further passed now than before, or null.</summary>
    public string? WorseThan(LimitExcess before) =>
        HourAngle > before.HourAngle ? "hour angle"
        : Horizon > before.Horizon ? "horizon"
        : Axis > before.Axis ? "axis"
        : null;

    // Only what has grown since before; the rest counts as nothing.
    public LimitExcess GrownSince(LimitExcess before) => new(
        HourAngle > before.HourAngle ? HourAngle : 0, Horizon > before.Horizon ? Horizon : 0,
        Axis > before.Axis ? Axis : 0);

    /// <summary>Measures a position against the limits.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="mount">Mount angles.</param>
    /// <param name="localSiderealHours">Local sidereal time.</param>
    /// <param name="minimumAltitudeDegrees">Horizon limit, if any.</param>
    /// <param name="tracking">
    /// Tracking, not moving by command: a German mount then ignores the horizon on the west side of the pier,
    /// where the sky it follows is rising (as GSServer).
    /// </param>
    public static LimitExcess Measure(
        AxisGeometry geometry, AxisPosition mount, double localSiderealHours, double? minimumAltitudeDegrees,
        bool tracking)
    {
        var (hourAngle, horizon, axis) =
            Past(geometry, mount, localSiderealHours, minimumAltitudeDegrees, tracking);
        static double Beyond(double? value) => value > Tolerance ? value.Value : 0;
        return new(Beyond(hourAngle), Beyond(horizon), Beyond(axis));
    }

    /// <summary>
    /// The fewest degrees left to any limit that applies, zero or less once it is reached; null if none applies.
    /// The arguments are those of <see cref="Measure"/>.
    /// </summary>
    public static double? Margin(
        AxisGeometry geometry, AxisPosition mount, double localSiderealHours, double? minimumAltitudeDegrees,
        bool tracking)
    {
        var (hourAngle, horizon, axis) =
            Past(geometry, mount, localSiderealHours, minimumAltitudeDegrees, tracking);
        return new[] { -hourAngle, -horizon, -axis }.Min();
    }

    // How far past each limit, negative while short of it, or null where the limit does not apply.
    private static (double? HourAngle, double? Horizon, double? Axis) Past(
        AxisGeometry geometry, AxisPosition mount, double localSiderealHours, double? minimumAltitudeDegrees,
        bool tracking)
    {
        var options = geometry.Options;
        var app = geometry.MountToApp(mount);
        var german = options.Mode == AlignmentMode.GermanPolar;
        double? hourAngle = null, horizon = null, axis = null;

        if (german)
        {
            var pointing = geometry.ToEquatorial(app, localSiderealHours);
            var west = SiderealTime.HourAngleHours(localSiderealHours, pointing.RightAscensionHours) * 15;
            hourAngle = geometry.SideOfPier(app) == PierSide.West
                ? west - options.HourAngleLimitWestDegrees
                : -west - options.HourAngleLimitEastDegrees;
        }
        else
        {
            axis = Math.Max(
                Math.Abs(mount.Axis1Degrees) - options.AxisLimitXDegrees,
                Math.Max(options.LowerLimitYDegrees - mount.Axis2Degrees,
                    mount.Axis2Degrees - options.UpperLimitYDegrees));
        }

        if (minimumAltitudeDegrees is { } minimum
            && !(tracking && german && geometry.SideOfPier(app) == PierSide.West))
            horizon = minimum - geometry.ToHorizontal(app).AltitudeDegrees;

        return (hourAngle, horizon, axis);
    }
}
