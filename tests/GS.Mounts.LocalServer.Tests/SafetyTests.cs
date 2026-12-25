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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Stopping the mounts on crash, sign-out and sleep (spec section 15).</summary>
public sealed class SafetyTests : IDisposable
{
    private sealed class Events : ISystemEvents
    {
        public event EventHandler<string>? Ending;
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;

        public void End(string reason) => Ending?.Invoke(this, reason);
        public void Suspend() => Suspending?.Invoke(this, EventArgs.Empty);
        public void Resume() => Resumed?.Invoke(this, EventArgs.Empty);
    }

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly Events _events = new();
    private readonly SafetyHandlers _safety;

    public SafetyTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _safety = new SafetyHandlers(_events, _h.Slots, _lifetime, _h.Monitor);
    }

    public void Dispose()
    {
        _safety.Dispose();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Moving(int slot = 1)
    {
        if (slot != 1) _h.Configure(slot);
        var session = _h.Session(slot);
        session.Connect(1);
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        session.Command(layer => layer.MoveAxis(Axis.Axis2, -1));
        return session;
    }

    /// <summary>Asks the simulated controller itself, whatever the server believes.</summary>
    private bool IsStopped(int slot)
    {
        var controller = _h.Simulator.Controller(slot);
        return Enumerable.Range(1, 2).All(axis =>
            controller.Execute($"axisstatus|{axis}", _h.Clock.GetTimestamp()).Split('|')[1] == "True");
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("crash")]
    public void Every_mount_is_stopped_when_the_process_is_ending(string reason)
    {
        Moving(1);
        Moving(2);
        IsStopped(1).ShouldBeFalse();
        var watch = System.Diagnostics.Stopwatch.StartNew();

        _events.End(reason);

        // It gives each mount half a second and waits a second for them all: the limit here is for a slow computer
        // on top of that, and still far short of a wait for the mounts to come to rest by themselves.
        watch.Elapsed.TotalSeconds.ShouldBeLessThan(10);
        SessionHarness.Until(() => IsStopped(1) && IsStopped(2), "the mounts to stop");
        _lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
        _h.Monitor.Entries.ShouldContain(e => e.Type == MonitorType.Warning && e.Message.Contains(reason));
    }

    // The stops are written even while a slow exchange holds the line.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_slow_connection_does_not_leave_the_mount_moving()
    {
        _h.Configure(1, s => s with { DriverSettings = new() { ["latencyMilliseconds"] = 150 } });
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 1));

        _events.End("sign-out");

        SessionHarness.Until(() => IsStopped(1), "the mount to stop");
    }

    [Fact]
    public void Ending_twice_does_no_harm()
    {
        Moving();

        _events.End("sign-out");
        Should.NotThrow(() => _events.End("exit"));
    }

    [Fact]
    public void Nothing_can_command_a_mount_after_the_emergency_stop()
    {
        var session = Moving();

        _events.End("crash");

        Should.Throw<InvalidOperationException>(() => session.Command(layer => layer.MoveAxis(Axis.Axis1, 1)));
    }

    [Fact]
    public void Sleep_stops_the_mount_and_refuses_commands()
    {
        var session = Moving();
        _h.Session().Command(layer => layer.MoveAxis(Axis.Axis1, 0));
        session.Command(layer => layer.Tracking = true);
        var context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
        ITelescopeV4 telescope = new Telescope1(context);
        telescope.Connected = true;

        _events.Suspend();

        IsStopped(1).ShouldBeTrue();
        Should.Throw<MountSuspendedException>(() => session.Command(layer => layer.Tracking = true));
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.MoveAxis(TelescopeAxes.axisPrimary, 1))
            .Message.ShouldContain("sleep");
        telescope.Tracking.ShouldBeFalse();
        telescope.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Waking_reconnects_and_leaves_tracking_off()
    {
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        var before = session.Mount;
        _events.Suspend();

        _events.Resume();

        SessionHarness.Until(() => !session.IsSuspended, "the reconnection");
        session.IsConnected(1).ShouldBeTrue();
        session.Mount.ShouldNotBeSameAs(before);
        session.Mount.State.Read().Tracking.ShouldBeFalse();
        session.Command(layer => layer.Tracking = true);
        session.Mount.State.Read().Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_that_is_gone_after_sleep_disconnects_its_clients()
    {
        var factory = new Unplugged(_h);
        using var slots = new SlotManager(_h.Services with { Drivers = [factory] });
        slots[1].Connect(1);
        slots.SuspendAll();
        factory.Gone = true;

        slots.ResumeAll();

        SessionHarness.Until(() => !slots[1].IsSuspended, "the attempt");
        slots[1].IsOpen.ShouldBeFalse();
        slots[1].IsConnected(1).ShouldBeFalse();
        _h.Monitor.Entries.ShouldContain(e => e.Type == MonitorType.Error && e.Message.Contains("after sleep"));
    }

    [Fact]
    public void A_slot_connected_during_sleep_is_held_too()
    {
        _events.Suspend();
        var session = _h.Session();
        session.Connect(1);

        Should.Throw<MountSuspendedException>(() => session.Command(layer => layer.Tracking = true));

        _events.Resume();
        SessionHarness.Until(() => !session.IsSuspended, "waking");
        Should.NotThrow(() => session.Command(layer => layer.Tracking = true));
    }
}
