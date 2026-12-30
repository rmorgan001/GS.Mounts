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
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Coarse slew, corrections, limits, timeout and cancellation (spec sections 9.2 and 15).</summary>
public sealed class SlewPlannerTests
{
    private const long StepsPerRevolution = 3_600_000; // 10,000 steps per degree

    /// <summary>Axes that travel towards their target at a fixed rate as fake time passes.</summary>
    private sealed class FakeMount(FakeTimeProvider time, double rate = 4) : IAxisActuator
    {
        private readonly double[] _position = new double[2];
        private readonly double[] _target = new double[2];
        private long _updated = time.GetTimestamp();

        public List<string> Calls { get; } = [];
        public List<(Axis Axis, double Degrees)> GoTos { get; } = [];
        public double Undershoot { get; set; }          // degrees short on every first move of an axis
        public bool[] Stuck { get; } = new bool[2];
        public Exception? StatusFault { get; set; }
        public Axis? StopFault { get; set; }

        public AxisPosition Position
        {
            get { Move(); return new(_position[0], _position[1]); }
            set { _position[0] = _target[0] = value.Axis1Degrees; _position[1] = _target[1] = value.Axis2Degrees; }
        }

        private void Move()
        {
            var now = time.GetTimestamp();
            var step = time.GetElapsedTime(_updated, now).TotalSeconds * rate;
            _updated = now;
            for (var i = 0; i < 2; i++)
            {
                if (Stuck[i]) continue;
                var delta = _target[i] - _position[i];
                _position[i] += Math.Clamp(delta, -step, step);
            }
        }

        public long StepsPerRevolution(Axis axis) => SlewPlannerTests.StepsPerRevolution;

        public void GoToSteps(Axis axis, long target)
        {
            Move();
            var degrees = target * 360.0 / SlewPlannerTests.StepsPerRevolution;
            var first = GoTos.All(g => g.Axis != axis);
            GoTos.Add((axis, degrees));
            var i = (int)axis;
            _target[i] = degrees - (first ? Math.Sign(degrees - _position[i]) * Undershoot : 0);
        }

        public AxisStatus GetAxisStatus(Axis axis)
        {
            if (StatusFault is not null && GoTos.Count > 0) throw StatusFault;
            Move();
            // A stuck axis never closes on its target, so it reads as moving until it is stopped.
            var stopped = Math.Abs(_target[(int)axis] - _position[(int)axis]) < 1e-9;
            return new AxisStatus(!stopped, stopped, true);
        }

        public void Stop(Axis axis, bool instant)
        {
            Move();
            Calls.Add($"stop {axis} {instant}");
            if (StopFault == axis && GoTos.Count > 0) throw new TimeoutException("stop failed");
            _target[(int)axis] = _position[(int)axis];
        }

        public void EmergencyStopAll() => throw new NotSupportedException();
        public void SetAxisRate(Axis axis, double degreesPerSecond) => throw new NotSupportedException();
        public void MoveSteps(Axis axis, long steps) => throw new NotSupportedException();
        public void SetAxisPosition(Axis axis, long steps) => throw new NotSupportedException();
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 1, 22, 0, 0, TimeSpan.Zero));
    private readonly FakeMount _mount;
    private readonly AxisGeometry _geometry = new(new GeometryOptions(AlignmentMode.GermanPolar, 51.5));

    public SlewPlannerTests() => _mount = new FakeMount(_time) { Position = new(0, 0) };

    private SlewPlanner Planner(SlewOptions? options = null) => new(_mount, () => _mount.Position, _time,
        (delay, token) =>
        {
            if (token.IsCancellationRequested) return false;
            _time.Advance(delay);
            return true;
        }, options ?? new SlewOptions());

    private double Lst(DateTime utc) => SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), 0);

    private EquatorialCoordinates AtHourAngle(double hours, double dec) =>
        new(Angles.Normalize24(Lst(_time.GetUtcNow().UtcDateTime) - hours), dec);

    private SlewGoal Equatorial(EquatorialCoordinates target, LimitSettings? limits = null, bool flip = false) =>
        SlewGoal.Equatorial(_geometry, target, Lst, limits?.MinimumAltitudeDegrees, flip);

    private sealed record LimitSettings(double MinimumAltitudeDegrees);

    // West limit 15 degrees. Each target is just inside it, or at the meridian, when the slew begins, and has
    // drifted past by the time of the correction.
    [Theory]
    [InlineData(15, 14.9, 194.9, false)]  // taken through the pole, keeping that side
    [InlineData(15, 14.9, 14.9, true)]    // a forced flip to that side
    [InlineData(0, -0.05, -0.05, false)]  // with no flip zone, across the meridian
    public void Corrections_stay_on_the_side_of_pier_the_slew_chose(
        double limit, double hourAngle, double currentX, bool flip)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)
        {
            HourAngleLimitEastDegrees = limit, HourAngleLimitWestDegrees = limit
        });
        var goal = SlewGoal.Equatorial(geometry, AtHourAngle(hourAngle / 15, 30), Lst, null, flip);
        var now = _time.GetUtcNow().UtcDateTime;
        var current = new AxisPosition(currentX, currentX > 90 ? 150 : 30);
        var first = goal.At(now, current, first: true)!.Value;

        var later = goal.At(now.AddSeconds(40), first, first: false)!.Value;

        later.Axis1Degrees.ShouldBe(first.Axis1Degrees + 40 * 15.0410671787 / 3600, 0.01);
        later.Axis2Degrees.ShouldBe(first.Axis2Degrees, 0.01);
    }

    // So near the pole, landing short leaves axis 2 on the other side of it, and the mount seems to be on the side of
    // the pier it has just left.
    [Theory]
    [InlineData(44)]
    [InlineData(-44)]
    public void A_flip_that_lands_short_near_the_pole_is_not_undone_by_its_correction(double latitude)
    {
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15
        });
        var normal = geometry.PrimaryFromHourAngle(5.0 / 15, Math.Sign(latitude) * 89.995);
        var other = geometry.Alternate(normal);
        _mount.Position = normal;
        _mount.Undershoot = 0.01;

        var result = Planner().Run(
            SlewGoal.Horizontal(geometry, geometry.ToHorizontal(geometry.MountToApp(normal)), forceFlip: true),
            CancellationToken.None);

        _mount.Position.Axis1Degrees.ShouldBe(other.Axis1Degrees, 0.01);
        _mount.Position.Axis2Degrees.ShouldBe(other.Axis2Degrees, 0.001);
        result.OnTarget.ShouldBeTrue();
        result.Corrections.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_slew_to_fixed_axis_angles_arrives()
    {
        var result = Planner().Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None);

        result.OnTarget.ShouldBeTrue();
        result.Corrections.ShouldBe(0);
        _mount.Position.ShouldBe(new AxisPosition(40, 20));
    }

    [Fact]
    public void The_caller_is_told_when_the_axes_have_started()
    {
        var movedWhenTold = -1;

        Planner().Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None, () => movedWhenTold = _mount.GoTos.Count);

        movedWhenTold.ShouldBe(2);
    }

    [Fact]
    public void A_short_arrival_is_corrected()
    {
        _mount.Undershoot = 0.5;

        var result = Planner().Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None);

        result.OnTarget.ShouldBeTrue();
        result.Corrections.ShouldBe(1);
        _mount.Position.Axis1Degrees.ShouldBe(40, 0.001);
    }

    [Fact]
    public void Corrections_follow_an_equatorial_target_as_the_sky_turns()
    {
        var target = AtHourAngle(2, 30);

        var result = Planner().Run(Equatorial(target), CancellationToken.None);

        result.OnTarget.ShouldBeTrue();
        result.Corrections.ShouldBeGreaterThan(0);
        var actual = _geometry.ToEquatorial(_geometry.MountToApp(_mount.Position), Lst(_time.GetUtcNow().UtcDateTime));
        // Within what the sky moves while the last correction is made.
        (Angles.Normalize12(actual.RightAscensionHours - target.RightAscensionHours) * 15).ShouldBe(0, 0.01);
        actual.DeclinationDegrees.ShouldBe(30, 0.001);
    }

    [Fact]
    public void Corrections_can_overshoot_by_a_set_fraction_for_each_axis()
    {
        _mount.Undershoot = 1;
        var options = new SlewOptions { Axis1Overshoot = 0.25, Axis2Overshoot = 0.1, MaximumCorrections = 1 };

        Planner(options).Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None);

        _mount.GoTos[2].Degrees.ShouldBe(40.25, 0.001);
        _mount.GoTos[3].Degrees.ShouldBe(20.1, 0.001);
    }

    [Fact]
    public void Corrections_are_limited_and_the_result_says_the_target_was_missed()
    {
        var wandering = 0.0;
        var goal = SlewGoal.FromFunction((_, _) => new AxisPosition(wandering += 5, 0));

        var result = Planner().Run(goal, CancellationToken.None);

        result.OnTarget.ShouldBeFalse();
        result.Corrections.ShouldBe(5);
        Math.Abs(result.Axis1ErrorDegrees).ShouldBeGreaterThan(0.001);
    }

    [Fact]
    public void A_target_below_the_horizon_limit_is_refused_before_anything_moves()
    {
        var refused = Should.Throw<SlewException>(() => Planner().Run(
            Equatorial(AtHourAngle(0, -30), new LimitSettings(10)), CancellationToken.None));

        refused.Reason.ShouldBe(SlewFailure.Unreachable);
        refused.Message.ShouldBe("The target is outside the horizon limit");
        _mount.GoTos.ShouldBeEmpty();
        _mount.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void A_fork_target_outside_the_axis_limits_is_refused()
    {
        var fork = new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, 51.5));

        var refused = Should.Throw<SlewException>(() => Planner().Run(
            SlewGoal.Equatorial(fork, AtHourAngle(1, -45), Lst, null, false), CancellationToken.None));

        refused.Reason.ShouldBe(SlewFailure.Unreachable);
        refused.Message.ShouldBe("The target is outside the axis 2 limit");
        _mount.GoTos.ShouldBeEmpty();
    }

    [Fact]
    public void A_stuck_axis_times_out_and_both_axes_are_stopped()
    {
        _mount.Stuck[1] = true;
        var options = new SlewOptions { RateDegreesPerSecond = 4, AccelerationDegreesPerSecondSquared = 2 };
        var start = _time.GetTimestamp();

        Should.Throw<SlewException>(() => Planner(options).Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None))
            .Reason.ShouldBe(SlewFailure.TimedOut);

        // Twice the expected 12 s, plus 10 s.
        _time.GetElapsedTime(start).TotalSeconds.ShouldBe(34, 0.5);
        _mount.Calls.ShouldContain("stop Axis1 False");
        _mount.Calls.ShouldContain("stop Axis2 False");
    }

    [Fact]
    public void Cancelling_stops_both_axes()
    {
        using var cancel = new CancellationTokenSource();

        Should.Throw<OperationCanceledException>(() =>
            Planner().Run(SlewGoal.Axes(new(80, 20)), cancel.Token, cancel.Cancel));

        _mount.Calls.ShouldBe(["stop Axis1 False", "stop Axis2 False", "stop Axis1 False", "stop Axis2 False"]);
        _mount.Position.Axis1Degrees.ShouldBeLessThan(80);
    }

    [Fact]
    public void A_mount_error_stops_both_axes_and_is_passed_on()
    {
        _mount.StatusFault = new IOException("unplugged");

        Should.Throw<IOException>(() => Planner().Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None));

        _mount.Calls.TakeLast(2).ShouldBe(["stop Axis1 False", "stop Axis2 False"]);
    }

    [Fact]
    public void A_failed_stop_still_stops_the_other_axis_and_keeps_the_first_error()
    {
        _mount.StatusFault = new IOException("unplugged");
        _mount.StopFault = Axis.Axis1;

        Should.Throw<IOException>(() => Planner().Run(SlewGoal.Axes(new(40, 20)), CancellationToken.None))
            .Message.ShouldBe("unplugged");

        _mount.Calls.TakeLast(2).ShouldBe(["stop Axis1 False", "stop Axis2 False"]);
    }

    [Fact]
    public void The_axes_are_stopped_before_a_slew_and_settle_afterwards()
    {
        var options = new SlewOptions { SettleTime = TimeSpan.FromSeconds(3) };
        var start = _time.GetTimestamp();

        Planner(options).Run(SlewGoal.Axes(new(4, 0)), CancellationToken.None);

        _mount.Calls.ShouldBe(["stop Axis1 False", "stop Axis2 False"]);
        _time.GetElapsedTime(start).TotalSeconds.ShouldBe(4, 0.3);
    }
}