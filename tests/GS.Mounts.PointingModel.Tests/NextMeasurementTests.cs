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
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class NextMeasurementTests
{
    private static readonly MeasurementTrustSettings Settings = new();

    private static SyncPlace At(double hours, double dec) => new(hours, dec);

    [Fact]
    public void With_no_syncs_there_is_no_suggestion()
    {
        NextMeasurement.Suggest([], Settings).ShouldBeNull();
    }

    [Fact]
    public void Too_little_hour_angle_suggests_going_further_round_on_the_side_with_more_room()
    {
        var west = NextMeasurement.Suggest([At(-4, 10), At(-3.5, 15), At(-3, 5)], Settings)!;
        var east = NextMeasurement.Suggest([At(3, 10), At(3.5, 15), At(4, 5)], Settings)!;

        west.Reason.ShouldBe(NextReason.Span);
        west.HourAngleHours.ShouldBeGreaterThan(-3, "more room lies towards the west");
        east.Reason.ShouldBe(NextReason.Span);
        east.HourAngleHours.ShouldBeLessThan(3);
        Math.Abs(west.HourAngleHours).ShouldBeLessThanOrEqualTo(NextMeasurement.MaxHourAngle);
    }

    [Fact]
    public void With_the_hour_angle_covered_but_nothing_near_the_equator_it_asks_for_the_equator_band()
    {
        var next = NextMeasurement.Suggest([At(-3, 50), At(0, 55), At(3, 60)], Settings)!;

        next.Reason.ShouldBe(NextReason.Equator);
        next.DeclinationDegrees.ShouldBe(Settings.EquatorBand / 2);
    }

    [Fact]
    public void A_southern_set_of_syncs_gets_a_southern_equator_band()
    {
        NextMeasurement.Suggest([At(-3, -50), At(0, -55), At(3, -60)], Settings)!.DeclinationDegrees.ShouldBe(-Settings.EquatorBand / 2);
    }

    [Fact]
    public void With_an_equator_sync_but_too_little_declination_it_suggests_going_further_in_declination()
    {
        var next = NextMeasurement.Suggest([At(-3, 5), At(0, 10), At(3, 8)], Settings)!;

        next.Reason.ShouldBe(NextReason.Declination);
        (next.DeclinationDegrees >= 10 + 9 || next.DeclinationDegrees <= 5 - 9).ShouldBeTrue("at least ten degrees beyond what is covered");
    }

    [Fact]
    public void Once_the_spread_is_enough_it_suggests_the_biggest_gap()
    {
        var used = new[] { At(-4, 5), At(-4, 45), At(4, 5), At(4, 45), At(-4, 25), At(4, 25), At(0, 5), At(0, 45) };

        var next = NextMeasurement.Suggest(used, Settings)!;

        next.Reason.ShouldBe(NextReason.Gap);
        used.Min(p => Math.Abs(p.HourAngleHours - next.HourAngleHours) / 2 + Math.Abs(p.DeclinationDegrees - next.DeclinationDegrees) / 20).ShouldBeGreaterThan(0.5);
    }

    [Fact]
    public void The_suggestion_never_lands_on_an_existing_sync()
    {
        var used = new[] { At(-4, 5), At(-2, 25), At(0, 5), At(2, 25), At(4, 5), At(0, 45) };

        var next = NextMeasurement.Suggest(used, Settings)!;

        used.ShouldNotContain(p => p.HourAngleHours == next.HourAngleHours && p.DeclinationDegrees == next.DeclinationDegrees);
    }
}
