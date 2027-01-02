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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.State;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Polling, the snapshot, projection and staleness (spec sections 6 and 10).</summary>
public sealed class MountStateServiceTests : IDisposable
{
    private static readonly TimeSpan Wire = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan ControllerDelay = TimeSpan.FromMilliseconds(2);

    private LayerHarness _h = null!;
    private MountStateService _state = null!;
    private readonly ShiftingTransform _conversions = new();

    private MountStateService Create(Func<SlotSettings, SlotSettings>? slot = null)
    {
        _h = new LayerHarness(slot: slot);
        _state = new MountStateService(_h.Driver, _h.Link, _h.Clock, _h.Clock, _conversions,
            new MountStateOptions
            {
                ActiveInterval = TimeSpan.FromMilliseconds(50),
                IdleInterval = TimeSpan.FromMilliseconds(250),
                WireTime = _ => Wire,
                ControllerDelay = ControllerDelay
            });
        _state.Attach(_h.Layer);
        return _state;
    }

    public void Dispose()
    {
        _state?.Dispose();
        _h?.Dispose();
    }

    [Fact]
    public void A_poll_publishes_the_whole_state()
    {
        var state = Create();

        state.PollOnce().ShouldBeTrue();

        var s = state.Current;
        s.Version.ShouldBe(1);
        s.Axis1.Degrees.ShouldBe(90, 1e-6);
        s.Axis2.Degrees.ShouldBe(90, 1e-6);
        var pointing = _h.Geometry.ToEquatorial(
            _h.Geometry.MountToApp(new(90, 90)), s.SiderealTimeHours);
        s.RaDec.RightAscensionHours.ShouldBe(pointing.RightAscensionHours, 1e-9);
        s.RaDec.DeclinationDegrees.ShouldBe(90, 1e-6);
        s.AltAz.AltitudeDegrees.ShouldBe(51.5, 1e-6);
        s.SideOfPier.ShouldBe(PierSide.East);
        s.AtHome.ShouldBeTrue();
        s.AtPark.ShouldBeFalse();
        s.Tracking.ShouldBeFalse();
        s.Slew.ShouldBe(SlewState.None);
        s.Link.ShouldBe(LinkState.Connected);
        s.FaultMessage.ShouldBeNull();
    }

    [Fact]
    public void The_sample_time_allows_for_the_wire_and_the_controller()
    {
        var state = Create();

        state.PollOnce();

        // The fake clock does not move while a command is sent.
        var expected = _h.Clock.GetTimestamp()
                       + (long)((Wire + ControllerDelay).TotalSeconds * _h.Clock.TimestampFrequency);
        state.Current.SampleTicks.ShouldBe(expected);
    }

    [Fact]
    public void Rates_come_from_the_sample_times()
    {
        var state = Create();
        _h.Layer.MoveAxis(Axis.Axis2, -0.5);
        state.PollOnce();

        _h.Clock.Advance(2);
        state.PollOnce();

        state.Current.Axis2.RateDegreesPerSecond.ShouldBe(-0.5, 1e-6);
        state.Current.Axis1.RateDegreesPerSecond.ShouldBe(0, 1e-9);
    }

    // Polls so many times, each followed by the interval then asked and any lateness.
    private void Polls(MountStateService state, int count, double lateSeconds = 0)
    {
        for (var i = 0; i < count; i++)
        {
            state.PollOnce();
            _h.Clock.Advance(state.NextInterval.TotalSeconds + lateSeconds);
        }
    }

    [Fact]
    public void Polls_on_time_achieve_what_was_asked()
    {
        var state = Create();
        _h.Layer.MoveAxis(Axis.Axis1, 0.1);

        Polls(state, 20);

        var timing = state.Timing.ShouldNotBeNull();
        timing.AchievedMs.ShouldBe(50, 0.001);
        timing.TargetMs.ShouldBe(50, 0.001);
    }

    [Fact]
    public void Late_polls_show_as_a_longer_interval_than_asked()
    {
        var state = Create();
        _h.Layer.MoveAxis(Axis.Axis1, 0.1);

        Polls(state, 20, lateSeconds: 0.031);

        var timing = state.Timing.ShouldNotBeNull();
        timing.AchievedMs.ShouldBe(81, 0.001);
        timing.TargetMs.ShouldBe(50, 0.001);
    }

    [Fact]
    public void A_change_from_idle_to_moving_is_not_a_shortfall()
    {
        var state = Create();
        Polls(state, 10);
        _h.Layer.MoveAxis(Axis.Axis1, 0.1);

        Polls(state, 10);

        var timing = state.Timing.ShouldNotBeNull();
        timing.AchievedMs.ShouldBe(timing.TargetMs, 0.001);
    }

    // The poll that finds a motion over is followed by the idle interval, and its gap is held against that. It was
    // held against the moving interval, noted before the poll's position had been acted on, so the end of every slew
    // counted as a poll 200 ms late: a second of "poll rate" warning in the owner's ConformU run of 2026-12-25.
    [Fact]
    public void A_motion_that_ends_as_its_last_poll_is_acted_on_is_not_a_shortfall()
    {
        var state = Create();
        _h.Layer.MoveAxis(Axis.Axis1, 0.1);
        Polls(state, 18);
        void Stop(object? sender, AxisPosition position)
        {
            state.PositionRead -= Stop;
            _h.Layer.MoveAxis(Axis.Axis1, 0);
        }
        state.PositionRead += Stop;

        Polls(state, 2);

        state.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(250));
        var timing = state.Timing.ShouldNotBeNull();
        timing.AchievedMs.ShouldBe(timing.TargetMs, 0.001);
    }

    [Fact]
    public void Too_few_polls_or_none_lately_say_nothing_of_timing()
    {
        var state = Create();
        Polls(state, 19);
        state.Timing.ShouldBeNull();
        Polls(state, 1);
        state.Timing.ShouldNotBeNull();

        _h.Clock.Advance(3);

        state.Timing.ShouldBeNull();
    }

    [Fact]
    public void The_age_of_the_position_and_the_age_it_is_too_old_are_told()
    {
        var state = Create();
        state.SampleAge.ShouldBeNull();
        state.PollOnce();

        _h.Clock.Advance(1);

        state.SampleAge.ShouldNotBeNull().TotalSeconds.ShouldBe(1, 0.01);
        state.StaleLimit.ShouldBe(TimeSpan.FromSeconds(2));
    }

    // The next poll was timed before the mount began to move, so the position may fairly be that old.
    [Fact]
    public void A_position_is_aged_against_the_longer_of_the_interval_then_and_now()
    {
        var state = Create();
        state.PollOnce();
        _h.Layer.MoveAxis(Axis.Axis1, 0.1);

        state.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(50));
        state.SampleInterval.ShouldBe(TimeSpan.FromMilliseconds(250));
        state.PollOnce();

        state.SampleInterval.ShouldBe(TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public void A_command_shows_at_once()
    {
        var state = Create();
        state.PollOnce();

        _h.Layer.Tracking = true;
        _h.Layer.TrackingRate = TrackingRate.Lunar;
        state.Refresh();

        state.Current.Tracking.ShouldBeTrue();
        state.Current.TrackingRate.ShouldBe(TrackingRate.Lunar);
        state.Current.Version.ShouldBe(2);
    }

    [Fact]
    public void A_sync_shows_at_once()
    {
        var state = Create();
        _h.SlewTo(_h.At(1, 20));
        state.PollOnce();
        var synced = _h.At(1.1, 22);

        _h.Layer.SyncToCoordinates(synced);
        state.Refresh();

        state.Current.RaDec.DeclinationDegrees.ShouldBe(22, 1e-3);
    }

    [Fact]
    public void A_J2000_slot_reports_J2000_coordinates()
    {
        var state = Create(s => s with { EquatorialSystem = EquatorialSystem.J2000 });

        state.PollOnce();

        var topocentric = _h.Geometry.ToEquatorial(
            _h.Geometry.MountToApp(new(90, 90)), state.Current.SiderealTimeHours);
        // The test transform subtracts an hour going to J2000.
        state.Current.RaDec.RightAscensionHours.ShouldBe(
            Angles.Normalize24(topocentric.RightAscensionHours - 1), 1e-9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_a_J2000_slot_reports_allows_for_refraction_if_the_slot_does(bool refraction)
    {
        var state = Create(s => s with { EquatorialSystem = EquatorialSystem.J2000, Refraction = refraction });

        state.PollOnce();

        _conversions.Refracted.ShouldNotBeEmpty();
        _conversions.Refracted.ShouldAllBe(asked => asked == refraction);
    }

    // The counters jump at a sync; the axes do not.
    [Fact]
    public void A_sync_is_not_taken_for_movement()
    {
        var state = Create();
        _h.SlewTo(_h.At(1, 20));
        state.PollOnce();
        _h.Clock.Advance(0.1);

        _h.Layer.SyncToCoordinates(_h.At(1.1, 22));
        state.Refresh();

        Math.Abs(state.Current.Axis1.RateDegreesPerSecond).ShouldBeLessThan(0.01);
        Math.Abs(state.Current.Axis2.RateDegreesPerSecond).ShouldBeLessThan(0.01);
    }

    [Fact]
    public void A_recent_sample_is_returned_as_it_is()
    {
        var state = Create();
        state.PollOnce();
        _h.Clock.Advance(0.1);

        state.Read().ShouldBeSameAs(state.Current);
    }

    [Fact]
    public void An_older_sample_is_projected_forward()
    {
        var state = Create();
        _h.Layer.MoveAxis(Axis.Axis2, -0.5);
        state.PollOnce();
        _h.Clock.Advance(1);
        state.PollOnce();

        _h.Clock.Advance(1);
        var read = state.Read();

        read.Axis2.Degrees.ShouldBe(_h.Position().Axis2Degrees, 0.002);
        var pointing = _h.Geometry.ToEquatorial(_h.Geometry.MountToApp(_h.Position()), _h.Lst());
        read.RaDec.DeclinationDegrees.ShouldBe(pointing.DeclinationDegrees, 0.002);
        read.SiderealTimeHours.ShouldBe(_h.Lst(), 2.0 / 3600);
    }

    // Stale means older than five polls or two seconds, whichever is longer.
    [Theory]
    [InlineData(1.9, false)]
    [InlineData(2.1, true)]
    public void A_stale_position_is_refused(double age, bool stale)
    {
        var state = Create();
        state.PollOnce();
        _h.Clock.Advance(age);

        if (stale)
            Should.Throw<PositionStaleException>(() => state.Read()).Message.ShouldContain("stale");
        else
            Should.NotThrow(() => state.Read());
    }

    [Fact]
    public void Nothing_can_be_read_before_the_first_poll()
    {
        var state = Create();

        Should.Throw<PositionStaleException>(() => state.Read());
    }

    [Fact]
    public void A_failed_poll_keeps_the_last_sample_and_the_state_follows()
    {
        var state = Create();
        state.PollOnce();
        var first = state.Current;
        _h.Layer.Tracking = true;
        _h.Link.Alter = command => command.StartsWith("degrees") ? "refused" : command;

        state.PollOnce().ShouldBeFalse();

        state.Current.SampleTicks.ShouldBe(first.SampleTicks);
        state.Current.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_poll_checks_the_limits()
    {
        var state = Create(s => s with { Limits = new LimitSettings(30, 20, 20) });
        _h.SlewTo(_h.At(2.5, 20));
        _h.Clock.Advance(2 * 3600);

        // A tracking mount is stopped by the second reading past a limit.
        state.PollOnce();
        state.PollOnce();

        state.Current.Tracking.ShouldBeFalse();
        state.Current.FaultMessage.ShouldBe("The horizon limit was passed; the mount was stopped");
    }

    [Fact]
    public void The_layer_reads_a_position_taken_after_its_last_command()
    {
        var state = Create();
        state.PollOnce();
        _h.Driver.SetAxisPosition(Axis.Axis1, 36_000 * 40);

        state.ReadFreshPosition().Axis1Degrees.ShouldBe(40, 1e-6);
    }

    [Fact]
    public void Polling_is_faster_while_the_mount_moves_and_slows_on_a_poor_link()
    {
        var state = Create();
        state.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(250));

        _h.Layer.MoveAxis(Axis.Axis1, 0.1);
        state.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(50));

        _h.Link.State = LinkState.Degraded;
        state.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void The_poll_thread_keeps_the_snapshot_current_on_the_real_clock()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var settings = new SimulatorSettings();
        var transport = new SimulatedTransport(
            new VirtualController(clock, settings), settings, clock, waiter, seed: 1);
        var driver = new SimulatorDriver();
        using var link = new MountLink(1, transport, clock, new NoLinkLog(), new TransportClaims());
        link.Start();
        var slot = new SlotSettings { Slot = 1, DriverId = "Simulator", Site = new ObservingSite(51.5, 0, 0) };
        driver.Attach(link, slot, clock);
        driver.Initialize(CancellationToken.None);
        using var state = new MountStateService(driver, link, clock, waiter, new ShiftingTransform(),
            new MountStateOptions
            {
                ActiveInterval = TimeSpan.FromMilliseconds(20), IdleInterval = TimeSpan.FromMilliseconds(40),
                WireTime = settings.WireTime
            });
        var options = PointingOptionsFactory.From(slot, driver.Alignment, driver.Capabilities.Mount);
        using var layer = new PointingLayer(options, driver, state.ReadFreshPosition, clock,
            (delay, token) => !token.WaitHandle.WaitOne(delay), new FakePulses(), new ShiftingTransform(), driver);
        state.Attach(layer);
        layer.Start();

        // No count is expected of a fixed time: a busy computer polls less often than it is asked to, and sleeps for
        // longer than it is told to. The polls are counted against the time they really had.
        var began = clock.GetTimestamp();
        state.Start();
        Thread.Sleep(1000);
        SpinWait.SpinUntil(() => Polled() >= 12, TimeSpan.FromSeconds(60)).ShouldBeTrue("the poll thread does not keep polling");
        // A computer that is held up for longer than a position may be old has a new one once it goes on.
        SpinWait.SpinUntil(IsRead, TimeSpan.FromSeconds(60)).ShouldBeTrue("the position is always too old");
        state.Dispose();
        var after = state.Current.Version;
        var took = clock.GetElapsedTime(began, clock.GetTimestamp());
        // Disposing waited for the poll thread to end, so nothing is left to poll again: the pause decides nothing.
        Thread.Sleep(200);

        // At most one poll each 40 ms, with the one that begins at once and one for the read above.
        after.ShouldBeLessThanOrEqualTo((long)(took.TotalMilliseconds / 40) + 2);
        state.Current.Version.ShouldBe(after);

        long Polled()
        {
            try { return state.Current.Version; }
            catch (PositionStaleException) { return 0; }
        }

        // One that is refused polls nothing, so that only the last of them counts below.
        bool IsRead()
        {
            try { return state.Read() is not null; }
            catch (PositionStaleException) { return false; }
        }
    }

    // A position measured while the mount was still arriving must not be offered as the position it arrived at.
    [Fact]
    public async Task A_sample_taken_before_a_motion_ended_still_reads_as_slewing()
    {
        var state = Create();
        _h.Layer.Tracking = true;
        // A first poll reads twice; this is not it.
        state.PollOnce();
        _h.Run.Reset();
        var slew = _h.Layer.SlewToCoordinatesAsync(_h.At(1, 20));
        // The slew finishes after the last command of the poll has reached the mount.
        var poller = 0;
        _h.Link.Sending = command =>
        {
            if (command != "axisstatus|2" || Environment.CurrentManagedThreadId != poller) return;
            _h.Link.Sending = null;
            _h.Run.Set();
            slew.Wait(TimeSpan.FromSeconds(30));
        };

        await Task.Run(() =>
        {
            poller = Environment.CurrentManagedThreadId;
            state.PollOnce();
        });

        _h.Layer.Slewing.ShouldBeFalse();
        state.Current.Slew.ShouldBe(SlewState.Settling);

        _h.Clock.Advance(0.05);
        state.PollOnce();
        state.Current.Slew.ShouldBe(SlewState.None);
    }

    [Fact]
    public void Each_publication_is_announced()
    {
        var state = Create();
        var seen = new List<long>();
        state.Changed += (_, snapshot) => seen.Add(snapshot.Version);

        state.PollOnce();
        state.Refresh();

        seen.ShouldBe([1, 2]);
    }
}
