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
using GS.Mounts.Infrastructure.PointingModel;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The raw frame of the pointing model (spec section 3.1): unwrapped counts, offsets, rollover.</summary>
public sealed class RawFrameTests
{
    private const long Steps = 9_000_000;
    private const long Modulus = 1L << 24;

    private static RawFrame Frame(long a = 1000, long b = 2000, long modulus = Modulus) =>
        RawFrame.Start([a, b], [Steps, Steps], [modulus, modulus], "first", DateTimeOffset.UnixEpoch);

    [Fact]
    public void Counts_are_unwrapped_across_the_counter_rollover()
    {
        var frame = Frame(a: Modulus - 100);

        frame.Observe(0, 50);   // rolled over: +150, not −(modulus − 150)
        frame.Observe(0, Modulus - 20); // and back the other way: −70

        frame.RawCount(0).ShouldBe(Modulus - 100 + 150 - 70);
    }

    [Theory]
    [InlineData(0, 10, 10)]
    [InlineData(10, 0, -10)]
    [InlineData(100, Modulus - 100, -200)]
    [InlineData(Modulus - 100, 100, 200)]
    public void Wrap_maps_a_difference_into_half_a_modulus_either_way(long from, long to, long expected) =>
        RawFrame.Wrap(to - from, Modulus).ShouldBe(expected);

    [Fact]
    public void A_counter_write_moves_the_offset_and_not_the_raw_count()
    {
        var frame = Frame();
        frame.Observe(0, 1500);

        frame.Write(new CounterWrite(Axis.Axis1, 1500, 4000));

        frame.RawCount(0).ShouldBe(1500);
        frame.Offset(0).ShouldBe(2500);
        frame.LastCount(0).ShouldBe(4000);
        frame.Observe(0, 4100); // 100 steps of real motion after the write
        frame.RawCount(0).ShouldBe(1600);
    }

    [Fact]
    public void A_write_after_unobserved_motion_adds_that_motion_first()
    {
        var frame = Frame();

        frame.Write(new CounterWrite(Axis.Axis2, 2300, 2000)); // the axis had moved 300 since the last read

        frame.RawCount(1).ShouldBe(2300);
        frame.Offset(1).ShouldBe(-300);
    }

    [Fact]
    public void A_write_and_its_rollback_net_to_nothing()
    {
        var frame = Frame();

        frame.Write(new CounterWrite(Axis.Axis1, 1000, 5000));
        frame.Write(new CounterWrite(Axis.Axis1, 5000, 1000));

        frame.Offset(0).ShouldBe(0);
        frame.RawCount(0).ShouldBe(1000);
    }

    [Fact]
    public void The_raw_count_at_a_sync_is_the_count_it_read_as_it_arrived_less_the_offset_before_its_writes()
    {
        var frame = Frame();
        frame.Write(new CounterWrite(Axis.Axis1, 1000, 1000)); // an earlier sync that changed nothing
        frame.Write(new CounterWrite(Axis.Axis2, 2000, 2000));
        frame.TryRawAtSync([1000, 2000], out _).ShouldBeTrue();
        // A sync arrives with the axes at 1200 and 2100, drifts to 1210 and 2105 while stopping, then writes 5000 and 6000.
        frame.Write(new CounterWrite(Axis.Axis1, 1210, 5000));
        frame.Write(new CounterWrite(Axis.Axis2, 2105, 6000));

        frame.TryRawAtSync([1200, 2100], out var raw).ShouldBeTrue();

        raw.ShouldBe([1200, 2100]);
        frame.RawCount(0).ShouldBe(1210);
        frame.Offset(0).ShouldBe(3790);
    }

    [Fact]
    public void A_sync_whose_writes_were_not_seen_gives_no_raw_counts()
    {
        var frame = Frame();
        frame.Write(new CounterWrite(Axis.Axis1, 1000, 2000));

        frame.TryRawAtSync([1000, 2000], out _).ShouldBeFalse();
    }

    [Fact]
    public void A_sync_uses_its_writes_once()
    {
        var frame = Frame();
        frame.Write(new CounterWrite(Axis.Axis1, 1000, 2000));
        frame.Write(new CounterWrite(Axis.Axis2, 2000, 3000));
        frame.TryRawAtSync([1000, 2000], out _).ShouldBeTrue();

        frame.TryRawAtSync([1000, 2000], out _).ShouldBeFalse();
    }

    [Fact]
    public void The_raw_angle_comes_from_the_raw_count_and_the_reference()
    {
        var frame = RawFrame.Start([Steps / 4, 0], [Steps, Steps], [Steps, Steps], "first", DateTimeOffset.UnixEpoch);

        frame.RawDegrees(0).ShouldBe(90, 1e-9);
    }

    [Fact]
    public void Integrity_goes_down_not_up_by_itself()
    {
        var frame = Frame();
        frame.MarkUncertain();
        frame.Integrity.ShouldBe(FrameIntegrity.Uncertain);

        frame.MarkValid();
        frame.Integrity.ShouldBe(FrameIntegrity.Valid);

        frame.MarkInvalid();
        frame.MarkValid();
        frame.Integrity.ShouldBe(FrameIntegrity.Invalid);
        frame.MarkUncertain();
        frame.Integrity.ShouldBe(FrameIntegrity.Invalid);
    }

    [Fact]
    public void A_saved_frame_comes_back_as_it_was()
    {
        var frame = Frame();
        frame.Observe(0, 1700);
        frame.Write(new CounterWrite(Axis.Axis2, 2000, 3500));
        frame.MarkUncertain();

        var back = RawFrame.From(frame.Snapshot(cleanExit: true));

        back.FrameId.ShouldBe(frame.FrameId);
        back.Integrity.ShouldBe(FrameIntegrity.Uncertain);
        back.RawCount(0).ShouldBe(1700);
        back.Offset(1).ShouldBe(1500);
        back.LastCount(1).ShouldBe(3500);
    }
}
