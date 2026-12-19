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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The figures kept of how long guide pulses took to reach the mount.</summary>
public sealed class PulseTimingRecorderTests
{
    private readonly FakeClock _clock = new();

    private long Ms(long start, double milliseconds) => start + (long)(milliseconds / 1000 * _clock.TimestampFrequency);

    // A pulse that arrived at one time, held the lock a while, woke a while after being queued, and was sent.
    private PulseRecord Pulse(
        double lockMs, double wakeMs, double dispatchMs, Axis axis = Axis.Axis1, double actual = 500, bool rejected = false,
        bool refused = false)
    {
        var received = _clock.GetTimestamp() + 1;
        var locked = Ms(received, lockMs);
        var queued = Ms(locked, 0.1);
        return new PulseRecord(
            axis, 500, actual, 0.002, rejected, 0, refused, null, received, locked, queued, Ms(queued, wakeMs),
            Ms(received, dispatchMs));
    }

    [Fact]
    public void Nothing_has_been_seen_to_start_with()
    {
        var timings = new PulseTimingRecorder(_clock).Snapshot();

        timings.Ra.ShouldBe(AxisPulseTimings.None);
        timings.Dec.ShouldBe(AxisPulseTimings.None);
        new PulseTimingRecorder(_clock).Summary().ShouldBeNull();
    }

    [Fact]
    public void The_three_spans_are_the_three_differences()
    {
        var recorder = new PulseTimingRecorder(_clock);

        recorder.Add(Pulse(lockMs: 30, wakeMs: 2, dispatchMs: 33));

        var ra = recorder.Snapshot().Ra;
        ra.Count.ShouldBe(1);
        ra.LockWait!.Max.ShouldBe(30, 1e-3);
        ra.Wake!.Max.ShouldBe(2, 1e-3);
        ra.Dispatch!.Max.ShouldBe(33, 1e-3);
        recorder.Snapshot().Dec.ShouldBe(AxisPulseTimings.None);
    }

    [Fact]
    public void Percentiles_are_nearest_rank_over_the_pulses_held()
    {
        var recorder = new PulseTimingRecorder(_clock);
        for (var i = 1; i <= 100; i++) recorder.Add(Pulse(lockMs: i / 10.0, wakeMs: 0.5, dispatchMs: i / 10.0 + 1));

        var lockWait = recorder.Snapshot().Ra.LockWait!;

        (lockWait.P50, lockWait.P95, lockWait.P99, lockWait.Max).ShouldBe((5.0, 9.5, 9.9, 10.0));
    }

    [Fact]
    public void Accuracy_is_how_far_each_pulse_was_from_its_length_and_a_cancelled_pulse_has_none()
    {
        var recorder = new PulseTimingRecorder(_clock);
        recorder.Add(Pulse(0.1, 0.1, 1, actual: 501));
        recorder.Add(Pulse(0.1, 0.1, 1, actual: 497));
        recorder.Add(Pulse(0.1, 0.1, 1, actual: 100, rejected: true));

        var accuracy = recorder.Snapshot().Ra.Accuracy!;

        (accuracy.P95, accuracy.Max).ShouldBe((3.0, 3.0));
        recorder.Snapshot().Ra.Count.ShouldBe(3);
    }

    [Fact]
    public void A_pulse_the_mount_refused_is_counted_and_not_timed()
    {
        var recorder = new PulseTimingRecorder(_clock);

        recorder.Add(Pulse(5, 5, 50, refused: true));
        recorder.Add(new UntimedPulse(Axis.Axis1, UntimedPulseKind.Refused, 1, 0));

        var ra = recorder.Snapshot().Ra;
        (ra.Count, ra.Refused).ShouldBe((0, 2));
        (ra.LockWait, ra.Wake, ra.Dispatch, ra.Accuracy).ShouldBe((null, null, null, null));
    }

    [Fact]
    public void An_altitude_azimuth_pulse_has_a_lock_wait_and_no_wake_or_dispatch()
    {
        var recorder = new PulseTimingRecorder(_clock);
        var arrived = _clock.GetTimestamp() + 1;

        recorder.Add(new UntimedPulse(Axis.Axis2, UntimedPulseKind.Target, arrived, Ms(arrived, 4)));

        var dec = recorder.Snapshot().Dec;
        dec.Count.ShouldBe(1);
        dec.LockWait!.Max.ShouldBe(4, 1e-3);
        (dec.Wake, dec.Dispatch, dec.Accuracy).ShouldBe((null, null, null));
    }

    [Fact]
    public void Only_the_last_pulses_are_held()
    {
        var recorder = new PulseTimingRecorder(_clock, kept: 10);
        for (var i = 1; i <= 25; i++) recorder.Add(Pulse(lockMs: i, wakeMs: 1, dispatchMs: i + 1));

        var ra = recorder.Snapshot().Ra;

        ra.Count.ShouldBe(10);
        ra.LockWait!.Max.ShouldBe(25, 1e-3);
        ra.LockWait.P50.ShouldBe(20, 1e-3);
    }

    [Fact]
    public void Pulses_older_than_the_window_are_dropped()
    {
        var recorder = new PulseTimingRecorder(_clock);
        recorder.Add(Pulse(50, 1, 51));
        _clock.Advance(TimeSpan.FromMinutes(4));
        recorder.Add(Pulse(2, 1, 3));
        recorder.Snapshot().Ra.Count.ShouldBe(2);

        _clock.Advance(TimeSpan.FromMinutes(2));

        var ra = recorder.Snapshot().Ra;
        ra.Count.ShouldBe(1);
        ra.LockWait!.Max.ShouldBe(2, 1e-3);
    }

    [Fact]
    public void Reset_forgets_both_axes()
    {
        var recorder = new PulseTimingRecorder(_clock);
        recorder.Add(Pulse(1, 1, 2));
        recorder.Add(Pulse(1, 1, 2, axis: Axis.Axis2));

        recorder.Reset();

        recorder.Snapshot().ShouldBe(new PulseTimings(AxisPulseTimings.None, AxisPulseTimings.None));
    }

    [Fact]
    public void The_summary_has_each_axis_that_has_pulsed()
    {
        var recorder = new PulseTimingRecorder(_clock);
        recorder.Add(Pulse(lockMs: 0.4, wakeMs: 0.5, dispatchMs: 2.2));
        recorder.Add(new UntimedPulse(Axis.Axis2, UntimedPulseKind.Refused, 1, 0));

        recorder.Summary().ShouldBe("|pulse|ra|lock p99=0.4 max=0.4|wake p99=0.5 max=0.5|dispatch p99=2.2 max=2.2|dec|refused=1");
    }

    [Fact]
    public void Adding_and_reading_from_two_threads_at_once_is_safe()
    {
        var recorder = new PulseTimingRecorder(_clock);
        var feed = Task.Run(() =>
        {
            for (var i = 0; i < 2000; i++) recorder.Add(Pulse(1, 1, 2));
        });
        var read = Task.Run(() =>
        {
            for (var i = 0; i < 2000; i++) _ = recorder.Summary();
        });

        Should.NotThrow(() => Task.WaitAll(feed, read));
        recorder.Snapshot().Ra.Count.ShouldBe(PulseTimingRecorder.Kept);
    }
}
