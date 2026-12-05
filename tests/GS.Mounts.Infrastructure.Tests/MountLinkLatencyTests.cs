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
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>How long a read is waited for once the mount's own speed is known, and what is said of that speed.</summary>
public sealed class MountLinkLatencyTests
{
    private static LinkHarness Harness(TimeSpan? summary = null) => new(new MountLinkOptions
    {
        ReplyWaitFloor = TimeSpan.FromMilliseconds(10), SummaryInterval = summary
    });

    private static void Answered(LinkHarness h, int times, double afterMs = 3)
    {
        for (var i = 0; i < times; i++)
        {
            h.Transport.Expect(":j1\r", (afterMs, "=020883\r"));
            h.Send(h.Request(":j1\r")).Status.ShouldBe(ReplyStatus.Ok);
        }
    }

    // How long a request that gets no answer was waited for.
    private static double Waited(LinkHarness h, RequestKind kind = RequestKind.Query)
    {
        h.Transport.Expect(":j1\r");
        var request = h.Request(":j1\r", kind);
        h.Send(request).Status.ShouldBe(ReplyStatus.NoReply);
        return h.Clock.GetElapsedTime(request.SendEndTicks, request.CompleteTicks).TotalMilliseconds;
    }

    [Fact]
    public void A_read_is_waited_for_as_long_as_asked_until_enough_replies_have_been_timed()
    {
        using var h = Harness();
        Answered(h, 19);

        Waited(h).ShouldBeGreaterThanOrEqualTo(100);
    }

    [Theory]
    [InlineData(3, 10, 20)]    // the least waited
    [InlineData(30, 60, 70)]   // twice the slowest seen
    public void A_read_is_then_waited_for_by_how_fast_the_mount_has_answered(double latency, double least, double most)
    {
        using var h = Harness();
        Answered(h, 20, latency);

        // The wait and then the quiet that follows a failure.
        Waited(h).ShouldBeInRange(least, most + 40);
        Waited(h).ShouldBeLessThan(100 + 40);
    }

    [Theory]
    [InlineData(RequestKind.Set)]
    [InlineData(RequestKind.Motion)]
    [InlineData(RequestKind.Stop)]
    public void What_changes_the_mount_is_always_waited_for_as_long_as_asked(RequestKind kind)
    {
        using var h = Harness();
        Answered(h, 20);

        Waited(h, kind).ShouldBeGreaterThanOrEqualTo(100);
    }

    [Fact]
    public void A_reply_that_turns_up_late_sets_the_mount_s_speed_to_be_learnt_again()
    {
        using var h = Harness();
        Answered(h, 20);
        Waited(h);
        h.Transport.Inject(0, "=020883\r");
        Answered(h, 1);

        Waited(h).ShouldBeGreaterThanOrEqualTo(100);
    }

    [Fact]
    public void Closing_the_link_logs_how_fast_each_command_was_answered()
    {
        var h = Harness(TimeSpan.FromHours(1));
        Answered(h, 5);

        h.Dispose();

        var summary = h.Log.Entries.Where(e => e.Event == LinkEvent.Summary)
            .Select(e => Encoding.UTF8.GetString(e.Bytes)).ShouldHaveSingleItem();
        summary.ShouldContain(":j1|n=5|p50=3.0|p95=3.0|p99=3.0");
    }
}
