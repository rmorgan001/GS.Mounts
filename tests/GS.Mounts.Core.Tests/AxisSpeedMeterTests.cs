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

    // An arrow let go of at a speed in degrees a second: the mount says at once that it is not slewing, and the axis
    // runs down over some seconds, to rest or to its tracking. The owner's EQ6 raised an alert so on 2026-12-31.
    private static List<AxisMotion> LetGo(
        double speed, double rampSeconds, double left, bool tracking, double poll, double until = 15)
    {
        const double stop = 3;
        var end = (tracking ? Sidereal / 3600 : 0) + left;
        double Degrees(double t)
        {
            if (t <= stop) return speed * t;
            var ramp = Math.Min(t - stop, rampSeconds);
            return speed * stop + speed * ramp + (end - speed) * ramp * ramp / (2 * rampSeconds)
                   + end * Math.Max(t - stop - rampSeconds, 0);
        }
        var meter = new AxisSpeedMeter();
        var seen = new List<AxisMotion>();
        for (var t = 0.0; t <= until; t += poll)
        {
            meter.Add(Snapshot(Start.AddSeconds(t), Degrees(t), 0, tracking,
                t < stop ? SlewState.RaDec : SlewState.None, pulsing: false), Sidereal, altAz: false);
            seen.Add(meter.Latest.Axis1.Motion);
        }
        return seen;
    }

    [Theory]
    [InlineData(3, 1.2, false, .25)]
    [InlineData(3, 2, false, .25)]
    [InlineData(3, 2, true, .25)]
    [InlineData(3, 4, false, .25)]
    [InlineData(3, 4, true, .05)]
    [InlineData(.5, 2, false, .5)]
    public void An_axis_running_down_after_a_stop_is_not_wrong(double speed, double ramp, bool tracking, double poll) =>
        LetGo(speed, ramp, left: 0, tracking, poll)
            .ShouldAllBe(m => m != AxisMotion.Unexpected && m != AxisMotion.OffRate);

    [Theory]
    [InlineData(3, 0.5, false, AxisMotion.Unexpected)]
    [InlineData(3, 0.01, false, AxisMotion.Unexpected)]
    [InlineData(3, 0.01, true, AxisMotion.OffRate)]
    [InlineData(3, 3, false, AxisMotion.Unexpected)] // it does not slow at all
    public void An_axis_that_slows_but_goes_on_moving_is_wrong(
        double speed, double left, bool tracking, AxisMotion expected) =>
        LetGo(speed, rampSeconds: 2, left, tracking, poll: .25)[^1].ShouldBe(expected);

    [Fact]
    public void A_slew_and_a_pulse_are_not_wrong()
    {
        Run(6, 10000, 10000, slew: SlewState.RaDec).Axis2.Motion.ShouldBe(AxisMotion.Slewing);
        Run(6, Sidereal * 1.5, tracking: true, pulsing: true).Axis1.Motion.ShouldBe(AxisMotion.Guiding);
    }

    // What ConformU did to the owner's simulator on 2026-12-25, which raised an alert: a right ascension rate taken
    // off, tracking switched off half a second after and on again a second after that. Each is the mount doing as it
    // is told, and the speed measured spans each change for a window after it.
    [Theory]
    [InlineData(.25, 0)]
    [InlineData(.25, .05)]
    [InlineData(.25, .1)]
    [InlineData(.25, .15)]
    [InlineData(.25, .2)]
    [InlineData(.05, 0)]
    [InlineData(.05, .02)]
    public void Changes_of_what_is_asked_that_follow_one_another_are_not_a_wrong_speed(double poll, double phase)
    {
        const double offset = -2.667, reset = 5, off = 5.456, on = 6.526;
        const double fast = Sidereal * (1 - offset);
        static double Arcseconds(double t) => fast * Math.Min(t, reset)
                                              + Sidereal * Math.Clamp(t - reset, 0, off - reset)
                                              + Sidereal * Math.Max(t - on, 0);
        var meter = new AxisSpeedMeter();

        var wrong = new List<double>();
        for (var i = 0; phase + i * poll <= 12; i++)
        {
            var t = phase + i * poll;
            var tracking = t < off || t >= on;
            meter.Add(Snapshot(Start.AddSeconds(t), Arcseconds(t) / 3600, 0, tracking, SlewState.None, false)
                with { RaRateOffset = t < reset ? offset : 0 }, Sidereal, altAz: false);
            if (meter.Latest.Axis1.Wrong) wrong.Add(t);
        }

        wrong.ShouldBeEmpty();
        meter.Latest.Axis1.Motion.ShouldBe(AxisMotion.Tracking);
    }

    // What ConformU did to the owner's EQ6 the same evening, which raised the alert on a real mount: it wrote six
    // right ascension rates a second apart, with tracking on throughout: none, a little either way, 40 arcseconds a
    // second either way, and none again. The mount did each as it was told.
    [Theory]
    [InlineData(.25, 0)]
    [InlineData(.25, .05)]
    [InlineData(.25, .1)]
    [InlineData(.25, .15)]
    [InlineData(.25, .2)]
    [InlineData(.05, 0)]
    [InlineData(.05, .02)]
    public void Rates_written_a_second_apart_are_not_a_wrong_speed(double poll, double phase)
    {
        (double From, double Offset)[] written =
            [(0, 0), (2.04, .0033), (3.08, -.0033), (4.11, 2.667), (5.15, -2.667), (6.19, 0)];
        double Offset(double t) => written.Last(w => w.From <= t).Offset;
        // Where the axis has got to: each rate for as long as it was asked.
        double Arcseconds(double t) => written
            .Select((w, i) => (w.From, To: i + 1 < written.Length ? written[i + 1].From : double.MaxValue, w.Offset))
            .Sum(w => Sidereal * (1 - w.Offset) * Math.Clamp(t - w.From, 0, w.To - w.From));
        var meter = new AxisSpeedMeter();

        var wrong = new List<double>();
        for (var i = 0; phase + i * poll <= 14; i++)
        {
            var t = phase + i * poll;
            meter.Add(Snapshot(Start.AddSeconds(t), Arcseconds(t) / 3600, 0, true, SlewState.None, false)
                with { RaRateOffset = Offset(t) }, Sidereal, altAz: false);
            if (meter.Latest.Axis1.Wrong) wrong.Add(t);
        }

        wrong.ShouldBeEmpty();
        meter.Latest.Axis1.Motion.ShouldBe(AxisMotion.Tracking);
    }

    [Fact]
    public void A_wrong_speed_that_has_lasted_stays_wrong_when_what_is_asked_changes()
    {
        var meter = new AxisSpeedMeter();
        Run(5, 3600, meter: meter).Axis1.Motion.ShouldBe(AxisMotion.Unexpected);

        var seen = new List<AxisMotion>();
        for (var t = 5.25; t <= 9; t += .25)
            seen.Add(Run(0, 3600, tracking: true, meter: meter, from: t).Axis1.Motion);

        seen.ShouldAllBe(m => m == AxisMotion.OffRate);
    }

    [Fact]
    public void An_axis_that_does_not_start_when_tracking_is_switched_on_is_wrong_once_it_lasts()
    {
        var meter = new AxisSpeedMeter();
        Run(3, 0, meter: meter).Axis1.Motion.ShouldBe(AxisMotion.Stopped);

        Run(1.5, 0, tracking: true, meter: meter, from: 3.25).Axis1.Wrong.ShouldBeFalse();
        Run(1.5, 0, tracking: true, meter: meter, from: 5).Axis1.Motion.ShouldBe(AxisMotion.OffRate);
    }

    // A client that follows a comet alters the rate a little every second: that is no reason to wait longer.
    [Fact]
    public void Small_changes_of_the_rate_asked_do_not_put_off_a_wrong_speed()
    {
        var meter = new AxisSpeedMeter();

        for (var i = 0; i <= 24; i++)
            meter.Add(Snapshot(Start.AddSeconds(i * .25), 0, 0, true, SlewState.None, false)
                with { RaRateOffset = i * .001 }, Sidereal, altAz: false);

        meter.Latest.Axis1.Motion.ShouldBe(AxisMotion.OffRate);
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
