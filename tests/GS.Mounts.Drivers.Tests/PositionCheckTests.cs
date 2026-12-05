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
using GS.Mounts.Infrastructure.State;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>What is done with a position read that cannot be right.</summary>
public sealed class PositionCheckTests : IDisposable
{
    private readonly LayerHarness _h = new(options: o => o with { SyncLimitDegrees = 180 });
    private readonly MountStateService _state;
    private double? _axis1;

    public PositionCheckTests()
    {
        _state = new MountStateService(_h.Driver, _h.Link, _h.Clock, _h.Clock, new ShiftingTransform(),
            new MountStateOptions
            {
                ActiveInterval = TimeSpan.FromMilliseconds(50),
                IdleInterval = TimeSpan.FromMilliseconds(250),
                WireTime = _ => TimeSpan.FromMilliseconds(1)
            });
        _state.Attach(_h.Layer);
        _h.Link.AlterReply = (command, reply) =>
            command == "degrees|1" && _axis1 is { } wrong ? FormattableString.Invariant($"={wrong}") : reply;
    }

    public void Dispose()
    {
        _state.Dispose();
        _h.Dispose();
    }

    private void Poll()
    {
        _h.Clock.Advance(0.25);
        _state.PollOnce().ShouldBeTrue();
    }

    [Fact]
    public void A_read_the_mount_cannot_have_made_leaves_the_last_good_position_marked_as_held()
    {
        Poll();
        _axis1 = 40;

        Poll();

        _state.Current.Axis1.Degrees.ShouldBe(90, 1e-6);
        _state.Current.Quality.ShouldBe(PositionQuality.Held);
        _axis1 = null;
        Poll();
        _state.Current.Quality.ShouldBe(PositionQuality.Good);
    }

    [Fact]
    public void A_single_wrong_read_past_a_limit_stops_nothing()
    {
        _h.Layer.Tracking = true;
        Poll();
        _axis1 = -150;

        Poll();
        _axis1 = null;
        Poll();

        _h.Faults.ShouldBeEmpty();
        _h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_position_that_three_reads_agree_on_is_taken_up()
    {
        Poll();
        _axis1 = 60;

        Poll();
        Poll();
        Poll();

        _state.Current.Axis1.Degrees.ShouldBe(60, 1e-6);
        _state.Current.Quality.ShouldBe(PositionQuality.Good);
    }

    [Fact]
    public void A_position_asked_for_afresh_is_not_one_wrong_read()
    {
        Poll();
        var wrong = 1;
        _h.Link.AlterReply = (command, reply) => command == "degrees|1" && wrong-- > 0 ? "=40" : reply;

        _state.ReadFreshPosition().Axis1Degrees.ShouldBe(90, 1e-6);
    }

    [Fact]
    public void A_sync_is_not_taken_for_a_wrong_read()
    {
        _h.Layer.Tracking = true;
        Poll();

        _h.Layer.SyncToCoordinates(_h.At(-3, 70));
        Poll();

        _state.Current.Quality.ShouldBe(PositionQuality.Good);
        Math.Abs(_state.Current.Axis2.Degrees - 90).ShouldBeGreaterThan(1);
    }

    [Fact]
    public void A_moving_mount_with_no_good_position_for_two_seconds_is_stopped()
    {
        _h.Layer.MoveAxis(Axis.Axis2, 0.5);
        Poll();
        var reads = 0;
        _h.Link.AlterReply = (command, reply) =>
            command == "degrees|1" ? ++reads % 2 == 0 ? "=10" : "=170" : reply;

        for (var i = 0; i < 6; i++) Poll();
        _h.Faults.ShouldBeEmpty();
        for (var i = 0; i < 4; i++) Poll();

        SpinWait.SpinUntil(() => _h.Faults.Count > 0, TimeSpan.FromSeconds(5)).ShouldBeTrue();
        _h.Faults.ShouldHaveSingleItem().ShouldContain("position");
        SpinWait.SpinUntil(() => _h.Link.Sent.Any(c => c.StartsWith("stop", StringComparison.OrdinalIgnoreCase)),
            TimeSpan.FromSeconds(5)).ShouldBeTrue();
    }

    [Fact]
    public void A_mount_at_rest_with_no_good_position_is_left_alone()
    {
        Poll();
        _h.Link.AlterReply = (command, reply) => command == "degrees|1" ? "!0" : reply;

        for (var i = 0; i < 20; i++)
        {
            _h.Clock.Advance(0.25);
            _state.PollOnce().ShouldBeFalse();
        }

        _h.Faults.ShouldBeEmpty();
    }
}