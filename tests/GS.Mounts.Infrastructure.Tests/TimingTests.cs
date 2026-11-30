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
using System.Diagnostics;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>These use the real clock and timers, so tolerances allow for a loaded build machine.</summary>
public sealed class TimingTests
{
    [Fact]
    public void Clock_timestamps_are_the_performance_counter()
    {
        using var clock = new MountClock();

        var before = Stopwatch.GetTimestamp();
        var stamp = clock.GetTimestamp();

        stamp.ShouldBeInRange(before, Stopwatch.GetTimestamp());
        clock.TimestampFrequency.ShouldBe(Stopwatch.Frequency);
    }

    [Fact]
    public void Utc_of_a_timestamp_advances_exactly_with_the_counter()
    {
        using var clock = new MountClock();
        var start = clock.GetTimestamp();

        var difference = clock.ToUtc(start + Stopwatch.Frequency * 2) - clock.ToUtc(start);

        difference.TotalSeconds.ShouldBe(2, 1e-6);
        clock.ToUtc(start).Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Fact]
    public void Utc_now_comes_from_the_same_mapping()
    {
        using var clock = new MountClock();

        clock.GetUtcNow().UtcDateTime.ShouldBe(DateTime.UtcNow, TimeSpan.FromMilliseconds(100));
        clock.GetUtcNow().Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Re_anchoring_keeps_utc_on_the_system_clock()
    {
        using var clock = new MountClock();

        clock.ReAnchor();

        clock.ToUtc(clock.GetTimestamp()).ShouldBe(DateTime.UtcNow, TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void Waiter_never_returns_early_and_is_precise()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var errors = new List<double>();

        for (var i = 0; i < 20; i++)
        {
            var target = clock.GetTimestamp() + clock.TimestampFrequency / 200; // 5 ms
            waiter.WaitUntil(target, CancellationToken.None).ShouldBeTrue();
            var now = clock.GetTimestamp();
            now.ShouldBeGreaterThanOrEqualTo(target);
            errors.Add(clock.GetElapsedTime(target, now).TotalMilliseconds);
        }

        errors.Order().ElementAt(10).ShouldBeLessThan(1.0); // median
    }

    [Fact]
    public void Waiter_returns_at_once_for_a_past_target()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);

        waiter.WaitUntil(clock.GetTimestamp() - 1, CancellationToken.None).ShouldBeTrue();
    }

    [Fact]
    public void Cancelling_wakes_the_waiter()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        using var cancel = new CancellationTokenSource();
        var cancelled = 0L;
        // From a thread of its own: a busy thread pool is late with a timer's cancellation, which is not what is
        // tested here.
        var canceller = new Thread(() =>
        {
            Thread.Sleep(30);
            Volatile.Write(ref cancelled, clock.GetTimestamp());
            cancel.Cancel();
        });
        canceller.Start();

        waiter.WaitUntil(clock.GetTimestamp() + clock.TimestampFrequency * 10, cancel.Token).ShouldBeFalse();

        var woken = clock.GetTimestamp();
        canceller.Join();
        clock.GetElapsedTime(Volatile.Read(ref cancelled), woken).ShouldBeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void One_waiter_serves_several_threads()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);

        Parallel.For(0, 4, i =>
        {
            var target = clock.GetTimestamp() + clock.TimestampFrequency / 100 * (i + 1);
            waiter.WaitUntil(target, CancellationToken.None).ShouldBeTrue();
            clock.GetTimestamp().ShouldBeGreaterThanOrEqualTo(target);
        });
    }

    [Fact]
    public void The_process_opts_out_of_power_throttling()
    {
        PowerThrottling.OptOut();

        PowerThrottling.IsOptedOut().ShouldBeTrue();
    }
}