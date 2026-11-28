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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A stop or a tracking change that does not reach the mount must not pass for done.</summary>
public sealed class UnconfirmedStopTests
{
    private static Func<string, string> Refusing(string prefix) =>
        command => command.StartsWith(prefix) ? "refused" : command;

    private static void ShouldBeStill(LayerHarness h)
    {
        var stopped = h.Position();
        h.Elapse(30);
        h.Position().ShouldBe(stopped);
    }

    [Theory]
    [InlineData("tracking|1|")]
    [InlineData("tracking|2|")]
    public void A_failed_switch_of_tracking_off_stops_the_mount(string lost)
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Link.Alter = Refusing(lost);

        Should.Throw<MountException>(() => h.Layer.Tracking = false);
        h.Link.Alter = null;
        h.Elapse(5);

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldNotBeNull();
        h.Faults.Count.ShouldBe(1);
        ShouldBeStill(h);
    }

    [Fact]
    public void A_failed_switch_of_tracking_on_leaves_it_off()
    {
        using var h = new LayerHarness();
        h.Link.Alter = Refusing("tracking|2|");

        Should.Throw<MountException>(() => h.Layer.Tracking = true);
        h.Link.Alter = null;
        h.Elapse(5);

        h.Layer.Tracking.ShouldBeFalse();
        ShouldBeStill(h);
    }

    [Fact]
    public void A_move_whose_rate_is_refused_does_not_start_later()
    {
        using var h = new LayerHarness();
        h.Link.Alter = Refusing("tracking|1|");

        Should.Throw<MountException>(() => h.Layer.MoveAxis(Axis.Axis1, 1));
        h.Link.Alter = null;
        h.Elapse(5);

        h.Layer.Slewing.ShouldBeFalse();
        ShouldBeStill(h);
    }

    [Fact]
    public void Altazimuth_tracking_does_not_go_back_to_an_old_target()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 20));
        h.Layer.EmergencyStop();
        h.Layer.SlewToAltAz(new(150, 40));
        h.Link.Alter = Refusing("degrees|");
        Should.Throw<MountException>(() => h.Layer.Tracking = true);
        h.Link.Alter = null;
        var here = h.Horizontal();

        h.Elapse(60);

        Math.Abs(h.Horizontal().AltitudeDegrees - here.AltitudeDegrees).ShouldBeLessThan(1);
    }

    [Theory]
    [InlineData("emergency stop")]
    [InlineData("fault")]
    public void A_stop_the_mount_refused_is_sent_again_until_the_axes_rest(string how)
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Link.Alter = Refusing("stop|");
        if (how == "emergency stop") h.Layer.EmergencyStop();
        else h.Layer.ReportFault("lost");
        h.Link.Alter = null;

        h.Elapse(2);

        ShouldBeStill(h);
    }

    [Fact]
    public void A_mount_that_goes_on_moving_after_a_stop_is_reported_and_reads_as_slewing()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Link.Alter = Refusing("stop|");
        h.Layer.EmergencyStop();

        h.Elapse(15);

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.Fault.ShouldNotBeNull().ShouldContain("did not stop");
        h.Faults.Count.ShouldBe(1);
        h.Link.Alter = null;
        h.Elapse(2);
        h.Layer.Slewing.ShouldBeFalse();
        ShouldBeStill(h);
    }

    [Theory]
    [InlineData("move axis")]
    [InlineData("stop axis")]
    [InlineData("abort")]
    public void An_axis_that_does_not_stop_is_not_taken_for_stopped(string how)
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 1);
        h.Link.Alter = Refusing("stop|");

        Should.Throw<SlewException>(() =>
        {
            switch (how)
            {
                case "move axis": h.Layer.MoveAxis(Axis.Axis1, 0); break;
                case "stop axis": h.Layer.StopAxis(Axis.Axis1, false); break;
                default: h.Layer.AbortSlew(); break;
            }
        });

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.Fault.ShouldNotBeNull();
        h.Link.Alter = null;
        h.Elapse(2);
        h.Layer.Slewing.ShouldBeFalse();
        ShouldBeStill(h);
    }

    [Fact]
    public void Moving_again_after_a_stop_is_not_undone_by_the_check()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Layer.EmergencyStop();

        h.Layer.MoveAxis(Axis.Axis1, 1);
        var from = h.Position();
        h.Elapse(5);

        h.Layer.Slewing.ShouldBeTrue();
        Math.Abs(h.Position().Axis1Degrees - from.Axis1Degrees).ShouldBeGreaterThan(3);
    }
}
