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
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>What the cable check has cleared, and the words for the sides of a mount.</summary>
public sealed class GymAreaTests
{
    private static bool Clear(GymArea area, double axis1, double axis2) => area.IsClear(new(axis1, axis2));

    [Fact]
    public void Nothing_is_clear_to_begin_with() => Clear(new GymArea(), 0, 0).ShouldBeFalse();

    [Fact]
    public void The_space_between_two_sweeps_is_clear_only_where_both_passed()
    {
        var area = new GymArea();
        area.Swept(0, -20, 20);
        area.Swept(15, 5, -20); // told from either end

        Clear(area, 7, 5).ShouldBeTrue();
        Clear(area, 14, -20).ShouldBeTrue();
        Clear(area, 7, 6).ShouldBeFalse();
        Clear(area, 0, 20).ShouldBeTrue();
        Clear(area, 15, 6).ShouldBeFalse();
        Clear(area, 16, 0).ShouldBeFalse();
        Clear(area, -1, 0).ShouldBeFalse();
        Clear(area, 0, 21).ShouldBeFalse();
    }

    [Fact]
    public void Sweeps_16_degrees_apart_clear_nothing_between()
    {
        var area = new GymArea();
        area.Swept(0, -20, 20);
        area.Swept(16, -20, 20);

        Clear(area, 0, 0).ShouldBeTrue();
        Clear(area, 16, 0).ShouldBeTrue();
        foreach (var between in Enumerable.Range(1, 15)) Clear(area, between, 0).ShouldBeFalse($"{between}");
    }

    [Fact]
    public void The_edges_hold_and_beyond_them_nothing_is_clear()
    {
        var area = new GymArea();
        area.Swept(180, -180, 180);
        area.Swept(-180, -180, 180);

        Clear(area, 180, 180).ShouldBeTrue();
        Clear(area, -180, -180).ShouldBeTrue();
        Clear(area, 181, 0).ShouldBeFalse();
        Clear(area, 0, -181).ShouldBeFalse();
        Clear(area, double.NaN, 0).ShouldBeFalse();
        Should.Throw<ArgumentOutOfRangeException>(() => area.Swept(181, 0, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => area.Swept(0, 0, -181));
    }

    [Fact]
    public void A_sweep_made_in_hops_clears_every_degree_it_passes()
    {
        var area = new GymArea();
        for (var hop = 0; hop < 20; hop++) area.Visited(new(3.001, hop * 0.45), new(3.001, (hop + 1) * 0.45));

        foreach (var degree in Enumerable.Range(0, 10)) Clear(area, 3, degree).ShouldBeTrue($"{degree}");
        Clear(area, 3, 10).ShouldBeFalse();
        Clear(area, 3, -1).ShouldBeFalse();
    }

    [Fact]
    public void A_move_of_axis_1_clears_only_where_it_ends()
    {
        var area = new GymArea();
        area.Visited(new(0, 5), new(4, 5));
        area.Visited(new(4, 5), new(6.55, 5));
        area.Visited(new(6.55, 5), new(9, 8));

        Clear(area, 4, 5).ShouldBeTrue();
        Clear(area, 3, 5).ShouldBeFalse();
        Clear(area, 4, 6).ShouldBeFalse();
        // It ended between two degrees.
        Clear(area, 7, 5).ShouldBeFalse();
        Clear(area, 10, 5).ShouldBeFalse();
        // Both axes turned, so what lies between was not passed one degree at a time.
        Clear(area, 9, 8).ShouldBeTrue();
        Clear(area, 9, 6).ShouldBeFalse();
    }

    [Fact]
    public void An_area_comes_back_from_its_lines()
    {
        var area = new GymArea();
        area.Swept(-180, -180, 180);
        area.Swept(15, -30, 10);
        area.Swept(15, 12, 12);

        area.Lines().ShouldBe(["-180 -180 180", "15 -30 10", "15 12 12"]);
        GymArea.From(area.Lines()).Lines().ShouldBe(area.Lines());
    }

    [Theory]
    [InlineData("")]
    [InlineData("15 -30")]
    [InlineData("15 -30 10 20")]
    [InlineData("15 30 10")]
    [InlineData("15 -30 181")]
    [InlineData("181 0 1")]
    [InlineData("15 a 10")]
    [InlineData("15 1.5 10")]
    public void A_line_that_is_not_a_sweep_is_refused(string line) =>
        Should.Throw<FormatException>(() => GymArea.From(["0 0 1", line]));

    [Fact]
    public void An_area_can_be_counted_from_another_origin()
    {
        var area = new GymArea();
        area.Swept(10, -5, 20);
        area.Swept(-180, 0, 0);

        area.CountedFrom(3, 10).Lines().ShouldBe(["7 -15 10"]);
        area.CountedFrom(-170, 0).Lines().ShouldBe(["-10 0 0", "180 -5 20"]);
    }

    [Fact]
    public void A_copy_goes_its_own_way()
    {
        var area = new GymArea();
        area.Swept(0, 0, 5);
        var copy = area.Copy();

        copy.Swept(0, 6, 10);

        Clear(copy, 0, 3).ShouldBeTrue();
        Clear(area, 0, 8).ShouldBeFalse();
    }

    // North of the equator, tracking turns the axis of an equatorial mount up, to the west. A declination axis that
    // leaves the pole with its angle falling points at hour angle 6 h, which is west.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 40, false, GymSide.West, GymSide.East)]
    [InlineData(AlignmentMode.GermanPolar, 40, true, GymSide.West, GymSide.West)]
    [InlineData(AlignmentMode.GermanPolar, -40, false, GymSide.East, GymSide.East)]
    [InlineData(AlignmentMode.GermanPolar, -40, true, GymSide.East, GymSide.East)]
    [InlineData(AlignmentMode.Polar, 40, false, GymSide.West, GymSide.North)]
    [InlineData(AlignmentMode.Polar, -40, false, GymSide.East, GymSide.South)]
    [InlineData(AlignmentMode.AltAz, 40, false, GymSide.Clockwise, GymSide.Up)]
    [InlineData(AlignmentMode.AltAz, -40, false, GymSide.Clockwise, GymSide.Up)]
    public void Each_way_an_axis_turns_has_the_word_for_where_the_telescope_goes(
        AlignmentMode mode, double latitude, bool mirrored, GymSide axis1Plus, GymSide axis2Plus)
    {
        var options = new GeometryOptions(mode, latitude) { NorthernDeclinationMirrored = mirrored };

        GymSides.Of(options, Axis.Axis1, plus: true).ShouldBe(axis1Plus);
        GymSides.Of(options, Axis.Axis2, plus: true).ShouldBe(axis2Plus);
        GymSides.Of(options, Axis.Axis1, plus: false).ShouldNotBe(axis1Plus);
        GymSides.Of(options, Axis.Axis2, plus: false).ShouldNotBe(axis2Plus);

        if (mode == AlignmentMode.AltAz) return;
        // And where it really points, by the geometry the mount is driven with.
        var geometry = new AxisGeometry(options);
        EquatorialCoordinates At(double axis1, double axis2) =>
            geometry.ToEquatorial(geometry.MountToApp(new(axis1, axis2)), 12);
        var home = DefaultPositions.Home(geometry);
        var (x, y) = (home.Axis1Degrees, home.Axis2Degrees);
        // Away from the pole. Right ascension falls to the west.
        (At(x + 10, 45).RightAscensionHours < At(x, 45).RightAscensionHours).ShouldBe(axis1Plus == GymSide.West);
        if (mode == AlignmentMode.Polar)
            (At(x, y + 10).DeclinationDegrees > At(x, y).DeclinationDegrees).ShouldBe(axis2Plus == GymSide.North);
        else
            (At(x, y + 10).RightAscensionHours < 12).ShouldBe(axis2Plus == GymSide.West);
    }
}
