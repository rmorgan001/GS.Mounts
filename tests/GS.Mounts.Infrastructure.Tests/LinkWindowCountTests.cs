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
