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
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// What the link counts against a request in its last five minutes, which health's link-errors check reads: a failed
/// request once, whatever its attempts (docs/specs/mount-health.md). The lanes' own totals count every attempt.
/// </summary>
public sealed class LinkWindowCountTests
{
    private const string Ok = "=020883\r";

    // As the link-errors check counts them.
    private static long Errors(LinkWindow w) => Math.Max(Math.Max(w.Timeouts, w.Resyncs - w.LateReplies), w.LateReplies);

    [Fact]
    public void A_request_that_loses_every_attempt_is_one_failure_of_one_request()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":W1\r");
        h.Transport.Expect(":W1\r", (3, "=0")); // cut short
        h.Transport.Expect(":W1\r");

        h.Send(h.Request(":W1\r", RequestKind.Set, retries: 2)).IsOk.ShouldBeFalse();

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((1, 1, 1, 0));
        Errors(window).ShouldBe(1);
        // Every attempt is still in the lane's own totals.
        (h.Link.Statistics.Normal.Timeouts, h.Link.Statistics.Normal.Retries).ShouldBe((3, 2));
    }

    [Fact]
    public void Two_requests_that_fail_are_two()
    {
        using var h = new LinkHarness();
        foreach (var command in new[] { ":W1\r", ":W1\r", ":W2\r", ":W2\r" }) h.Transport.Expect(command);

        h.Send(h.Request(":W1\r", RequestKind.Set, retries: 1)).IsOk.ShouldBeFalse();
        h.Send(h.Request(":W2\r", RequestKind.Set, retries: 1)).IsOk.ShouldBeFalse();

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs).ShouldBe((2, 2, 2));
        Errors(window).ShouldBe(2);
    }

    [Fact]
    public void A_lost_reply_that_comes_late_is_still_one_failure()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (300, "=111111\r")); // after the drain
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        h.Send(h.Request(":j1\r"));
        h.Clock.Advance(TimeSpan.FromMilliseconds(500));

        h.Send(h.Request(":j2\r")).IsOk.ShouldBeTrue();

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 1, 2, 1));
        Errors(window).ShouldBe(1);
    }

    // The three below lose both attempts of one request and then have both replies come late, each by a different
    // way in. The harness waits 100 ms for a reply to begin and drains for 40 ms after a failure, so the second attempt
    // goes 140 ms after the first and the request has failed at 280 ms.

    // The first reply is read as the second attempt's answer and refused when that attempt's own follows; the request
    // is sent again and lost; the reply to that comes in front of the next command's and is refused there.
    [Fact]
    public void A_request_whose_late_replies_are_refused_in_its_own_retry_and_in_the_next_command_is_one_failure()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (150, "=111111\r"));
        h.Transport.Expect(":j1\r", (60, "=111111\r")); // reads the first reply; this one follows it
        h.Transport.Expect(":j1\r", (150, "=111111\r")); // sent again, and late again
        h.Transport.Expect(":j2\r", (60, "=222222\r")); // reads that reply; this one follows it
        h.Transport.Expect(":j2\r", (3, "=222222\r"));

        h.Send(h.Request(":j1\r", retries: 1)).Status.ShouldBe(ReplyStatus.NoReply);
        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 1, 2, 1));
        Errors(window).ShouldBe(1);
        // Each late reply is still in the lane's own totals.
        h.Link.Statistics.Normal.LateReplies.ShouldBe(2);
    }

    // The first reply is found waiting before the next command is sent; the second comes in front of that command's
    // own reply and is refused.
    [Fact]
    public void A_request_whose_late_replies_come_before_and_in_front_of_the_next_command_is_one_failure()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (300, "=111111\r")); // comes at 300 ms
        h.Transport.Expect(":j1\r", (200, "=111111\r")); // comes at 340 ms
        h.Transport.Expect(":j2\r", (60, "=222222\r"));
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        h.Send(h.Request(":j1\r", retries: 1)).Status.ShouldBe(ReplyStatus.NoReply);
        h.Clock.Advance(TimeSpan.FromMilliseconds(50)); // 330 ms: the first has come, the second has not

        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 1, 2, 1));
        Errors(window).ShouldBe(1);
        h.Link.Statistics.Normal.LateReplies.ShouldBe(2);
    }

    // Each reply is found waiting before a later command is sent, with a command answered cleanly between them.
    [Fact]
    public void A_request_whose_late_replies_come_one_at_a_time_before_later_commands_is_one_failure()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (300, "=111111\r")); // comes at 300 ms
        h.Transport.Expect(":j1\r", (400, "=111111\r")); // comes at 540 ms
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        h.Transport.Expect(":a1\r", (3, "=333333\r"));
        var lost = h.Request(":j1\r", retries: 1);
        h.Send(lost).Status.ShouldBe(ReplyStatus.NoReply);
        h.Clock.Advance(TimeSpan.FromMilliseconds(50)); // 330 ms: the first has come
        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");
        h.Clock.Advance(TimeSpan.FromMilliseconds(200)); // the second has come

        LinkHarness.Text(h.Send(h.Request(":a1\r"))).ShouldBe("333333");

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((3, 1, 2, 1));
        Errors(window).ShouldBe(1);
        // Both are in the lane's own totals, and the log says whose each was.
        h.Link.Statistics.Normal.LateReplies.ShouldBe(2);
        h.Log.Entries.Count(e => e.Event == LinkEvent.LateReply && e.Seq == lost.Seq).ShouldBe(2);
    }

    // Only the replies a request is owed are taken for its: with none owed, a command that is refused for a second
    // reply behind its own is a failure of its own, so a line that keeps doing it is not read as one failure.
    [Fact]
    public void A_command_refused_when_no_late_reply_is_owed_is_a_failure_of_its_own()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (150, "=111111\r"));
        h.Transport.Expect(":j2\r", (60, "=222222\r")); // reads the late reply; this one follows it
        h.Transport.Expect(":j3\r", (3, "=333333\r"), (50, "=333333\r")); // nothing is owed now
        h.Send(h.Request(":j1\r", RequestKind.Poll)).Status.ShouldBe(ReplyStatus.NoReply);
        h.Send(h.Request(":j2\r", RequestKind.Poll)).Status.ShouldBe(ReplyStatus.Overrun);

        h.Send(h.Request(":j3\r", RequestKind.Poll)).Status.ShouldBe(ReplyStatus.Overrun);

        var window = h.Link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((3, 1, 3, 2));
        Errors(window).ShouldBe(2);
    }

    // A poll given up so that a stop need not wait says nothing of the line, and nor does its reply when it comes.
    [Fact]
    public void The_late_reply_to_a_poll_given_up_for_a_stop_is_no_failure()
    {
        using var h = new LinkHarness();
        var hold = h.Transport.ExpectHeld("P1\r", (90, "=111111\r"));
        h.Transport.Expect("X\r", (1, Ok));
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        var poll = h.Request("P1\r", RequestKind.Poll);
        h.Link.Submit(poll);
        SpinWait.SpinUntil(() => h.Transport.Written.Count == 1, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        var stop = h.Request("X\r", RequestKind.Stop, lane: Lane.Express);
        h.Link.Submit(stop);
        hold.Set();
        LinkHarness.Result(stop).IsOk.ShouldBeTrue();
        LinkHarness.Result(poll).Message.ShouldBe("given up for a stop");
        h.Clock.Advance(TimeSpan.FromMilliseconds(500));

        h.Send(h.Request(":j2\r")).IsOk.ShouldBeTrue();

        // It came, and is in the lane's totals and the log; the five minutes health reads hold nothing against the line.
        h.Link.Statistics.Normal.LateReplies.ShouldBe(1);
        h.Log.Entries.ShouldContain(e => e.Event == LinkEvent.LateReply && e.Seq == poll.Seq);
        var window = h.Link.Window.ShouldNotBeNull();
        (window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((0, 0, 0));
        Errors(window).ShouldBe(0);
    }
}
