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

/// <summary>Stops that matter: after a serial fault, and when the mount refuses one.</summary>
public sealed class LinkRecoveryTests
{
    private const string Ok = "=000000\r";

    // What is waited for comes in a moment. The limit is for a test that has failed, and is long so that a busy
    // computer is not taken for one.
    private static void Wait(Func<bool> until) =>
        SpinWait.SpinUntil(until, TimeSpan.FromSeconds(30)).ShouldBeTrue("not reached");

    private static MountRequest Stop(LinkHarness h, int retries = 0) =>
        h.Request("stop\r", RequestKind.Stop, retries, lane: Lane.Express);

    // A link that faults at its first failure and stops its mount with one command.
    private static LinkHarness Faulting(Action<LinkHarness>? during = null, Func<MountLinkOptions, MountLinkOptions>? tune = null)
    {
        LinkHarness? harness = null;
        var options = new MountLinkOptions
        {
            DegradedAfter = 1,
            FaultAfter = 1,
            ReopenDelay = TimeSpan.FromMilliseconds(1),
            EmergencyStop = () =>
            {
                during?.Invoke(harness!);
                harness!.Link.Submit(Stop(harness));
            }
        };
        return harness = new LinkHarness(tune is null ? options : tune(options));
    }

    [Fact]
    public void The_stop_is_sent_again_once_the_line_is_open_again()
    {
        var openedAtStop = new List<int>();
        using var h = Faulting(x => openedAtStop.Add(x.Transport.Opens));
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r"); // lost on the faulty line
        h.Transport.Expect("stop\r", (1, Ok));

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        openedAtStop.ShouldBe([1, 2]);
        h.Transport.Written.ShouldBe(["j\r", "stop\r", "stop\r"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("!0\r")]
    public void A_mount_that_will_not_confirm_the_stop_after_reopening_is_given_up(string reply)
    {
        using var h = Faulting(tune: o => o with { ReopenAttempts = 1 });
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r", reply.Length == 0 ? [] : [(1d, reply)]);
        h.Transport.Expect("stop\r"); // the last stop
        // Looked at as the change is told, on the link's own thread: whoever sees the mount given up can read why.
        var explained = false;
        h.Link.StateChanged += (_, state) =>
        {
            if (state == LinkState.Disconnected) explained = h.Log.Entries.Any(e => e.Event == LinkEvent.ReopenFailed);
        };

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Link.State == LinkState.Disconnected);
        Wait(() => Volatile.Read(ref explained));
    }

    [Fact]
    public void The_line_is_reopened_again_when_the_first_reopen_does_not_confirm_the_stop()
    {
        using var h = Faulting();
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r"); // lost on the faulty line
        h.Transport.Expect("stop\r"); // first reopen: no answer
        h.Transport.Expect("stop\r", (1, Ok)); // second reopen: confirmed

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Transport.Opens == 3 && h.Link.State == LinkState.Connected);
        // A try that failed is not the mount given up: it is written as a try.
        h.Log.Entries.Count(e => e.Event == LinkEvent.ReopenAttempt).ShouldBe(1);
        h.Log.Entries.ShouldNotContain(e => e.Event == LinkEvent.ReopenFailed);
    }

    [Fact]
    public void A_mount_still_unconfirmed_after_every_reopen_attempt_is_given_up()
    {
        using var h = Faulting(tune: o => o with { ReopenAttempts = 3 });
        h.Transport.Expect("j\r");
        for (var i = 0; i < 5; i++) h.Transport.Expect("stop\r");

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Link.State == LinkState.Disconnected);
        h.Transport.Opens.ShouldBe(4);
        h.Log.Entries.Count(e => e.Event == LinkEvent.ReopenAttempt).ShouldBe(2);
        var given = h.Log.Entries.Where(e => e.Event == LinkEvent.ReopenFailed).ShouldHaveSingleItem();
        System.Text.Encoding.UTF8.GetString(given.Bytes).ShouldStartWith("Gave up the connection: ");
    }

    [Fact]
    public void A_line_that_keeps_failing_after_each_reopen_is_given_up_without_another_reopen()
    {
        using var h = Faulting(tune: o => o with { MaximumRecoveries = 1 });
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));
        h.Send(h.Request("j\r", RequestKind.Poll));
        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r"); // the last stop

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Link.State == LinkState.Disconnected);
        h.Transport.Opens.ShouldBe(2);
        h.Log.Entries.ShouldContain(e => e.Event == LinkEvent.ReopenFailed);
    }

    [Fact]
    public void A_last_stop_is_written_before_the_mount_is_given_up()
    {
        using var h = Faulting(tune: o => o with { ReopenAttempts = 2 });
        h.Transport.Expect("j\r");
        for (var i = 0; i < 4; i++) h.Transport.Expect("stop\r");

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Link.State == LinkState.Disconnected);
        // The poll, then a stop over the faulty line, one after each of two reopens, and the last one.
        h.Transport.Written.Count(w => w == "stop\r").ShouldBe(4);
        h.Transport.Written[^1].ShouldBe("stop\r");
    }

    [Fact]
    public void A_line_given_up_for_too_many_recoveries_is_still_sent_a_stop()
    {
        using var h = Faulting(tune: o => o with { MaximumRecoveries = 1 });
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));
        h.Send(h.Request("j\r", RequestKind.Poll));
        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r");
        var before = h.Transport.Written.Count(w => w == "stop\r");

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Link.State == LinkState.Disconnected);
        h.Transport.Written.Count(w => w == "stop\r").ShouldBeGreaterThan(before);
    }

    [Fact]
    public void A_command_waiting_when_the_line_fails_is_never_sent()
    {
        using var h = Faulting();
        var hold = h.Transport.ExpectHeld("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));
        var first = h.Request("j\r", RequestKind.Poll);
        h.Link.Submit(first);
        Wait(() => h.Transport.Written.Count == 1);
        var waiting = h.Request("go\r", RequestKind.Motion);
        h.Link.Submit(waiting);

        hold.Set();

        LinkHarness.Result(waiting).Status.ShouldBe(ReplyStatus.NoReply);
        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        h.Transport.Written.ShouldNotContain("go\r");
    }

    [Theory]
    [InlineData(Lane.Normal, RequestKind.Motion)]
    [InlineData(Lane.Express, RequestKind.Pulse)]
    public void Nothing_but_stops_is_accepted_while_the_link_recovers(Lane lane, RequestKind kind)
    {
        var late = new List<MountRequest>();
        using var h = Faulting(x =>
        {
            var request = x.Request("go\r", kind, lane: lane);
            late.Add(request);
            x.Link.Submit(request);
        });
        h.Transport.Expect("j\r");
        h.Transport.Expect("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));

        h.Send(h.Request("j\r", RequestKind.Poll));

        Wait(() => h.Transport.Opens == 2 && h.Link.State == LinkState.Connected);
        late.Count.ShouldBe(2);
        foreach (var request in late) LinkHarness.Result(request).IsOk.ShouldBeFalse();
        h.Transport.Written.ShouldNotContain("go\r");
    }

    [Fact]
    public void A_refused_stop_is_sent_again()
    {
        using var h = new LinkHarness();
        h.Transport.Expect("stop\r", (1, "!0\r"));
        h.Transport.Expect("stop\r", (1, Ok));

        h.Send(Stop(h, retries: 2)).IsOk.ShouldBeTrue();

        h.Transport.Written.Count.ShouldBe(2);
    }
}
