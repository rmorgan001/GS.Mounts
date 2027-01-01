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
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The last five minutes of a link's figures, for health (docs/specs/mount-health.md).</summary>
public sealed class LinkWindowTests
{
    private static readonly TimeSpan Expected = TimeSpan.FromMilliseconds(50);

    private sealed class Clock : IDisposable
    {
        private readonly MountClock _real = new();
        public long Now { get; private set; } = 1_000_000_000;
        public long Frequency => _real.TimestampFrequency;
        public void Advance(double seconds) => Now += (long)(seconds * Frequency);
        public void Dispose() => _real.Dispose();
    }

    private readonly Clock _clock = new();

    private LinkWindowRecorder Recorder() => new(() => _clock.Now, _clock.Frequency);

    private static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    [Fact]
    public void An_empty_window_has_no_figures()
    {
        var window = Recorder().Snapshot(Expected);

        window.ShouldBe(new LinkWindow(null, null, null, 0, 0, 0, 0, Expected));
    }

    [Fact]
    public void The_95th_percentile_and_the_mean_are_of_the_round_trips()
    {
        var recorder = Recorder();
        for (var i = 100; i >= 1; i--) recorder.RoundTrip(Ms(i));

        var window = recorder.Snapshot(Expected);

        window.Percentile95RoundTrip.ShouldBe(Ms(95));
        window.AverageRoundTrip.ShouldBe(Ms(50.5));
    }

    [Fact]
    public void Requests_and_errors_are_counted()
    {
        var recorder = Recorder();
        recorder.Request(Lane.Normal, Ms(1));
        recorder.Request(Lane.Express, Ms(2));
        recorder.Timeout();
        recorder.Resync();
        recorder.Resync();
        recorder.LateReply();

        var window = recorder.Snapshot(Expected);

        (window.Requests, window.Timeouts, window.Resyncs, window.LateReplies).ShouldBe((2, 1, 2, 1));
    }

    [Fact]
    public void The_longest_wait_is_of_the_express_lane_alone()
    {
        var recorder = Recorder();
        recorder.Request(Lane.Express, Ms(3));
        recorder.Request(Lane.Normal, Ms(400));
        recorder.Request(Lane.Express, Ms(7));

        recorder.Snapshot(Expected).MaximumExpressWait.ShouldBe(Ms(7));
    }

    [Fact]
    public void A_request_that_did_not_wait_for_the_lane_leaves_the_longest_wait()
    {
        var recorder = Recorder();
        recorder.Request(Lane.Express, Ms(7));
        // The rest of a pulse's group, and every stop.
        recorder.Request(Lane.Express, null);

        recorder.Snapshot(Expected).MaximumExpressWait.ShouldBe(Ms(7));
    }

    [Fact]
    public void The_longest_poll_is_told_while_it_is_recent()
    {
        var recorder = Recorder();
        recorder.Snapshot(Expected).LongestPoll.ShouldBeNull();
        recorder.Poll(Ms(40));
        _clock.Advance(100);
        recorder.Poll(Ms(25));

        recorder.Snapshot(Expected).LongestPoll.ShouldBe(Ms(40));
        _clock.Advance(201);
        recorder.Snapshot(Expected).LongestPoll.ShouldBe(Ms(25));
    }

    [Fact]
    public void Figures_older_than_five_minutes_leave()
    {
        var recorder = Recorder();
        recorder.Request(Lane.Express, Ms(9));
        recorder.RoundTrip(Ms(9));
        recorder.Timeout();
        _clock.Advance(200);
        recorder.Request(Lane.Normal, Ms(1));
        recorder.RoundTrip(Ms(1));

        _clock.Advance(99);
        recorder.Snapshot(Expected).Requests.ShouldBe(2);
        _clock.Advance(2);
        var window = recorder.Snapshot(Expected);

        window.ShouldBe(new LinkWindow(Ms(1), Ms(1), null, 1, 0, 0, 0, Expected));
    }
}
