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

    internal AxisPosition? At(DateTime utc, AxisPosition current, bool first) =>
        first ? _first(utc, current) : _later(utc, current);

    /// <summary>A goal computed from the time and present position; null means it cannot be reached.</summary>
    public static SlewGoal FromFunction(Func<DateTime, AxisPosition, AxisPosition?> target) => new(target, target);

    /// <summary>Fixed mount angles, as for park and home.</summary>
    public static SlewGoal Axes(AxisPosition mount) => FromFunction((_, _) => mount);

    /// <summary>A fixed altitude and azimuth.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="target">Where to point.</param>
    /// <param name="forceFlip">Flip, where there are two solutions. See <see cref="AxisGeometry.SlewTarget"/>.</param>
    public static SlewGoal Horizontal(AxisGeometry geometry, HorizontalCoordinates target, bool forceFlip)
    {
        // A German mount's side is chosen once, as for an equatorial goal. A correction that chose again could undo a
        // flip ending near the pole, where a small error in landing puts the mount on the other side. The others choose
        // again from where they are.
        AxisPosition? chosen = null;
        return new SlewGoal(
            (_, current) => chosen = geometry.SlewTarget(geometry.PrimaryFromHorizontal(target), current, forceFlip),
            (_, current) =>
            {
                var primary = geometry.PrimaryFromHorizontal(target);
                return chosen is { } side
                    ? geometry.SameSide(primary, side, current)
                    : geometry.SlewTarget(primary, current);
            });
    }

    /// <summary>A position on the sky, which moves across the mount as time passes.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="target">Topocentric coordinates.</param>
    /// <param name="localSiderealHours">Local sidereal time of an instant.</param>
    /// <param name="minimumAltitudeDegrees">Horizon limit, if any.</param>
    /// <param name="forceFlip">Flip, where there are two solutions. See <see cref="AxisGeometry.SlewTarget"/>.</param>
    public static SlewGoal Equatorial(
        AxisGeometry geometry, EquatorialCoordinates target, Func<DateTime, double> localSiderealHours,
        double? minimumAltitudeDegrees, bool forceFlip)
    {
        AxisPosition? Solve(DateTime utc, AxisPosition current, bool flip)
        {
            var hourAngle = SiderealTime.HourAngleHours(localSiderealHours(utc), target.RightAscensionHours);
            if (minimumAltitudeDegrees is { } minimum)
            {
                var horizontal = CoordinateTransforms.ToHorizontal(
                    hourAngle, target.DeclinationDegrees, geometry.Options.LatitudeDegrees);
                if (Limits.IsBelowHorizonLimit(horizontal, minimum)) return null;
            }
            return geometry.SlewTarget(
                geometry.PrimaryFromHourAngle(hourAngle, target.DeclinationDegrees), current, flip);
        }

        // The side of pier is chosen once. A correction that chose again could turn into a meridian flip when the target
        // drifts past a flip limit; the tracking limit deals with that drift. A correction is never refused for the
        // horizon: the target was accepted when the slew began.
        AxisPosition? chosen = null;
        return new SlewGoal(
            (utc, current) => chosen = Solve(utc, current, forceFlip),
            (utc, current) =>
            {
                var hourAngle = SiderealTime.HourAngleHours(localSiderealHours(utc), target.RightAscensionHours);
                var primary = geometry.PrimaryFromHourAngle(hourAngle, target.DeclinationDegrees);
                return chosen is { } side
                    ? geometry.SameSide(primary, side, current)
                    : geometry.SlewTarget(primary, current);
            });
    }
}
