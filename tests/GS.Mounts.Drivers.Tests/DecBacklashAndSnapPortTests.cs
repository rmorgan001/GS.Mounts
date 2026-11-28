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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Declination backlash on guide pulses, and the simulator's snap ports.</summary>
public sealed class DecBacklashAndSnapPortTests
{
    // At half the sidereal rate, 200 ms of travel.
    private static (LayerHarness Harness, int Steps) WithBacklash()
    {
        int steps;
        using (var probe = new LayerHarness())
        {
            var perStep = 360.0 / new SimulatorSettings().StepsPerRevolution;
            steps = (int)Math.Round(probe.Layer.GuideRateDeclination * 0.2 / perStep);
        }
        var h = new LayerHarness(options: o => o with { DecBacklashSteps = steps });
        h.Layer.Tracking = true;
        return (h, steps);
    }

    private static int Pulse(LayerHarness h, GuideDirection direction)
    {
        h.Layer.PulseGuide(direction, 100);
        var started = h.Pulses.Started[^1];
        h.Pulses.Finish(started.Axis);
        return started.Milliseconds;
    }

    [Fact]
    public void A_declination_pulse_that_reverses_is_lengthened_by_the_backlash()
    {
        var (h, _) = WithBacklash();
        using var disposing = h;

        Pulse(h, GuideDirection.North).ShouldBe(100); // nothing yet to reverse
        Pulse(h, GuideDirection.North).ShouldBe(100);
        Pulse(h, GuideDirection.South).ShouldBeInRange(298, 302);
        Pulse(h, GuideDirection.South).ShouldBe(100);
        Pulse(h, GuideDirection.North).ShouldBeInRange(298, 302);
    }

    [Fact]
    public void Right_ascension_pulses_are_left_alone_and_do_not_count_as_a_reversal()
    {
        var (h, _) = WithBacklash();
        using var disposing = h;

        Pulse(h, GuideDirection.North);
        Pulse(h, GuideDirection.East).ShouldBe(100);
        Pulse(h, GuideDirection.West).ShouldBe(100);
        Pulse(h, GuideDirection.North).ShouldBe(100);
    }

    [Fact]
    public void The_backlash_adds_at_most_a_second()
    {
        using var h = new LayerHarness(options: o => o with { DecBacklashSteps = 100000 });
        h.Layer.Tracking = true;

        Pulse(h, GuideDirection.North);
        Pulse(h, GuideDirection.South).ShouldBe(1100);
    }

    [Fact]
    public void With_none_set_a_reversal_is_as_asked()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        Pulse(h, GuideDirection.North);
        Pulse(h, GuideDirection.South).ShouldBe(100);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_simulator_switches_a_snap_port(int port)
    {
        var clock = new FakeClock();
        var controller = new VirtualController(clock, new SimulatorSettings());

        controller.Execute($"snapport|{port}|True", clock.GetTimestamp()).ShouldBe("=ok");

        controller.SnapPort(port).ShouldBeTrue();
        controller.SnapPort(3 - port).ShouldBeFalse();
        controller.Execute($"snapport|{port}|False", clock.GetTimestamp()).ShouldBe("=ok");
        controller.SnapPort(port).ShouldBeFalse();
    }

    [Theory]
    [InlineData("snapport|3|True")]
    [InlineData("snapport|1")]
    [InlineData("snapport|1|maybe")]
    public void A_bad_snap_command_is_refused(string command)
    {
        var clock = new FakeClock();

        new VirtualController(clock, new SimulatorSettings()).Execute(command, clock.GetTimestamp()).ShouldBe("!1");
    }
}
