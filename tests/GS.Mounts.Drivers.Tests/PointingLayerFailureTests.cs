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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>What the pointing layer does when something goes wrong part way through.</summary>
public sealed class PointingLayerFailureTests
{
    /// <summary>The command is not understood, so the mount answers with an error.</summary>
    private static Func<string, string> Refusing(string prefix) =>
        command => command.StartsWith(prefix) ? "refused" : command;

    private static void ShouldBeStill(LayerHarness h)
    {
        var stopped = h.Position();
        h.Elapse(30);
        h.Position().ShouldBe(stopped);
    }

    [Fact]
    public async Task Move_axis_that_ends_a_slew_does_not_return_to_the_old_target()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 20));
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 40));
        h.Clock.Advance(5);

        await h.Interrupt(slew, () => h.Layer.MoveAxis(Axis.Axis1, 1));

        // The other axis tracks from where it is.
        Math.Abs(h.Layer.DesiredRate(Axis.Axis2)).ShouldBeLessThan(0.02);
    }

    [Theory]
    [InlineData("emergency stop")]
    [InlineData("pulse fault")]
    [InlineData("tracking off")]
    public void A_pulse_that_will_not_end_does_not_prevent_a_stop(string stop)
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));
        h.Layer.PulseGuide(GuideDirection.North, 20_000);
        h.Pulses.CancelFails = true;

        switch (stop)
        {
            case "emergency stop": h.Layer.EmergencyStop(); break;
            case "pulse fault": h.Layer.ReportFault("lost"); break;
            default: h.Layer.Tracking = false; break;
        }
        h.Pulses.CancelFails = false;
        h.Pulses.Cancel();

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(0);
        ShouldBeStill(h);
    }

    [Fact]
    public async Task A_pulse_fault_during_a_slew_ends_the_slew()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(3);

        await h.Interrupt(slew, () => h.Layer.ReportFault("lost"));

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldBe("lost");
        h.Clock.Advance(5); // to brake
        ShouldBeStill(h);
    }

    [Fact]
    public async Task Auto_home_that_cannot_reach_a_position_leaves_the_counters()
    {
        using var h = new LayerHarness();
        h.Link.Sent.Clear();
        // Axis 2 always ends half a degree beyond where it was sent.
        h.Link.Alter = command => command.StartsWith("gototarget|2|")
            ? "gototarget|2|" + (double.Parse(command[13..], System.Globalization.CultureInfo.InvariantCulture) + 0.5)
                .ToString(System.Globalization.CultureInfo.InvariantCulture)
            : command;

        var failed = await Should.ThrowAsync<SlewException>(() => h.Layer.AutoHome());
        h.WaitWhileSlewing();

        failed.Reason.ShouldBe(SlewFailure.Missed);
        h.Layer.LastError.ShouldBe(failed);
        h.Link.Sent.ShouldNotContain(c => c.StartsWith("setdegrees"));
    }

    [Fact]
    public void A_failure_to_resume_tracking_stops_the_mount()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        // Axis 1 will take its tracking rate; axis 2 will not.
        h.Link.Alter = Refusing("tracking|2|");

        h.Run.Set();
        h.WaitWhileSlewing();

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldNotBeNull();
        h.Faults.Count.ShouldBe(1);
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(0);
        ShouldBeStill(h);
    }

    [Fact]
    public void An_axis_is_commanded_again_after_a_stop_that_failed()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 20));
        h.Layer.MoveAxis(Axis.Axis1, 1);
        // The position cannot be read once the axis has stopped.
        h.Link.Alter = Refusing("degrees|");

        Should.Throw<MountException>(() => h.Layer.MoveAxis(Axis.Axis1, 0));
        h.Link.Alter = null;
        h.Link.Sent.Clear();
        h.Elapse(5);

        h.Link.Sent.ShouldContain(c => c.StartsWith("tracking|1|"));
        h.Layer.Slewing.ShouldBeFalse();
        Math.Abs(h.Layer.DesiredRate(Axis.Axis1)).ShouldBeLessThan(0.02);
    }

    // A command may arrive while the slot is closing. It must not set the mount moving after it was stopped.
    [Fact]
    public void A_closed_layer_commands_nothing()
    {
        using var h = new LayerHarness();
        h.Layer.Dispose();
        h.Link.Sent.Clear();
        Action[] commands =
        [
            () => h.Layer.Tracking = true,
            () => h.Layer.SlewToAltAz(new(150, 40)),
            () => h.Layer.MoveAxis(Axis.Axis1, 1),
            () => h.Layer.Park(),
            () => h.Layer.Unpark(),
            () => h.Layer.SetPark(),
            () => h.Layer.FindHome(),
            () => h.Layer.AutoHome(),
            () => h.Layer.SyncToAltAz(new(150, 40)),
            () => h.Layer.PulseGuide(GuideDirection.North, 100)
        ];

        foreach (var command in commands) Should.Throw<ObjectDisposedException>(command);

        h.Link.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Find_home_turns_tracking_off_even_when_already_there()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        await h.Layer.FindHome();

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.DesiredRate(Axis.Axis1).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracking_cannot_be_switched_on_while_homing(bool autoHome)
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(3, 20));
        h.Layer.Tracking = false;
        h.Run.Reset();
        var homing = autoHome ? h.Layer.AutoHome() : h.Layer.FindHome();

        Should.Throw<InvalidOperationException>(() => h.Layer.Tracking = true);

        h.Run.Set();
        await homing;
        h.Layer.Tracking.ShouldBeFalse();
    }
}
