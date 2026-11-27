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

/// <summary>Framing, validation, drains and retries (spec sections 7.3 to 7.5).</summary>
public sealed class MountLinkReplyTests
{
    [Fact]
    public void A_valid_frame_completes_with_its_data()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "=020883\r"));

        var response = h.Send(h.Request(":j1\r"));

        response.Status.ShouldBe(ReplyStatus.Ok);
        response.Flagged.ShouldBeFalse();
        LinkHarness.Text(response).ShouldBe("020883");
    }

    [Fact]
    public void A_frame_may_arrive_in_pieces()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "=02"), (10, "0883"), (25, "\r"));

        LinkHarness.Text(h.Send(h.Request(":j1\r"))).ShouldBe("020883");
    }

    [Fact]
    public void An_error_reply_is_a_device_error_with_its_code()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":W1\r", (3, "!0\r"));

        var response = h.Send(h.Request(":W1\r", RequestKind.Set, retries: 3));

        response.Status.ShouldBe(ReplyStatus.DeviceError);
        LinkHarness.Text(response).ShouldBe("0");
        h.Transport.Written.Count.ShouldBe(1); // a device error is an answer: no retry
    }

    [Fact]
    public void An_echoed_command_is_skipped_when_tolerated()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":e1\r", (3, "::e1\r=020883\r"));

        LinkHarness.Text(h.Send(h.Request(":e1\r", echo: true))).ShouldBe("020883");
    }

    [Fact]
    public void Null_bytes_are_stripped()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "\0=02\00883\r\0"));

        LinkHarness.Text(h.Send(h.Request(":j1\r"))).ShouldBe("020883");
    }

    [Theory]
    [InlineData("x=020883\r", ReplyStatus.BadChars)]     // junk before the start byte
    [InlineData("=0208\r", ReplyStatus.BadLength)]
    [InlineData("=02088312\r", ReplyStatus.Overrun)]
    [InlineData("=020883\r=1", ReplyStatus.Overrun)]     // merged replies
    [InlineData("=02zz83\r", ReplyStatus.BadChars)]
    [InlineData("=02", ReplyStatus.Partial)]
    [InlineData("\r", ReplyStatus.BadChars)]
    public void A_bad_frame_is_rejected(string reply, ReplyStatus expected)
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, reply));

        var response = h.Send(h.Request(":j1\r"));

        response.Status.ShouldBe(expected);
        response.IsOk.ShouldBeFalse();
    }

    [Fact]
    public void Silence_is_no_reply_and_counts_a_timeout()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r");

        h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.NoReply);

        h.Link.Statistics.Normal.Timeouts.ShouldBe(1);
    }

    [Theory]
    [InlineData(RequestKind.Query)]
    [InlineData(RequestKind.Poll)]
    public void A_complete_read_without_terminator_is_accepted_and_flagged(RequestKind kind)
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "=020883"));

        var response = h.Send(h.Request(":j1\r", kind));

        response.Status.ShouldBe(ReplyStatus.Ok);
        response.Flagged.ShouldBeTrue();
        LinkHarness.Text(response).ShouldBe("020883");
    }

    [Theory]
    [InlineData(RequestKind.Set)]
    [InlineData(RequestKind.Motion)]
    public void A_write_without_terminator_fails(RequestKind kind)
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":J1\r", (3, "=020883"));

        h.Send(h.Request(":J1\r", kind)).Status.ShouldBe(ReplyStatus.MissingTerminator);
    }

    [Fact]
    public void A_terminator_inside_the_grace_period_is_an_ordinary_reply()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "=020883"), (33, "\r")); // gap 20 ms, grace 20 ms

        var response = h.Send(h.Request(":j1\r"));

        response.IsOk.ShouldBeTrue();
        response.Flagged.ShouldBeFalse();
    }

    [Fact]
    public void Bytes_arriving_during_the_drain_never_reach_the_next_request()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (120, "=111111\r")); // 20 ms after the first-byte timeout
        // Without the drain, the late reply would arrive before this one and be taken for it.
        h.Transport.Expect(":j2\r", (30, "=222222\r"));

        h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.NoReply);

        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");
    }

    [Fact]
    public void A_late_reply_found_before_sending_is_drained_and_logged_against_its_request()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (300, "=111111\r")); // after the drain
        h.Transport.Expect(":j2\r", (3, "=222222\r"));
        var first = h.Request(":j1\r");
        h.Send(first);
        h.Clock.Advance(TimeSpan.FromMilliseconds(500));

        LinkHarness.Text(h.Send(h.Request(":j2\r"))).ShouldBe("222222");

        h.Link.Statistics.Normal.LateReplies.ShouldBe(1);
        h.Log.Entries.ShouldContain(e => e.Event == LinkEvent.LateReply && e.Seq == first.Seq);
    }

    [Fact]
    public void A_query_is_retried_up_to_its_policy()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":e1\r");
        h.Transport.Expect(":e1\r", (3, "=0"));
        h.Transport.Expect(":e1\r", (3, "=020883\r"));

        h.Send(h.Request(":e1\r", RequestKind.Query, retries: 2)).IsOk.ShouldBeTrue();

        h.Link.Statistics.Normal.Retries.ShouldBe(2);
    }

    [Theory]
    [InlineData(RequestKind.Poll)]
    [InlineData(RequestKind.Motion)]
    [InlineData(RequestKind.Pulse)]
    [InlineData(RequestKind.Raw)]
    public void Some_requests_are_never_sent_twice(RequestKind kind)
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":J1\r");

        h.Send(h.Request(":J1\r", kind, retries: 3)).Status.ShouldBe(ReplyStatus.NoReply);

        h.Transport.Written.Count.ShouldBe(1);
    }

    [Fact]
    public void A_transport_error_fails_the_request_and_the_link_carries_on()
    {
        using var h = new LinkHarness();
        h.Transport.ExpectFault(":j1\r", new IOException("unplugged"));
        h.Transport.Expect(":j2\r", (3, "=222222\r"));

        var failed = h.Send(h.Request(":j1\r"));

        failed.Status.ShouldBe(ReplyStatus.NoReply);
        failed.Message.ShouldNotBeNull().ShouldContain("unplugged");
        h.Send(h.Request(":j2\r")).IsOk.ShouldBeTrue();
    }

    [Fact]
    public void Timestamps_describe_the_exchange()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (7, "=020883\r"));
        var request = h.Request(":j1\r");

        h.Send(request);

        h.Clock.GetElapsedTime(request.SendEndTicks, request.FirstByteTicks).TotalMilliseconds.ShouldBe(7, 0.01);
        request.QueuedTicks.ShouldBeLessThanOrEqualTo(request.SendStartTicks);
        request.CompleteTicks.ShouldBeGreaterThanOrEqualTo(request.FirstByteTicks);
        h.Link.Statistics.Normal.MaximumRoundTrip.TotalMilliseconds.ShouldBe(7, 0.01);
        h.Link.Statistics.Express.MaximumRoundTrip.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Every_send_and_reply_is_logged_with_its_sequence_number()
    {
        using var h = new LinkHarness();
        h.Transport.Expect(":j1\r", (3, "=020883\r"));
        var request = h.Request(":j1\r");

        h.Send(request);

        h.Log.Entries.Where(e => e.Seq == request.Seq).Select(e => e.Event)
            .ShouldBe([LinkEvent.Sent, LinkEvent.Completed]);
    }
}