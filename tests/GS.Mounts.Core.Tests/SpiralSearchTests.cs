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

/// <summary>The points of a spiral search, as GSServer GenerateSpiral lays them out.</summary>
public sealed class SpiralSearchTests
{
    // One degree of right ascension and two of declination a step: right ascension in steps of 1/15 hour.
    private static SpiralSearch Spiral(double ra = 5, double dec = 20) => new(new(ra, dec), 1, 2);

    private static (int Ra, int Dec) Steps(SpiralSearch spiral, int index)
    {
        var point = spiral.At(index);
        return ((int)Math.Round((point.RightAscensionHours - spiral.Centre.RightAscensionHours) * 15),
            (int)Math.Round((point.DeclinationDegrees - spiral.Centre.DeclinationDegrees) / 2));
    }

    [Fact]
    public void It_winds_outwards_from_the_centre()
    {
        var spiral = Spiral();

        Enumerable.Range(0, 13).Select(i => Steps(spiral, i)).ShouldBe(
        [
            (0, 0), (-1, 0), (-1, 1), (0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-2, -1), (-2, 0),
            (-2, 1), (-2, 2)
        ]);
    }

    [Fact]
    public void Its_49_points_fill_a_square_of_seven_each_way_one_step_apart()
    {
        var spiral = Spiral();

        var steps = Enumerable.Range(0, 49).Select(i => Steps(spiral, i)).ToArray();

        SpiralSearch.Last.ShouldBe(48);
        steps.Distinct().Count().ShouldBe(49);
        steps.ShouldAllBe(s => Math.Abs(s.Ra) <= 3 && Math.Abs(s.Dec) <= 3);
        for (var i = 1; i < steps.Length; i++)
            (Math.Abs(steps[i].Ra - steps[i - 1].Ra) + Math.Abs(steps[i].Dec - steps[i - 1].Dec)).ShouldBe(1);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(49)]
    public void There_is_nothing_before_the_centre_or_after_the_end(int index) =>
        Should.Throw<ArgumentOutOfRangeException>(() => Spiral().At(index));

    [Fact]
    public void Right_ascension_wraps_at_midnight() =>
        Spiral(ra: 0).At(1).RightAscensionHours.ShouldBe(24 - 1.0 / 15, 1e-9);

    [Fact]
    public void A_point_beyond_the_pole_is_refused() =>
        Should.Throw<InvalidOperationException>(() => Spiral(dec: 89).At(2))
            .Message.ShouldContain("pole");

    // As GSServer: the farthest corner and four tenths again, and never less than a degree.
    [Fact]
    public void Its_reach_is_the_farthest_corner_and_a_little_more()
    {
        Spiral(dec: 0).ReachDegrees.ShouldBe(1.4 * Math.Sqrt(9 + 36), 0.05);
        new SpiralSearch(new(5, 20), 0.01, 0.01).ReachDegrees.ShouldBe(1);
    }
}
