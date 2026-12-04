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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>
/// A Sky-Watcher German mount's declination axis counts the other way from the simulator's north of the equator
/// (GSServer Axes.cs).
/// </summary>
public sealed class MirroredDeclinationTests
{
    private static AxisGeometry Geometry(
        double latitude = 28, AlignmentMode mode = AlignmentMode.GermanPolar) => new(
        new GeometryOptions(mode, latitude) { NorthernDeclinationMirrored = true });

    [Theory]
    [InlineData(90, 90, 90, 90)]
    [InlineData(90, 114, 90, 66)]
    [InlineData(30, 45, 30, 135)]
    public void North_of_the_equator_application_and_mount_declination_angles_are_mirrored(
        double x, double y, double appX, double appY)
    {
        var geometry = Geometry();

        geometry.MountToApp(new(x, y)).ShouldBe(new AxisPosition(appX, appY));
        geometry.AppToMount(new(appX, appY)).ShouldBe(new AxisPosition(x, y));
    }

    [Theory]
    [InlineData(-33, AlignmentMode.GermanPolar)]
    [InlineData(28, AlignmentMode.Polar)]
    [InlineData(28, AlignmentMode.AltAz)]
    public void Other_arrangements_are_as_the_simulator_s(double latitude, AlignmentMode mode)
    {
        var plain = new AxisGeometry(new GeometryOptions(mode, latitude));
        var at = new AxisPosition(30, 45);

        Geometry(latitude, mode).MountToApp(at).ShouldBe(plain.MountToApp(at));
        Geometry(latitude, mode).AppToMount(at).ShouldBe(plain.AppToMount(at));
    }

    [Theory]
    [InlineData(90, 66)]     // before the pole as the application counts it past, and the other way about
    [InlineData(90, 114)]
    [InlineData(30, 20)]
    public void A_declination_rate_northwards_raises_the_declination(double x, double y)
    {
        var geometry = Geometry();
        var at = new AxisPosition(x, y);

        var rates = Tracking.EquatorialRates(geometry, at, new(true, TrackingRate.Sidereal, DecRateOffset: 3600));

        var later = at with { Axis2Degrees = at.Axis2Degrees + rates.Axis2DegreesPerSecond * 0.5 };
        double Declination(AxisPosition p) => geometry.ToEquatorial(geometry.MountToApp(p), 5).DeclinationDegrees;
        (Declination(later) - Declination(at)).ShouldBe(0.5, 1e-9);
    }
}
