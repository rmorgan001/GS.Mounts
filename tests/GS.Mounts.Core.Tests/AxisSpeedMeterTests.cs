/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

public class AxisSpeedMeterTests
{
    private const double Sidereal = 15.0410671787;
    private static readonly DateTime Start = new(2026, 12, 16, 20, 0, 0, DateTimeKind.Utc);

    // Reads a mount four times a second for some seconds, its axes turning at the given arcseconds a second.
    private static (AxisReading Axis1, AxisReading Axis2) Run(
        double seconds, double axis1, double axis2 = 0, bool tracking = false, SlewState slew = SlewState.None,
        bool pulsing = false, AxisSpeedMeter? meter = null, double from = 0, double wrapAt = 0)
    {
        meter ??= new AxisSpeedMeter();
        for (var t = from; t <= from + seconds; t += .25)
            meter.Add(Snapshot(Start.AddSeconds(t), wrapAt + axis1 * t / 3600, axis2 * t / 3600, tracking, slew, pulsing),
                Sidereal, altAz: false);
        return meter.Latest;
    }

    private static MountSnapshot Snapshot(
        DateTime at, double axis1, double axis2, bool tracking, SlewState slew, bool pulsing) => new(
        1, 0, 0, at, new AxisSample(0, axis1 % 360, 0, default), new AxisSample(0, axis2, 0, default), default,
        default, 0, PierSide.East, tracking, TrackingRate.Sidereal, 0, 0, slew, false, false, pulsing, false,
        LinkState.Connected, null);

    [Fact]
    public void Tracking_at_the_set_speed_reads_as_tracking()
    {
        var (ra, dec) = Run(5, Sidereal, tracking: true);

        ra.Motion.ShouldBe(AxisMotion.Tracking);
        ra.Sidereal!.Value.ShouldBe(1, .001);
        dec.Motion.ShouldBe(AxisMotion.Stopped);
    }

    [Fact]
    public void An_axis_moving_while_the_mount_says_it_is_still_is_wrong_once_it_lasts()
    {
        var meter = new AxisSpeedMeter();

        Run(2, 3600, meter: meter).Axis1.Wrong.ShouldBeFalse();
        var (ra, dec) = Run(2, 3600, meter: meter, from: 2.25);

        ra.Motion.ShouldBe(AxisMotion.Unexpected);
        dec.Wrong.ShouldBeFalse();
    }

    // A poll that fails puts out the last sample again, with its time, give or take what setting the clock's anchor
    // afresh moves it by.
    [Theory]
    [InlineData(0)]
    [InlineData(-200)]
    [InlineData(200)]
    public void A_sample_put_out_again_does_not_start_the_measurement_over(long shiftTicks)
    {
        var meter = new AxisSpeedMeter();
        MountSnapshot At(double t) =>
            Snapshot(Start.AddSeconds(t), 180 * t / 3600, 0, tracking: false, SlewState.None, pulsing: false);

        var seen = new List<AxisMotion>();
        var last = At(0);
        for (var i = 0; i <= 80; i++)
        {
            var now = i % 8 == 7 ? last with { SampleUtc = last.SampleUtc.AddTicks(shiftTicks) } : At(i * .25);
            meter.Add(now, Sidereal, altAz: false);
            if (i % 8 != 7) last = now;
            seen.Add(meter.Latest.Axis1.Motion);
        }

        // It goes red, and stays red through every lost poll after.
        var red = seen.IndexOf(AxisMotion.Unexpected);
        red.ShouldBeInRange(0, 20);
        seen.Skip(red).ShouldAllBe(m => m == AxisMotion.Unexpected);
    }

    [Fact]
    public void A_clock_put_back_starts_the_measurement_over()
    {
        var meter = new AxisSpeedMeter();
        Run(5, 3600, meter: meter).Axis1.Wrong.ShouldBeTrue();

        meter.Add(Snapshot(Start.AddSeconds(-60), 0, 0, false, SlewState.None, false), Sidereal, altAz: false);

        meter.Latest.Axis1.ShouldBe(new AxisReading(null, AxisMotion.Stopped));
    }

    [Theory]
    [InlineData(0, 0, AxisMotion.OffRate)]
    [InlineData(Sidereal, 100, AxisMotion.Tracking)]
    public void Tracking_that_is_not_what_was_asked_is_wrong(double axis1, double axis2, AxisMotion expected1)
    {
        var (ra, dec) = Run(6, axis1, axis2, tracking: true);

        ra.Motion.ShouldBe(expected1);
        dec.Motion.ShouldBe(axis2 == 0 ? AxisMotion.Stopped : AxisMotion.Unexpected);
    }

    [Fact]
    public void A_slew_and_a_pulse_are_not_wrong()
    {
        Run(6, 10000, 10000, slew: SlewState.RaDec).Axis2.Motion.ShouldBe(AxisMotion.Slewing);
        Run(6, Sidereal * 1.5, tracking: true, pulsing: true).Axis1.Motion.ShouldBe(AxisMotion.Guiding);
    }

    [Fact]
    public void An_axis_passing_360_degrees_is_not_read_as_going_all_the_way_back()
    {
        var (ra, _) = Run(5, Sidereal, tracking: true, wrapAt: 359.99);

        ra.DegreesPerSecond!.Value.ShouldBe(Sidereal / 3600, 1e-6);
    }

    [Theory]
    [InlineData(52.0)]
    [InlineData(-33.0)]
    public void Tracking_brings_a_German_mount_to_the_limit_ahead_of_it(double latitude)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = 10, HourAngleLimitWestDegrees = 20
        });
        // Tracking turns axis 1 forwards in the north and backwards in the south.
        var step = latitude < 0 ? -1.0 : 1.0;
        const double from = 90;

        var ahead = geometry.DegreesAheadToHourAngleLimit(from, 0);

        ahead.ShouldBeGreaterThan(0);
        geometry.PastHourAngleLimit(from + step * ahead).ShouldBe(0, 1e-9);
        geometry.PastHourAngleLimit(from + step * (ahead + 1)).ShouldBe(1, 1e-9);
        geometry.DegreesAheadToHourAngleLimit(from, 5).ShouldBe(ahead + 5, 1e-9);
    }
}

public class LimitHeadroomTests
{
    // East limit 10 degrees, west limit 20; axis 1 is on the meridian at 0 and 180.
    [Theory]
    [InlineData(52.0, 5, LimitKind.HourAngleEast, 15)]
    [InlineData(52.0, 190, LimitKind.HourAngleWest, 10)]
    [InlineData(-33.0, 5, LimitKind.HourAngleWest, 25)]
    [InlineData(-33.0, 190, LimitKind.HourAngleEast, 0)]
    public void The_nearest_hour_angle_limit_is_named_with_its_distance(
        double latitude, double axis1, LimitKind kind, double degrees)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = 10, HourAngleLimitWestDegrees = 20
        });

        var nearest = LimitExcess.Nearest(geometry, new AxisPosition(axis1, 45), null, false, 0)!.Value;

        nearest.Kind.ShouldBe(kind);
        nearest.Degrees.ShouldBe(degrees, 1e-9);
    }
}
