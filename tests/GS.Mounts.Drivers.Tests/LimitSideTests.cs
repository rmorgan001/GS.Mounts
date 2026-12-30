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
using System.Collections.Concurrent;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The limit that a message names: east or west by the setting's own name, north and south of the equator, and the axis
/// of a fork.
/// </summary>
public sealed class LimitSideTests
{
    private static readonly LimitPark Safe = new("Safe", new AxisPosition(90, 60));

    // A German mount that may go 5 degrees past the meridian in the east and 12 in the west.
    private static LayerHarness German(double latitude, Func<PointingOptions, PointingOptions>? more = null) =>
        Harness(GotoSide.KeepCurrent, latitude, margin: 0, trackingLimit: 0, more: o =>
        {
            var options = o with
            {
                Geometry = o.Geometry with { HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 12 }
            };
            return more?.Invoke(options) ?? options;
        });

    // Axis 1 may turn 100 degrees either way, and axis 2 from -10 to 80.
    private static LayerHarness Fork(
        Func<PointingOptions, PointingOptions>? more = null, double lowest = -90, double latitude = 51.5) =>
        new(AlignmentMode.Polar, latitude, s => s with
        {
            AxisTravel = new(100, -10, 80), Limits = new LimitSettings(lowest, 20, 20)
        }, options: more);

    // A tenth of a degree short of one of the limits, counterweight up, and tracking towards it.
    private static void TrackTowards(LayerHarness h, bool east)
    {
        Stand(h, Up(h, (east ? -4.9 : 11.9) / 15));
        // Tracking goes west by itself. Told to follow something that moves east faster than the sky goes west, the
        // mount goes the other way.
        if (east) h.Layer.RightAscensionRate = 11;
    }

    // Tracking down in the west, less than a minute of sky above a horizon limit of 30 degrees.
    private static void TrackTowardsTheHorizon(LayerHarness h)
    {
        var hourAngle = 0.0;
        while (h.Geometry.ToHorizontal(h.Geometry.MountToApp(Normal(h, hourAngle))).AltitudeDegrees > 30.1)
            hourAngle += 0.001;
        Stand(h, Normal(h, hourAngle));
    }

    private static string Passed(string limit) => $"The {limit} limit was passed; the mount was stopped";

    [Theory]
    [InlineData(44, false)]
    [InlineData(44, true)]
    [InlineData(-44, false)]
    [InlineData(-44, true)]
    public void The_side_passed_by_tracking_is_named(double latitude, bool east)
    {
        using var h = German(latitude);
        TrackTowards(h, east);

        h.Elapse(east ? 20 : 60);

        h.Faults.ShouldBe([Passed(east ? "east hour angle" : "west hour angle")]);
    }

    [Theory]
    [InlineData(44, 2, "west")]
    [InlineData(44, -2, "east")]
    [InlineData(-44, 2, "east")]
    [InlineData(-44, -2, "west")]
    public void The_side_passed_by_a_move_is_named(double latitude, double degreesPerSecond, string side)
    {
        using var h = German(latitude);
        h.Layer.MoveAxis(Axis.Axis2, -2);
        h.Elapse(5);
        h.Layer.MoveAxis(Axis.Axis2, 0);

        h.Layer.MoveAxis(Axis.Axis1, degreesPerSecond);
        h.Elapse(80, 0.25);

        h.Faults.ShouldBe([Passed($"{side} hour angle")]);
    }

    [Theory]
    [InlineData(44)]
    [InlineData(-44)]
    public void The_side_is_named_while_settling(double latitude)
    {
        using var h = German(latitude);
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
        Stand(h, Up(h, 10.0 / 15));

        Should.Throw<InvalidOperationException>(() => h.Layer.SlewToCoordinates(At(h, 11.9 / 15)))
            .Message.ShouldBe(Passed("west hour angle"));

        h.Faults.ShouldBe([Passed("west hour angle")]);
    }

    // The rate is of the axis named, in degrees a second; none is tracking.
    [Theory]
    [InlineData(99.9, 20, null, "axis 1")]
    [InlineData(95, 20, 2.0, "axis 1")]
    [InlineData(0, 75, 2.0, "axis 2")]
    [InlineData(0, -5, -2.0, "axis 2")]
    public void The_axis_passed_is_named(double axis1, double axis2, double? move, string axis)
    {
        using var h = Fork();
        h.Layer.ReSyncToPark(new AxisPosition(axis1, axis2));

        if (move is { } rate) h.Layer.MoveAxis(axis == "axis 1" ? Axis.Axis1 : Axis.Axis2, rate);
        else h.Layer.Tracking = true;
        h.Elapse(120);

        h.Faults.ShouldBe([Passed(axis)]);
    }

    [Theory]
    [InlineData(44, LimitKind.HourAngleWest)]
    [InlineData(44, LimitKind.HourAngleEast)]
    [InlineData(-44, LimitKind.HourAngleWest)]
    [InlineData(-44, LimitKind.HourAngleEast)]
    [InlineData(51.5, LimitKind.Axis1)]
    [InlineData(51.5, LimitKind.Horizon)]
    public void A_limit_that_parks_tells_which_it_was(double latitude, LimitKind kind)
    {
        var parksAtTheMeridian = (PointingOptions o) =>
            o with { MeridianAction = LimitAction.Park, MeridianPark = Safe };
        using var h = kind switch
        {
            LimitKind.Horizon => Fork(
                o => o with { HorizonAction = LimitAction.Park, HorizonPark = Safe }, lowest: 30, latitude),
            LimitKind.Axis1 => Fork(parksAtTheMeridian, latitude: latitude),
            _ => German(latitude, parksAtTheMeridian)
        };
        var parks = new List<LimitParking>();
        h.Layer.ParkingAtLimit += (_, parking) => parks.Add(parking);
        if (kind == LimitKind.Horizon) TrackTowardsTheHorizon(h);
        else if (kind == LimitKind.Axis1) Stand(h, new AxisPosition(99.9, 20));
        else TrackTowards(h, kind == LimitKind.HourAngleEast);

        h.ElapseUntilStoppedByALimit(120, step: 0.5);

        WaitForTheParkAskedFor(h);
        parks.ShouldBe([new LimitParking("Safe", kind)]);
    }

    // A limit asks for its park on the test's thread. It is made on another, which tells of it before it counts it as
    // settled.
    private static void WaitForTheParkAskedFor(LayerHarness h)
    {
        h.Layer.LimitParksAsked.ShouldBeGreaterThan(0, "the limit asked for no park");
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == h.Layer.LimitParksAsked, TimeSpan.FromSeconds(30))
            .ShouldBeTrue("the park the limit asked for was neither made nor let go");
    }

    // Axis 1 may turn 100 degrees and axis 2 may go up to 80.
    [Theory]
    [InlineData(103, 82, 3, LimitKind.Axis1)]
    [InlineData(102, 83, 3, LimitKind.Axis2)]
    [InlineData(102, 82, 2, LimitKind.Axis1)]
    public void Of_two_axes_past_their_travel_the_further_is_named_and_axis_1_if_they_are_equal(
        double axis1, double axis2, double past, LimitKind kind)
    {
        using var h = Fork();

        var excess = LimitExcess.Measure(h.Geometry, new AxisPosition(axis1, axis2), null, tracking: true);

        (Math.Max(excess.Axis1, excess.Axis2), excess.AxisKind).ShouldBe((past, kind));
    }

    // Axis 1 may turn 100 degrees and axis 2 may go up to 80: a fork five degrees past the one and five short of the
    // other.
    private static LayerHarness PastAxis1()
    {
        var h = Fork();
        h.Layer.ReSyncToPark(new AxisPosition(105, 75));
        return h;
    }

    [Fact]
    public void Past_the_limit_of_one_axis_a_move_of_the_other_is_stopped_at_its_own()
    {
        using var h = PastAxis1();

        h.Layer.MoveAxis(Axis.Axis2, 1);
        h.ElapseUntilStoppedByALimit(20, step: 0.25);
        h.Elapse(5);

        h.Faults.ShouldBe([Passed("axis 2")]);
        // On the fake clock. Judged by how far axis 1 is past, it would have gone on to 85.
        h.Position().Axis2Degrees.ShouldBeInRange(80, 84);
    }

    [Fact]
    public void Past_the_limit_of_one_axis_a_pulse_past_the_limit_of_the_other_is_refused()
    {
        using var h = PastAxis1();

        // To 83 degrees: less far past than axis 1 is.
        Should.Throw<InvalidOperationException>(() => h.Layer.PulseAxis(Axis.Axis2, 2, 4000))
            .Message.ShouldBe("The pulse would pass the axis 2 limit");

        h.Pulses.Started.ShouldBeEmpty();
    }

    [Fact]
    public void Past_the_limit_of_one_axis_an_angle_past_the_limit_of_the_other_is_refused_for_the_other()
    {
        using var h = PastAxis1();

        Should.Throw<SlewException>(() => { h.Layer.MoveAxisTo(Axis.Axis2, 83); })
            .Message.ShouldBe("The target is outside the axis 2 limit");
    }

    [Fact]
    public async Task Past_the_limit_of_one_axis_the_other_goes_to_an_angle_within_its_own()
    {
        using var h = PastAxis1();

        await h.Layer.MoveAxisTo(Axis.Axis2, 40);

        h.Position().Axis2Degrees.ShouldBe(40, 0.01);
        h.Position().Axis1Degrees.ShouldBe(105, 0.01);
    }

    [Fact]
    public void Past_the_limit_of_one_axis_it_may_be_moved_back_and_the_other_within_its_own()
    {
        using var h = PastAxis1();

        h.Layer.MoveAxis(Axis.Axis2, -1);
        h.Layer.MoveAxis(Axis.Axis1, -1);
        h.Elapse(10, 0.25);

        h.Faults.ShouldBeEmpty();
        h.Position().Axis1Degrees.ShouldBeLessThan(100);
        h.Position().Axis2Degrees.ShouldBeLessThan(70);
    }

    [Fact]
    public async Task An_axis_that_is_turning_when_the_other_is_sent_to_an_angle_is_held_where_it_stops()
    {
        using var h = PastAxis1();
        h.Layer.MoveAxis(Axis.Axis1, -2);
        h.Elapse(1);
        // It turns for half a second more before its stop takes: a degree.
        var before = double.NaN;
        h.Link.Alter = command =>
        {
            if (!double.IsNaN(before) || !command.StartsWith("stop|1", StringComparison.Ordinal)) return command;
            before = 0;
            before = h.Position().Axis1Degrees;
            h.Clock.Advance(0.5);
            return command;
        };
        var stopped = double.NaN;
        h.Link.Sending = command =>
        {
            if (double.IsNaN(stopped) && command.StartsWith("gototarget", StringComparison.Ordinal))
                stopped = h.Position().Axis1Degrees;
        };

        await h.Layer.MoveAxisTo(Axis.Axis2, 40);

        stopped.ShouldBeLessThan(before - 0.9);
        h.Position().Axis1Degrees.ShouldBe(stopped, 0.01);
        h.Position().Axis2Degrees.ShouldBe(40, 0.01);
    }

    // Axis 1 may turn 100 degrees. It is at 99 when the command comes, and at 101 before its stop takes.
    [Fact]
    public async Task An_axis_that_coasts_past_its_limit_when_the_other_is_sent_to_an_angle_is_brought_back()
    {
        using var h = Fork();
        h.Layer.ReSyncToPark(new AxisPosition(97, 75));
        h.Layer.MoveAxis(Axis.Axis1, 2);
        h.Elapse(1);
        var coasted = false;
        h.Link.Alter = command =>
        {
            if (coasted || !command.StartsWith("stop|1", StringComparison.Ordinal)) return command;
            coasted = true;
            h.Clock.Advance(1);
            return command;
        };

        await h.Layer.MoveAxisTo(Axis.Axis2, 40);

        coasted.ShouldBeTrue();
        h.Position().Axis1Degrees.ShouldBe(99, 0.01);
        h.Position().Axis2Degrees.ShouldBe(40, 0.01);
    }

    [Theory]
    [InlineData(LimitKind.HourAngleWest, false, "Meridian Limit Alarm: Park: False | Position:  | Stop Tracking: True")]
    [InlineData(LimitKind.HourAngleWest, true,
        "Meridian Limit Alarm: Park: True | Position: Safe | Stop Tracking: True")]
    [InlineData(LimitKind.Axis1, false, "Meridian Limit Alarm: Park: False | Position:  | Stop Tracking: True")]
    [InlineData(LimitKind.Horizon, false, "Horizon Limit Alarm: Park: False | Position:  | Stop Tracking: True")]
    public void The_GSServer_lines_stay_as_they_were(LimitKind kind, bool parks, string line)
    {
        var action = (PointingOptions o) =>
            parks ? o with { MeridianAction = LimitAction.Park, MeridianPark = Safe } : o;
        using var h = kind == LimitKind.HourAngleWest ? German(44, action)
            : Fork(action, lowest: kind == LimitKind.Horizon ? 30 : -90);
        // The park is made on another thread, which has things to note as well.
        var notes = new ConcurrentQueue<LayerNote>();
        h.Layer.Noted += (_, note) => notes.Enqueue(note);
        if (kind == LimitKind.Horizon) TrackTowardsTheHorizon(h);
        else if (kind == LimitKind.Axis1) Stand(h, new AxisPosition(99.9, 20));
        else TrackTowards(h, east: false);

        h.ElapseUntilStoppedByALimit(120, step: 0.5);
        if (parks) WaitForTheParkAskedFor(h);
        else h.Elapse(60);

        notes.Where(n => n.Method is "set_LimitAlarm" or "CheckAxisLimits")
            .Select(n => (n.Method, n.Message, n.Level))
            .ShouldBe(
            [
                ("set_LimitAlarm", "True", NoteLevel.Warning), ("CheckAxisLimits", line, NoteLevel.Warning),
                // The park clears the alarm as it starts.
                .. new[] { ("set_LimitAlarm", "False", NoteLevel.Information) }.Where(_ => parks)
            ]);
    }

    [Theory]
    [InlineData(51.5, "east")]
    [InlineData(-33, "west")]
    public void A_pulse_that_would_pass_a_limit_names_it(double latitude, string side)
    {
        using var h = new LayerHarness(
            latitude: latitude, slot: s => s with { Limits = new LimitSettings(-90, 5, 5) });

        Should.Throw<InvalidOperationException>(() => h.Layer.PulseAxis(Axis.Axis1, -4, 30_000))
            .Message.ShouldBe($"The pulse would pass the {side} hour angle limit");
    }

    // A guide button's pulse at a speed of its own: right ascension falls as the mount goes west.
    [Theory]
    [InlineData(44, GuideDirection.West, "west")]
    [InlineData(44, GuideDirection.East, "east")]
    [InlineData(-44, GuideDirection.West, "west")]
    [InlineData(-44, GuideDirection.East, "east")]
    public void A_guide_pulse_that_would_pass_a_limit_names_it(double latitude, GuideDirection direction, string side)
    {
        using var h = German(latitude);
        // A degree past the meridian on that side.
        Stand(h, Up(h, (direction == GuideDirection.East ? -1.0 : 1.0) / 15));

        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(direction, 30_000, 1))
            .Message.ShouldBe($"The pulse would pass the {side} hour angle limit");
    }
}
