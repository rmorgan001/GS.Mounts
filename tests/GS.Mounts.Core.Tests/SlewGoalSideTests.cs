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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>
/// The side of the pier a slew's goal chooses, and keeps through its corrections. N is the normal side, counterweight
/// down, and U the side with the counterweight up.
/// </summary>
public sealed class SlewGoalSideTests
{
    private static readonly DateTime Start = new(2026, 3, 1, 22, 0, 0, DateTimeKind.Utc);

    // Degrees of hour angle and declination, away from the pole and from the edges of the flip limits.
    private static readonly (double HourAngle, double Declination)[] Places =
    [
        .. from hourAngle in new[] { -100.0, -14, -5, -1, 1, 5, 14, 100, -170, 170 }
           from declination in new[] { -20.0, 20, 60, 85 }
           select (hourAngle, declination)
    ];

    // What a goal given no choice did before there was one: it must stay so.
    [Fact]
    public void A_horizontal_goal_given_no_choice_makes_its_first_choice_as_before_and_stays_there()
    {
        foreach (var geometry in Germans())
        foreach (var place in Places)
        foreach (var forceFlip in new[] { false, true })
        {
            var normal = Normal(geometry, place.HourAngle, place.Declination);
            var target = geometry.ToHorizontal(geometry.MountToApp(normal));
            foreach (var from in new[] { normal, geometry.Alternate(normal), DefaultPositions.Home(geometry) })
            {
                var goal = SlewGoal.Horizontal(geometry, target, forceFlip);

                // The record of GotoSideTests holds SlewTarget to what it did.
                var first = goal.At(Start, from, first: true)!.Value;
                first.ShouldBe(geometry.SlewTarget(geometry.PrimaryFromHorizontal(target), from, forceFlip)!.Value);

                foreach (var error in new[] { -0.5, -0.01, 0, 0.01, 0.5 })
                    goal.At(Start, first with { Axis1Degrees = first.Axis1Degrees + error }, first: false)
                        .ShouldBe(first, $"{place}, forced flip {forceFlip}, from {from}, landing {error} off");
            }
        }
    }

    [Theory]
    [InlineData(AlignmentMode.Polar, 190)]  // reaches through the pole
    [InlineData(AlignmentMode.Polar, 80)]
    [InlineData(AlignmentMode.AltAz, 190)]
    public void A_horizontal_goal_of_a_fork_or_altazimuth_mount_chooses_again_from_where_the_mount_is_as_before(
        AlignmentMode mode, double highestAxis2)
    {
        var moved = 0;
        foreach (var latitude in new[] { 44.0, -44 })
        {
            var geometry = new AxisGeometry(new(mode, latitude) { UpperLimitYDegrees = highestAxis2 });
            AxisPosition[] standing =
                [new(0, 40), new(-150, 130), new(150, 130), new(90, 0), new(-90, 60), new(190, 30), new(-200, 60)];
            foreach (var target in new HorizontalCoordinates[]
                         { new(100, 30), new(175, 30), new(185, 30), new(260, 60), new(10, 50), new(350, 50) })
            foreach (var from in standing)
            foreach (var forceFlip in new[] { false, true })
            {
                var primary = geometry.PrimaryFromHorizontal(target);
                var goal = SlewGoal.Horizontal(geometry, target, forceFlip);

                var first = goal.At(Start, from, first: true);
                first.ShouldBe(geometry.SlewTarget(primary, from, forceFlip));

                foreach (var at in standing)
                {
                    var later = goal.At(Start, at, first: false);
                    later.ShouldBe(geometry.SlewTarget(primary, at));
                    if (first is not null && later != first) moved++;
                }
            }
        }
        // With one solution in reach there is nothing to choose; otherwise these goals do not keep their first choice.
        if (highestAxis2 > 180) moved.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_correction_of_a_horizontal_goal_made_from_the_other_side_stays_where_first_chosen(bool forceFlip)
    {
        foreach (var geometry in Germans())
        foreach (var declination in new[] { 20, 89.995 })
        {
            var normal = Normal(geometry, 5, declination);
            var target = geometry.ToHorizontal(geometry.MountToApp(normal));
            foreach (var from in new[] { normal, geometry.Alternate(normal) })
            {
                var goal = SlewGoal.Horizontal(geometry, target, forceFlip);
                var first = goal.At(Start, from, first: true)!.Value;
                Letter(geometry, first).ShouldBe(Letter(geometry, from) == 'U' != forceFlip ? 'U' : 'N');

                goal.At(Start, normal, first: false).ShouldBe(first);
                goal.At(Start, geometry.Alternate(normal), first: false).ShouldBe(first);
            }
        }
    }

    [Fact]
    public void A_goal_keeps_the_decision_of_its_first_choice()
    {
        var choice = new GotoSideChoice(Guard: new TrackingGuard(2.507, 0));
        foreach (var geometry in Germans())
        foreach (var goal in Goals(geometry, 14, forceFlip: false, choice))
        {
            var normal = Normal(geometry, 14, 20);
            var other = geometry.Alternate(normal);
            goal.Decision.ShouldBeNull();

            // One degree short of the west limit on the side the mount is on, so the guard changes it.
            var first = goal.At(Start, other, first: true)!.Value;

            var decision = goal.Decision!;
            decision.Target.ShouldBe(first);
            decision.Reason.ShouldBe(SideReason.Guard);
            decision.Guarded.ShouldBeTrue();
            Letter(geometry, first).ShouldBe('N');
            goal.At(Start.AddSeconds(40), other, first: false);
            goal.Decision.ShouldBeSameAs(decision);

            // Asked again before it moves, as a slew's log line does, it is the later answer that counts.
            goal.At(Start, normal, first: true);
            goal.Decision!.Reason.ShouldBe(SideReason.KeepCurrent);
        }
    }

    [Fact]
    public void A_goal_that_cannot_be_reached_has_no_decision()
    {
        var geometry = Germans().First();
        var normal = Normal(geometry, 5, 20);
        // From 44 north the target is 65 degrees up at first, and 7 degrees up when it is asked for again.
        var goal = SlewGoal.Equatorial(
            geometry, new(0, 20), utc => (utc == Start ? 5.0 : 100) / 15, 30, forceFlip: false);
        goal.At(Start, normal, first: true).ShouldNotBeNull();
        goal.Decision.ShouldNotBeNull();

        goal.At(Start.AddHours(6), normal, first: true).ShouldBeNull();

        goal.Decision.ShouldBeNull();
    }

    [Theory]
    [InlineData(GotoSide.KeepCurrent)]
    [InlineData(GotoSide.Normal)]
    [InlineData(GotoSide.NormalKeepSmall)]
    [InlineData(GotoSide.Shortest)]
    public void A_correction_stays_on_the_side_first_chosen_whatever_the_option(GotoSide option) =>
        StaysOnTheSideFirstChosen(option, horizontal: false);

    [Theory]
    [InlineData(GotoSide.KeepCurrent)]
    [InlineData(GotoSide.Normal)]
    [InlineData(GotoSide.NormalKeepSmall)]
    [InlineData(GotoSide.Shortest)]
    public void A_horizontal_goal_stays_on_the_side_first_chosen_whatever_the_option(GotoSide option) =>
        StaysOnTheSideFirstChosen(option, horizontal: true);

    // The later calls are made from each side, and the first choice by the setting, by each rule of the caller's in its
    // place, and with a forced flip.
    private static void StaysOnTheSideFirstChosen(GotoSide option, bool horizontal)
    {
        GotoSideChoice?[] choices =
        [
            null, new GotoSideChoice(), new GotoSideChoice(null, new TrackingGuard(2.507, 0)),
            .. Enum.GetValues<GotoSide>().Select(rule => (GotoSideChoice?)new GotoSideChoice(rule))
        ];
        foreach (var geometry in Germans(option))
        foreach (var hourAngle in new[] { -5.0, 5, 14 })
        foreach (var choice in choices)
        foreach (var forceFlip in new[] { false, true })
        {
            var normal = Normal(geometry, hourAngle, 20);
            var other = geometry.Alternate(normal);
            foreach (var from in new[] { normal, other })
            {
                var goal = Goals(geometry, hourAngle, forceFlip, choice)[horizontal ? 1 : 0];
                var first = goal.At(Start, from, first: true)!.Value;
                var expected = geometry.Decide(normal, from, choice ?? new(GotoSide.KeepCurrent), forceFlip)!.Target;
                Letter(geometry, first).ShouldBe(Letter(geometry, expected));

                foreach (var at in new[] { first, normal, other })
                    Letter(geometry, goal.At(Start.AddSeconds(40), at, first: false)!.Value).ShouldBe(
                        Letter(geometry, first), $"{option}, {choice}, forced flip {forceFlip}, at {hourAngle}");
            }
        }
    }

    // As the spiral does: the setting is Normal side, and the caller has the side kept.
    [Fact]
    public void A_goal_told_to_keep_the_counterweight_up_side_is_not_turned_back_by_the_setting()
    {
        foreach (var geometry in Germans(GotoSide.Normal))
        foreach (var goal in Goals(geometry, 5, forceFlip: false, new GotoSideChoice(GotoSide.KeepCurrent)))
        {
            var other = geometry.Alternate(Normal(geometry, 5, 20));

            Letter(geometry, goal.At(Start, other, first: true)!.Value).ShouldBe('U');
            goal.Decision!.Reason.ShouldBe(SideReason.KeepCurrent);
            Letter(geometry, goal.At(Start.AddSeconds(40), other, first: false)!.Value).ShouldBe('U');
        }
    }

    // One degree short of the limit, where a guard would act, and with the setting on Normal side.
    [Fact]
    public void A_goal_given_no_choice_keeps_the_side_as_before()
    {
        foreach (var geometry in Germans(GotoSide.Normal))
        foreach (var goal in Goals(geometry, 14, forceFlip: false, choice: null))
        {
            var other = geometry.Alternate(Normal(geometry, 14, 20));

            Letter(geometry, goal.At(Start, other, first: true)!.Value).ShouldBe('U');
            goal.Decision!.Reason.ShouldBe(SideReason.KeepCurrent);
            goal.Decision.Guarded.ShouldBeFalse();
        }
    }

    [Fact]
    public void A_goal_for_fixed_axes_has_no_decision()
    {
        var goal = SlewGoal.Axes(new(40, 20));

        goal.At(Start, new(0, 0), first: true).ShouldBe(new AxisPosition(40, 20));

        goal.Decision.ShouldBeNull();
    }

    // The equatorial goal and the horizontal one for a target at this hour angle and declination 20 as the slew starts.
    private static SlewGoal[] Goals(AxisGeometry geometry, double hourAngle, bool forceFlip, GotoSideChoice? choice) =>
    [
        SlewGoal.Equatorial(
            geometry, new(0, Math.Sign(geometry.Options.LatitudeDegrees) * 20),
            utc => Angles.Normalize24(hourAngle / 15 + (utc - Start).TotalHours * 1.0027379), null, forceFlip, choice),
        SlewGoal.Horizontal(
            geometry, geometry.ToHorizontal(geometry.MountToApp(Normal(geometry, hourAngle, 20))), forceFlip, choice)
    ];

    // As a Sky-Watcher counts its declination axis, the last.
    private static IEnumerable<AxisGeometry> Germans(GotoSide option = GotoSide.KeepCurrent) =>
        from mount in new[] { (Latitude: 44.0, Mirrored: false), (-44, false), (44, true) }
        select new AxisGeometry(new(AlignmentMode.GermanPolar, mount.Latitude)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15, GotoSideNearMeridian = option,
            NorthernDeclinationMirrored = mount.Mirrored
        });

    // The south is the mirror: the same hour angle, and the declination negated. Degrees, west positive.
    private static AxisPosition Normal(AxisGeometry geometry, double hourAngleDegrees, double declination) =>
        geometry.PrimaryFromHourAngle(
            hourAngleDegrees / 15, Math.Sign(geometry.Options.LatitudeDegrees) * declination);

    private static char Letter(AxisGeometry geometry, AxisPosition mount) =>
        geometry.IsCounterweightUp(mount) ? 'U' : 'N';
}
