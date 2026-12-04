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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Auto-home against the simulated sensors, ported from GSServer AutohomeSim.</summary>
public sealed class AutoHomeTests
{
    /// <summary>The sensor trips where the counter says home, so the counter agrees with the mount.</summary>
    private static void ShouldAgreeWithTheSensors(LayerHarness h, int declinationOffset = 0)
    {
        foreach (var axis in new[] { Axis.Axis1, Axis.Axis2 })
        {
            var home = axis == Axis.Axis1
                ? h.Options.HomePosition.Axis1Degrees
                : h.Options.HomePosition.Axis2Degrees - declinationOffset;
            h.Driver.GoToSteps(axis, (long)((home - 2) * 36_000));
            h.Clock.Advance(30);
            h.Driver.ResetHomeSensor(axis);
            h.Driver.GoToSteps(axis, (long)((home + 2) * 36_000));
            h.Clock.Advance(30);
            var reading = h.Driver.ReadHomeSensor(axis);
            reading.State.ShouldBe(GS.Mounts.Core.Actuators.HomeSensorState.Tripped);
            (reading.Steps / 36_000.0).ShouldBe(home, 0.01, $"{axis}");
        }
    }

    private static SimulatorSettings SwitchedOnAt(LayerHarness reference, double offset1, double offset2) => new()
    {
        PowerOnPosition = new AxisPosition(
            reference.Options.HomePosition.Axis1Degrees + offset1,
            reference.Options.HomePosition.Axis2Degrees + offset2)
    };

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 30, -20)]
    [InlineData(AlignmentMode.GermanPolar, 51.5, -45, 60)]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 0, 0)]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 2, -2)]     // found on the way back from the first move
    [InlineData(AlignmentMode.GermanPolar, 51.5, -6, 11)]
    [InlineData(AlignmentMode.GermanPolar, -33, 25, -70)]
    [InlineData(AlignmentMode.Polar, 51.5, -30, 15)]
    [InlineData(AlignmentMode.AltAz, 51.5, 50, 12)]
    [InlineData(AlignmentMode.AltAz, -33, -80, -3)]
    public async Task Auto_home_corrects_a_mount_switched_on_away_from_home(
        AlignmentMode mode, double latitude, double offset1, double offset2)
    {
        using var reference = new LayerHarness(mode, latitude);
        using var h = new LayerHarness(mode, latitude, simulator: SwitchedOnAt(reference, offset1, offset2));

        await h.Layer.AutoHome();
        h.WaitWhileSlewing();

        h.Layer.LastError.ShouldBeNull();
        h.Layer.AtHome.ShouldBeTrue();
        h.Layer.Tracking.ShouldBeFalse();
        ShouldAgreeWithTheSensors(h);
    }

    // A side saddle's home is a quarter turn of axis 2 from the sensor (GSServer's declination offset).
    [Theory]
    [InlineData(51.5, 90)]
    [InlineData(51.5, -90)]
    [InlineData(-33, 90)]
    [InlineData(-33, -90)]
    public async Task A_declination_offset_puts_home_that_far_from_the_sensor(double latitude, int offset)
    {
        using var reference = new LayerHarness(latitude: latitude);
        using var h = new LayerHarness(latitude: latitude, simulator: SwitchedOnAt(reference, 20, -15));

        await h.Layer.AutoHome(declinationOffsetDegrees: offset);
        h.WaitWhileSlewing();

        h.Layer.LastError.ShouldBeNull();
        h.Layer.AtHome.ShouldBeTrue();
        ShouldAgreeWithTheSensors(h, offset);
    }

    // GSServer applies the offset to its application angle, which a Sky-Watcher counts the other way north of the
    // equator.
    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    public async Task A_mirrored_declination_axis_takes_the_offset_the_other_way(int offset)
    {
        using var reference = new LayerHarness();
        using var h = new LayerHarness(
            options: o => o with { Geometry = o.Geometry with { NorthernDeclinationMirrored = true } },
            simulator: SwitchedOnAt(reference, 20, -15));

        await h.Layer.AutoHome(declinationOffsetDegrees: offset);
        h.WaitWhileSlewing();

        h.Layer.LastError.ShouldBeNull();
        ShouldAgreeWithTheSensors(h, -offset);
    }

    [Theory]
    [InlineData(91)]
    [InlineData(-91)]
    public void A_declination_offset_beyond_a_quarter_turn_is_refused(int offset)
    {
        using var h = new LayerHarness();

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.AutoHome(declinationOffsetDegrees: offset));
        h.Layer.Slewing.ShouldBeFalse();
    }

    // GSServer offers the offset for German equatorial mounts only.
    [Theory]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public void Only_a_German_mount_takes_a_declination_offset(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode);

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.AutoHome(declinationOffsetDegrees: 90));
        h.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public async Task Auto_home_recovers_from_a_bad_sync()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(2, 20));
        h.Layer.SyncToCoordinates(h.At(3, 35));

        await h.Layer.AutoHome();
        h.WaitWhileSlewing();

        h.Layer.AtHome.ShouldBeTrue();
        ShouldAgreeWithTheSensors(h);
    }

    [Fact]
    public async Task Auto_home_is_slewing_until_done_and_can_be_aborted()
    {
        using var h = new LayerHarness();
        h.Run.Reset();

        var homing = h.Layer.AutoHome();

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldBe(SlewState.Home);
        await h.Interrupt(homing, h.Layer.AbortSlew);
        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task A_sensor_too_far_away_is_not_found()
    {
        using var reference = new LayerHarness();
        using var h = new LayerHarness(simulator: SwitchedOnAt(reference, 150, 0));
        var before = h.Position();

        var failed = await Should.ThrowAsync<AutoHomeException>(() => h.Layer.AutoHome());
        h.WaitWhileSlewing();

        failed.Reason.ShouldBe(AutoHomeFailure.SensorNotFound);
        h.Layer.AutoHomeOutcome.ShouldBe(new AutoHomeOutcome(AutoHomeEnd.SensorNotFound));
        failed.Axis.ShouldBe(Axis.Axis1);
        h.Layer.LastError.ShouldBe(failed);
        h.Layer.Fault.ShouldNotBeNull();
        // The search gave up after 100 degrees and the counters were not redefined.
        Math.Abs(h.Position().Axis1Degrees - before.Axis1Degrees).ShouldBeLessThan(110);
        h.Link.Sent.Count(c => c.StartsWith("setdegrees")).ShouldBe(0 + 2); // only those made on connecting
    }

    private static double Counter(LayerHarness h, Axis axis) =>
        axis == Axis.Axis1 ? h.Position().Axis1Degrees : h.Position().Axis2Degrees;

    // GSServer sets the counters to the sensor positions chosen in its dialog.
    [Theory]
    [InlineData(51.5, 91.5, 88)]
    [InlineData(-33, 93, 86)]
    public async Task The_counters_are_set_to_the_sensor_positions_chosen(double latitude, double ra, double dec)
    {
        using var h = new LayerHarness(latitude: latitude);
        var geometry = new AxisGeometry(h.Options.Geometry);

        await h.Layer.AutoHome(sensor: new AxisPosition(ra, dec));
        h.WaitWhileSlewing();

        var shown = geometry.MountToApp(h.Position());
        var expected = geometry.MountToApp(geometry.AppToMount(new AxisPosition(ra, dec)));
        shown.Axis1Degrees.ShouldBe(expected.Axis1Degrees, 0.001);
        shown.Axis2Degrees.ShouldBe(expected.Axis2Degrees, 0.001);
        h.Position().Axis1Degrees.ShouldBe(geometry.AppToMount(new AxisPosition(ra, dec)).Axis1Degrees, 0.001);
    }

    [Theory]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public async Task Sensor_positions_are_a_German_mount_s(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode);

        await h.Layer.AutoHome(sensor: new AxisPosition(93, 87));
        h.WaitWhileSlewing();

        Counter(h, Axis.Axis1).ShouldBe(h.Options.HomePosition.Axis1Degrees, 0.001);
        Counter(h, Axis.Axis2).ShouldBe(h.Options.HomePosition.Axis2Degrees, 0.001);
    }

    [Fact]
    public async Task The_progress_rises_while_homing_and_is_gone_afterwards()
    {
        using var h = new LayerHarness();
        h.Layer.AutoHomeProgress.ShouldBeNull();
        var seen = new List<int>();
        h.Layer.Noted += (_, _) =>
        {
            if (h.Layer.AutoHomeProgress is { } done) seen.Add(done);
        };

        await h.Layer.AutoHome();
        h.WaitWhileSlewing();

        h.Layer.AutoHomeProgress.ShouldBeNull();
        seen.ShouldBe(seen.Order());
        seen.ShouldContain(d => d > 0 && d < 50);
        seen.ShouldContain(d => d > 50);
    }

    [Fact]
    public async Task A_run_is_logged_as_GSServer_logs_it()
    {
        using var h = new LayerHarness();
        var notes = new List<LayerNote>();
        h.Layer.Noted += (_, note) =>
        {
            lock (notes) notes.Add(note);
        };

        await h.Layer.AutoHome();
        h.WaitWhileSlewing();

        (notes[0].Method, notes[0].Message).ShouldBe(("AutoHomeAsync", "Started"));
        notes.ShouldContain(n => n.Method == "ResetHomeSensor" && n.Message == "True|Axis1");
        notes.Count(n => n.Method == "StartAutoHome"
                         && n.Message.StartsWith("AutoHome sensor vs initialised home|Axis:")).ShouldBe(2);
        notes.Where(n => n.Method == "SlewMount").ShouldAllBe(n => n.Message.EndsWith("|SlewType|SlewMoveAxis"));
        notes.ShouldContain(n => n.Method == "AutoHomeAsync" && n.Message == "Complete: Success|Success");
        notes.ShouldContain(n => n.Method == "ReSyncAxes" && n.Message == "AutoHome|90|90");
        notes.ShouldNotContain(n => n.Method == "GoToAsync");
    }

    // The log tools read numbers with points, whatever the computer's region.
    [Fact]
    public async Task The_log_s_numbers_do_not_follow_the_computer_s_region()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try
        {
            using var h = new LayerHarness();
            var notes = new List<LayerNote>();
            h.Layer.Noted += (_, note) =>
            {
                lock (notes) notes.Add(note);
            };

            await h.Layer.AutoHome(sensor: new AxisPosition(91.5, 88.25));
            h.WaitWhileSlewing();

            lock (notes)
            {
                notes.ShouldContain(n => n.Method == "ReSyncAxes" && n.Message == "AutoHome|91.5|88.25");
                notes.ShouldAllBe(n => !n.Message.Contains(','));
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public async Task A_stopped_run_is_logged_as_stopped()
    {
        using var h = new LayerHarness();
        var notes = new List<LayerNote>();
        h.Layer.Noted += (_, note) =>
        {
            lock (notes) notes.Add(note);
        };
        h.Run.Reset();
        var homing = h.Layer.AutoHome();

        await h.Interrupt(homing, h.Layer.AbortSlew);

        h.Layer.AutoHomeProgress.ShouldBeNull();
        lock (notes)
        {
            notes.ShouldContain(n => n.Method == "AutoHomeAsync" && n.Message == "Complete: StopRequested|NotRun");
            notes.ShouldNotContain(n => n.Method == "GoToAsync");
        }
    }

    [Fact]
    public async Task A_failed_run_is_logged_with_why()
    {
        using var reference = new LayerHarness();
        using var h = new LayerHarness(simulator: SwitchedOnAt(reference, 150, 0));
        var notes = new List<LayerNote>();
        h.Layer.Noted += (_, note) =>
        {
            lock (notes) notes.Add(note);
        };

        await Should.ThrowAsync<AutoHomeException>(() => h.Layer.AutoHome());
        h.WaitWhileSlewing();

        lock (notes)
            notes.ShouldContain(n => n.Method == "AutoHomeAsync"
                                     && n.Message == "Complete: HomeSensorNotFound|NotRun");
    }

    [Fact]
    public void A_mount_without_sensors_refuses_auto_home()
    {
        using var h = new LayerHarness(simulator: new SimulatorSettings { HomeSensor = false });

        Should.Throw<CapabilityException>(() => h.Layer.AutoHome());
    }
}
