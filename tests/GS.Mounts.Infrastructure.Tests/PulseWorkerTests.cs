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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Pulse guiding behaviour (spec section 8).</summary>
public sealed class PulseWorkerTests : IDisposable
{
    private readonly FakeClock _clock = new();
    private readonly FakeWaiter _waiter;
    private readonly FakePulseMount _mount;
    private readonly PulseWorker _worker;
    private double _trackingRate = 0.004;

    public PulseWorkerTests()
    {
        _waiter = new FakeWaiter(_clock);
        _mount = new FakePulseMount(_clock);
        // 1 ms of wire time per command.
        _worker = new PulseWorker(Axis.Axis1, _mount, _mount, _clock, _waiter,
            _ => TimeSpan.FromMilliseconds(1), () => _trackingRate);
    }

    public void Dispose() => _worker.Dispose();

    private PulseRecord Finish()
    {
        _worker.Idle.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        return _worker.LastPulse.ShouldNotBeNull();
    }

    [Fact]
    public void A_pulse_carries_the_times_it_passed_each_point_in_order()
    {
        var received = _clock.GetTimestamp();
        _clock.Advance(TimeSpan.FromMilliseconds(3));
        var locked = _clock.GetTimestamp();

        _worker.Pulse(0.002, 100, 0, received, locked);
        var record = Finish();

        record.ReceivedTicks.ShouldBe(received);
        record.LockedTicks.ShouldBe(locked);
        record.QueuedTicks.ShouldBeGreaterThanOrEqualTo(locked);
        record.WokeTicks.ShouldBeGreaterThanOrEqualTo(record.QueuedTicks);
        record.SentTicks.ShouldBeGreaterThan(0);
        _clock.GetElapsedTime(record.ReceivedTicks, record.LockedTicks).TotalMilliseconds.ShouldBe(3, 1e-6);
    }

    [Fact]
    public void A_pulse_starts_waits_and_restores_for_exactly_its_length()
    {
        var begin = _clock.GetTimestamp();

        _worker.Pulse(0.002, 500);
        var record = Finish();

        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004"]);
        record.RequestedMilliseconds.ShouldBe(500);
        record.ActualMilliseconds.ShouldBe(500, 0.001);
        record.Rejected.ShouldBeFalse();
        // The restore is sent one wire time early: start arrives at +1 ms, so send at +500 ms.
        _clock.GetElapsedTime(begin, _waiter.Targets.ShouldHaveSingleItem()).TotalMilliseconds.ShouldBe(500, 0.001);
    }

    [Fact]
    public void The_restore_is_announced_to_the_link_and_the_reservation_released()
    {
        _worker.Pulse(0.002, 100);
        Finish();

        _mount.Reservations.ShouldHaveSingleItem().ShouldBe(_waiter.Targets.Single());
        _mount.OpenReservations.ShouldBe(0);
    }

    [Fact]
    public void The_call_returns_with_the_pulse_active_and_a_second_pulse_is_refused()
    {
        _waiter.Hold();

        _worker.Pulse(0.002, 100);

        _worker.IsPulsing.ShouldBeTrue();
        _mount.Calls.ShouldBe(["start Axis1 0.002"]);
        Should.Throw<InvalidOperationException>(() => _worker.Pulse(0.002, 100));
        _waiter.Release.Set();
        Finish();
        _worker.IsPulsing.ShouldBeFalse();
    }

    [Fact]
    public void The_restore_uses_the_tracking_rate_wanted_at_that_moment()
    {
        _waiter.Hold();
        _worker.Pulse(0.002, 100);

        _trackingRate = 0.009;
        _waiter.Release.Set();
        Finish();

        _mount.Calls.Last().ShouldBe("restore Axis1 0.009");
    }

    [Fact]
    public void Aborting_wakes_the_wait_and_still_restores()
    {
        _waiter.Hold();
        _worker.Pulse(0.002, 30000);

        _worker.Cancel(PulseEnd.Restore);
        // Cut short, which the mount did not refuse.
        Finish().Refused.ShouldBeFalse();

        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004"]);
    }

    [Fact]
    public void Shutdown_stops_the_axis_and_never_restarts_tracking()
    {
        _waiter.Hold();
        _worker.Pulse(0.002, 30000);

        _worker.Cancel(PulseEnd.StopAxis);
        Finish();

        _mount.Calls.ShouldBe(["start Axis1 0.002", "stop Axis1"]);
    }

    [Fact]
    public void A_failed_restore_is_retried_once()
    {
        _mount.Results.Enqueue(ReplyStatus.Ok);
        _mount.Results.Enqueue(ReplyStatus.NoReply);
        var faults = new List<string>();
        _worker.Faulted += (_, message) => faults.Add(message);

        _worker.Pulse(0.002, 100);
        Finish();

        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004", "restore Axis1 0.004"]);
        faults.ShouldBeEmpty();
    }

    [Fact]
    public void A_restore_that_fails_twice_stops_the_axis_and_raises_a_fault()
    {
        _mount.Results.Enqueue(ReplyStatus.Ok);
        _mount.Results.Enqueue(ReplyStatus.NoReply);
        _mount.Results.Enqueue(ReplyStatus.NoReply);
        var faults = new List<string>();
        _worker.Faulted += (_, message) => faults.Add(message);

        _worker.Pulse(0.002, 100);
        Finish();

        _mount.Calls.Last().ShouldBe("stop Axis1");
        faults.ShouldHaveSingleItem().ShouldContain("Axis1");
    }

    [Fact]
    public void A_failed_start_is_reported_to_the_caller_and_the_rate_is_restored()
    {
        _mount.Results.Enqueue(ReplyStatus.NoReply); // the mount may still have received it

        Should.Throw<MountException>(() => _worker.Pulse(0.002, 100));
        var record = Finish();
        (record.Rejected, record.Refused).ShouldBe((true, true));

        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004"]);
        _worker.IsPulsing.ShouldBeFalse();
    }

    [Fact]
    public void A_start_that_throws_is_a_refused_pulse_and_not_a_fault()
    {
        _mount.Throws.Enqueue(true);
        var faults = new List<string>();
        _worker.Faulted += (_, message) => faults.Add(message);

        Should.Throw<MountException>(() => _worker.Pulse(0.002, 100));
        var record = Finish();

        (record.Rejected, record.Refused).ShouldBe((true, true));
        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004"]);
        faults.ShouldBeEmpty();
    }

    [Fact]
    public void A_restore_that_throws_is_tried_again()
    {
        _mount.Throws.Enqueue(false);
        _mount.Throws.Enqueue(true);
        var faults = new List<string>();
        _worker.Faulted += (_, message) => faults.Add(message);

        _worker.Pulse(0.002, 100);
        Finish().Rejected.ShouldBeFalse();

        _mount.Calls.ShouldBe(["start Axis1 0.002", "restore Axis1 0.004", "restore Axis1 0.004"]);
        faults.ShouldBeEmpty();
    }

    [Fact]
    public void A_restore_that_throws_twice_stops_the_axis_and_raises_a_fault()
    {
        _mount.Throws.Enqueue(false);
        _mount.Throws.Enqueue(true);
        _mount.Throws.Enqueue(true);
        var faults = new List<string>();
        _worker.Faulted += (_, message) => faults.Add(message);

        _worker.Pulse(0.002, 100);
        Finish();

        _mount.Calls.Last().ShouldBe("stop Axis1");
        faults.ShouldHaveSingleItem().ShouldContain("Axis1");
    }

    [Fact]
    public void A_refused_start_gives_the_reason_of_the_command_sent_first_whichever_times_the_pulse()
    {
        _mount.StartRefusedInOrderSent = true;

        var refused = Should.Throw<MountException>(() => _worker.Pulse(0.002, 100));
        Finish();

        refused.Message.ShouldContain("the mount said no");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(30001)]
    public void Durations_outside_0_to_30000_ms_are_refused(int milliseconds) =>
        Should.Throw<ArgumentOutOfRangeException>(() => _worker.Pulse(0.002, milliseconds));

    [Fact]
    public void A_zero_length_pulse_sends_nothing()
    {
        _worker.Pulse(0.002, 0);

        _mount.Calls.ShouldBeEmpty();
        _worker.IsPulsing.ShouldBeFalse();
    }

    [Fact]
    public void Disposing_during_a_pulse_stops_the_axis()
    {
        _waiter.Hold();
        _worker.Pulse(0.002, 30000);

        _worker.Dispose();

        _mount.Calls.Last().ShouldBe("stop Axis1");
        Should.Throw<InvalidOperationException>(() => _worker.Pulse(0.002, 100));
    }
}