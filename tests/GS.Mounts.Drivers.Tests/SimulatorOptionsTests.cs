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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Mount type, switchable capabilities and home sensors (spec sections 9.3 and 18.1).</summary>
public sealed class SimulatorOptionsTests
{
    private const string Ahead = "=2147483647";   // the sensor is in the positive direction
    private const string Behind = "=-2147483648"; // the sensor is in the negative direction

    private static SlotSettings Slot(string json, double latitude = 51.5) => new()
    {
        Slot = 1, DriverId = "Simulator", Site = new ObservingSite(latitude, 0, 0),
        DriverSettings = JsonNode.Parse(json)!.AsObject()
    };

    [Theory]
    [InlineData("{}", AlignmentMode.GermanPolar)]
    [InlineData("""{"mountType":"Polar"}""", AlignmentMode.Polar)]
    [InlineData("""{"mountType":"AltAz"}""", AlignmentMode.AltAz)]
    public void The_mount_type_is_a_setting(string json, AlignmentMode mode)
    {
        var driver = new SimulatorDriver();

        driver.Attach(new NoLink(), Slot(json), new FakeClock());

        driver.Alignment.ShouldBe(mode);
    }

    [Fact]
    public void Every_capability_is_on_unless_switched_off()
    {
        var driver = new SimulatorDriver();

        driver.Attach(new NoLink(), Slot("""{"capabilities":{"canPark":false,"canMoveAxis2":false}}"""), new FakeClock());

        driver.Capabilities.Mount.ShouldBe(new MountCapabilities { CanPark = false, CanMoveAxis2 = false });
        typeof(MountCapabilities).GetProperties().Where(p => p.PropertyType == typeof(bool))
            .ShouldAllBe(p => (bool)p.GetValue(new MountCapabilities())!);
    }

    [Theory]
    [InlineData("{}", 90, 90)]
    [InlineData("""{"mountType":"AltAz"}""", 0, 0)]
    [InlineData("""{"homeSensorPosition":{"axis1Degrees":80,"axis2Degrees":70}}""", 80, 70)]
    public void The_home_sensors_default_to_the_home_position(string json, double x, double y)
    {
        var settings = SimulatorSettings.From(Slot(json));

        settings.SensorPosition.ShouldBe(new AxisPosition(x, y));
    }

    [Fact]
    public void A_forks_sensors_follow_the_site()
    {
        var north = SimulatorSettings.From(Slot("""{"mountType":"Polar"}""", 51.5)).SensorPosition;
        var south = SimulatorSettings.From(Slot("""{"mountType":"Polar"}""", -33)).SensorPosition;

        north.ShouldNotBe(south);
    }

    private static (FakeClock Clock, Func<string, string> Send) Controller(SimulatorSettings? settings = null)
    {
        var clock = new FakeClock();
        var controller = new VirtualController(clock, settings ?? new SimulatorSettings());
        return (clock, command => controller.Execute(command, clock.GetTimestamp()));
    }

    private static void Go(FakeClock clock, Func<string, string> send, int axis, double degrees)
    {
        send($"gototarget|{axis}|{degrees}").ShouldBe("=ok");
        clock.Advance(120);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void After_a_reset_the_sensor_says_which_way_it_lies(int axis)
    {
        var (clock, send) = Controller();

        // The counter starts at zero with the mount physically at home.
        Go(clock, send, axis, 5);
        send($"homesensorreset|{axis}").ShouldBe("=ok");
        send($"homesensor|{axis}").ShouldBe(Behind);

        Go(clock, send, axis, -5);
        send($"homesensorreset|{axis}");
        send($"homesensor|{axis}").ShouldBe(Ahead);
    }

    [Theory]
    [InlineData(5, -5)]
    [InlineData(-5, 5)]
    public void Passing_the_sensor_latches_the_position(double from, double to)
    {
        var (clock, send) = Controller();
        Go(clock, send, 1, from);
        send("homesensorreset|1");
        send("homesensorreset|2");

        Go(clock, send, 1, to);

        send("homesensor|1").ShouldBe("=0");
        send("homesensor|2").ShouldNotBe("=0"); // the other axis has not moved
    }

    [Fact]
    public void Redefining_the_position_does_not_move_the_sensor()
    {
        var (clock, send) = Controller();
        Go(clock, send, 1, 5);
        send("setdegrees|1|100"); // physically still 5 degrees past the sensor
        send("homesensorreset|1");
        send("homesensor|1").ShouldBe(Behind);

        Go(clock, send, 1, 90);

        // The sensor is now at counter 95 degrees: 95 x 36000 steps.
        send("homesensor|1").ShouldBe("=3420000");
    }

    [Fact]
    public void A_mount_can_be_switched_on_away_from_home()
    {
        var (_, send) = Controller(new SimulatorSettings { PowerOnPosition = new AxisPosition(60, 120) });

        send("homesensorreset|1");
        send("homesensorreset|2");

        send("homesensor|1").ShouldBe(Ahead);
        send("homesensor|2").ShouldBe(Behind);
    }

    [Theory]
    [InlineData(true, "True")]
    [InlineData(false, "False")]
    public void Capabilities_report_the_home_sensors_as_GSServer_does(bool fitted, string expected)
    {
        var (_, send) = Controller(new SimulatorSettings { HomeSensor = fitted });

        send("capabilities").ShouldBe($"=False|False|False|False|{expected}|False|False|False|SimScope|0100");
    }

    [Fact]
    public void Without_sensors_the_sensor_commands_are_unknown()
    {
        var (_, send) = Controller(new SimulatorSettings { HomeSensor = false });

        send("homesensor|1").ShouldBe("!0");
        send("homesensorreset|1").ShouldBe("!0");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_driver_reads_the_sensors_through_the_link(bool fitted)
    {
        var clock = new FakeClock();
        var settings = new SimulatorSettings { JitterMilliseconds = 0, HomeSensor = fitted };
        var driver = new SimulatorDriver();
        var transport = new SimulatedTransport(new VirtualController(clock, settings), settings, clock, clock, seed: 1);
        using var link = new MountLink(1, transport, clock, new NoLinkLog(), new TransportClaims());
        link.Start();
        driver.Attach(link, new SlotSettings { Slot = 1, DriverId = "Simulator" }, clock);
        driver.Initialize(CancellationToken.None);

        driver.HasHomeSensor.ShouldBe(fitted);
        if (!fitted) return;

        driver.GoToSteps(Axis.Axis1, 180_000); // 5 degrees
        clock.Advance(30);
        driver.ResetHomeSensor(Axis.Axis1);
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.BehindAxis);
        driver.GoToSteps(Axis.Axis1, -180_000);
        clock.Advance(30);
        driver.ReadHomeSensor(Axis.Axis1).ShouldBe(new HomeSensorReading(HomeSensorState.Tripped, 0));
        driver.ResetHomeSensor(Axis.Axis1);
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.AheadOfAxis);
    }
}
