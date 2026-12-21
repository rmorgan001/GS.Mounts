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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The simulator's power-loss and clutch-move switches and its settable pointing errors (pointing model spec section 15).</summary>
public sealed class SimulatorPointingSwitchesTests
{
    private readonly FakeClock _clock = new();
    private readonly SimulatorSettings _settings = new();
    private readonly VirtualController _controller;

    public SimulatorPointingSwitchesTests() => _controller = new VirtualController(_clock, _settings);

    private string Send(string command) => _controller.Execute(command, _clock.GetTimestamp());

    private double Degrees(int axis) => double.Parse(Send($"degrees|{axis}")[1..], System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A_clutch_move_changes_the_true_angle_and_leaves_the_counter_alone()
    {
        Send("setdegrees|1|10");
        var before = _controller.TrueDegrees(1);

        _controller.SlipClutch(1, 2.5);

        Degrees(1).ShouldBe(10);
        _controller.TrueDegrees(1).ShouldBe(before + 2.5, 1e-12);
        _controller.TrueDegrees(2).ShouldBe(_controller.TrueDegrees(2));
    }

    [Fact]
    public void Losing_power_zeroes_the_counters_stops_the_axes_and_leaves_the_true_angles()
    {
        Send("tracking|1|0.5");
        _clock.Advance(100);
        Degrees(1).ShouldBe(50, 1e-6);
        var trueBefore = _controller.TrueDegrees(1);

        _controller.LosePower();
        _clock.Advance(100);

        Degrees(1).ShouldBe(0);
        Degrees(2).ShouldBe(0);
        _controller.TrueDegrees(1).ShouldBe(trueBefore, 1e-9);
        Send("axisstatus|1").ShouldBe("=False|True|True");
    }

    [Fact]
    public void An_axis_other_than_one_or_two_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => _controller.SlipClutch(3, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => _controller.TrueDegrees(0));
    }

    [Fact]
    public void The_api_sets_the_pointing_errors_and_reaches_the_switches_while_the_mount_runs()
    {
        var api = new SimulatorApi(_settings, _controller)
        {
            PolarAzimuthArcseconds = 300,
            PolarElevationArcseconds = -200,
            ConeArcseconds = 60,
            RefractionArcseconds = 57,
        };

        _settings.PointingErrors.PolarAzimuthArcseconds.ShouldBe(300);
        _settings.PointingErrors.PolarElevationArcseconds.ShouldBe(-200);
        _settings.PointingErrors.ConeArcseconds.ShouldBe(60);
        _settings.PointingErrors.RefractionArcseconds.ShouldBe(57);

        Send("setdegrees|1|5");
        api.LosePower();
        Degrees(1).ShouldBe(0);
    }

    [Fact]
    public void The_api_refuses_a_non_finite_error_a_negative_refraction_and_switches_without_a_running_mount()
    {
        var api = new SimulatorApi(_settings);

        Should.Throw<ArgumentOutOfRangeException>(() => api.ConeArcseconds = double.NaN);
        Should.Throw<ArgumentOutOfRangeException>(() => api.RefractionArcseconds = -1);
        Should.Throw<InvalidOperationException>(api.LosePower);
        Should.Throw<InvalidOperationException>(() => api.SlipClutch(1, 1));
    }

    [Fact]
    public void The_errors_are_all_zero_by_default_so_an_ordinary_simulator_is_unchanged()
    {
        var e = new SimulatorSettings().PointingErrors;

        new[]
        {
            e.IndexHourAngleArcseconds, e.IndexDeclinationArcseconds, e.ConeArcseconds, e.NonPerpendicularArcseconds,
            e.PolarAzimuthArcseconds, e.PolarElevationArcseconds, e.FlexureArcseconds, e.RefractionArcseconds,
        }.ShouldAllBe(x => x == 0);
    }
}
