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

/// <summary>Home and park positions in mount angles, with GSServer's defaults and at-home test.</summary>
public static class DefaultPositions
{
    // GSServer: the squared distance from home is below this (about 0.119 degrees).
    private const double HomeRadiusSquared = 0.01414;

    /// <summary>The home position a new mount has.</summary>
    public static AxisPosition Home(AxisGeometry geometry) => Default(geometry, forkAltitude: 5);

    /// <summary>The park position a new mount has.</summary>
    public static AxisPosition Park(AxisGeometry geometry) => Default(geometry, forkAltitude: 0);

    /// <summary>True when mount angles are at the home position.</summary>
    public static bool IsAtHome(AxisGeometry geometry, AxisPosition mount, AxisPosition home)
    {
        var at = geometry.MountToApp(mount);
        var target = geometry.MountToApp(home);
        static double Apart(double a, double b) => Math.Abs(Angles.Normalize360(a - b + 180) - 180);
        var x = Apart(at.Axis1Degrees, target.Axis1Degrees);
        var y = Apart(at.Axis2Degrees, target.Axis2Degrees);
        return x * x + y * y < HomeRadiusSquared;
    }

    private static AxisPosition Default(AxisGeometry geometry, double forkAltitude) => geometry.Options.Mode switch
    {
        AlignmentMode.GermanPolar => new(90, 90),
        // A fork is set by where it looks: towards the equator, which is on the meridian. The hour angle is given as
        // nought and not worked out: the sine of 180 degrees is not quite nought, so it came out a hair east of the
        // meridian, and near the equator that was enough to give the position reached through the pole.
        AlignmentMode.Polar => geometry.PrimaryFromHourAngle(0, CoordinateTransforms.ToHourAngle(
            new(geometry.Options.LatitudeDegrees < 0 ? 0 : 180, forkAltitude), geometry.Options.LatitudeDegrees)
            .DeclinationDegrees),
        _ => new(0, 0)
    };
}
