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

/// <summary>
/// These use the real clock and timers. Nothing here is asked to be done within a short time of the test's own asking:
/// a build computer that is busy stops a thread for a second and more.
/// </summary>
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

    // The system clock is read before and after: the clock's time lies between the two, however long the test's
    // thread is kept from running between one reading and the next.
    private static void ShouldBeOnTheSystemClock(Func<DateTime> read)
    {
        var slack = TimeSpan.FromMilliseconds(100);
        var before = DateTime.UtcNow;
        var time = read();
        var after = DateTime.UtcNow;

        time.ShouldBeInRange(before - slack, after + slack);
    }

    [Fact]
    public void Utc_now_comes_from_the_same_mapping()
    {
        using var clock = new MountClock();

        ShouldBeOnTheSystemClock(() => clock.GetUtcNow().UtcDateTime);
        clock.GetUtcNow().Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Re_anchoring_keeps_utc_on_the_system_clock()
    {
        using var clock = new MountClock();

        clock.ReAnchor();

        ShouldBeOnTheSystemClock(() => clock.ToUtc(clock.GetTimestamp()));
    }

    // No wait may ever end early. How late it ends is the waiter's doing only while its thread is left to run: the
    // waits are made on a thread that other work does not keep from running, and twenty of them are timed again, up to
    // a limit, until a score is seen that the computer did not disturb.
    [Fact]
    public void Waiter_never_returns_early_and_is_precise()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var median = double.MaxValue;
        var (waits, early, cancelled) = (0, 0, 0);
        var timing = new Thread(() =>
        {
            for (var go = 1; go <= 25 && median >= 1.0; go++)
            {
                var errors = new List<double>();
                for (var i = 0; i < 20; i++)
                {
                    var target = clock.GetTimestamp() + clock.TimestampFrequency / 200; // 5 ms
                    if (!waiter.WaitUntil(target, CancellationToken.None)) cancelled++;
                    var now = clock.GetTimestamp();
                    if (now < target) early++;
                    waits++;
                    errors.Add(clock.GetElapsedTime(target, now).TotalMilliseconds);
                }
                median = errors.Order().ElementAt(10);
            }
        }) { Priority = ThreadPriority.Highest };

        timing.Start();
        timing.Join();

        waits.ShouldBeGreaterThanOrEqualTo(20);
        cancelled.ShouldBe(0);
        early.ShouldBe(0);
        median.ShouldBeLessThan(1.0, "the waits ended late each time");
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

        // A waiter that the cancelling did not wake comes back at its target, a minute away, and not before. One that
        // was woken has most of that minute left, however slow the computer was in letting its thread run.
        var target = clock.GetTimestamp() + clock.TimestampFrequency * 60;

        waiter.WaitUntil(target, cancel.Token).ShouldBeFalse();

        var woken = clock.GetTimestamp();
        canceller.Join();
        woken.ShouldBeGreaterThanOrEqualTo(Volatile.Read(ref cancelled));
        clock.GetElapsedTime(woken, target).ShouldBeGreaterThan(TimeSpan.FromSeconds(30));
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