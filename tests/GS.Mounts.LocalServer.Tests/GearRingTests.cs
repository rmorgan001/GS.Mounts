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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The gear map as a ring, and the places marked on it.</summary>
public sealed class GearRingTests
{
    private static readonly DateTime Begun = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    // A noise heard at a place: the axis is a second further by the time it is marked.
    private static GymMark Heard(double at, int pass, bool positive = true, double speed = 2, Axis axis = Axis.Axis1) =>
        new(axis, at + (positive ? speed : -speed) / 2, speed, positive, speed, 1, Begun.AddMinutes(pass), Begun.AddMinutes(pass));

    private static GymGear Gear(Action<int[]> use, int from = 60, int to = 120)
    {
        var times = new int[360];
        use(times);
        return new(times, [.. Enumerable.Range(0, 360).Select(d => d >= from && d < to)]);
    }

    [Fact]
    public void A_ring_has_what_was_used_what_is_in_reach_and_what_is_not()
    {
        var gear = Gear(times =>
        {
            Array.Fill(times, 1, 80, 10);
            Array.Fill(times, 6, 90, 5);
        });

        GearRing.Stretches(gear).ShouldBe(
        [
            new(0, 60, GearPart.OutOfReach, 0), new(60, 80, GearPart.Unused, 0), new(80, 90, GearPart.Used, 1),
            new(90, 95, GearPart.Used, 6), new(95, 120, GearPart.Unused, 0), new(120, 360, GearPart.OutOfReach, 0)
        ]);
        GearRing.Figures(gear).ShouldBe(new GearFigures(15, 60));
        // With no mount, what was used is known and what is in reach is not.
        GearRing.Figures(gear with { InReach = null }).ShouldBeNull();
        GearRing.Stretches(gear with { InReach = null }).ShouldContain(new GearStretch(80, 90, GearPart.Used, 1));
    }

    [Fact]
    public void More_use_is_a_higher_band() =>
        new[] { 1, 2, 5 }.Select(GearRing.Height).ShouldBeInOrder(SortDirection.Ascending);

    [Fact]
    public void A_ring_used_all_the_way_round_is_drawn()
    {
        // An arc that ended where it began would be no arc.
        var band = GearRing.Band(0, 360, 66, 90);
        band.Count(c => c == 'Z').ShouldBe(2);
        GearRing.Arc(0, 360, 66).Count(c => c == 'A').ShouldBe(2);
    }

    [Theory]
    [InlineData(0, 2.9, true)]
    [InlineData(0, 3.2, false)]
    [InlineData(358.5, 1, true)] // on both sides of 0
    [InlineData(179, 181, true)]
    public void Marks_within_3_degrees_on_separate_passes_are_one_repeated_spot(double one, double other, bool same)
    {
        var spots = GearRing.Spots([Heard(one, 1), Heard(other, 2)], Axis.Axis1);

        if (same)
        {
            var spot = spots.ShouldHaveSingleItem();
            spot.Repeated.ShouldBeTrue();
            spot.Marks.ShouldBe(2);
            Math.Abs(Math.IEEERemainder(spot.Degrees - (one + GearRing.Round(other - one) / 2), 360)).ShouldBeLessThan(0.001);
        }
        else
        {
            spots.Count.ShouldBe(2);
            spots.ShouldAllBe(s => !s.Repeated);
        }
    }

    [Fact]
    public void Two_marks_of_one_pass_are_one_spot_but_not_a_repeated_one()
    {
        var spot = GearRing.Spots([Heard(90, 1), Heard(91, 1)], Axis.Axis1).ShouldHaveSingleItem();

        spot.Marks.ShouldBe(2);
        spot.Repeated.ShouldBeFalse();
    }

    // At 4 degrees a second the two presses are 4 degrees apart, on either side of the place.
    [Fact]
    public void A_place_heard_on_the_way_out_and_on_the_way_back_is_the_same_place()
    {
        GymMark[] marks = [Heard(90, 1, speed: 4), Heard(90, 2, positive: false, speed: 4)];
        Math.Abs(marks[0].Degrees - marks[1].Degrees).ShouldBeGreaterThan(GearRing.SamePlace);

        var spot = GearRing.Spots(marks, Axis.Axis1).ShouldHaveSingleItem();

        spot.Repeated.ShouldBeTrue();
        spot.Degrees.ShouldBe(90, 0.001);
        spot.Width.ShouldBe(4);
    }

    [Fact]
    public void Each_axis_has_its_own_spots()
    {
        GymMark[] marks = [Heard(90, 1), Heard(90, 2, axis: Axis.Axis2)];

        GearRing.Spots(marks, Axis.Axis1).ShouldHaveSingleItem().Repeated.ShouldBeFalse();
        GearRing.Spots(marks, Axis.Axis2).ShouldHaveSingleItem().Repeated.ShouldBeFalse();
    }

    // ---- What is kept ------------------------------------------------------------------------------------

    [Fact]
    public void A_doubt_is_kept_with_the_map_and_goes_only_with_a_new_one()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gsm-ring-" + Guid.NewGuid().ToString("N"));
        try
        {
            GymFiles Files() => new(folder, 1);
            // Nothing is on it, so there is nothing to line up.
            Files().MapMayBeOff(GymMapDoubt.Jumped);
            Files().Map().Doubt.ShouldBe(GymMapDoubt.None);
            var map = new GearMap();
            map.Turned(Axis.Axis1, 90, 95);
            Files().Save(map);

            Files().MapMayBeOff(GymMapDoubt.Jumped);

            Files().Map().Doubt.ShouldBe(GymMapDoubt.Jumped);
            Files().Map().Times(Axis.Axis1, 92).ShouldBe(1);
            // A run that began before it saves its map.
            Files().Save(map);
            Files().Map().Doubt.ShouldBe(GymMapDoubt.Jumped);
            Files().Save(new GearMap());
            Files().Save(map);
            Files().Map().Doubt.ShouldBe(GymMapDoubt.None);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
