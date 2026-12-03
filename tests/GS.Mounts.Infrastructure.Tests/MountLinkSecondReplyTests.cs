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
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// A reply so late that it follows the resync is read as the next command's answer, and that command's own reply is
/// then still on its way. The harness waits 100 ms for a reply to begin and drains for 40 ms after a failure, so a
/// reply due 150 to 170 ms after its command arrives just after the next command has gone.
/// </summary>
public class MountLinkSecondReplyTests
{
    [Fact]
    public void A_retried_query_leaves_no_reply_behind_for_the_next_request()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (170, "=111111\r"));
        h.Transport.Expect(":j1\r", (60, "=111111\r")); // the retry reads the first reply; this one follows it
        h.Transport.Expect(":j1\r", (3, "=111111\r"));  // sent again, without using up an attempt
        h.Transport.Expect(":j2\r", (60, "=222222\r"));

        LinkHarness.Text(h.Send(h.Request(":j1\r", retries: 1))).ShouldBe("111111");

        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");
        h.Link.Statistics.Normal.LateReplies.ShouldBe(1);
    }

    [Fact]
    public void A_poll_followed_by_a_second_reply_is_refused_and_not_sent_again()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (150, "=111111\r"));
        h.Transport.Expect(":j2\r", (60, "=222222\r"));
        h.Transport.Expect(":a1\r", (60, "=333333\r"));
        h.Send(h.Request(":j1\r", RequestKind.Poll)).Status.ShouldBe(ReplyStatus.NoReply);

        h.Send(h.Request(":j2\r", RequestKind.Poll)).Status.ShouldBe(ReplyStatus.Overrun);

        LinkHarness.Text(h.Send(h.Request(":a1\r"))).ShouldBe("333333");
        h.Transport.Written.Count.ShouldBe(3);
    }

    [Fact]
    public void A_motion_command_followed_by_a_second_reply_is_refused_and_not_sent_again()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":K1\r", (150, "=\r"));
        h.Transport.Expect(":J1\r", (60, "!2\r"));
        h.Send(h.Request(":K1\r", RequestKind.Motion, length: 0)).Status.ShouldBe(ReplyStatus.NoReply);

        h.Send(h.Request(":J1\r", RequestKind.Motion, length: 0)).Status.ShouldBe(ReplyStatus.Overrun);

        h.Transport.Written.Count.ShouldBe(2);
    }

    [Fact]
    public void A_query_is_sent_again_only_once_for_a_second_reply()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (150, "=111111\r"));
        h.Transport.Expect(":j2\r", (60, "=222222\r"));
        h.Transport.Expect(":j2\r", (3, "=222222\r"), (50, "=222222\r"));
        h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.NoReply);

        h.Send(h.Request(":j2\r")).Status.ShouldBe(ReplyStatus.Overrun);

        h.Transport.Written.Count.ShouldBe(3);
    }

    [Fact]
    public void The_link_listens_for_a_second_reply_only_until_one_exchange_comes_through_clean()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r");
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        h.Transport.Expect(":a1\r", (3, "=333333\r"));
        h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.NoReply);

        Time(h, h.Request(":j2\r")).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100));

        Time(h, h.Request(":a1\r")).ShouldBeLessThan(TimeSpan.FromMilliseconds(20));
    }

    [Theory]
    [InlineData(RequestKind.Pulse)]
    [InlineData(RequestKind.Stop)]
    public void A_pulse_or_a_stop_is_not_held_up_and_the_next_request_is_checked_instead(RequestKind kind)
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r");
        h.Transport.Expect(":K1\r", (3, "=\r"));
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.NoReply);

        Time(h, h.Request(":K1\r", kind, length: 0, lane: Lane.Express)).ShouldBeLessThan(TimeSpan.FromMilliseconds(20));

        Time(h, h.Request(":j2\r")).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100));
    }

    private static TimeSpan Time(LinkHarness h, MountRequest request)
    {
        h.Send(request).IsOk.ShouldBeTrue();
        return h.Clock.GetElapsedTime(request.SendStartTicks, request.CompleteTicks);
    }
}
