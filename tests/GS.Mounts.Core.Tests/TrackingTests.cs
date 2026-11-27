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
/// Tracking rates. The main checks are physical: drive the axes at the computed rates and see that the
/// mount still points where it should. The signs agree with GSServer's simulator rules.
/// </summary>
public sealed class TrackingTests
{
    /// <summary>Hours of sidereal time that pass in one SI second.</summary>
    private const double SiderealHoursPerSecond = 15.0410671787 / 3600 / 15;

    private const double Sidereal = 15.0410671787 / 3600;

    private static AxisGeometry Geometry(AlignmentMode mode, double latitude, double east = 0, double west = 0) =>
        new(new GeometryOptions(mode, latitude)
        {
            HourAngleLimitEastDegrees = east, HourAngleLimitWestDegrees = west, UpperLimitYDegrees = 190
        });

    public static TheoryData<AlignmentMode, double, double, double> Pointings()
    {
        var data = new TheoryData<AlignmentMode, double, double, double>();
        foreach (var mode in new[] { AlignmentMode.GermanPolar, AlignmentMode.Polar })
        foreach (var latitude in new[] { 51.5, -33.0 })
        foreach (var hourAngle in new[] { -3.0, 2.0 })       // one on each pier side
        foreach (var dec in new[] { -20.0, 40.0 })
            data.Add(mode, latitude, hourAngle, dec);
        return data;
    }

    private static (double RaDrift, double DecDrift) Drive(
        AlignmentMode mode, double latitude, double hourAngle, double dec, TrackingState state, double seconds)
    {
        var geometry = Geometry(mode, latitude);
        const double lst = 5;
        var start = geometry.PrimaryFromHourAngle(hourAngle, dec);
        var before = geometry.ToEquatorial(geometry.MountToApp(start), lst);

        var rates = Tracking.EquatorialRates(geometry, start, state);
        var end = new AxisPosition(
            start.Axis1Degrees + rates.Axis1DegreesPerSecond * seconds,
            start.Axis2Degrees + rates.Axis2DegreesPerSecond * seconds);
        var after = geometry.ToEquatorial(geometry.MountToApp(end), lst + SiderealHoursPerSecond * seconds);

        return (Angles.Normalize12(after.RightAscensionHours - before.RightAscensionHours),
                after.DeclinationDegrees - before.DeclinationDegrees);
    }

    [Theory, MemberData(nameof(Pointings))]
    public void Sidereal_tracking_holds_the_position(AlignmentMode mode, double latitude, double ha, double dec)
    {
        var (ra, decDrift) = Drive(mode, latitude, ha, dec, new(true, TrackingRate.Sidereal), 600);

        ra.ShouldBe(0, 1e-9);
        decDrift.ShouldBe(0, 1e-9);
    }

    [Theory, MemberData(nameof(Pointings))]
    public void Rate_offsets_move_the_position_by_ASCOMs_definition(
        AlignmentMode mode, double latitude, double ha, double dec)
    {
        // RightAscensionRate: seconds of RA per sidereal second. DeclinationRate: arcseconds per second.
        var state = new TrackingState(true, TrackingRate.Sidereal, RaRateOffset: 0.02, DecRateOffset: 0.5);

        var (ra, decDrift) = Drive(mode, latitude, ha, dec, state, 600);

        var siderealSeconds = 600 * SiderealHoursPerSecond * 3600;
        (ra * 3600).ShouldBe(0.02 * siderealSeconds, 1e-6);
        (decDrift * 3600).ShouldBe(0.5 * 600, 1e-6);
    }

    [Theory]
    [InlineData(TrackingRate.Lunar, 14.685)]
    [InlineData(TrackingRate.Solar, 15.0)]
    [InlineData(TrackingRate.King, 15.0369)]
    public void Other_rates_drift_against_the_stars_and_ignore_the_offsets(TrackingRate rate, double arcseconds)
    {
        var state = new TrackingState(true, rate, RaRateOffset: 0.5, DecRateOffset: 5);

        var (ra, decDrift) = Drive(AlignmentMode.GermanPolar, 51.5, 2, 20, state, 3600);

        (ra * 15).ShouldBe((15.0410671787 - arcseconds) * 3600 / 3600, 1e-9);
        decDrift.ShouldBe(0, 1e-9);
    }

    [Theory]
    [InlineData(51.5, 2, Sidereal)]     // GSServer: positive in the north
    [InlineData(-33.0, 2, -Sidereal)]   // negative in the south
    public void The_hour_axis_turns_the_GSServer_way(double latitude, double ha, double expected)
    {
        var geometry = Geometry(AlignmentMode.GermanPolar, latitude);

        var rates = Tracking.EquatorialRates(
            geometry, geometry.PrimaryFromHourAngle(ha, 10), new(true, TrackingRate.Sidereal));

        rates.Axis1DegreesPerSecond.ShouldBe(expected, 1e-12);
        rates.Axis2DegreesPerSecond.ShouldBe(0);
    }

    [Fact]
    public void Tracking_off_means_no_motion_whatever_the_offsets()
    {
        var geometry = Geometry(AlignmentMode.GermanPolar, 51.5);
        var state = new TrackingState(false, TrackingRate.Sidereal, 1, 1);

        Tracking.EquatorialRates(geometry, new(30, 20), state).ShouldBe(new AxisRates(0, 0));
    }

    [Fact]
    public void Equatorial_rates_are_refused_for_an_altazimuth_mount() =>
        Should.Throw<InvalidOperationException>(() => Tracking.EquatorialRates(
            Geometry(AlignmentMode.AltAz, 51.5), new(0, 0), new(true, TrackingRate.Sidereal)));

    [Theory]
    [InlineData(51.5, -3, 20, TrackingRate.Sidereal, 0, 0)]
    [InlineData(51.5, 0.01, 10, TrackingRate.Sidereal, 0, 0)]   // crossing the south point
    [InlineData(51.5, 12.0, 70, TrackingRate.Sidereal, 0, 0)]   // crossing north, where azimuth wraps
    [InlineData(-33.0, 2, -60, TrackingRate.Sidereal, 0, 0)]
    [InlineData(51.5, 2, 30, TrackingRate.Lunar, 0, 0)]
    [InlineData(51.5, 2, 30, TrackingRate.Sidereal, 0.02, 0.5)]
    public void Altazimuth_tracking_follows_the_target(
        double latitude, double ha, double dec, TrackingRate rate, double raOffset, double decOffset)
    {
        var geometry = Geometry(AlignmentMode.AltAz, latitude);
        var begin = new DateTime(2026, 3, 1, 22, 0, 0, DateTimeKind.Utc);
        double Lst(DateTime utc) => 5 + (utc - begin).TotalSeconds * SiderealHoursPerSecond;
        var target = new EquatorialCoordinates(Angles.Normalize24(5 - ha), dec);
        var state = new TrackingState(true, rate, raOffset, decOffset);
        var tracker = new AltAzTracker(geometry, target, begin, state, Lst);
        var position = geometry.PrimaryFromHourAngle(ha, dec);
        var step = TimeSpan.FromSeconds(2.5);

        for (var i = 0; i < 240; i++) // ten minutes
        {
            var rates = tracker.Rates(begin + i * step, position, step);
            Math.Abs(rates.Axis1DegreesPerSecond).ShouldBeLessThan(0.2);
            position = new(position.Axis1Degrees + rates.Axis1DegreesPerSecond * step.TotalSeconds,
                position.Axis2Degrees + rates.Axis2DegreesPerSecond * step.TotalSeconds);
        }

        var end = begin + 240 * step;
        var actual = geometry.ToEquatorial(geometry.MountToApp(position), Lst(end));
        var drift = (15.0410671787 - TrackingRates.ArcsecondsPerSecond(rate)) * 600 / 3600 / 15;
        var expectedRa = target.RightAscensionHours + drift + raOffset * 600 * SiderealHoursPerSecond;
        (Angles.Normalize12(actual.RightAscensionHours - expectedRa) * 15 * 3600).ShouldBe(0, 0.1);
        ((actual.DeclinationDegrees - (dec + decOffset * 600 / 3600)) * 3600).ShouldBe(0, 0.1);
    }

    [Fact]
    public void Near_the_zenith_the_rates_are_limited()
    {
        var geometry = Geometry(AlignmentMode.AltAz, 51.5);
        var now = new DateTime(2026, 3, 1, 22, 0, 0, DateTimeKind.Utc);
        var tracker = new AltAzTracker(geometry, new(5, 51.5001), now, new(true, TrackingRate.Sidereal),
            _ => 5, maximumRate: 4);

        var rates = tracker.Rates(now, new(-90, 89.999), TimeSpan.FromSeconds(2.5));

        Math.Abs(rates.Axis1DegreesPerSecond).ShouldBe(4);
    }

    [Fact]
    public void An_altazimuth_tracker_that_is_off_does_not_move()
    {
        var geometry = Geometry(AlignmentMode.AltAz, 51.5);
        var now = new DateTime(2026, 3, 1, 22, 0, 0, DateTimeKind.Utc);
        var tracker = new AltAzTracker(geometry, new(5, 20), now, new(false, TrackingRate.Sidereal), _ => 5);

        tracker.Rates(now, new(0, 0), TimeSpan.FromSeconds(2.5)).ShouldBe(new AxisRates(0, 0));
    }

    // East limit 5 degrees, west limit 15 degrees, tracking from each side.
    [Theory]
    [InlineData(51.5, 2.0, false, false)]    // normal pointing state, well west
    [InlineData(51.5, -2.0, false, false)]   // normal pointing state, well east
    [InlineData(51.5, -0.9, false, false)]
    [InlineData(51.5, 0.9, true, false)]     // flipped side taken 13.5 degrees past the meridian
    [InlineData(51.5, 1.1, true, true)]      // 16.5 degrees past
    [InlineData(-33.0, 0.9, true, false)]
    [InlineData(-33.0, 1.1, true, true)]
    public void The_tracking_limit_follows_the_pointing_state(
        double latitude, double hourAngleNow, bool stayedOnEasternState, bool past)
    {
        var geometry = Geometry(AlignmentMode.GermanPolar, latitude, east: 5, west: 15);
        // A mount that began tracking east of the meridian keeps that pointing state as the target crosses.
        var dec = latitude > 0 ? 20 : -20;
        var position = geometry.PrimaryFromHourAngle(hourAngleNow, dec);
        if (stayedOnEasternState) position = geometry.Alternate(position);

        Tracking.IsPastHourAngleLimit(geometry, position, localSiderealHours: 5).ShouldBe(past);
    }

    [Fact]
    public void Only_German_mounts_have_an_hour_angle_tracking_limit() =>
        Tracking.IsPastHourAngleLimit(Geometry(AlignmentMode.Polar, 51.5), new(170, 20), 5).ShouldBeFalse();
}