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

/// <summary>The drift alignment's arithmetic: the fit, the error, the advice and the targets.</summary>
public sealed class DriftMathTests
{
    private static DriftSample[] Line(double slopePerMinute, double offset, int count = 19) =>
        [.. Enumerable.Range(0, count).Select(i => new DriftSample(i * 10.0, offset + slopePerMinute * i * 10 / 60))];

    [Fact]
    public void A_straight_line_gives_its_slope_and_start()
    {
        var fit = DriftFit.Of(Line(-2.5, 4))!;

        fit.SlopeArcsecondsPerMinute.ShouldBe(-2.5, 1e-9);
        fit.InterceptArcseconds.ShouldBe(4, 1e-9);
        fit.RSquared.ShouldBe(1, 1e-9);
        fit.Noisy.ShouldBeFalse();
        fit.SpanMinutes.ShouldBe(3, 1e-9);
        fit.At(60).ShouldBe(1.5, 1e-9);
    }

    [Fact]
    public void A_scatter_gives_the_least_squares_line_as_numpy_has_it()
    {
        // numpy.polyfit and corrcoef for these five points: slope 0.85, intercept 0.1, R squared 0.870482, SE 0.189297.
        var fit = DriftFit.Of(
            [new(0, 0), new(60, 1), new(120, 1.5), new(180, 3.5), new(240, 3)])!;

        fit.SlopeArcsecondsPerMinute.ShouldBe(0.85, 1e-9);
        fit.InterceptArcseconds.ShouldBe(0.1, 1e-9);
        fit.RSquared.ShouldBe(0.8704819, 1e-6);
        fit.SlopeStandardError.ShouldBe(0.1892969, 1e-6);
    }

    [Fact]
    public void Noise_with_no_trend_is_flagged_as_noisy()
    {
        var jitter = new[] { 1.0, -1.2, 0.8, -0.9, 1.1, -1.0, 0.7, -0.8, 1.2, -1.1 };
        var fit = DriftFit.Of([.. jitter.Select((v, i) => new DriftSample(i * 18.0, v))])!;

        fit.Noisy.ShouldBeTrue();
        fit.RSquared.ShouldBeLessThan(0.5);
    }

    [Fact]
    public void A_flat_measurement_is_a_perfect_fit_with_no_drift()
    {
        var fit = DriftFit.Of(Line(0, 3))!;

        (fit.SlopeArcsecondsPerMinute, fit.RSquared).ShouldBe((0, 1));
    }

    [Fact]
    public void Too_few_samples_or_one_moment_give_no_fit()
    {
        DriftFit.Of([new(0, 1), new(10, 2)]).ShouldBeNull();
        DriftFit.Of([new(5, 1), new(5, 2), new(5, 3)]).ShouldBeNull();
    }

    [Fact]
    public void The_factor_is_one_over_the_drift_an_arc_minute_of_error_makes()
    {
        // An azimuth error of 1' drifts the star by 1' x 2 pi / (one sidereal day in minutes) a minute at declination 0.
        var driftPerArcminute = 60 * 2 * Math.PI / 1436.0682;

        PolarError.ArcminutesPerDrift.ShouldBe(1 / driftPerArcminute, 0.005);
    }

    [Theory]
    [InlineData(1, 1, 3.81)]
    [InlineData(-2, 1, 7.62)]
    [InlineData(1, 0.5, 7.62)]
    [InlineData(0, 1, 0)]
    public void The_error_is_3_81_times_the_drift_over_how_much_of_it_the_star_shows(double drift, double shows, double arcminutes) =>
        PolarError.FromDrift(drift, shows).ShouldBe(arcminutes, 1e-9);

    [Fact]
    public void A_star_that_shows_none_of_an_error_gives_no_figure() =>
        double.IsPositiveInfinity(PolarError.FromDrift(1, 0)).ShouldBeTrue();

    // Declination drift is the altitude error times sin H plus the azimuth error times cos H.
    [Theory]
    [InlineData(false, 0, 1)]
    [InlineData(false, 1, 0.9659258)]
    [InlineData(true, 6, 1)]
    [InlineData(true, -3.7781981, 0.835548)]
    [InlineData(true, 2, 0.5)]
    public void Each_error_shows_by_the_hour_angle(bool altitude, double hourAngle, double shows) =>
        PolarError.Shows(altitude, hourAngle).ShouldBe(shows, 1e-5);

    // A measurement of a star that shows all of the error: the slope, as the error it stands for.
    private static PolarReading Slope(double slope, double standardError) =>
        PolarError.Signed(new DriftFit(20, slope, 0, 0.9, standardError, 3), false, 0);

    private static DriftFit Fit(double slope, double standardError) => new(20, slope, 0, 0.9, standardError, 3);

    [Fact]
    public void A_measurement_is_the_error_at_its_own_hour_angle_with_its_noise_scaled_the_same()
    {
        var east = PolarError.Signed(Fit(2, 0.05), true, -4);
        east.Arcminutes.ShouldBe(-3.81 * 2 / Math.Sin(Math.PI / 3), 1e-9);
        east.StandardError.ShouldBe(3.81 * 0.05 / Math.Sin(Math.PI / 3), 1e-9);
        Math.Abs(east.Arcminutes).ShouldBe(PolarError.FromDrift(2, PolarError.Shows(true, -4)), 1e-9);

        var south = PolarError.Signed(Fit(-2, 0.05), false, 1);
        south.Arcminutes.ShouldBe(-3.81 * 2 / Math.Cos(Math.PI / 12), 1e-9);
        south.StandardError.ShouldBe(3.81 * 0.05 / Math.Cos(Math.PI / 12), 1e-9);
    }

    // The same error drifts a star faster the more of it the star shows: that is not a turn of the knob.
    [Theory]
    [InlineData(true, -3.2, -3.78)]
    [InlineData(true, 4.4, 3.78)]
    [InlineData(true, -3.8, -3.3)]
    [InlineData(false, 0.6, 0.02)]
    public void One_error_measured_at_two_hour_angles_is_no_change(bool altitude, double first, double second)
    {
        DriftFit Of(double hours) => Fit(8 * PolarError.Shows(altitude, hours) / 3.81, 0.02);
        Math.Abs(Of(first).SlopeArcsecondsPerMinute - Of(second).SlopeArcsecondsPerMinute).ShouldBeGreaterThan(0.01);

        PolarError.Compare(PolarError.Signed(Of(first), altitude, first), PolarError.Signed(Of(second), altitude, second))
            .ShouldBe(NudgeAdvice.Unclear);
    }

    // An altitude star on the other side of the meridian drifts the other way under the same error.
    [Fact]
    public void A_star_on_the_other_side_of_the_meridian_has_not_gone_past()
    {
        var east = PolarError.Signed(Fit(-1.8, 0.02), true, -3.78);
        var west = PolarError.Signed(Fit(1.8, 0.02), true, 3.78);

        PolarError.Compare(east, west).ShouldBe(NudgeAdvice.Unclear);
    }

    [Fact]
    public void A_star_that_shows_none_of_the_error_gives_no_advice() =>
        PolarError.Compare(PolarError.Signed(Fit(2, 0.05), true, 0), Slope(1, 0.05)).ShouldBe(NudgeAdvice.Unclear);

    [Fact]
    public void A_drift_that_got_smaller_says_keep_turning()
    {
        PolarError.Compare(Slope(2, 0.05), Slope(1, 0.05)).ShouldBe(NudgeAdvice.KeepTurning);
        PolarError.Compare(Slope(-2, 0.05), Slope(-0.5, 0.05)).ShouldBe(NudgeAdvice.KeepTurning);
    }

    // The drift changing sign means the knob has gone past the pole: smaller or not, the way on is back.
    [Theory]
    [InlineData(2, -1)]
    [InlineData(2, -2)]
    [InlineData(2, -3)]
    [InlineData(-1.5, 0.6)]
    public void A_drift_that_changed_sign_says_the_knob_has_gone_past(double before, double after) =>
        PolarError.Compare(Slope(before, 0.05), Slope(after, 0.05)).ShouldBe(NudgeAdvice.Overshot);

    // Until the review of 2026-12-24 this asserted "keep turning" for the first and "no clear change" for the second.
    [Fact]
    public void A_sign_inside_the_noise_is_not_a_change_of_sign_and_not_a_reason_to_turn_on()
    {
        PolarError.Compare(Slope(2, 0.2), Slope(-0.1, 0.2)).ShouldBe(NudgeAdvice.AsNearAsMeasured);
        PolarError.Compare(Slope(0.1, 0.2), Slope(-0.1, 0.2)).ShouldBe(NudgeAdvice.AsNearAsMeasured);
    }

    // The review's case: past zero by one and a half of its own standard errors. The knob is at the place or just past it.
    [Theory]
    [InlineData(2, -0.3, 0.2)]
    [InlineData(2, 0.3, 0.2)]
    [InlineData(-2, 0.05, 0.05)]
    [InlineData(8, 3, 2)]
    public void An_error_that_cannot_be_told_from_none_never_says_keep_turning(double before, double after, double standardError) =>
        PolarError.Compare(Slope(before, 0.2), Slope(after, standardError)).ShouldBe(NudgeAdvice.AsNearAsMeasured);

    // Just outside its own noise on either side, the old answers stand.
    [Fact]
    public void An_error_just_outside_its_own_noise_is_still_told_as_before()
    {
        PolarError.Compare(Slope(2, 0.2), Slope(0.5, 0.2)).ShouldBe(NudgeAdvice.KeepTurning);
        PolarError.Compare(Slope(2, 0.2), Slope(-0.5, 0.2)).ShouldBe(NudgeAdvice.Overshot);
    }

    [Fact]
    public void A_drift_that_got_larger_says_turn_the_other_way() =>
        PolarError.Compare(Slope(1, 0.05), Slope(2, 0.05)).ShouldBe(NudgeAdvice.TurnOtherWay);

    [Fact]
    public void A_change_inside_the_noise_is_not_told()
    {
        PolarError.Compare(Slope(2, 0.2), Slope(1.8, 0.2)).ShouldBe(NudgeAdvice.Unclear);
        PolarError.Compare(Slope(2, 0.2), Slope(2.3, 0.2)).ShouldBe(NudgeAdvice.Unclear);
    }

    [Fact]
    public void The_azimuth_star_is_on_the_meridian_towards_the_elevated_pole()
    {
        var north = DriftTargets.Azimuth(51.5, 6.25, 10);
        (north.RightAscensionHours, north.DeclinationDegrees, north.HourAngleHours).ShouldBe((6.25, 10, 0));
        north.AltitudeDegrees.ShouldBe(48.5, 1e-9);
        north.AzimuthDegrees.ShouldBe(180);

        var south = DriftTargets.Azimuth(-35, 23.5, 10);
        (south.DeclinationDegrees, south.AltitudeDegrees, south.AzimuthDegrees).ShouldBe((-10, 65, 0));
    }

    [Fact]
    public void A_sidereal_time_past_24_wraps()
    {
        DriftTargets.Azimuth(40, 24.5, 5).RightAscensionHours.ShouldBe(0.5, 1e-9);
    }

    [Fact]
    public void The_altitude_star_is_at_the_height_on_its_side_as_an_independent_calculation_has_it()
    {
        // Latitude 51.5, declination 0, altitude 20: hour angle 56.67297 degrees (3.77820 h), azimuth 117.2306 degrees.
        var east = DriftTargets.Altitude(51.5, 10, HorizonSide.East, 0, 20)!.Value;
        var west = DriftTargets.Altitude(51.5, 10, HorizonSide.West, 0, 20)!.Value;

        east.HourAngleHours.ShouldBe(-3.7781981, 1e-6);
        east.RightAscensionHours.ShouldBe(13.7781981, 1e-6);
        east.AzimuthDegrees.ShouldBe(117.2306, 1e-3);
        west.HourAngleHours.ShouldBe(3.7781981, 1e-6);
        west.RightAscensionHours.ShouldBe(6.2218019, 1e-6);
        west.AzimuthDegrees.ShouldBe(360 - 117.2306, 1e-3);
        (east.DeclinationDegrees, east.AltitudeDegrees).ShouldBe((0, 20));
    }

    [Fact]
    public void The_horizon_is_added_to_the_height()
    {
        var target = DriftTargets.Altitude(40, 0, HorizonSide.West, 14, 20)!.Value;

        target.AltitudeDegrees.ShouldBe(34);
        // Checked the way round: the altitude of declination 0 at that hour angle.
        var h = target.HourAngleHours * 15 * Math.PI / 180;
        var altitude = Math.Asin(Math.Cos(40 * Math.PI / 180) * Math.Cos(h)) * 180 / Math.PI;
        altitude.ShouldBe(34, 1e-9);
    }

    [Theory]
    [InlineData(60, 0, 40)]
    [InlineData(0, 0, 70)]
    [InlineData(45, 20, 41)]
    [InlineData(90, 0, 20)]
    [InlineData(40, 0, 0)]
    public void An_altitude_the_equator_does_not_reach_or_above_the_highest_allowed_has_no_target(
        double latitude, double horizon, double height) =>
        DriftTargets.Altitude(latitude, 0, HorizonSide.East, horizon, height).ShouldBeNull();

    [Fact]
    public void The_side_with_the_lower_horizon_is_chosen()
    {
        var choice = DriftTargets.ChooseSide(51.5, eastHorizonDegrees: 25, westHorizonDegrees: 10, heightDegrees: 20);

        (choice.Side, choice.HorizonDegrees, choice.TargetDegrees).ShouldBe((HorizonSide.West, 10.0, 30.0));
        DriftTargets.ChooseSide(51.5, 5, 10, 20).Side.ShouldBe(HorizonSide.East);
    }

    [Fact]
    public void A_flat_horizon_is_a_tie_that_goes_to_the_side_further_from_its_limit()
    {
        DriftTargets.ChooseSide(51.5, 0, 0, 20, eastMarginDegrees: 5, westMarginDegrees: 30).Side.ShouldBe(HorizonSide.West);
        DriftTargets.ChooseSide(51.5, 0, 0, 20, eastMarginDegrees: 30, westMarginDegrees: 5).Side.ShouldBe(HorizonSide.East);
        DriftTargets.ChooseSide(51.5, 0, 0, 20, eastMarginDegrees: 10, westMarginDegrees: 10).Side.ShouldBe(HorizonSide.East);
        DriftTargets.ChooseSide(51.5, 0, 0, 20).Side.ShouldBe(HorizonSide.East, "no limits is no difference");
    }

    [Fact]
    public void A_side_that_cannot_be_reached_leaves_the_other_and_neither_says_why()
    {
        // The east horizon is high enough to put the target past the highest allowed; the west is not.
        var west = DriftTargets.ChooseSide(45, eastHorizonDegrees: 45, westHorizonDegrees: 5, heightDegrees: 20);
        west.Side.ShouldBe(HorizonSide.West);

        var none = DriftTargets.ChooseSide(60, 0, 0, 40);
        (none.Side, none.Problem).ShouldBe((null, SideProblem.TooHigh));
    }
}
