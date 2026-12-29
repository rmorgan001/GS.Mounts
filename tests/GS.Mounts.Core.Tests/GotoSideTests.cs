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
/// Which side of the pier a German mount takes where a target near the meridian leaves it a choice. The cases are those
/// of docs/specs/goto-side.md: N is the normal side, counterweight down, and U the side with the counterweight up.
/// </summary>
public sealed class GotoSideTests
{
    private static readonly double[] Latitudes = [44, -44];

    // Each row: the case, and the side under KeepCurrent, Normal, NormalKeepSmall, Shortest, in that order.
    public static TheoryData<string, string> Sides => new()
    {
        { "1", "NNNU" }, { "2", "UNNN" }, { "3", "NNNN" }, { "5a", "UNUU" }, { "5b", "UNUU" }, { "8", "NNNN" },
        { "11", "UNUU" }, { "12", "UNNU" }, { "east0-east", "NNNN" }, { "east0-west", "UNNN" },
        { "west0-east", "NNNU" }
    };

    [Theory, MemberData(nameof(Sides))]
    public void Each_option_ends_on_the_side_the_spec_gives_north_and_south(string @case, string sides)
    {
        foreach (var latitude in Latitudes)
        foreach (var option in Enum.GetValues<GotoSide>())
        {
            var (geometry, current, target) = Arrange(@case, option, latitude);
            var decision = geometry.Decide(target, current, new SideChoice())!;
            Letter(geometry, decision.Target).ShouldBe(sides[(int)option], $"{@case} {option} {latitude}");
        }
    }

    [Fact]
    public void The_park_of_the_cases_is_on_the_west_side_of_the_pier()
    {
        var north = Geometry(GotoSide.KeepCurrent, 44);
        var park = Park(north);

        park.Axis1Degrees.ShouldBe(5.75, 1e-9);
        park.Axis2Degrees.ShouldBe(130, 1e-9);
        north.SideOfPier(north.MountToApp(park)).ShouldBe(PierSide.West);
    }

    [Fact]
    public void Keep_current_side_with_a_small_move_of_5_degrees_is_the_default()
    {
        var options = new GeometryOptions(AlignmentMode.GermanPolar, 44);

        options.GotoSideNearMeridian.ShouldBe(GotoSide.KeepCurrent);
        options.KeepSideMaxMoveDegrees.ShouldBe(5);
    }

    [Theory]
    [InlineData("2", GotoSide.KeepCurrent, SideReason.KeepCurrent)]
    [InlineData("1", GotoSide.KeepCurrent, SideReason.KeepCurrent)]
    [InlineData("2", GotoSide.Normal, SideReason.Normal)]
    [InlineData("5b", GotoSide.NormalKeepSmall, SideReason.SmallMove)]
    [InlineData("2", GotoSide.NormalKeepSmall, SideReason.Normal)]
    [InlineData("1", GotoSide.Shortest, SideReason.Shortest)]
    [InlineData("3", GotoSide.KeepCurrent, SideReason.AtPole)]
    [InlineData("3", GotoSide.Normal, SideReason.AtPole)]
    [InlineData("3", GotoSide.NormalKeepSmall, SideReason.AtPole)]
    [InlineData("3", GotoSide.Shortest, SideReason.Shortest)]
    [InlineData("8", GotoSide.KeepCurrent, SideReason.OutsideLimits)]
    [InlineData("8", GotoSide.Shortest, SideReason.OutsideLimits)]
    public void The_reason_is_given_with_the_side(string @case, GotoSide option, SideReason reason)
    {
        foreach (var latitude in Latitudes)
        {
            var (geometry, current, target) = Arrange(@case, option, latitude);

            var decision = geometry.Decide(target, current)!;

            decision.Reason.ShouldBe(reason);
            decision.PoleRule.ShouldBe(reason == SideReason.AtPole);
            decision.NormalSide.ShouldBe(target);
            decision.OtherSide.ShouldBe(reason == SideReason.OutsideLimits ? null : geometry.Alternate(target));
            decision.Guarded.ShouldBeFalse();
        }
    }

    [Theory, MemberData(nameof(EachOption))]
    public void A_target_at_the_pole_has_one_side_and_says_so(GotoSide option)
    {
        foreach (var latitude in Latitudes)
        foreach (var forceFlip in new[] { false, true })
        {
            var geometry = Geometry(option, latitude);
            var target = geometry.PrimaryFromHourAngle(0.5, latitude > 0 ? 90 : -90);

            var decision = geometry.Decide(target, Park(geometry), forceFlip: forceFlip)!;

            decision.Reason.ShouldBe(SideReason.TargetAtPole);
            decision.Target.ShouldBe(target);
            decision.OtherSide.ShouldBeNull();
            decision.AheadOtherDegrees.ShouldBeNull();
        }
    }

    // On the counterweight-up side, from hour angle 'from' at one declination to 'to' at another, in degrees.
    [Theory]
    [InlineData(3, 20, 5, 60, 5, false)]     // 2 degrees by axis 1, 40 on the sky
    [InlineData(3, 85, 3.75, 85, 5, true)]   // 3 minutes of hour angle
    [InlineData(2, 85, 12, 85, 5, true)]     // 10 degrees by axis 1, under 1 on the sky
    [InlineData(3, 20, 5, 20, 1, false)]     // the setting is the measure
    public void A_small_move_is_measured_on_the_sky_and_not_by_the_axis(
        double from, double fromDeclination, double to, double toDeclination, double largest, bool small)
    {
        // By the cosine rule, apart from the way the product works it out.
        const double radians = Math.PI / 180;
        var expected = Math.Acos(
            Math.Sin(fromDeclination * radians) * Math.Sin(toDeclination * radians)
            + Math.Cos(fromDeclination * radians) * Math.Cos(toDeclination * radians)
            * Math.Cos((to - from) * radians)) / radians;
        foreach (var latitude in Latitudes)
        {
            var geometry = Geometry(GotoSide.NormalKeepSmall, latitude, largestMove: largest);
            var sign = Math.Sign(latitude);
            var current = geometry.Alternate(geometry.PrimaryFromHourAngle(from / 15, sign * fromDeclination));

            var decision = geometry.Decide(geometry.PrimaryFromHourAngle(to / 15, sign * toDeclination), current)!;

            decision.SkyMoveDegrees!.Value.ShouldBe(expected, 1e-6);
            decision.SmallMove.ShouldBe(small);
            decision.Reason.ShouldBe(small ? SideReason.SmallMove : SideReason.Normal);
            Letter(geometry, decision.Target).ShouldBe(small ? 'U' : 'N');
        }
    }

    [Fact]
    public void A_small_move_on_the_normal_side_is_not_the_reason_for_staying_there()
    {
        foreach (var latitude in Latitudes)
        {
            var geometry = Geometry(GotoSide.NormalKeepSmall, latitude);

            var decision = geometry.Decide(Target(geometry, 5.0 / 15), Target(geometry, 3.0 / 15))!;

            decision.SmallMove.ShouldBeTrue();
            decision.Reason.ShouldBe(SideReason.Normal);
            Letter(geometry, decision.Target).ShouldBe('N');
        }
    }

    [Fact]
    public void A_move_of_nothing_is_a_small_move()
    {
        foreach (var latitude in Latitudes)
        {
            var (geometry, current, target) = Arrange("11", GotoSide.NormalKeepSmall, latitude);

            var decision = geometry.Decide(target, current)!;

            decision.SkyMoveDegrees!.Value.ShouldBe(0, 1e-6);
            decision.Reason.ShouldBe(SideReason.SmallMove);
            decision.Target.ShouldBe(current);
        }
    }

    // A target 30 minutes east is at 172.5 or -7.5 on axis 1 in the north, and at 7.5 or 187.5 in the south.
    [Theory]
    [InlineData(44, 82.5, 'N')]
    [InlineData(44, 82.4, 'U')]
    [InlineData(-44, 97.5, 'N')]
    [InlineData(-44, 97.6, 'U')]
    public void Shortest_move_takes_the_normal_side_when_both_are_as_far(double latitude, double axis1, char side)
    {
        var geometry = Geometry(GotoSide.Shortest, latitude);

        var decision = geometry.Decide(Target(geometry, -0.5), new AxisPosition(axis1, 130))!;

        Letter(geometry, decision.Target).ShouldBe(side);
        decision.Reason.ShouldBe(SideReason.Shortest);
    }

    // At the pole with axis 1 at 30 in the north (150 in the south) the counterweight-up side of a target 20 minutes
    // east is the nearer: 35 degrees against 145. From home, at 90, the normal side is always the nearer.
    [Fact]
    public void Shortest_move_passes_over_the_pole_rule()
    {
        foreach (var latitude in Latitudes)
        {
            var current = new AxisPosition(latitude > 0 ? 30 : 150, 90);
            var shortest = Geometry(GotoSide.Shortest, latitude);
            var keep = Geometry(GotoSide.KeepCurrent, latitude);

            var decision = shortest.Decide(Target(shortest, -1.0 / 3), current)!;

            Letter(shortest, decision.Target).ShouldBe('U');
            decision.Reason.ShouldBe(SideReason.Shortest);
            decision.PoleRule.ShouldBeFalse();
            keep.Decide(Target(keep, -1.0 / 3), current)!.Reason.ShouldBe(SideReason.AtPole);
        }
    }

    [Fact]
    public void A_rule_given_by_the_caller_is_used_in_place_of_the_setting()
    {
        foreach (var latitude in Latitudes)
        {
            var (geometry, current, target) = Arrange("1", GotoSide.Shortest, latitude);

            var decision = geometry.Decide(target, current, new SideChoice(GotoSide.Normal))!;

            Letter(geometry, decision.Target).ShouldBe('N');
            decision.Reason.ShouldBe(SideReason.Normal);
        }
    }

    [Fact]
    public void The_members_from_before_the_setting_keep_the_side_whatever_it_says()
    {
        foreach (var latitude in Latitudes)
        {
            var (geometry, current, target) = Arrange("2", GotoSide.Normal, latitude);
            var declination = latitude > 0 ? 20 : -20;

            Letter(geometry, geometry.SlewTarget(target, current)!.Value).ShouldBe('U');
            geometry.DestinationSideOfPier(0.5, declination, current).ShouldBe(PierSide.West);
            var decision = geometry.DestinationDecision(0.5, declination, current, new SideChoice())!;
            Letter(geometry, decision.Target).ShouldBe('N');
            decision.ShouldBe(geometry.Decide(target, current));
        }
    }

    [Theory, MemberData(nameof(EachOption))]
    public void A_forced_flip_takes_the_other_side_whatever_the_option(GotoSide option)
    {
        foreach (var latitude in Latitudes)
        {
            var geometry = Geometry(option, latitude);
            var normal = Target(geometry, 5.0 / 15);
            var other = geometry.Alternate(normal);

            var up = geometry.Decide(normal, normal, forceFlip: true)!;
            var down = geometry.Decide(normal, other, forceFlip: true)!;

            (up.Target, up.Reason).ShouldBe((other, SideReason.ForcedFlip));
            (down.Target, down.Reason).ShouldBe((normal, SideReason.ForcedFlip));
        }
        HoldToRecord(c => c.Geometry.Options.Mode == AlignmentMode.GermanPolar && c.ForceFlip,
            ("Decide", c => c.Geometry.Decide(c.Target, c.Current, new SideChoice(option), c.ForceFlip)?.Target));
    }

    // The real degrees, whether there is a guard or not; its allowance is added.
    [Fact]
    public void The_degrees_ahead_to_the_west_limit_are_given_for_each_side()
    {
        foreach (var latitude in Latitudes)
        {
            var (geometry, current, target) = Arrange("2", GotoSide.KeepCurrent, latitude);

            var alone = geometry.Decide(target, current)!;
            var allowed = geometry.Decide(target, current, new SideChoice(Guard: new TrackingGuard(0, 10)))!;

            alone.AheadNormalDegrees.ShouldBe(187.5, 1e-9);
            alone.AheadOtherDegrees!.Value.ShouldBe(7.5, 1e-9);
            allowed.AheadNormalDegrees.ShouldBe(197.5, 1e-9);
            allowed.AheadOtherDegrees!.Value.ShouldBe(17.5, 1e-9);
        }
    }

    [Theory, MemberData(nameof(EachOption))]
    public void A_fork_or_altazimuth_mount_is_as_before(GotoSide option)
    {
        HoldToRecord(c => c.Geometry.Options.Mode != AlignmentMode.GermanPolar, ("Decide", c =>
        {
            var decision = c.Geometry.Decide(c.Target, c.Current, new SideChoice(option), c.ForceFlip);
            if (decision is null) return null;
            decision.Reason.ShouldBe(SideReason.OutsideLimits);
            decision.OtherSide.ShouldBeNull();
            return decision.Target;
        }));
    }

    [Fact]
    public void Keep_current_side_with_no_guard_chooses_as_the_version_before_did() => HoldToRecord(_ => true,
        ("Decide", c => c.Geometry.Decide(
            c.Target, c.Current, new SideChoice(GotoSide.KeepCurrent), c.ForceFlip)?.Target),
        ("SlewTarget", c => c.Geometry.SlewTarget(c.Target, c.Current, c.ForceFlip)));

    // The name goes by the side of the meridian and is the same in both hemispheres.
    [Theory]
    [InlineData(44, -2, PierSide.West)]
    [InlineData(44, 2, PierSide.East)]
    [InlineData(-44, -2, PierSide.West)]
    [InlineData(-44, 2, PierSide.East)]
    public void The_pier_side_named_for_the_normal_side_in_each_hemisphere(
        double latitude, double hourAngle, PierSide expected)
    {
        var geometry = Geometry(GotoSide.KeepCurrent, latitude);
        var normal = Target(geometry, hourAngle);

        geometry.IsCounterweightUp(normal).ShouldBeFalse();
        geometry.IsCounterweightUp(geometry.Alternate(normal)).ShouldBeTrue();
        geometry.SideOfPier(geometry.MountToApp(normal)).ShouldBe(expected);
        geometry.SideOfPier(geometry.MountToApp(geometry.Alternate(normal))).ShouldNotBe(expected);
    }

    public static TheoryData<GotoSide> EachOption => new(Enum.GetValues<GotoSide>());

    private static void HoldToRecord(
        Func<SideRecord.Case, bool> which, params (string Name, Func<SideRecord.Case, AxisPosition?> Choose)[] members)
    {
        var recorded = SideRecord.Read();
        var (index, held) = (0, 0);
        foreach (var @case in SideRecord.Cases())
        {
            index.ShouldBeLessThan(recorded.Length, "The record is shorter than the grid");
            var expected = recorded[index++];
            if (!which(@case)) continue;
            held++;
            foreach (var (name, choose) in members)
            {
                var letter = SideRecord.Letter(@case, choose(@case));
                if (letter != expected)
                    Assert.Fail($"{name}, case {index}: {letter} and not {expected} as recorded. {@case}");
            }
        }
        index.ShouldBe(recorded.Length, "The record is longer than the grid");
        held.ShouldBeGreaterThan(0);
    }

    private static AxisGeometry Geometry(
        GotoSide option, double latitude, double east = 15, double west = 15, double largestMove = 5) =>
        new(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = east, HourAngleLimitWestDegrees = west,
            GotoSideNearMeridian = option, KeepSideMaxMoveDegrees = largestMove
        });

    // The south is the mirror: the same hour angle, and the declination negated. Hours, west positive.
    private static AxisPosition Target(AxisGeometry geometry, double hourAngle, double declination = 20) =>
        geometry.PrimaryFromHourAngle(hourAngle, Math.Sign(geometry.Options.LatitudeDegrees) * declination);

    private static AxisPosition Park(AxisGeometry geometry) => Target(geometry, -(12 - 23.0 / 60), 50);

    private static (AxisGeometry Geometry, AxisPosition Current, AxisPosition Target) Arrange(
        string @case, GotoSide option, double latitude)
    {
        var (east, west) = @case switch
        {
            "8" => (0, 0),
            "east0-east" or "east0-west" => (0, 15),
            "west0-east" => (15, 0),
            _ => (15, 15)
        };
        var geometry = Geometry(option, latitude, east, west);
        AxisPosition At(double hourAngle, double declination = 20) => Target(geometry, hourAngle, declination);
        var (current, target) = @case switch
        {
            "1" or "8" or "east0-east" or "west0-east" => (Park(geometry), At(-0.5)),
            "2" or "east0-west" => (Park(geometry), At(0.5)),
            "3" => (DefaultPositions.Home(geometry), At(-5.0 / 60)),
            "5a" => (At(-1.0 / 15), At(1.0 / 15)),
            "5b" => (geometry.Alternate(At(3.0 / 15)), At(5.0 / 15)),
            "11" => (geometry.Alternate(At(5.0 / 15)), At(5.0 / 15)),
            "12" => (Park(geometry), At(11.5, 70)),
            _ => throw new ArgumentOutOfRangeException(nameof(@case), @case, "No such case")
        };
        return (geometry, current, target);
    }

    private static char Letter(AxisGeometry geometry, AxisPosition mount) =>
        geometry.IsCounterweightUp(mount) ? 'U' : 'N';
}
