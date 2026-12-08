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
using System.Globalization;
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Physics computed from elapsed time (spec section 9.3).</summary>
public sealed class VirtualControllerTests
{
    private readonly FakeClock _clock = new();
    private readonly VirtualController _controller;

    public VirtualControllerTests() =>
        _controller = new VirtualController(_clock, new SimulatorSettings { MaximumRate = 4, Acceleration = 2 });

    private string Send(string command) => _controller.Execute(command, _clock.GetTimestamp());

    private double Degrees(int axis) => double.Parse(Send($"degrees|{axis}")[1..], CultureInfo.InvariantCulture);

    [Fact]
    public void Reports_the_GSServer_simulator_identity_and_resolution()
    {
        Send("mountname").ShouldBe("=SimScope");
        Send("mountversion").ShouldBe("=0100");
        Send("getrevsteps").ShouldBe("=12960000");
    }

    [Theory]
    [InlineData(0, "=64800")]
    [InlineData(60, "=9024.641")]
    [InlineData(5, "=3008.214")]
    public void The_worm_turns_in_the_period_asked_for_and_never_under_twenty_seconds(double seconds, string steps) =>
        new VirtualController(_clock, new SimulatorSettings { WormPeriodSeconds = seconds })
            .Execute("spw", _clock.GetTimestamp()).ShouldBe(steps);

    [Fact]
    public void Tracking_moves_in_proportion_to_elapsed_time_per_axis()
    {
        Send("tracking|1|0.5").ShouldBe("=ok");
        _clock.Advance(3600);

        Degrees(1).ShouldBe(1800, 1e-6);
        Degrees(2).ShouldBe(0);
        Send("steps|1").ShouldBe("=64800000");
    }

    [Fact]
    public void Reading_often_or_rarely_gives_the_same_position()
    {
        Send("tracking|1|0.1");
        for (var i = 0; i < 1000; i++)
        {
            _clock.Advance(0.007);
            Degrees(1);
        }

        Degrees(1).ShouldBe(0.7, 1e-9);
    }

    [Fact]
    public void A_pulse_adds_to_tracking_until_cleared()
    {
        Send("tracking|1|0.004");
        Send("pulse|1|0.002");
        _clock.Advance(10);
        Send("pulse|1|0");
        _clock.Advance(10);

        Degrees(1).ShouldBe(0.1, 1e-9);
    }

    [Fact]
    public void A_long_goto_accelerates_cruises_and_brakes()
    {
        Send("gototarget|1|20"); // 2 s and 4 degrees to reach 4 deg/s, 3 s cruising, 2 s braking

        _clock.Advance(1);
        Degrees(1).ShouldBe(1, 1e-9);
        _clock.Advance(2);
        Degrees(1).ShouldBe(8, 1e-9);
        _clock.Advance(3.9);
        Send("axisstatus|1").ShouldBe("=True|False|True");
        _clock.Advance(0.1);
        Degrees(1).ShouldBe(20, 1e-9);
        Send("axisstatus|1").ShouldBe("=False|True|True");
    }

    [Fact]
    public void A_short_goto_never_reaches_full_speed()
    {
        Send("gototarget|2|-2"); // peaks at 2 deg/s after 1 s

        _clock.Advance(1);
        Degrees(2).ShouldBe(-1, 1e-9);
        _clock.Advance(1);
        Degrees(2).ShouldBe(-2, 1e-9);
        Send("axisstatus|2").ShouldBe("=False|True|False");
        _clock.Advance(100);
        Degrees(2).ShouldBe(-2, 1e-9);
    }

    [Fact]
    public void Tracking_resumes_when_a_goto_ends()
    {
        Send("tracking|1|0.01");
        Send("gototarget|1|2");

        _clock.Advance(12); // 2 s goto, then 10 s tracking

        Degrees(1).ShouldBe(2.1, 1e-9);
    }

    [Fact]
    public void A_gentle_stop_brakes_and_an_instant_stop_does_not()
    {
        Send("gototarget|1|20");
        _clock.Advance(3); // at 8 degrees, 4 deg/s
        Send("stop|1|False");
        _clock.Advance(10);
        Degrees(1).ShouldBe(12, 1e-9);

        Send("gototarget|1|40");
        _clock.Advance(1);
        Send("stop|1|True");
        _clock.Advance(10);
        Degrees(1).ShouldBe(13, 1e-9);
    }

    [Fact]
    public void Stop_ends_every_kind_of_motion()
    {
        foreach (var command in new[] { "tracking|1|1", "pulse|1|1", "moveaxisrate|1|1", "slew|1|1", "radecrate|1|1" })
            Send(command);
        Send("stop|1|True");
        _clock.Advance(5);

        Degrees(1).ShouldBe(0);
        Send("axisstatus|1").ShouldBe("=False|True|True");
    }

    [Fact]
    public void Move_axis_replaces_tracking_and_is_limited_to_the_maximum_rate()
    {
        Send("tracking|1|0.5");
        Send("moveaxisrate|1|-100");
        _clock.Advance(2);

        Degrees(1).ShouldBe(-8, 1e-9);
        Send("axisstatus|1").ShouldBe("=True|False|False");
    }

    [Fact]
    public void The_position_can_be_redefined_without_motion()
    {
        Send("setdegrees|2|90");
        _clock.Advance(1);

        Degrees(2).ShouldBe(90);
    }

    [Theory]
    [InlineData("nonsense", "!0")]
    [InlineData("steps", "!1")]
    [InlineData("steps|3", "!1")]
    [InlineData("tracking|1|fast", "!1")]
    [InlineData("tracking|1|NaN", "!1")]
    [InlineData("gototarget|1", "!1")]
    public void Bad_commands_get_error_codes(string command, string reply) => Send(command).ShouldBe(reply);
}