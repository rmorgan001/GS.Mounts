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

public sealed class MoveDetectorTests
{
    private const double Arcsec = Math.PI / 180 / 3600;
    private const double Deg = Math.PI / 180;

    [Fact]
    public void Two_errors_in_the_same_mechanical_direction_are_one_move()
    {
        MoveDetector.SameDirection([300, 200], 30 * Deg, [350, 150], 40 * Deg).ShouldBeTrue();
    }

    [Fact]
    public void Errors_more_than_forty_five_degrees_apart_are_two_bad_syncs_not_a_move()
    {
        MoveDetector.SameDirection([300, 0], 30 * Deg, [0, 300], 30 * Deg).ShouldBeFalse();
        MoveDetector.SameDirection([300, 0], 30 * Deg, [-300, 0], 30 * Deg).ShouldBeFalse();
    }

    [Fact]
    public void A_clutch_slip_seen_from_both_pier_sides_is_one_direction_though_the_sky_errors_are_opposite()
    {
        // The same mechanical error: on the sky eₓ = Δh cos δₘ changes sign when the telescope is through the pole (δₘ over 90°).
        MoveDetector.SameDirection([300, 100], 30 * Deg, [-300, 100], 150 * Deg).ShouldBeTrue();
        MoveDetector.SameDirection([300, 100], 30 * Deg, [300, 100], 150 * Deg).ShouldBeFalse();
    }

    [Fact]
    public void A_zero_error_has_no_direction()
    {
        MoveDetector.SameDirection([0, 0], 0, [100, 100], 0).ShouldBeFalse();
    }

    private static PointingMeasurement Sync(double hours, double dec, double ihArcsec, double idArcsec) =>
        new(hours * Math.PI / 12, dec * Deg, ihArcsec * Arcsec, idArcsec * Arcsec, 10);

    [Fact]
    public void A_frame_whose_syncs_share_one_index_error_holds_together()
    {
        List<PointingMeasurement> data = [Sync(-1, 20, 100, -80), Sync(1, 40, 100, -80), Sync(2, 30, 100, -80), Sync(-2, 25, 100, -80)];

        MoveDetector.Consistent(data).ShouldBeTrue();
    }

    [Fact]
    public void A_step_of_seven_arcminutes_between_two_groups_fails_it()
    {
        // Four from before and two after the mount was moved: the fit sits two thirds of the way, so the two stand well over 180″ off.
        List<PointingMeasurement> data =
        [
            Sync(-1, 20, 100, -80), Sync(1, 40, 100, -80), Sync(0, 30, 100, -80), Sync(-3, 35, 100, -80),
            Sync(2, 30, 500, -80), Sync(-2, 25, 500, -80),
        ];

        MoveDetector.Consistent(data).ShouldBeFalse();
    }

    [Fact]
    public void A_step_in_declination_fails_it_and_an_empty_frame_passes()
    {
        List<PointingMeasurement> data = [Sync(-1, 20, 0, 0), Sync(1, 40, 0, 0), Sync(2, 30, 0, 600), Sync(-2, 25, 0, 600)];

        MoveDetector.Consistent(data).ShouldBeFalse();
        MoveDetector.Consistent([]).ShouldBeTrue();
    }
}
