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

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The side of the pier a real slew ends on, for the cases of docs/specs/goto-side.md. N is the normal side,
/// counterweight down, and U the side with the counterweight up.
/// </summary>
public sealed class GotoSideLayerTests
{
    internal static readonly double[] Latitudes = [44, -44];

    // Each row: the case, and the side under KeepCurrent, Normal, NormalKeepSmall, Shortest, in that order.
    public static TheoryData<string, string> Sides => new()
    {
        { "1", "NNNU" }, { "2", "UNNN" }, { "3", "NNNN" }, { "5a", "UNUU" }, { "5b", "UNUU" }, { "11", "UNUU" },
        { "12", "UNNU" }
    };

    // The rows above, with those that have a test of their own below.
    public static TheoryData<string> EveryCase =>
        ["1", "2", "3", "5a", "5b", "11", "12", "4", "4 back", "7", "7 no margin", "7 allowance"];

    [Theory, MemberData(nameof(Sides))]
    public void A_GoTo_ends_on_the_side_the_spec_gives(string @case, string sides) => EndsOn(@case, sides);

    [Fact]
    public void A_GoTo_after_a_flip_by_SideOfPier_follows_the_option() => EndsOn("4", "UNUU");

    [Fact]
    public void Flipped_to_the_normal_side_every_option_stays_there() => EndsOn("4 back", "NNNN");

    [Fact]
    public void A_GoTo_minutes_short_of_the_limit_goes_to_the_normal_side() => EndsOn("7", "NNNN");

    [Fact]
    public void With_the_margin_at_nothing_it_keeps_its_side() => EndsOn("7 no margin", "UNUU");

    // The limit is 1 degree away, and tracking may go 10 past it.
    [Fact]
    public void The_guard_counts_the_tracking_allowed_past_the_limit() => EndsOn("7 allowance", "UNUU");

    [Theory, MemberData(nameof(EveryCase))]
    public void DestinationSideOfPier_says_the_side_the_GoTo_ends_on(string @case)
    {
        foreach (var (option, latitude) in Mounts())
        {
            var (h, target) = Arrange(@case, option, latitude);
            using var _ = h;

            var asked = h.Layer.DestinationSideOfPier(target);
            h.Layer.SlewToCoordinates(target);

            h.Layer.SideOfPier.ShouldBe(asked, $"{@case} {option} {latitude}");
        }
    }

    // Case 7, from a park where the mount stands in it.
    [Theory]
    [InlineData(10, "NNNN")]
    [InlineData(0, "UNUU")]
    public async Task Asked_while_parked_it_says_the_side_of_the_GoTo_after_the_unpark(double margin, string sides)
    {
        foreach (var (option, latitude) in Mounts())
        {
            using var h = Harness(option, latitude, margin, trackingLimit: 0);
            Stand(h, Up(h, 13.0 / 15));
            await h.Layer.ParkAt(h.Position());
            h.WaitWhileSlewing();
            h.Layer.AtPark.ShouldBeTrue();
            h.Layer.Tracking.ShouldBeFalse();
            var target = At(h, 14.0 / 15);

            var asked = h.Layer.DestinationSideOfPier(target);
            h.Layer.Unpark();
            h.Layer.SlewToCoordinates(target);

            h.Layer.SideOfPier.ShouldBe(asked, $"{option} {latitude}");
            Letter(h).ShouldBe(sides[(int)option], $"{option} {latitude}");
        }
    }

    // Asked at every wait of the flip, by the pretend clock. Under Normal side the answer is the side being left.
    [Fact]
    public void A_question_asked_while_a_flip_is_under_way_changes_nothing()
    {
        foreach (var (option, latitude) in Mounts())
        {
            using var h = Harness(option, latitude);
            Stand(h, Normal(h, 5.0 / 15));
            var target = At(h, 5.0 / 15);
            var from = h.Position();
            var wanted = Other(h.Layer.SideOfPier);
            var turned = new List<double>();
            h.OnPause = _ =>
            {
                h.Layer.DestinationSideOfPier(target);
                turned.Add(Math.Abs(h.Position().Axis1Degrees - from.Axis1Degrees));
            };

            h.Layer.SideOfPier = wanted;
            h.WaitWhileSlewing();
            h.OnPause = null;

            turned.ShouldContain(degrees => degrees > 20 && degrees < 160, "never asked part of the way over");
            h.Layer.SideOfPier.ShouldBe(wanted, $"{option} {latitude}");
            Letter(h).ShouldBe('U', $"{option} {latitude}");
            h.ErrorArcseconds(target).ShouldBeLessThan(20);
            h.Faults.ShouldBeEmpty();
        }
    }

    // Ten minutes are 2.507 degrees at the sidereal rate and 2.448 at the lunar. The target is 2.48 short of the limit.
    [Fact]
    public void The_guard_counts_degrees_at_the_tracking_rate_selected()
    {
        (TrackingRate Rate, BaseTrackingRates Speeds, char Side)[] rows =
        [
            (TrackingRate.Sidereal, new(), 'N'),
            (TrackingRate.Lunar, new(), 'U'),
            (TrackingRate.Sidereal, new(Sidereal: 14.685), 'U')  // the owner's own figure for the rate
        ];
        foreach (var latitude in Latitudes)
        foreach (var (rate, speeds, side) in rows)
        {
            using var h = Harness(
                GotoSide.KeepCurrent, latitude, trackingLimit: 0, more: o => o with { BaseRates = speeds });
            Stand(h, Up(h, 12.0 / 15));
            h.Layer.TrackingRate = rate;
            var target = At(h, (15 - 2.48) / 15);

            var asked = h.Layer.DestinationSideOfPier(target);
            h.Layer.SlewToCoordinates(target);

            Letter(h).ShouldBe(side, $"{rate} {speeds.Sidereal} {latitude}");
            h.Layer.SideOfPier.ShouldBe(asked);
        }
    }

    [Fact]
    public void The_guard_answers_with_tracking_off()
    {
        foreach (var (option, latitude) in Mounts())
        {
            var (h, target) = Arrange("7", option, latitude);
            using var _ = h;
            var up = h.Layer.SideOfPier;
            h.Layer.Tracking = false;

            h.Layer.DestinationSideOfPier(target).ShouldBe(Other(up), $"{option} {latitude}");
        }
    }

    [Theory]
    [InlineData(false, LimitAction.StopTracking)]
    [InlineData(true, LimitAction.Nothing)]
    public void With_limits_off_or_nothing_done_at_the_meridian_there_is_no_guard(bool on, LimitAction action) =>
        EndsOn("7", "UNUU", o => o with { LimitsOn = on, MeridianAction = action });

    // Case 2 for the option, and case 7, where a guard would act.
    [Theory]
    [InlineData("2", "UNNN")]
    [InlineData("7", "UNUU")]
    public void A_slew_to_altitude_and_azimuth_follows_the_option_without_the_guard(string @case, string sides)
    {
        foreach (var (option, latitude) in Mounts())
        {
            var (h, target) = Arrange(@case, option, latitude);
            using var _ = h;
            h.Layer.Tracking = false;
            var place = CoordinateTransforms.ToHorizontal(
                SiderealTime.HourAngleHours(h.Lst(), target.RightAscensionHours), target.DeclinationDegrees, latitude);

            h.Layer.SlewToAltAz(place);

            Letter(h).ShouldBe(sides[(int)option], $"{@case} {option} {latitude}");
            h.Horizontal().AltitudeDegrees.ShouldBe(place.AltitudeDegrees, 0.01);
        }
    }

    [Theory]
    [InlineData("7", GotoSide.KeepCurrent, 'U')]  // where a guard would act
    [InlineData("2", GotoSide.KeepCurrent, 'U')]
    [InlineData("2", GotoSide.Normal, 'N')]
    public async Task A_caller_that_fixes_the_rule_gets_it_and_no_guard(string @case, GotoSide rule, char side)
    {
        foreach (var (option, latitude) in Mounts())
        {
            var (h, target) = Arrange(@case, option, latitude);
            using var _ = h;

            var asked = h.Layer.DestinationSideOfPier(target, rule);
            await h.Layer.SlewToCoordinatesAsync(target, rule);

            Letter(h).ShouldBe(side, $"{@case} {option} {latitude}");
            h.Layer.SideOfPier.ShouldBe(asked);
        }
    }

    [Fact]
    public async Task Every_way_to_start_a_GoTo_follows_the_option()
    {
        Func<PointingLayer, EquatorialCoordinates, Task>[] ways =
        [
            (layer, target) => layer.SlewToCoordinatesAsync(target),
            (layer, target) =>
            {
                (layer.TargetRightAscension, layer.TargetDeclination) =
                    (target.RightAscensionHours, target.DeclinationDegrees);
                layer.SlewToTarget();
                return Task.CompletedTask;
            },
            (layer, target) =>
            {
                (layer.TargetRightAscension, layer.TargetDeclination) =
                    (target.RightAscensionHours, target.DeclinationDegrees);
                return layer.SlewToTargetAsync();
            }
        ];
        foreach (var latitude in Latitudes)
        foreach (var way in ways)
        {
            var (h, target) = Arrange("2", GotoSide.Normal, latitude);
            using var _ = h;

            await way(h.Layer, target);

            Letter(h).ShouldBe('N');
        }
    }

    [Fact]
    public async Task A_setting_changed_during_a_GoTo_waits_for_its_end_and_leaves_it_its_side()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target) = Arrange("5b", GotoSide.KeepCurrent, latitude);
            using var _ = h;
            using var held = new ManualResetEventSlim();
            h.OnPause = _ =>
            {
                h.Run.Reset();
                held.Set();
            };
            var slew = h.Layer.SlewToCoordinatesAsync(target);
            held.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the slew never waited");
            var before = h.Layer.Options;
            var next = before with
            {
                TrackingLimitMarginMinutes = 20,
                Geometry = before.Geometry with { GotoSideNearMeridian = GotoSide.Normal, KeepSideMaxMoveDegrees = 3 }
            };

            h.Layer.Reconfigure(next);

            h.Layer.Slewing.ShouldBeTrue();
            h.Layer.Options.ShouldBe(before);
            h.OnPause = null;
            h.Run.Set();
            await slew.WaitAsync(TimeSpan.FromSeconds(30));
            Letter(h).ShouldBe('U');
            h.Elapse(1); // the next poll takes the change up
            h.Layer.Options.ShouldBe(next);
            h.Layer.SlewToCoordinates(target);
            Letter(h).ShouldBe('N');
        }
    }

    private static void EndsOn(string @case, string sides, Func<PointingOptions, PointingOptions>? more = null)
    {
        foreach (var (option, latitude) in Mounts())
        {
            var (h, target) = Arrange(@case, option, latitude, more);
            using var _ = h;

            h.Layer.SlewToCoordinates(target);

            Letter(h).ShouldBe(sides[(int)option], $"{@case} {option} {latitude}");
            h.ErrorArcseconds(target).ShouldBeLessThan(20);
            h.Faults.ShouldBeEmpty();
        }
    }

    private static IEnumerable<(GotoSide Option, double Latitude)> Mounts() =>
        from option in Enum.GetValues<GotoSide>() from latitude in Latitudes select (option, latitude);

    internal static LayerHarness Harness(
        GotoSide option, double latitude, double margin = 10, double trackingLimit = 10,
        Func<PointingOptions, PointingOptions>? more = null) =>
        new(latitude: latitude, options: built =>
        {
            var options = built with
            {
                TrackingLimitDegrees = trackingLimit,
                TrackingLimitMarginMinutes = margin,
                Geometry = built.Geometry with
                {
                    HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15, GotoSideNearMeridian = option
                }
            };
            return more?.Invoke(options) ?? options;
        });

    // The mount standing, tracking, where the case begins, and the target of its GoTo.
    private static (LayerHarness Harness, EquatorialCoordinates Target) Arrange(
        string @case, GotoSide option, double latitude, Func<PointingOptions, PointingOptions>? more = null)
    {
        // With a tracking limit of 10 degrees both sides have more than the margin ahead, and the guard cannot act.
        var h = Harness(
            option, latitude, @case == "7 no margin" ? 0 : 10, @case is "7" or "7 no margin" ? 0 : 10, more);
        var (from, hourAngle, declination) = @case switch
        {
            "1" => (Park(h), -0.5, 20.0),
            "2" => (Park(h), 0.5, 20),
            "3" => (h.Options.HomePosition, -5.0 / 60, 20),
            "4" => (Normal(h, -0.5), -0.5, 20),
            "4 back" => (Up(h, -0.5), -0.5, 20),
            "5a" => (Normal(h, -1.0 / 15), 1.0 / 15, 20),
            "5b" => (Up(h, 3.0 / 15), 5.0 / 15, 20),
            "7" or "7 no margin" or "7 allowance" => (Up(h, 13.0 / 15), 14.0 / 15, 20),
            "11" => (Up(h, 5.0 / 15), 5.0 / 15, 20),
            "12" => (Park(h), 11.5, 70),
            _ => throw new ArgumentOutOfRangeException(nameof(@case), @case, "No such case")
        };
        Stand(h, from);
        var target = At(h, hourAngle, declination);
        if (@case is "4" or "4 back")
        {
            var before = Letter(h);
            h.Layer.SideOfPier = Other(h.Layer.SideOfPier);
            h.WaitWhileSlewing();
            Letter(h).ShouldNotBe(before);
        }
        return (h, target);
    }

    // Without moving: the mount is told that it is there.
    internal static void Stand(LayerHarness h, AxisPosition at)
    {
        h.Layer.ReSyncToPark(at);
        h.Layer.Tracking = true;
    }

    // The south is the mirror: the same hour angle, and the declination negated. Hours, west positive.
    internal static AxisPosition Normal(LayerHarness h, double hourAngle, double declination = 20) =>
        h.Geometry.PrimaryFromHourAngle(hourAngle, Math.Sign(h.Geometry.Options.LatitudeDegrees) * declination);

    internal static AxisPosition Up(LayerHarness h, double hourAngle, double declination = 20) =>
        h.Geometry.Alternate(Normal(h, hourAngle, declination));

    // On the west side of the pier: axis 1 at 5.75 degrees and axis 2 at 130 in the north.
    private static AxisPosition Park(LayerHarness h) => Normal(h, -(12 - 23.0 / 60), 50);

    internal static EquatorialCoordinates At(LayerHarness h, double hourAngle, double declination = 20) =>
        h.At(hourAngle, Math.Sign(h.Geometry.Options.LatitudeDegrees) * declination);

    internal static PierSide Other(PierSide side) => side == PierSide.East ? PierSide.West : PierSide.East;

    // From the axes, not from the name of the pier side.
    internal static char Letter(LayerHarness h) => h.Geometry.IsCounterweightUp(h.Position()) ? 'U' : 'N';
}
