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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Lanes, groups, hold-off, escalation and shutdown (spec sections 7, 8 and 15).</summary>
public sealed class MountLinkLaneTests
{
    private const string Ok = "=000000\r";

    // What is waited for comes in a moment. The limit is for a test that has failed, and is long so that a busy
    // computer is not taken for one.
    private static void Wait(Func<bool> condition) =>
        SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(30)).ShouldBeTrue();

    // Opens the gate once the link has been told to end, which a request that it will not take shows. Not after a
    // time: a link let go before it is told to end goes on to send what is still queued.
    private static void ReleaseOnceEnding(LinkHarness h, ManualResetEventSlim hold) => new Thread(() =>
    {
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (limit.Elapsed < TimeSpan.FromSeconds(30))
        {
            // Taken while the link still runs, and never sent: the link's thread is held at the gate.
            var tried = h.Request("never sent\r");
            h.Link.Submit(tried);
            if (tried.Done.Task.IsCompleted) break;
            Thread.Sleep(1);
        }
        hold.Set();
    }).Start();

    [Fact]
    public void Express_goes_first_and_each_lane_keeps_its_order()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("first\r", (1, Ok));
        foreach (var payload in new[] { "E1\r", "E2\r", "N1\r", "N2\r" }) h.Transport.Expect(payload, (1, Ok));
        h.Link.Submit(h.Request("first\r"));
        Wait(() => h.Transport.Written.Count == 1);

        var n1 = h.Request("N1\r");
        var e1 = h.Request("E1\r", lane: Lane.Express);
        var n2 = h.Request("N2\r");
        var e2 = h.Request("E2\r", lane: Lane.Express);
        foreach (var r in new[] { n1, e1, n2, e2 }) h.Link.Submit(r);
        hold.Set();

        LinkHarness.Result(n2);
        h.Transport.Written.ShouldBe(["first\r", "E1\r", "E2\r", "N1\r", "N2\r"]);
    }

    // On a line that has gone silent a Set is asked again twice: a stop that is waiting does not wait for that.
    // (A query is given up for a stop as it waits, and asked again after it.)
    [Fact]
    public void A_stop_does_not_wait_for_the_retries_of_a_set_that_gets_no_answer()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("S1\r");
        h.Transport.Expect("X\r", (1, Ok));
        var silent = h.Request("S1\r", RequestKind.Set, retries: 2);
        h.Link.Submit(silent);
        Wait(() => h.Transport.Written.Count == 1);
        var stop = h.Request("X\r", RequestKind.Stop, lane: Lane.Express);
        h.Link.Submit(stop);
        // Only now does the silence begin: the stop is already waiting.
        hold.Set();

        // Time passes until the silent request has given up, however it does.
        SpinWait.SpinUntil(() =>
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(50));
            return stop.Done.Task.IsCompleted;
        }, TimeSpan.FromSeconds(30)).ShouldBeTrue("the stop was never sent");

        h.Transport.Written.ShouldBe(["S1\r", "X\r"], "no second try of the silent request before the stop");
        LinkHarness.Result(silent).Status.ShouldBe(ReplyStatus.NoReply);
    }

    // The second of a pulse's two commands waits on the first, which says nothing of the lane.
    [Fact]
    public void Only_the_first_of_a_group_counts_as_having_waited()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("G1\r", (1, Ok));
        h.Transport.Expect("G2\r", (1, Ok));
        var g2 = h.Request("G2\r", RequestKind.Pulse, lane: Lane.Express);
        h.Link.SubmitGroup([h.Request("G1\r", RequestKind.Pulse, lane: Lane.Express), g2]);
        Wait(() => h.Transport.Written.Count == 1);
        h.Clock.Advance(TimeSpan.FromSeconds(2));
        hold.Set();

        LinkHarness.Result(g2);

        h.Link.Window!.MaximumExpressWait.ShouldNotBeNull().ShouldBeLessThan(TimeSpan.FromSeconds(1));
    }

    // Stops pressed together queue behind one another, which says nothing of how soon a pulse goes.
    [Fact]
    public void Only_a_pulses_wait_is_counted()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("S1\r", (1, Ok));
        h.Transport.Expect("S2\r", (1, Ok));
        h.Link.Submit(h.Request("S1\r", RequestKind.Stop, lane: Lane.Express));
        Wait(() => h.Transport.Written.Count == 1);
        var second = h.Request("S2\r", RequestKind.Stop, lane: Lane.Express);
        h.Link.Submit(second);
        h.Clock.Advance(TimeSpan.FromSeconds(2));
        hold.Set();

        LinkHarness.Result(second);

        h.Link.Window!.MaximumExpressWait.ShouldBeNull();
    }

    // A poll is a group, and what a pulse may have to wait for.
    [Fact]
    public void A_group_of_polls_is_timed_whole_and_other_groups_are_not()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("P1\r", (1, Ok));
        h.Transport.Expect("P2\r", (1, Ok));
        h.Transport.Expect("Q1\r", (1, Ok));
        var second = h.Request("P2\r", RequestKind.Poll);
        h.Link.SubmitGroup([h.Request("P1\r", RequestKind.Poll), second]);
        Wait(() => h.Transport.Written.Count == 1);
        h.Clock.Advance(TimeSpan.FromSeconds(2));
        hold.Set();
        LinkHarness.Result(second);
        h.Send(h.Request("Q1\r"));

        var poll = h.Link.Window!.LongestPoll.ShouldNotBeNull();

        poll.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2));
        poll.ShouldBeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void A_group_is_not_interrupted()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("G1\r", (1, Ok));
        h.Transport.Expect("G2\r", (1, Ok));
        h.Transport.Expect("E1\r", (1, Ok));
        var g2 = h.Request("G2\r");
        h.Link.SubmitGroup([h.Request("G1\r"), g2]);
        Wait(() => h.Transport.Written.Count == 1);

        var express = h.Request("E1\r", lane: Lane.Express);
        h.Link.Submit(express);
        hold.Set();

        LinkHarness.Result(express);
        h.Transport.Written.ShouldBe(["G1\r", "G2\r", "E1\r"]);
    }

    [Fact]
    public void A_failure_abandons_the_rest_of_its_group()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("G1\r");
        var first = h.Request("G1\r", RequestKind.Motion);
        var second = h.Request("G2\r", RequestKind.Motion);

        h.Link.SubmitGroup([first, second]);

        LinkHarness.Result(second).Status.ShouldBe(ReplyStatus.NoReply);
        h.Transport.Written.ShouldBe(["G1\r"]);
    }

    [Fact]
    public void A_group_must_use_one_lane()
    {
        using var h = new LinkHarness();

        Should.Throw<ArgumentException>(() =>
            h.Link.SubmitGroup([h.Request("a\r"), h.Request("b\r", lane: Lane.Express)]));
    }

    [Fact]
    public void A_reservation_holds_back_a_normal_send_that_would_overrun_it()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("E1\r", (1, Ok));
        h.Transport.Expect("N1\r", (1, Ok));
        var reservation = h.Link.ReserveExpress(h.Clock.After(TimeSpan.FromMilliseconds(5)));
        var normal = h.Request("N1\r");
        h.Link.Submit(normal);

        // The link asks the time each time it looks at a request it holds back, and again several times between
        // taking one and writing it. Fifty askings after the request was queued are so either fifty looks that held it
        // back or a request long since written: no wait of a length would tell the two apart on a slow computer.
        var asked = h.Clock.Readings;
        Wait(() => h.Clock.Readings >= asked + 50);
        normal.Done.Task.IsCompleted.ShouldBeFalse();
        h.Transport.Written.ShouldBeEmpty();
        h.Send(h.Request("E1\r", lane: Lane.Express)).IsOk.ShouldBeTrue();
        reservation.Dispose();

        LinkHarness.Result(normal).IsOk.ShouldBeTrue();
        h.Transport.Written.ShouldBe(["E1\r", "N1\r"]);
    }

    [Fact]
    public void A_distant_reservation_does_not_delay_normal_sends()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("N1\r", (1, Ok));
        using var reservation = h.Link.ReserveExpress(h.Clock.After(TimeSpan.FromSeconds(10)));

        h.Send(h.Request("N1\r")).IsOk.ShouldBeTrue();
    }

    [Fact]
    public void A_forgotten_reservation_expires()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("N1\r", (1, Ok));
        h.Link.ReserveExpress(h.Clock.After(TimeSpan.Zero));
        h.Clock.Advance(TimeSpan.FromSeconds(2));

        h.Send(h.Request("N1\r")).IsOk.ShouldBeTrue();
    }

    private static void Fail(LinkHarness h, int times)
    {
        for (var i = 0; i < times; i++)
        {
            h.Transport.Expect("j\r");
            h.Send(h.Request("j\r", RequestKind.Poll));
        }
    }

    [Fact]
    public void Three_failures_degrade_the_link_and_a_success_restores_it()
    {
        using var h = new LinkHarness();
        Fail(h, 2);
        h.Link.State.ShouldBe(LinkState.Connected);
        Fail(h, 1);
        h.Link.State.ShouldBe(LinkState.Degraded);

        h.Transport.Expect("j\r", (1, Ok));
        h.Send(h.Request("j\r"));

        h.Link.State.ShouldBe(LinkState.Connected);
    }

    [Fact]
    public void Ten_failures_stop_the_mount_reopen_the_transport_and_resume()
    {
        LinkHarness? harness = null;
        var options = new MountLinkOptions
        {
            EmergencyStop = () => harness!.Link.Submit(harness.Request("stop\r", RequestKind.Stop, lane: Lane.Express))
        };
        using var h = harness = new LinkHarness(options);
        Fail(h, 9);
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r", (1, Ok));
        h.Transport.Expect("stop\r", (1, Ok)); // again once reopened

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        h.Transport.Written[^1].ShouldBe("stop\r");
        h.States.ShouldBe([LinkState.Connected, LinkState.Degraded, LinkState.SerialFault, LinkState.Connected]);
    }

    [Fact]
    public void A_failed_reopen_disconnects_and_fails_everything()
    {
        using var h = new LinkHarness(new MountLinkOptions { DegradedAfter = 1, FaultAfter = 2 });
        Fail(h, 1);
        h.Transport.OpenFault = new IOException("gone");
        Fail(h, 1);

        Wait(() => h.Link.State == LinkState.Disconnected);
        var response = h.Send(h.Request("j\r"));
        response.Status.ShouldBe(ReplyStatus.NoReply);
        response.Message.ShouldNotBeNull().ShouldContain("not connected");
    }

    [Fact]
    public void Emergency_shutdown_writes_the_stops_and_fails_queued_requests()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("busy\r", (1, Ok));
        h.Transport.Expect("stop\r");
        h.Link.Submit(h.Request("busy\r"));
        Wait(() => h.Transport.Written.Count == 1);
        var queued = h.Request("queued\r");
        h.Link.Submit(queued);
        var stop = h.Request("stop\r", RequestKind.Stop, lane: Lane.Express);
        ReleaseOnceEnding(h, hold);

        h.Link.EmergencyShutdown(() => h.Link.Submit(stop), TimeSpan.FromMilliseconds(500));

        LinkHarness.Result(queued).Status.ShouldBe(ReplyStatus.NoReply);
        stop.Done.Task.IsCompleted.ShouldBeTrue();
        h.Transport.Written.ShouldBe(["busy\r", "stop\r"]);
        h.Link.State.ShouldBe(LinkState.Disconnected);
    }

    [Fact]
    public void Only_stops_are_written_during_an_emergency()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("stop\r");
        var poll = h.Request("poll\r", RequestKind.Poll);

        h.Link.EmergencyShutdown(() =>
        {
            h.Link.Submit(poll);
            h.Link.Submit(h.Request("stop\r", RequestKind.Stop, lane: Lane.Express));
        }, TimeSpan.FromMilliseconds(500));

        LinkHarness.Result(poll).Status.ShouldBe(ReplyStatus.NoReply);
        h.Transport.Written.ShouldBe(["stop\r"]);
    }

    [Fact]
    public void An_unexpected_transport_error_does_not_end_the_link_thread()
    {
        using var h = new LinkHarness();
        h.Transport.ExpectFault("a\r", new NotSupportedException("odd driver"));
        h.Transport.Expect("b\r", (1, Ok));

        h.Send(h.Request("a\r")).Status.ShouldBe(ReplyStatus.NoReply);

        h.Send(h.Request("b\r")).IsOk.ShouldBeTrue();
    }

    [Fact]
    public void A_failing_state_listener_does_not_end_the_link_thread()
    {
        using var h = new LinkHarness(new MountLinkOptions { DegradedAfter = 1 });
        h.Link.StateChanged += (_, _) => throw new InvalidDataException("listener");
        Fail(h, 1);
        h.Transport.Expect("b\r", (1, Ok));

        h.Send(h.Request("b\r")).IsOk.ShouldBeTrue();
    }

    [Fact] // section 7.7
    public void A_slow_lane_is_reported_once_and_so_is_its_recovery()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("a\r", (1, Ok));
        foreach (var p in new[] { "b\r", "c\r", "d\r" }) h.Transport.Expect(p, (1, Ok));
        h.Link.Submit(h.Request("a\r"));
        Wait(() => h.Transport.Written.Count == 1);
        var b = h.Request("b\r");
        var c = h.Request("c\r");
        h.Link.Submit(b);
        h.Link.Submit(c);
        h.Clock.Advance(TimeSpan.FromMilliseconds(150));
        hold.Set();
        LinkHarness.Result(c);

        h.Send(h.Request("d\r"));

        h.Log.Entries.Where(e => e.Event is LinkEvent.LaneSlow or LinkEvent.LaneRecovered)
            .Select(e => e.Event).ShouldBe([LinkEvent.LaneSlow, LinkEvent.LaneRecovered]);
    }

    [Fact]
    public void Disposing_completes_whatever_is_still_queued()
    {
        var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("busy\r", (1, Ok));
        h.Link.Submit(h.Request("busy\r"));
        Wait(() => h.Transport.Written.Count == 1);
        var queued = h.Request("queued\r");
        h.Link.Submit(queued);
        ReleaseOnceEnding(h, hold);

        h.Dispose();

        LinkHarness.Result(queued).Status.ShouldBe(ReplyStatus.NoReply);
        h.Transport.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void Two_links_cannot_open_the_same_device()
    {
        var clock = new FakeClock();
        var claims = new TransportClaims();
        using var first = new MountLink(1, new ScriptedTransport(clock, "COM5"), clock, new RecordingLog(), claims);
        var secondTransport = new ScriptedTransport(clock, "com5");
        using var second = new MountLink(2, secondTransport, clock, new RecordingLog(), claims);
        first.Start();

        Should.Throw<InvalidOperationException>(second.Start).Message.ShouldContain("GS Mount 1");
        secondTransport.Opens.ShouldBe(0);

        first.Dispose();
        second.Start();
        second.State.ShouldBe(LinkState.Connected);
    }

    [Fact]
    public void Transports_without_a_key_are_never_claimed()
    {
        var clock = new FakeClock();
        var claims = new TransportClaims();
        using var first = new MountLink(1, new ScriptedTransport(clock), clock, new RecordingLog(), claims);
        using var second = new MountLink(2, new ScriptedTransport(clock), clock, new RecordingLog(), claims);

        first.Start();
        second.Start();

        second.State.ShouldBe(LinkState.Connected);
    }

    [Fact]
    public void A_failed_open_leaves_the_device_free()
    {
        var clock = new FakeClock();
        var claims = new TransportClaims();
        var broken = new ScriptedTransport(clock, "COM5") { OpenFault = new IOException("busy") };
        using var first = new MountLink(1, broken, clock, new RecordingLog(), claims);
        using var second = new MountLink(2, new ScriptedTransport(clock, "COM5"), clock, new RecordingLog(), claims);

        Should.Throw<IOException>(first.Start);

        second.Start();
        second.State.ShouldBe(LinkState.Connected);
    }
}