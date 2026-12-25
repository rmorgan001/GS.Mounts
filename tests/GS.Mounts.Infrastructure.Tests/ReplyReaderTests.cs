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
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// A reader whose thread was kept from running. The reply came in time, but the reader did not look until its wait
/// was over by the clock: what is already waiting is the reply, and is taken before the wait is given up. A line
/// with nothing waiting is as silent as it was.
/// </summary>
public sealed class ReplyReaderTests
{
    /// <summary>The fake clock, which a test can have jump just after the reader has next read it.</summary>
    private sealed class HeldUpClock(FakeClock inner) : IMountClock
    {
        private long _jump;

        public long TimestampFrequency => inner.TimestampFrequency;
        public TimeSpan GetElapsedTime(long start, long end) => inner.GetElapsedTime(start, end);
        public DateTime ToUtc(long timestamp) => inner.ToUtc(timestamp);

        /// <summary>The thread is kept from running for so long once it has next read the time.</summary>
        public void HoldUpAfterNextReading(TimeSpan time) => Interlocked.Exchange(ref _jump, time.Ticks);

        public long GetTimestamp()
        {
            var now = inner.GetTimestamp();
            if (Interlocked.Exchange(ref _jump, 0) is > 0 and var ticks) inner.Advance(TimeSpan.FromTicks(ticks));
            return now;
        }
    }

    /// <summary>The scripted transport, which tells a test of each write and of each read that brought bytes.</summary>
    private sealed class Watched(ScriptedTransport inner) : ITransport
    {
        public Action? Wrote { get; set; }
        public Action<int>? ReadBytes { get; set; }
        public int Reads { get; private set; }
        private int _withBytes;

        public bool IsOpen => inner.IsOpen;
        public string Description => inner.Description;
        public string? ExclusiveKey => inner.ExclusiveKey;
        public int BytesToRead => inner.BytesToRead;
        public void Open() => inner.Open();
        public void Close() => inner.Close();
        public void DiscardInput() => inner.DiscardInput();
        public void Dispose() => inner.Dispose();

        public void Write(ReadOnlySpan<byte> data)
        {
            inner.Write(data);
            Wrote?.Invoke();
        }

        public int Read(Span<byte> buffer, TimeSpan timeout)
        {
            Reads++;
            var count = inner.Read(buffer, timeout);
            if (count > 0) ReadBytes?.Invoke(++_withBytes);
            return count;
        }
    }

    private readonly FakeClock _time = new();
    private readonly HeldUpClock _clock;
    private readonly ScriptedTransport _line;
    private readonly Watched _transport;
    private readonly ReplyReader _reader;
    private long _seq;

    public ReplyReaderTests()
    {
        _clock = new HeldUpClock(_time);
        _line = new ScriptedTransport(_time);
        _transport = new Watched(_line);
        _reader = new ReplyReader(_transport, _clock, 256);
    }

    // Waited for 100 ms to begin, and for 20 ms within it.
    private MountRequest Request(string payload, RequestKind kind = RequestKind.Query) =>
        new(Interlocked.Increment(ref _seq), Lane.Normal, Encoding.ASCII.GetBytes(payload),
            new ResponseSpec("=!"u8.ToArray(), (byte)'\r', 6, "0123456789ABCDEF", (byte)'!'),
            new RetryPolicy(0), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(20), kind);

    // As the link sends it.
    private MountRequest Sent(string payload)
    {
        var request = Request(payload);
        _transport.Write(request.Payload);
        request.SendEndTicks = _clock.GetTimestamp();
        return request;
    }

    private ReplyReader.Reply Read(MountRequest request) => _reader.Read(request, request.FirstByteTimeout);

    [Fact]
    public void A_reply_that_is_waiting_is_taken_though_the_wait_for_it_is_over_before_the_reader_looks()
    {
        _line.Expect(":j1\r", (3, "=020883\r"));
        var request = Sent(":j1\r");
        // The reply came after 3 ms. The reader's thread is given no time until 250 ms have gone, of the 100 allowed.
        _time.Advance(TimeSpan.FromMilliseconds(250));

        var reply = Read(request);

        reply.Status.ShouldBe(ReplyStatus.Ok);
        reply.Flagged.ShouldBeFalse();
        Encoding.ASCII.GetString(reply.Data).ShouldBe("020883");
        // Nothing was waited for: the clock stands where the thread was let go on.
        _time.GetElapsedTime(request.SendEndTicks, _time.GetTimestamp()).ShouldBe(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void The_rest_of_a_reply_that_is_waiting_is_taken_though_the_gap_allowed_is_over_before_the_reader_looks()
    {
        _line.Expect(":j1\r", (3, "=02"), (4, "08"), (5, "83\r"));
        var request = Sent(":j1\r");
        // Held up for 250 ms, of the 20 allowed between bytes, once the second piece has been read and the wait for
        // the next begun. The last piece came a millisecond after it.
        _transport.ReadBytes = piece =>
        {
            if (piece == 2) _clock.HoldUpAfterNextReading(TimeSpan.FromMilliseconds(250));
        };

        var reply = Read(request);

        reply.Status.ShouldBe(ReplyStatus.Ok);
        Encoding.ASCII.GetString(reply.Data).ShouldBe("020883");
    }

    [Fact]
    public void A_reader_held_up_past_its_wait_with_nothing_waiting_has_no_reply_and_waits_no_longer()
    {
        // The reply is still 50 ms away when the reader looks, 250 ms after a wait of 100 began.
        _line.Expect(":j1\r", (300, "=020883\r"));
        var request = Sent(":j1\r");
        _time.Advance(TimeSpan.FromMilliseconds(250));

        var reply = Read(request);

        reply.Status.ShouldBe(ReplyStatus.NoReply);
        reply.Raw.ShouldBeEmpty();
        // The line was not listened to, and no time went by.
        _transport.Reads.ShouldBe(0);
        _time.GetElapsedTime(request.SendEndTicks, _time.GetTimestamp()).ShouldBe(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void A_reader_held_up_past_the_gap_with_nothing_more_waiting_has_part_of_a_reply()
    {
        // The rest is 300 ms behind the second piece, and the reader is held up for 250 of them once it has begun to
        // wait for it.
        _line.Expect(":j1\r", (3, "=0"), (4, "2"), (304, "0883\r"));
        var request = Sent(":j1\r");
        _transport.ReadBytes = piece =>
        {
            if (piece == 2) _clock.HoldUpAfterNextReading(TimeSpan.FromMilliseconds(250));
        };

        var reply = Read(request);

        reply.Status.ShouldBe(ReplyStatus.Partial);
        Encoding.ASCII.GetString(reply.Raw).ShouldBe("=02");
        // The line was not listened to again.
        _transport.Reads.ShouldBe(2);
    }

    [Fact]
    public void Nulls_waiting_when_the_wait_is_over_are_no_reply_and_do_not_keep_the_reader_listening()
    {
        // A line that sends nulls without end would otherwise never be given up.
        _line.Expect(":j1\r", (3, "\0\0"), (4, "\0\0"), (5, "\0\0"));
        var request = Sent(":j1\r");
        _time.Advance(TimeSpan.FromMilliseconds(250));

        var reply = Read(request);

        reply.Status.ShouldBe(ReplyStatus.NoReply);
        _transport.Reads.ShouldBe(1);
    }

    // The same through a link, whose thread is held up between sending a command and listening for its reply.
    [Fact]
    public void A_link_whose_thread_is_held_up_past_the_wait_takes_the_reply_that_came_in_time_and_counts_no_failure()
    {
        using var link = new MountLink(1, _transport, _clock, new RecordingLog(), new TransportClaims());
        link.Start();
        _line.Expect(":j1\r", (3, "=020883\r"));
        _line.Expect(":j2\r", (3, "=000001\r"));
        // After the reading that says when the command had been sent.
        _transport.Wrote = () =>
        {
            _transport.Wrote = null;
            _clock.HoldUpAfterNextReading(TimeSpan.FromMilliseconds(250));
        };

        var held = Request(":j1\r");
        link.Submit(held);
        var response = LinkHarness.Result(held);
        var next = Request(":j2\r");
        link.Submit(next);

        response.Status.ShouldBe(ReplyStatus.Ok);
        LinkHarness.Text(response).ShouldBe("020883");
        LinkHarness.Text(LinkHarness.Result(next)).ShouldBe("000001");
        var window = link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 0, 0, 0));
        var lane = link.Statistics.Normal;
        (lane.Timeouts, lane.Resyncs, lane.LateReplies, lane.Retries).ShouldBe((0, 0, 0, 0));
        link.State.ShouldBe(LinkState.Connected);
        _line.Problems.ShouldBeEmpty();
    }

    // What is truly late is still late: it comes after the link has given the request up, and is counted as before.
    [Fact]
    public void A_link_held_up_past_the_wait_with_nothing_waiting_counts_the_lost_reply_and_the_late_one_as_before()
    {
        using var link = new MountLink(1, _transport, _clock, new RecordingLog(), new TransportClaims());
        link.Start();
        _line.Expect(":j1\r", (300, "=111111\r")); // after the drain that follows the failure
        _line.Expect(":j2\r", (3, "=222222\r"));
        _transport.Wrote = () =>
        {
            _transport.Wrote = null;
            _clock.HoldUpAfterNextReading(TimeSpan.FromMilliseconds(250));
        };

        var lost = Request(":j1\r");
        link.Submit(lost);
        LinkHarness.Result(lost).Status.ShouldBe(ReplyStatus.NoReply);
        _time.Advance(TimeSpan.FromMilliseconds(500));
        var next = Request(":j2\r");
        link.Submit(next);

        LinkHarness.Result(next).IsOk.ShouldBeTrue();
        var window = link.Window.ShouldNotBeNull();
        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 1, 2, 1));
        _line.Problems.ShouldBeEmpty();
    }
}
