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
        failed.Axis.ShouldBe(Axis.Axis1);
        h.Layer.LastError.ShouldBe(failed);
        h.Layer.Fault.ShouldNotBeNull();
        // The search gave up after 100 degrees and the counters were not redefined.
        Math.Abs(h.Position().Axis1Degrees - before.Axis1Degrees).ShouldBeLessThan(110);
        h.Link.Sent.Count(c => c.StartsWith("setdegrees")).ShouldBe(0 + 2); // only those made on connecting
    }

    [Fact]
    public void A_mount_without_sensors_refuses_auto_home()
    {
        using var h = new LayerHarness(simulator: new SimulatorSettings { HomeSensor = false });

        Should.Throw<CapabilityException>(() => h.Layer.AutoHome());
    }
}
