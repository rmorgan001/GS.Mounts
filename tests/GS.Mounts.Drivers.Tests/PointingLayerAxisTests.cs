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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Moves of single axes, as the mount API asks for them. Limits apply to them (spec section 12).</summary>
public sealed class PointingLayerAxisTests
{
    [Fact]
    public void An_axis_moved_by_command_reports_its_rate_until_it_is_set_to_zero()
    {
        using var h = new LayerHarness();
        h.Layer.MoveRate(Axis.Axis1).ShouldBe(0);

        h.Layer.MoveAxis(Axis.Axis1, 0.5);
        h.Layer.MoveAxis(Axis.Axis2, -0.25);

        h.Layer.MoveRate(Axis.Axis1).ShouldBe(0.5);
        h.Layer.MoveRate(Axis.Axis2).ShouldBe(-0.25);

        h.Layer.MoveAxis(Axis.Axis1, 0);

        h.Layer.MoveRate(Axis.Axis1).ShouldBe(0);
        h.Layer.MoveRate(Axis.Axis2).ShouldBe(-0.25);
    }

    [Fact]
    public void Stopping_an_axis_ends_tracking_and_leaves_both_still()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));

        h.Layer.StopAxis(Axis.Axis1, instant: false);

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        var stopped = h.Position();
        h.Elapse(30);
        h.Position().ShouldBe(stopped);
    }

    [Fact]
    public async Task Stopping_an_axis_ends_a_slew()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(3);

        await h.Interrupt(slew, () => h.Layer.StopAxis(Axis.Axis2, instant: false));

        h.Layer.Slewing.ShouldBeFalse();
        h.Clock.Advance(5);
        var stopped = h.Position();
        h.Elapse(30);
        h.Position().ShouldBe(stopped);
    }

    [Fact]
    public void Stopping_one_moving_axis_leaves_the_other_moving()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 0.1);
        h.Layer.MoveAxis(Axis.Axis2, -0.1);

        h.Layer.StopAxis(Axis.Axis1, instant: true);

        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(0);
        h.Layer.DesiredRate(Axis.Axis2).ShouldBe(-0.1);
        h.Layer.Slewing.ShouldBeTrue();
    }

    [Fact]
    public async Task An_axis_goes_to_an_angle_while_the_other_stays()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();

        var move = h.Layer.MoveAxisTo(Axis.Axis2, 40);

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.Tracking.ShouldBeFalse();
        h.Run.Set();
        await move;
        h.Position().Axis1Degrees.ShouldBe(90, 0.01);
        h.Position().Axis2Degrees.ShouldBe(40, 0.01);
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, Axis.Axis1, -30)]   // past the hour angle limit
    [InlineData(AlignmentMode.AltAz, Axis.Axis2, 85)]          // past the altitude limit
    [InlineData(AlignmentMode.Polar, Axis.Axis1, 150)]         // past the fork's travel
    public void An_angle_past_a_limit_is_refused(AlignmentMode mode, Axis axis, double degrees)
    {
        using var h = new LayerHarness(mode);
        h.Link.Sent.Clear();

        var refused = Should.Throw<SlewException>(() => h.Layer.MoveAxisTo(axis, degrees));

        refused.Reason.ShouldBe(SlewFailure.Unreachable);
        h.Link.Sent.ShouldNotContain(c => c.StartsWith("gototarget"));
    }

    [Fact]
    public void An_axis_pulse_adds_its_rate()
    {
        using var h = new LayerHarness();

        h.Layer.PulseAxis(Axis.Axis2, -0.01, 500);
        h.Layer.PulseAxis(Axis.Axis1, 0.01, 0); // nothing

        h.Pulses.Started.ShouldBe([(Axis.Axis2, -0.01, 500)]);
    }

    [Theory]
    [InlineData(5, 100)]
    [InlineData(0.01, 30_001)]
    [InlineData(double.NaN, 100)]
    public void An_axis_pulse_out_of_range_is_refused(double rate, int milliseconds)
    {
        using var h = new LayerHarness();

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.PulseAxis(Axis.Axis1, rate, milliseconds));
        h.Pulses.Started.ShouldBeEmpty();
    }

    [Fact]
    public void An_axis_pulse_that_would_pass_a_limit_is_refused()
    {
        using var h = new LayerHarness(slot: s => s with { Limits = new LimitSettings(-90, 5, 5) });

        // From axis 1 at 90 degrees, 120 degrees towards and past the limit near zero.
        Should.Throw<InvalidOperationException>(() => h.Layer.PulseAxis(Axis.Axis1, -4, 30_000));
        h.Layer.PulseAxis(Axis.Axis1, -4, 1000);

        h.Pulses.Started.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_parked_mount_refuses_axis_moves_but_may_be_told_to_stop()
    {
        using var h = new LayerHarness();
        await h.Layer.Park();
        h.WaitWhileSlewing();

        Should.Throw<MountParkedException>(() => h.Layer.MoveAxisTo(Axis.Axis1, 80));
        Should.Throw<MountParkedException>(() => h.Layer.PulseAxis(Axis.Axis1, 0.01, 100));
        Should.NotThrow(() => h.Layer.StopAxis(Axis.Axis1, instant: false));
        h.Layer.AtPark.ShouldBeTrue();
    }
}
