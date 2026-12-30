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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Sync by redefining the axis positions, as GSServer does without an alignment model.</summary>
public sealed class MountSyncTests
{
    private const long Steps = 3_600_000; // 10,000 steps per degree
    private const double Lst = 5;

    private sealed class Mount : IAxisActuator
    {
        public double[] Degrees { get; } = [0, 0];
        public List<string> Calls { get; } = [];
        public Axis? SetFault { get; set; }
        public bool NeverStops { get; set; }
        private bool _setFaulted;

        /// <summary>Reads for which the first axis goes on moving a little.</summary>
        public int CoastReads { get; set; }

        public AxisPosition Position => new(Degrees[0], Degrees[1]);

        public AxisPosition Read()
        {
            // The read as the sync arrives, before anything is stopped, is not part of the running down.
            if (CoastReads > 0 && Calls.Contains("stop Axis1"))
            {
                CoastReads--;
                Degrees[0] += 0.0003;
            }
            return Position;
        }
        public long StepsPerRevolution(Axis axis) => Steps;
        public void Stop(Axis axis, bool instant) => Calls.Add($"stop {axis}");
        public AxisStatus GetAxisStatus(Axis axis) => new(false, !NeverStops, true);

        public void SetAxisPosition(Axis axis, long steps)
        {
            Calls.Add($"set {axis}");
            if (SetFault == axis && !_setFaulted)
            {
                _setFaulted = true;
                throw new IOException("lost");
            }
            Degrees[(int)axis] = steps * 360.0 / Steps;
        }

        public void EmergencyStopAll() => throw new NotSupportedException();
        public void SetAxisRate(Axis axis, double degreesPerSecond) => throw new NotSupportedException();
        public void MoveSteps(Axis axis, long steps) => throw new NotSupportedException();
        public void GoToSteps(Axis axis, long target) => throw new NotSupportedException();
    }

    private sealed class Fixture
    {
        public Mount Mount { get; } = new();
        public AxisGeometry Geometry { get; }
        public bool Tracking { get; set; }
        public bool Parked { get; set; }
        public MountSync Sync { get; }

        public Fixture(AlignmentMode mode = AlignmentMode.GermanPolar, double latitude = 51.5,
            double? limit = 30, bool? tracking = null, double hourAngleLimit = 0,
            GotoSide gotoSide = GotoSide.KeepCurrent)
        {
            Geometry = new AxisGeometry(new GeometryOptions(mode, latitude)
            {
                HourAngleLimitEastDegrees = hourAngleLimit, HourAngleLimitWestDegrees = hourAngleLimit,
                GotoSideNearMeridian = gotoSide
            });
            Tracking = tracking ?? mode != AlignmentMode.AltAz;
            Sync = new MountSync(Geometry, Mount, Mount.Read,
                operation => { if (Parked) throw new MountParkedException(operation); },
                () => Tracking,
                on => { Tracking = on; Mount.Calls.Add(on ? "tracking on" : "tracking off"); },
                (_, _) => true, limit);
        }

        public void PointAt(double hourAngle, double dec)
        {
            // The solution a slew would have taken: a fork cannot always reach the first one.
            var primary = Geometry.PrimaryFromHourAngle(hourAngle, dec);
            var mount = Geometry.SlewTarget(primary, new(0, 0)) ?? primary;
            Mount.Degrees[0] = mount.Axis1Degrees;
            Mount.Degrees[1] = mount.Axis2Degrees;
        }

        public EquatorialCoordinates Reading() => Geometry.ToEquatorial(Geometry.MountToApp(Mount.Position), Lst);
    }

    private static EquatorialCoordinates At(double hourAngle, double dec) => new(Angles.Normalize24(Lst - hourAngle), dec);

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 2)]
    [InlineData(AlignmentMode.GermanPolar, 51.5, -3)]
    [InlineData(AlignmentMode.GermanPolar, -33, 2)]
    [InlineData(AlignmentMode.Polar, 51.5, -1)]
    public void After_a_sync_the_mount_reads_the_synced_coordinates(AlignmentMode mode, double latitude, double ha)
    {
        var dec = latitude > 0 ? 20 : -20;
        var f = new Fixture(mode, latitude);
        f.PointAt(ha, dec);
        var target = At(ha + 0.2, dec + 3);

        f.Sync.ToEquatorial(target, Lst);

        var reading = f.Reading();
        (Angles.Normalize12(reading.RightAscensionHours - target.RightAscensionHours) * 15).ShouldBe(0, 1e-3);
        reading.DeclinationDegrees.ShouldBe(target.DeclinationDegrees, 1e-3);
    }

    [Theory]
    [InlineData(-0.1, 0.2, true)]   // from just east of the meridian to just west of it
    [InlineData(0.1, -0.2, true)]
    [InlineData(-1.0, 0.2, false)]  // both east
    [InlineData(2.0, 0.5, false)]   // both west
    public void No_sync_past_the_meridian_refuses_a_sync_to_its_other_side_and_changes_nothing(
        double ha, double change, bool refused)
    {
        // A fork: a German mount would have to flip to cross, which is another refusal.
        var f = new Fixture(AlignmentMode.Polar);
        f.Sync.NoSyncPastMeridian = true;
        f.PointAt(ha, 20);
        var before = f.Mount.Position;

        if (refused)
            Should.Throw<SyncRefusedException>(() => f.Sync.ToEquatorial(At(ha + change, 20), Lst))
                .Message.ShouldContain("meridian");
        else Should.NotThrow(() => f.Sync.ToEquatorial(At(ha + change, 20), Lst));

        if (refused) f.Mount.Position.ShouldBe(before);
    }

    [Fact]
    public void Without_the_switch_a_sync_may_cross_the_meridian()
    {
        var f = new Fixture(AlignmentMode.Polar);
        f.PointAt(-0.1, 20);

        Should.NotThrow(() => f.Sync.ToEquatorial(At(0.1, 20), Lst));
    }

    // A real controller can say it has stopped while the axis that was tracking is still running down.
    [Fact]
    public void A_sync_waits_for_an_axis_that_runs_on_after_the_mount_says_it_has_stopped()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        var rest = f.Mount.Degrees[0] + 3 * 0.0003;
        f.Mount.CoastReads = 3;
        var written = new List<CounterWrite>();
        f.Sync.Counters.Written = written.Add;
        SyncCapture? capture = null;
        f.Sync.Captured = c => capture = c;

        f.Sync.ToEquatorial(At(2, 21), Lst);

        written[0].StepsBefore.ShouldBe(f.Sync.Counters.Steps(Axis.Axis1, rest));
        // What it ran on by after saying it had stopped, for the log. The first of the reads came before the stop wait.
        capture!.CoastArcsec.ShouldBe(2 * 0.0003 * 3600, 1e-6);
    }

    [Fact]
    public void A_sync_is_refused_if_the_position_never_comes_to_rest()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        f.Mount.CoastReads = int.MaxValue;

        Should.Throw<SlewException>(() => f.Sync.ToEquatorial(At(2, 21), Lst));

        f.Mount.Calls.ShouldNotContain("set Axis1");
    }

    [Fact]
    public void A_sync_stops_tracking_and_the_axes_then_restores_tracking()
    {
        var f = new Fixture();
        f.PointAt(2, 20);

        f.Sync.ToEquatorial(At(2, 21), Lst);

        f.Mount.Calls.ShouldBe(["tracking off", "stop Axis1", "stop Axis2", "set Axis1", "set Axis2", "tracking on"]);
        f.Tracking.ShouldBeTrue();
    }

    [Theory]
    [InlineData(2.0, 51, true)]    // 31 degrees in declination
    [InlineData(2.0, 49, false)]
    [InlineData(4.1, 20, true)]    // 31.5 degrees in hour angle
    [InlineData(3.9, 20, false)]
    public void The_sync_limit_refuses_a_large_jump_before_anything_happens(double ha, double dec, bool refused)
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        var before = f.Mount.Position;

        if (refused)
        {
            Should.Throw<SyncRefusedException>(() => f.Sync.ToEquatorial(At(ha, dec), Lst));
            f.Mount.Calls.ShouldBeEmpty();
            f.Mount.Position.ShouldBe(before);
        }
        else
        {
            Should.NotThrow(() => f.Sync.ToEquatorial(At(ha, dec), Lst));
        }
    }

    [Fact]
    public void A_sync_onto_the_other_pointing_state_is_too_far()
    {
        var f = new Fixture();
        f.PointAt(0.1, 20);

        Should.Throw<SyncRefusedException>(() => f.Sync.ToEquatorial(At(-0.1, 20), Lst));
    }

    [Fact]
    public void Without_a_limit_any_distance_is_accepted()
    {
        var f = new Fixture(limit: null);
        f.PointAt(2, 20);

        Should.NotThrow(() => f.Sync.ToEquatorial(At(5, -60), Lst));
    }

    [Theory]
    [InlineData(24.01, 0)]
    [InlineData(-0.01, 0)]
    [InlineData(1, 90.01)]
    [InlineData(1, -90.01)]
    [InlineData(double.NaN, 0)]
    public void Impossible_coordinates_are_refused(double ra, double dec) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new Fixture().Sync.ToEquatorial(new(ra, dec), Lst));

    [Fact]
    public void A_parked_mount_cannot_sync()
    {
        var f = new Fixture { Parked = true };

        Should.Throw<MountParkedException>(() => f.Sync.ToEquatorial(At(2, 20), Lst));
        Should.Throw<MountParkedException>(() => f.Sync.ToHorizontal(new(100, 20)));
        f.Mount.Calls.ShouldBeEmpty();
    }

    [Fact] // ASCOM: equatorial syncs need tracking on, altazimuth syncs need it off
    public void Each_kind_of_sync_needs_the_right_tracking_state()
    {
        var still = new Fixture(tracking: false);
        still.PointAt(2, 20);
        Should.Throw<SyncRefusedException>(() => still.Sync.ToEquatorial(At(2, 20), Lst));
        var moving = new Fixture(AlignmentMode.AltAz, tracking: true);
        Should.Throw<SyncRefusedException>(() => moving.Sync.ToHorizontal(new(10, 10)));
    }

    [Theory]
    [InlineData(AlignmentMode.AltAz)]
    [InlineData(AlignmentMode.GermanPolar)]
    public void After_a_horizontal_sync_the_mount_reads_that_position(AlignmentMode mode)
    {
        var f = new Fixture(mode, tracking: false);
        var start = new HorizontalCoordinates(100, 30);
        var mount = f.Geometry.PrimaryFromHorizontal(start);
        f.Mount.Degrees[0] = mount.Axis1Degrees;
        f.Mount.Degrees[1] = mount.Axis2Degrees;

        f.Sync.ToHorizontal(new(105, 35));

        var reading = f.Geometry.ToHorizontal(f.Geometry.MountToApp(f.Mount.Position));
        reading.AzimuthDegrees.ShouldBe(105, 1e-3);
        reading.AltitudeDegrees.ShouldBe(35, 1e-3);
        f.Tracking.ShouldBeFalse();
    }

    [Theory]
    [InlineData(361, 0)]
    [InlineData(-0.1, 0)]
    [InlineData(0, 90.1)]
    public void Impossible_horizontal_coordinates_are_refused(double azimuth, double altitude) =>
        Should.Throw<ArgumentOutOfRangeException>(() =>
            new Fixture(tracking: false).Sync.ToHorizontal(new(azimuth, altitude)));

    [Fact]
    public void A_half_done_sync_is_undone_and_tracking_stays_off()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        var before = f.Mount.Position;
        f.Mount.SetFault = Axis.Axis2;

        Should.Throw<IOException>(() => f.Sync.ToEquatorial(At(2.2, 22), Lst));

        f.Mount.Degrees[0].ShouldBe(before.Axis1Degrees, 1e-3);
        f.Mount.Degrees[1].ShouldBe(before.Axis2Degrees, 1e-3);
        f.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_half_done_sync_reports_the_rollback_so_the_writes_net_to_nothing_and_the_failure()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        var writes = new List<CounterWrite>();
        var failed = new List<Axis>();
        var captures = 0;
        f.Sync.Counters.Written = writes.Add;
        f.Sync.Counters.Failed = failed.Add;
        f.Sync.Captured = _ => captures++;
        f.Mount.SetFault = Axis.Axis2;

        Should.Throw<IOException>(() => f.Sync.ToEquatorial(At(2.2, 22), Lst));

        writes.Select(w => w.Axis).ShouldBe([Axis.Axis1, Axis.Axis1]);
        (writes[0].StepsAfter - writes[0].StepsBefore + writes[1].StepsAfter - writes[1].StepsBefore).ShouldBe(0);
        failed.ShouldBe([Axis.Axis2]);
        captures.ShouldBe(0);
    }

    [Fact]
    public void A_sync_reports_what_it_measured_once_the_counters_are_written()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        SyncCapture? seen = null;
        f.Sync.Captured = c => seen = c;
        var client = new EquatorialCoordinates(7, 21);

        f.Sync.ToEquatorial(At(2.2, 22), Lst, client);

        seen.ShouldNotBeNull();
        seen.Client.ShouldBe(client);
        seen.Topocentric.ShouldBe(At(2.2, 22));
        seen.SiderealHours.ShouldBe(Lst);
        seen.Flipped.ShouldBeFalse();
        // The mount pointed at hour angle 2 h, declination 20; the target is at 2.2 h, 22.
        seen.DeltaHourAngle.ShouldBe(-0.2 * 15 * Math.PI / 180, 1e-6);
        seen.DeltaDeclination.ShouldBe(-2 * Math.PI / 180, 1e-6);
    }

    // Mount angles (200, 150) and (-20, 150) are beyond the flip limits with the counterweight up.
    [Theory]
    [InlineData(51.5, 200, 30.0)]
    [InlineData(51.5, 200, null)]
    [InlineData(51.5, -20, null)]
    [InlineData(-33.0, 200, null)]
    [InlineData(-33.0, -20, 30.0)]
    public void A_sync_past_a_flip_limit_keeps_the_mount_where_it_is(double latitude, double x, double? limit)
    {
        var f = new Fixture(latitude: latitude, limit: limit, tracking: true);
        (f.Mount.Degrees[0], f.Mount.Degrees[1]) = (x, 150);
        var at = f.Reading();
        var target = new EquatorialCoordinates(Angles.Normalize24(at.RightAscensionHours + 0.05), at.DeclinationDegrees);

        f.Sync.ToEquatorial(target, Lst);

        f.Mount.Degrees[1].ShouldBe(150, 1e-3);
        Math.Abs(f.Mount.Degrees[0] - x).ShouldBe(0.75, 1e-3);
        (Angles.Normalize12(f.Reading().RightAscensionHours - target.RightAscensionHours) * 15).ShouldBe(0, 1e-3);
    }

    // From 2 degrees east of the meridian with the counterweight down to 3 degrees west, inside the limits of 15. The
    // counterweight-down side there is half a turn away: a sync that took it would put the axes that far out.
    [Fact]
    public void A_sync_across_the_meridian_keeps_the_side_whatever_the_option()
    {
        foreach (var option in Enum.GetValues<GotoSide>())
        foreach (var latitude in new[] { 44.0, -44 })
        {
            var f = new Fixture(latitude: latitude, limit: null, hourAngleLimit: 15, gotoSide: option);
            var dec = latitude > 0 ? 20 : -20;
            var from = f.Geometry.PrimaryFromHourAngle(-2.0 / 15, dec);
            (f.Mount.Degrees[0], f.Mount.Degrees[1]) = (from.Axis1Degrees, from.Axis2Degrees);
            f.Geometry.IsCounterweightUp(f.Mount.Position).ShouldBeFalse();
            var side = f.Geometry.SideOfPier(f.Geometry.MountToApp(f.Mount.Position));
            var target = At(3.0 / 15, dec);

            f.Sync.ToEquatorial(target, Lst);

            Math.Abs(f.Mount.Degrees[0] - from.Axis1Degrees).ShouldBe(5, 1e-3, $"{option} {latitude}");
            f.Mount.Degrees[1].ShouldBe(from.Axis2Degrees, 1e-3);
            f.Geometry.SideOfPier(f.Geometry.MountToApp(f.Mount.Position)).ShouldBe(side);
            (Angles.Normalize12(f.Reading().RightAscensionHours - target.RightAscensionHours) * 15).ShouldBe(0, 1e-3);
        }
    }

    [Fact]
    public void Axes_that_will_not_stop_are_not_redefined()
    {
        var f = new Fixture();
        f.PointAt(2, 20);
        f.Mount.NeverStops = true;
        var sync = new MountSync(f.Geometry, f.Mount, () => f.Mount.Position, _ => { }, () => true, _ => { },
            (_, _) => true, 30, stopTimeout: TimeSpan.FromMilliseconds(100));

        Should.Throw<SlewException>(() => sync.ToEquatorial(At(2, 21), Lst));

        f.Mount.Calls.ShouldNotContain("set Axis1");
    }
}