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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Rule 1: a MoveAxis whose client has gone quiet is stopped (docs/specs/client-watchdog.md).</summary>
public sealed class ClientWatchdogMoveAxisTests : IDisposable
{
    private readonly WatchdogRig _r = new();

    public void Dispose() => _r.Dispose();

    // A client calls MoveAxis: the layer takes it, then the watchdog is told.
    private void Moves(long client, Axis axis = Axis.Axis1, double rate = 2.0)
    {
        _r.Call(client);
        _r.Target.Rates[(int)axis] = rate;
        _r.Dog.MoveStarted(client, axis, rate);
    }

    [Fact]
    public void A_silent_clients_axis_stops_at_the_timeout()
    {
        Moves(7);

        _r.Pass(9);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        var alert = _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem();
        alert.Severity.ShouldBe(AlertSeverity.Critical);
        alert.Message.ShouldContain("GS Mount 1");
        alert.Message.ShouldContain("10 s");
    }

    [Fact]
    public void The_timeout_is_the_one_set()
    {
        _r.Settings = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 30 };
        Moves(7);

        _r.Pass(29);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void A_client_that_keeps_calling_is_never_stopped()
    {
        Moves(7);

        for (var i = 0; i < 60; i++)
        {
            _r.Pass(1);
            if (i % 5 == 0) _r.Call(7);
        }

        _r.Target.Calls.ShouldBeEmpty();
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldBeEmpty();
    }

    [Fact]
    public void Another_clients_calls_do_not_keep_it_alive()
    {
        Moves(7);

        for (var i = 0; i < 15; i++)
        {
            _r.Pass(1);
            _r.Call(8);
        }

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void A_second_client_taking_the_axis_becomes_its_owner()
    {
        Moves(7);
        _r.Pass(5);
        Moves(8);

        for (var i = 0; i < 20; i++)
        {
            _r.Pass(1);
            _r.Call(8);
        }

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Each_axis_has_its_own_owner()
    {
        Moves(7, Axis.Axis1);
        Moves(8, Axis.Axis2, -1.0);

        for (var i = 0; i < 15; i++)
        {
            _r.Pass(1);
            _r.Call(8);
        }

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        _r.Target.Rates[1].ShouldBe(-1.0);
    }

    [Fact]
    public void MoveAxis_zero_before_the_timeout_means_no_stop_and_no_alert()
    {
        Moves(7);
        _r.Pass(5);

        _r.Dog.MoveEnded(Axis.Axis1);
        _r.Target.Rates[0] = 0;
        _r.Pass(60);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldBeEmpty();
    }

    [Fact]
    public void A_rate_of_zero_in_MoveStarted_ends_the_watch()
    {
        Moves(7);

        _r.Dog.MoveStarted(7, Axis.Axis1, 0);
        _r.Pass(60);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void The_owner_disconnecting_stops_the_axis_at_once()
    {
        Moves(7);
        _r.Pass(2);

        _r.Dog.ClientGone(7);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem().Message.ShouldContain("disconnected");
    }

    [Fact]
    public void A_stale_owner_whose_axis_has_gone_still_is_not_stopped_when_it_disconnects()
    {
        Moves(7);
        // A park or a limit has taken the axis since.
        _r.Target.Rates[0] = 0;

        _r.Dog.ClientGone(7);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void A_stop_that_never_answers_is_a_failure_after_the_deadline()
    {
        using var quick = new WatchdogRig(TimeSpan.FromMilliseconds(100));
        quick.Target.OnStopAxis = _ => new TaskCompletionSource<bool>().Task;
        quick.Call(7);
        quick.Target.Rates[0] = 1.0;
        quick.Dog.MoveStarted(7, Axis.Axis1, 1.0);

        quick.Pass(11);
        SessionHarness.Until(() => quick.Open(AlertCatalog.WatchdogFailed(1)).Count > 0, "the failure");

        quick.Target.Calls.ShouldContain("stop all");
    }

    [Fact]
    public void Another_client_disconnecting_changes_nothing()
    {
        Moves(7);

        _r.Dog.ClientGone(8);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void An_axis_no_longer_moving_loses_its_owner()
    {
        Moves(7);
        // A limit stop, a park or a fault ended it.
        _r.Target.Rates[0] = 0;

        _r.Pass(60);

        _r.Target.Calls.ShouldBeEmpty();
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldBeEmpty();
    }

    [Fact]
    public void A_stop_that_does_not_take_stops_both_axes_and_raises_failed_and_unconfirmed()
    {
        _r.Target.OnStopAxis = _ => Task.FromResult(false);
        Moves(7);

        _r.Pass(11);

        _r.Target.Calls.ShouldBe(["stop Axis1", "stop all"]);
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldHaveSingleItem().Severity.ShouldBe(AlertSeverity.Critical);
        _r.Open(AlertCatalog.StopUnconfirmed(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_stop_cut_short_by_the_mount_closing_is_not_a_failure()
    {
        _r.Target.OnStopAxis = _ =>
        {
            _r.Dog.Dispose();
            throw new InvalidOperationException("The mount is not connected");
        };
        Moves(7);

        _r.Pass(11);

        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldBeEmpty();
        _r.Open(AlertCatalog.StopUnconfirmed(1)).ShouldBeEmpty();
        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void A_stop_still_going_is_not_sent_again()
    {
        var pending = new TaskCompletionSource<bool>();
        _r.Target.OnStopAxis = _ => pending.Task;
        Moves(7);

        _r.Pass(15);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
        pending.SetResult(true);
    }

    [Fact]
    public void A_call_in_progress_counts_as_activity()
    {
        Moves(7);
        _r.Clients.Enter(7, _r.Now);

        _r.Pass(120);
        _r.Target.Calls.ShouldBeEmpty();

        _r.Clients.Leave(7, _r.Now);
        _r.Pass(9);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2);
        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void After_a_wake_every_owner_gets_a_fresh_timeout()
    {
        Moves(7);
        // The computer slept for an hour without a tick.
        _r.Now += 3600 * WatchdogRig.PerSecond;

        _r.Dog.Restart();
        _r.Dog.Tick();
        _r.Pass(9);
        _r.Target.Calls.ShouldBeEmpty();
        _r.Pass(2);

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void A_held_slot_is_not_a_failure_and_is_tried_again()
    {
        var held = true;
        _r.Target.OnStopAxis = axis =>
        {
            if (held) throw new MountSuspendedException("asleep");
            _r.Target.Rates[(int)axis] = 0;
            return Task.FromResult(true);
        };
        Moves(7);

        _r.Pass(12);
        _r.Open(AlertCatalog.WatchdogFailed(1)).ShouldBeEmpty();
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldBeEmpty();
        var tries = _r.Target.Calls.Count;
        tries.ShouldBeGreaterThan(0);

        held = false;
        _r.Pass(2);

        _r.Target.Calls.Count.ShouldBeGreaterThan(tries);
        _r.Open(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_tick_that_throws_does_not_stop_later_ticks()
    {
        var first = true;
        Moves(7);
        _r.Target.OnMoveRate = axis =>
        {
            if (first)
            {
                first = false;
                throw new InvalidOperationException("closing");
            }
            return _r.Target.Rates[(int)axis];
        };

        Should.NotThrow(() => _r.Pass(12));

        _r.Target.Calls.ShouldBe(["stop Axis1"]);
    }

    [Fact]
    public void Off_means_nothing_is_watched()
    {
        _r.Settings = new WatchdogSettings { On = false };
        Moves(7);

        _r.Pass(120);

        _r.Target.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Turning_it_off_forgets_the_owners_even_if_it_is_turned_on_again()
    {
        Moves(7);
        _r.Settings = new WatchdogSettings { On = false };
        _r.Pass(5);
        _r.Settings = new WatchdogSettings { On = true };

        _r.Pass(60);

        _r.Target.Calls.ShouldBeEmpty();
    }
}
