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

/// <summary>A mount reading against a target in the pointing model's mechanical coordinates (spec section 2).</summary>
/// <param name="App">The reading as application angles.</param>
/// <param name="PierSide">The pier side at the reading.</param>
/// <param name="Flipped">The reading is the telescope through the pole. Never for an altazimuth mount.</param>
/// <param name="TargetHourAngle">Mechanical hour angle hₘ of the target (radians, west positive): the hour angle, plus π when flipped.</param>
/// <param name="TargetDeclination">Mechanical declination δₘ of the target (radians): the declination, or π less it when flipped.</param>
/// <param name="DeltaHourAngle">Δh = hₘ(reading) − hₘ(target), wrapped to ±π (radians).</param>
/// <param name="DeltaDeclination">Δδ = δₘ(reading) − δₘ(target) (radians).</param>
public readonly record struct MechanicalError(
    AxisPosition App, PierSide PierSide, bool Flipped, double TargetHourAngle, double TargetDeclination,
    double DeltaHourAngle, double DeltaDeclination)
{
    private const double Radians = Math.PI / 180;

    /// <summary>Compares where mount angles point with a topocentric target.</summary>
    /// <param name="geometry">Axis geometry.</param>
    /// <param name="mount">The reading, as mount angles.</param>
    /// <param name="target">The target.</param>
    /// <param name="localSiderealHours">Local apparent sidereal time of the reading and the target.</param>
    public static MechanicalError Measure(
        AxisGeometry geometry, AxisPosition mount, EquatorialCoordinates target, double localSiderealHours)
    {
        var app = geometry.MountToApp(mount);
        var flipped = geometry.IsThroughPole(app);
        var reading = geometry.ToEquatorial(app, localSiderealHours);
        var targetHour = SiderealTime.HourAngleHours(localSiderealHours, target.RightAscensionHours) * 15 * Radians;
        var readingHour = SiderealTime.HourAngleHours(localSiderealHours, reading.RightAscensionHours) * 15 * Radians;
        var targetDec = target.DeclinationDegrees * Radians;
        var readingDec = reading.DeclinationDegrees * Radians;
        var deltaHour = Math.Atan2(Math.Sin(readingHour - targetHour), Math.Cos(readingHour - targetHour));
        return new MechanicalError(
            app, geometry.SideOfPier(app), flipped,
            flipped ? Math.Atan2(Math.Sin(targetHour + Math.PI), Math.Cos(targetHour + Math.PI)) : targetHour,
            flipped ? Math.PI - targetDec : targetDec,
            deltaHour, flipped ? targetDec - readingDec : readingDec - targetDec);
    }
}
