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
using Shouldly;

namespace GS.Mounts.Core.Tests;

public sealed class DriftRefractionTests
{
    private const double Hour = Math.PI / 12;

    [Fact]
    public void A_star_south_of_the_zenith_is_lifted_north_so_its_declination_rises()
    {
        // At latitude 45 on the meridian at declination 0 the star is at altitude 45, where refraction is about a minute of arc.
        var shift = DriftRefraction.DeclinationShiftArcseconds(45, 0, 0);

        shift.ShouldBeInRange(50, 70);
    }

    [Fact]
    public void A_star_north_of_the_zenith_is_lifted_south()
    {
        DriftRefraction.DeclinationShiftArcseconds(45, 0, 80).ShouldBeLessThan(0);
    }

    [Fact]
    public void On_the_meridian_the_shift_is_at_its_extreme_so_the_rate_is_nil()
    {
        DriftRefraction.DeclinationRateArcsecondsPerMinute(45, 0, 20).ShouldBe(0, 1e-6);
    }

    [Fact]
    public void The_rate_is_opposite_either_side_of_the_meridian_and_grows_as_the_star_gets_low()
    {
        var east = DriftRefraction.DeclinationRateArcsecondsPerMinute(45, -2 * Hour, 20);
        var west = DriftRefraction.DeclinationRateArcsecondsPerMinute(45, 2 * Hour, 20);
        var lowWest = DriftRefraction.DeclinationRateArcsecondsPerMinute(45, 4 * Hour, 20);

        west.ShouldBe(-east, 1e-9);
        Math.Abs(lowWest).ShouldBeGreaterThan(Math.Abs(west));
    }

    [Fact]
    public void At_four_hours_and_latitude_forty_five_the_rate_matches_the_reviews_polar_error_of_a_few_arcminutes()
    {
        // The review put the effect at about 3.9 arcminutes of equivalent polar error there (spec section 6.5): one arcsecond
        // a minute is 3.81 arcminutes of polar error.
        var rate = Math.Abs(DriftRefraction.DeclinationRateArcsecondsPerMinute(45, 4 * Hour, 0));

        (rate * 3.81).ShouldBeInRange(1.5, 6.5);
    }

    [Fact]
    public void A_star_below_the_horizon_is_not_refracted()
    {
        DriftRefraction.DeclinationShiftArcseconds(45, 0, -80).ShouldBe(0, 1e-9);
    }
}
