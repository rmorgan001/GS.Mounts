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

/// <summary>Which parts of the main gears have been used.</summary>
public sealed class GearMapTests
{
    [Fact]
    public void The_map_counts_each_degree_once_a_pass()
    {
        var map = new GearMap();

        // Across 359 to 0, in hops that end in the middle of a part and elsewhere.
        for (var at = 350.0; at < 370; at += 2.5) map.Turned(Axis.Axis1, at, at + 2.5);

        for (var degree = 350; degree < 370; degree++) map.Times(Axis.Axis1, degree).ShouldBe(1, $"{degree}");
        map.Times(Axis.Axis1, 349).ShouldBe(0);
        map.Times(Axis.Axis1, 370).ShouldBe(0);
        map.Times(Axis.Axis1, 5).ShouldBe(1);
        map.Times(Axis.Axis1, -5).ShouldBe(1);
        map.Times(Axis.Axis2, 355).ShouldBe(0);

        map.Turned(Axis.Axis1, 370, 350);

        for (var degree = 350; degree < 370; degree++) map.Times(Axis.Axis1, degree).ShouldBe(2, $"{degree}, back");
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, Axis.Axis1, 208)]
    [InlineData(AlignmentMode.Polar, Axis.Axis1, 228)]
    [InlineData(AlignmentMode.AltAz, Axis.Axis1, 360)]
    [InlineData(AlignmentMode.GermanPolar, Axis.Axis2, 360)]
    [InlineData(AlignmentMode.Polar, Axis.Axis2, 178)]
    [InlineData(AlignmentMode.AltAz, Axis.Axis2, 88)]
    public void What_is_in_reach_is_what_the_limits_leave(AlignmentMode mode, Axis axis, int degrees)
    {
        var world = GymWorlds.Of(mode, range: GymWorlds.Widest);

        world.Map.Figures(axis, world).ShouldBe(new GearFigures(0, degrees));
    }

    [Fact]
    public void What_is_used_counts_only_in_reach()
    {
        var world = GymWorlds.Of(AlignmentMode.GermanPolar);
        world.Map.Turned(Axis.Axis1, 110, 130); // the range ends at 120
        world.Map.Turned(Axis.Axis1, 130, 110);

        world.Map.Figures(Axis.Axis1, world).ShouldBe(new GearFigures(10, 60));
    }

    [Fact]
    public void A_copy_goes_its_own_way_and_has_the_marks()
    {
        var map = new GearMap();
        var mark = new GymMark(Axis.Axis2, 45, 1, true, 1, 1, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        map.Mark(mark);

        var copy = map.Copy();
        copy.Turned(Axis.Axis1, 0, 5);
        copy.Mark(mark);

        map.Times(Axis.Axis1, 2).ShouldBe(0);
        map.Marks.ShouldBe([mark]);
        copy.Marks.Count.ShouldBe(2);
    }
}
