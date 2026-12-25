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
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>An abort that returns once the axes have been told to stop, and sees to the rest by itself.</summary>
public sealed class AbortWithoutWaitingTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // A slew at speed, held there: every wait of the layer stands until Run is set.
    private static void SlewAndHold(LayerHarness h)
    {
        h.Layer.Tracking = true;
        h.Run.Reset();
        _ = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(5);
    }

    private static async Task<Task> Begun(LayerHarness h)
    {
        var call = Task.Factory.StartNew(h.Layer.BeginAbortSlew);
        (await Task.WhenAny(call, Task.Delay(Patience))).ShouldBeSameAs(call, "the abort waited for the axes");
        return await call;
    }

    [Fact]
    public async Task It_returns_while_the_axes_brake_and_reads_as_slewing_until_they_rest()
    {
        using var h = new LayerHarness();
        SlewAndHold(h);

        var rest = await Begun(h);

        rest.IsCompleted.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeTrue();
        h.Run.Set();
        await rest.WaitAsync(Patience);
        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.Fault.ShouldBeNull();
        var at = h.Pointing();
        h.Elapse(30);
        h.ErrorArcseconds(at).ShouldBeLessThan(5);
    }

    [Fact]
    public async Task A_command_given_meanwhile_waits_for_the_abort_to_finish()
    {
        using var h = new LayerHarness();
        SlewAndHold(h);
        var rest = await Begun(h);

        var move = Task.Run(() => h.Layer.MoveAxis(Axis.Axis1, 1));

        // The pause decides nothing, and correct code cannot fail it. What shows that the move waited is below: it is
        // still under way at the end, which an abort that finished after it would have ended.
        (await Task.WhenAny(move, Task.Delay(200))).ShouldNotBeSameAs(move);
        h.Run.Set();
        await move.WaitAsync(Patience);
        await rest.WaitAsync(Patience);
        h.Layer.SlewState.ShouldBe(SlewState.MoveAxis);
        var from = h.Position();
        h.Elapse(5);
        Math.Abs(h.Position().Axis1Degrees - from.Axis1Degrees).ShouldBeGreaterThan(3);
    }

    [Fact]
    public void An_abort_whose_first_stop_is_refused_still_tells_the_other_axis()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis2, 2);
        h.Link.Sent.Clear();
        var first = true;
        // The link fails on the first stop, as a serial line that times out does.
        h.Link.Sending = command =>
        {
            if (!command.StartsWith("stop|", StringComparison.Ordinal) || !first) return;
            first = false;
            throw new TimeoutException("The mount did not answer");
        };

        Should.Throw<Exception>(() => h.Layer.BeginAbortSlew());

        h.Link.Sent.Count(command => command.StartsWith("stop|", StringComparison.Ordinal)).ShouldBe(2,
            "each axis is told, whatever became of the other");
    }

    // A debugger takes an exception that leaves code on a thread of its own for unhandled, and stops the server.
    [Fact]
    public void A_parked_mount_refuses_on_the_callers_own_thread()
    {
        using var h = new LayerHarness();
        h.Layer.Park();
        h.WaitWhileSlewing();
        var raised = new ConcurrentQueue<(Exception Exception, int Thread)>();
        void See(object? sender, FirstChanceExceptionEventArgs e) =>
            raised.Enqueue((e.Exception, Environment.CurrentManagedThreadId));
        AppDomain.CurrentDomain.FirstChanceException += See;
        try
        {
            var refusal = Should.Throw<MountParkedException>(() => { _ = h.Layer.BeginAbortSlew(); });

            raised.Where(r => ReferenceEquals(r.Exception, refusal)).Select(r => r.Thread).Distinct()
                .ShouldBe([Environment.CurrentManagedThreadId]);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= See;
        }
    }

    [Fact]
    public async Task Axes_that_do_not_stop_are_reported_to_whoever_watches_Slewing()
    {
        using var h = new LayerHarness();
        h.Layer.MoveAxis(Axis.Axis1, 1);
        h.Link.Alter = command => command.StartsWith("stop|") ? "refused" : command;

        var rest = h.Layer.BeginAbortSlew();

        await Should.ThrowAsync<SlewException>(() => rest.WaitAsync(Patience));
        h.Layer.LastError.ShouldBeOfType<SlewException>();
        h.Layer.Fault.ShouldNotBeNull();
        h.Layer.Slewing.ShouldBeTrue();
    }
}
