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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A stop does not wait for ever for a motion that will not end.</summary>
public sealed class MotionEndLimitTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public void The_usual_wait_for_a_motion_to_end_is_ten_seconds()
    {
        new PointingOptionsFor().Limit.ShouldBe(TimeSpan.FromSeconds(10));
    }

    // A slew whose thread is stuck where no cancellation can reach it, as a driver that hangs would leave it.
    private static LayerHarness Hung(ManualResetEventSlim hang, ManualResetEventSlim stuck, TimeSpan limit)
    {
        var h = new LayerHarness(options: o => o with { MotionEndLimit = limit });
        h.OnPause = _ =>
        {
            stuck.Set();
            hang.Wait();
        };
        return h;
    }

    [Fact]
    public async Task An_abort_returns_after_the_limit_when_the_motion_does_not_end_and_the_mount_is_free_again()
    {
        using var hang = new ManualResetEventSlim();
        using var stuck = new ManualResetEventSlim();
        using var h = Hung(hang, stuck, TimeSpan.FromMilliseconds(300));
        h.Layer.Tracking = true;
        _ = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        stuck.Wait(Patience).ShouldBeTrue("the slew never began");

        await Task.Run(h.Layer.AbortSlew).WaitAsync(Patience);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
        // The stuck motion, let go at last, ends without touching what came after it.
        h.OnPause = null;
        hang.Set();
        h.Run.Set();
        h.Layer.Tracking = true;
        h.Layer.SlewToCoordinates(h.At(1, 30));
        h.Layer.Slewing.ShouldBeFalse();
    }

    // What the stuck motion does when it comes back must not reach the mount: it had been stopping both axes, under a
    // mount that was tracking again.
    [Fact]
    public async Task A_motion_let_go_does_not_stop_the_mount_when_it_comes_back()
    {
        using var hang = new ManualResetEventSlim();
        using var stuck = new ManualResetEventSlim();
        using var h = Hung(hang, stuck, TimeSpan.FromMilliseconds(300));
        h.Layer.Tracking = true;
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        stuck.Wait(Patience).ShouldBeTrue("the slew never began");
        await Task.Run(h.Layer.AbortSlew).WaitAsync(Patience);
        h.OnPause = null;
        h.Driver.GetAxisStatus(Core.Domain.Axis.Axis1).FullStop.ShouldBeFalse("the mount is not tracking again");

        hang.Set();
        await Should.ThrowAsync<OperationCanceledException>(async () => await slew.WaitAsync(Patience));

        h.Driver.GetAxisStatus(Core.Domain.Axis.Axis1).FullStop.ShouldBeFalse();
    }

    private sealed record PointingOptionsFor
    {
        public TimeSpan Limit { get; } = new LayerHarness().Options.MotionEndLimit;
    }
}
