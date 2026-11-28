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
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Faults in stopping found by the second review of the whole codebase.</summary>
public sealed class FifthReviewTests
{
    // ---- 2: abort while the poll thread is busy with a slow line ---------------------------------------

    [Fact]
    public async Task Abort_tells_both_axes_to_stop_while_the_poll_is_waiting_for_the_mount()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 1);
        h.Layer.MoveAxis(Axis.Axis2, 1);
        using var waiting = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        var held = 0;
        h.Link.Sending = command =>
        {
            if (!command.StartsWith("degrees|") || Interlocked.Exchange(ref held, 1) != 0) return;
            waiting.Set();
            answer.Wait(TimeSpan.FromSeconds(10));
        };
        var poll = Task.Run(h.Layer.Update);
        waiting.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        h.Link.Sent.Clear();

        var abort = Task.Run(h.Layer.AbortSlew);
        var both = SpinWait.SpinUntil(() =>
        {
            var sent = h.Link.Sent.ToArray();
            return sent.Any(c => c.StartsWith("stop|1")) && sent.Any(c => c.StartsWith("stop|2"));
        }, TimeSpan.FromSeconds(3));

        answer.Set();
        await Task.WhenAll(poll, abort).WaitAsync(TimeSpan.FromSeconds(10));
        both.ShouldBeTrue("axis 2 was not told to stop while the poll waited");
    }

    // ---- 10: a sync that fails -------------------------------------------------------------------------

    // Tracking stays off, as it must after counters half redefined, and that is said.
    [Fact]
    public void A_sync_that_leaves_tracking_off_says_so()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(2, 20));
        h.Link.Alter = command => command.StartsWith("setdegrees|2") ? "refused" : command;

        Should.Throw<Exception>(() => h.Layer.SyncToCoordinates(h.At(2.1, 21)));

        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Fault.ShouldNotBeNull().ShouldContain("tracking was left off");
        h.Faults.Count.ShouldBe(1);
    }

    // A sync refused before anything was touched leaves tracking as it was, with no fault.
    [Fact]
    public void A_refused_sync_raises_no_fault()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(2, 20));

        Should.Throw<SyncRefusedException>(() => h.Layer.SyncToCoordinates(h.At(8, -10)));

        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
    }

    // ---- 11: a slow axis -------------------------------------------------------------------------------

    [Fact]
    public void A_stop_is_sent_again_once_a_second_not_at_every_poll()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        // The mount never reports rest, as its stops are not understood.
        h.Link.Alter = command => command.StartsWith("stop|") ? "refused" : command;
        h.Layer.EmergencyStop();
        h.Link.Sent.Clear();

        h.Elapse(5, step: 0.05);

        h.Link.Sent.Count(c => c.StartsWith("stop|1")).ShouldBeInRange(3, 6);
        h.Link.Alter = null;
    }
}
