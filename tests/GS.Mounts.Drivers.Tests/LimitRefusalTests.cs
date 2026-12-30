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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A slew, a move or a flip refused because of a limit says which limit, in the whole of its message.</summary>
public sealed class LimitRefusalTests
{
    private static LayerHarness Mount(
        AlignmentMode mode, double lowest, double latitude = 51.5, AxisTravelSettings? travel = null) =>
        new(mode, latitude, s => s with { Limits = new LimitSettings(lowest, 20, 20), AxisTravel = travel });

    private static string Outside(string limit) => $"The target is outside the {limit} limit";

    private static void IsRefused(Action command, string words)
    {
        var refused = Should.Throw<SlewException>(command);
        refused.Message.ShouldBe(words);
        refused.Reason.ShouldBe(SlewFailure.Unreachable);
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 1, -45, "horizon")]
    [InlineData(AlignmentMode.AltAz, 0, 50, "axis 2")]
    [InlineData(AlignmentMode.Polar, 9, 70, "axis 1")]
    public void A_GoTo_out_of_reach_says_which_limit(
        AlignmentMode mode, double hourAngle, double declination, string limit)
    {
        using var h = Mount(mode, lowest: 0);
        h.Layer.Tracking = true;
        var target = h.At(hourAngle, declination);

        h.Layer.SlewProblem(target).ShouldBe(Outside(limit));
        IsRefused(() => { h.Layer.SlewToCoordinatesAsync(target); }, Outside(limit));
    }

    [Fact]
    public void A_slew_to_a_low_altitude_says_the_horizon()
    {
        using var h = Mount(AlignmentMode.GermanPolar, lowest: 10);

        IsRefused(() => h.Layer.SlewToAltAz(new(180, 5)), Outside("horizon"));
    }

    // Axis 1 may turn 100 degrees. The target is short of that by less than the sky turns during the slew, which is
    // of 100 degrees.
    [Fact]
    public void A_target_that_goes_out_of_reach_during_the_slew_says_which_limit()
    {
        using var h = Mount(AlignmentMode.Polar, lowest: -90, travel: new(100, -10, 80));
        h.Layer.ReSyncToPark(new AxisPosition(0, 20));
        h.Layer.Tracking = true;

        IsRefused(
            () => h.Layer.SlewToCoordinates(h.At(99.999 / 15, 20)), "The target left the axis 1 limit");
    }

    // From axis 1 at 90 degrees, axis 2 of a German mount turned down to 5 points it 4 degrees above the horizon.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5, -90, Axis.Axis1, -30, "east hour angle")]
    [InlineData(AlignmentMode.GermanPolar, -33, -90, Axis.Axis1, -30, "west hour angle")]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 10, Axis.Axis2, 5, "horizon")]
    [InlineData(AlignmentMode.AltAz, 51.5, -90, Axis.Axis2, 85, "axis 2")]
    [InlineData(AlignmentMode.Polar, 51.5, -90, Axis.Axis1, 150, "axis 1")]
    public void An_angle_past_a_limit_says_which(
        AlignmentMode mode, double latitude, double lowest, Axis axis, double degrees, string limit)
    {
        using var h = Mount(mode, lowest, latitude);

        IsRefused(() => { h.Layer.MoveAxisTo(axis, degrees); }, Outside(limit));
    }

    // No limit of a German mount is the reason, so none is named.
    [Fact]
    public void An_axis_wound_round_keeps_the_general_words()
    {
        using var h = Mount(AlignmentMode.GermanPolar, lowest: -90);

        IsRefused(
            () => { h.Layer.MoveAxisTo(Axis.Axis1, 450); }, "The target is outside the limits of the mount");
    }

    // Beyond 90 degrees the side is the opposite of the side of the sky: it is the limit the flipped mount would pass.
    [Theory]
    [InlineData(44, 18, "west")]
    [InlineData(44, -18, "east")]
    [InlineData(44, 100, "east")]
    [InlineData(44, -100, "west")]
    [InlineData(-44, 18, "west")]
    [InlineData(-44, -18, "east")]
    [InlineData(-44, 100, "east")]
    [InlineData(-44, -100, "west")]
    public void A_flip_refused_says_the_side(double latitude, double degreesWest, string side)
    {
        using var h = Harness(GotoSide.KeepCurrent, latitude);
        Stand(h, Normal(h, degreesWest / 15));
        var other = Other(h.Layer.SideOfPier);

        Should.Throw<InvalidOperationException>(() => h.Layer.SideOfPier = other)
            .Message.ShouldBe($"SideOfPier: {other} is outside the {side} hour angle limit");
    }

    // Stopped at a limit, the same move again went a little further each time: each was judged from where it began.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5, -90, Axis.Axis1, -4, "east hour angle")]
    [InlineData(AlignmentMode.GermanPolar, -33, -90, Axis.Axis1, -4, "west hour angle")]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 10, Axis.Axis2, -4, "horizon")]
    [InlineData(AlignmentMode.AltAz, 51.5, -90, Axis.Axis2, 4, "axis 2")]
    [InlineData(AlignmentMode.Polar, 51.5, -90, Axis.Axis1, 4, "axis 1")]
    public void A_move_further_past_a_limit_already_passed_is_refused_and_the_way_back_is_open(
        AlignmentMode mode, double latitude, double lowest, Axis axis, double rate, string limit)
    {
        using var h = Mount(mode, lowest, latitude);
        h.Layer.MoveAxis(axis, rate);
        h.ElapseUntilStoppedByALimit(100, step: 0.25);
        h.Elapse(2);
        var rest = h.Position();
        var fault = h.Layer.Fault;

        for (var again = 0; again < 3; again++)
            Should.Throw<InvalidOperationException>(() => h.Layer.MoveAxis(axis, rate))
                .Message.ShouldBe($"The move would go further past the {limit} limit");
        h.Elapse(2);

        h.Position().ShouldBe(rest);
        h.Layer.MoveRate(axis).ShouldBe(0);
        // The limit still stands as it was told: a refused move clears nothing.
        h.Layer.Fault.ShouldBe(fault);
        h.Faults.Count.ShouldBe(1);
        // A rate of nothing is always taken.
        h.Layer.MoveAxis(axis, 0);

        h.Layer.MoveAxis(axis, -rate);
        h.Elapse(1);

        var back = axis == Axis.Axis1 ? h.Position().Axis1Degrees : h.Position().Axis2Degrees;
        var was = axis == Axis.Axis1 ? rest.Axis1Degrees : rest.Axis2Degrees;
        ((back - was) * rate).ShouldBeLessThan(0);
        h.Faults.Count.ShouldBe(1);
    }

    [Fact]
    public void With_limits_off_a_move_past_a_limit_is_taken()
    {
        using var h = new LayerHarness(options: o => o with { LimitsOn = false });
        // Sixty degrees past the meridian, and further.
        h.Layer.ReSyncToPark(new AxisPosition(-60, 45));

        h.Layer.MoveAxis(Axis.Axis1, -4);

        h.Layer.MoveRate(Axis.Axis1).ShouldBe(-4);
    }
}
