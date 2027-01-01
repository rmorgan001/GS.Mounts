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
    public void A_wider_allowance_takes_up_at_once_a_read_that_would_have_been_held()
    {
        Poll();
        _state.SetPositionJumpAllowance(5);
        _axis1 = 93;

        Poll();

        _state.Current.Quality.ShouldBe(PositionQuality.Good);
        _state.Current.Axis1.Degrees.ShouldBe(93, 1e-6);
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
    public void A_position_that_three_reads_agree_on_is_reported_once_as_a_jump_for_the_rate_test()
    {
        var jumps = new List<AxisPosition>();
        _state.PositionJumped += (_, at) => jumps.Add(at);
        Poll();
        _axis1 = 60;

        Poll();
        Poll();
        jumps.ShouldBeEmpty("two reads are not yet agreement, and the mount has not been taken at its word");
        Poll();
        Poll();

        jumps.Count.ShouldBe(1);
        jumps[0].Axis1Degrees.ShouldBe(60, 1e-6);
    }

    [Fact]
    public void Every_good_read_is_passed_on_to_unwrap_the_counters_and_a_wrong_one_is_not()
    {
        var reads = new List<AxisPosition>();
        _state.PositionRead += (_, at) => reads.Add(at);
        Poll();
        _axis1 = 40;
        Poll();
        _axis1 = null;
        Poll();

        reads.Select(r => Math.Round(r.Axis1Degrees)).ShouldBe([90, 90]);
    }

    [Fact]
    public void A_single_wrong_read_and_a_sync_are_not_jumps()
    {
        var jumps = 0;
        _state.PositionJumped += (_, _) => jumps++;
        _h.Layer.Tracking = true;
        Poll();
        _axis1 = 40;
        Poll();
        _axis1 = null;
        Poll();

        _h.Layer.SyncToCoordinates(_h.At(-3, 70));
        Poll();
        Poll();

        jumps.ShouldBe(0);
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

    // Syncs, doing something once when the mount is first sent a command that starts this way after the sync began.
    private void SyncDuring(string commandStart, int occurrence, Action during)
    {
        var seen = 0;
        _h.Link.Sending = command =>
        {
            if (!command.StartsWith(commandStart, StringComparison.Ordinal) || ++seen != occurrence) return;
            _h.Link.Sending = null;
            _h.Clock.Advance(0.25);
            during();
        };
        _h.Layer.SyncToCoordinates(_h.At(-3, 70));
        seen.ShouldBeGreaterThanOrEqualTo(occurrence, "the sync did not send the command");
    }

    [Fact]
    public void A_poll_between_the_two_axes_of_a_sync_is_held_without_being_called_wrong()
    {
        _h.Layer.Tracking = true;
        Poll();
        using var warnings = new Warnings();
        MountSnapshot? during = null;

        SyncDuring("setdegrees|1", 1, () =>
        {
            _state.PollOnce();
            during = _state.Current;
        });

        during.ShouldNotBeNull().Quality.ShouldBe(PositionQuality.Held);
        during.Axis1.Degrees.ShouldBe(90, 0.1);
        warnings.Text.ShouldNotContain("Position rejected");
    }

    // The counters are written before tracking is started again.
    [Fact]
    public void A_poll_after_a_sync_has_written_the_counters_reads_the_new_position()
    {
        _h.Layer.Tracking = true;
        Poll();
        var written = false;
        MountSnapshot? during = null;
        _h.Link.Sending = command =>
        {
            if (command.StartsWith("setdegrees|2", StringComparison.Ordinal)) written = true;
            else if (written && command.StartsWith("tracking|", StringComparison.Ordinal) && during is null)
            {
                _h.Link.Sending = null;
                _h.Clock.Advance(0.25);
                _state.PollOnce();
                during = _state.Current;
            }
        };

        _h.Layer.SyncToCoordinates(_h.At(-3, 70));

        during.ShouldNotBeNull().Quality.ShouldBe(PositionQuality.Good);
        Math.Abs(during.Axis2.Degrees - 90).ShouldBeGreaterThan(1);
    }

    // A read on its way while the counters are written is sent before they are and answered after: it is of the new place,
    // and the one before it of the old. The sync between them is no speed of the axes.
    [Fact]
    public void A_position_read_as_a_sync_writes_the_counters_has_no_speed_from_the_sync()
    {
        _h.Layer.Tracking = true;
        Poll();
        Poll();
        var synced = false;
        _h.Link.Alter = command =>
        {
            if (synced || command != "degrees|1") return command;
            synced = true;
            _h.Layer.SyncToCoordinates(_h.At(-3, 70));
            return command;
        };

        Poll();

        synced.ShouldBeTrue();
        _state.Current.Quality.ShouldBe(PositionQuality.Good);
        Math.Abs(_state.Current.Axis2.Degrees - 90).ShouldBeGreaterThan(1, "the read was not of after the sync");
        foreach (var axis in new[] { _state.Current.Axis1, _state.Current.Axis2 })
            Math.Abs(axis.RateDegreesPerSecond).ShouldBeLessThan(0.01);
        // And the next is of the axes again.
        Poll();
        Poll();
        _state.Current.Axis1.RateDegreesPerSecond.ShouldBe(15.041 / 3600, 1e-4);
    }

    [Fact]
    public void A_sync_that_fails_with_one_axis_redefined_does_not_leave_that_axis_looking_wrong()
    {
        _h.Layer.Tracking = true;
        Poll();
        var first = 0;
        // The second axis is refused, and so is putting the first one back.
        _h.Link.Alter = command =>
            command.StartsWith("setdegrees|2", StringComparison.Ordinal)
            || command.StartsWith("setdegrees|1", StringComparison.Ordinal) && ++first > 1
                ? "nonsense"
                : command;

        Should.Throw<Exception>(() => _h.Layer.SyncToCoordinates(_h.At(-3, 70)));
        Poll();

        _state.Current.Quality.ShouldBe(PositionQuality.Good);
        Math.Abs(_state.Current.Axis1.Degrees - 90).ShouldBeGreaterThan(1);
    }

    // The warnings written on this thread while it lasts.
    private sealed class Warnings : System.Diagnostics.TraceListener
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private readonly System.Text.StringBuilder _text = new();

        public Warnings() => System.Diagnostics.Trace.Listeners.Add(this);

        public string Text => _text.ToString();

        public override void Write(string? message)
        {
            if (Environment.CurrentManagedThreadId == _thread) _text.Append(message);
        }

        public override void WriteLine(string? message) => Write(message + "\n");

        protected override void Dispose(bool disposing)
        {
            if (disposing) System.Diagnostics.Trace.Listeners.Remove(this);
            base.Dispose(disposing);
        }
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

        SpinWait.SpinUntil(() => _h.Faults.Count > 0, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        _h.Faults.ShouldHaveSingleItem().ShouldContain("position");
        SpinWait.SpinUntil(() => _h.Link.SentSoFar().Any(c => c.StartsWith("stop", StringComparison.OrdinalIgnoreCase)),
            TimeSpan.FromSeconds(30)).ShouldBeTrue();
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