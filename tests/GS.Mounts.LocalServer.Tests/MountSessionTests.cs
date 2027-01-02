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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A slot's session: connecting, sharing, commands and what is saved (spec sections 5 and 11.6).</summary>
public sealed class MountSessionTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountSession Connected(long client = 1)
    {
        var session = _h.Session();
        session.Connect(client);
        return session;
    }

    [Fact]
    public void An_unconfigured_slot_says_so()
    {
        var session = _h.Session(2);

        var refused = Should.Throw<SlotNotConfiguredException>(() => session.Connect(1));

        refused.Message.ShouldBe("GS Mount 2 is not configured \u2014 open Setup");
        session.IsConnected(1).ShouldBeFalse();
        session.IsConnecting(1).ShouldBeFalse();
    }

    [Fact]
    public void Connecting_gives_a_state_that_can_be_read_at_once()
    {
        var session = Connected();

        session.IsConnected(1).ShouldBeTrue();
        var state = session.Mount.State.Read();
        state.AtHome.ShouldBeTrue();
        state.Link.ShouldBe(LinkState.Connected);
    }

    [Fact]
    public void Nothing_can_be_commanded_before_connecting()
    {
        var session = _h.Session();

        Should.Throw<MountNotConnectedException>(() => _ = session.Mount);
        Should.Throw<MountNotConnectedException>(() => session.Command(layer => layer.Tracking = true));
    }

    [Fact]
    public void A_second_client_shares_the_mount_and_only_the_last_to_leave_closes_it()
    {
        var session = Connected(1);
        var mount = session.Mount;

        session.Connect(2);
        session.Mount.ShouldBeSameAs(mount);
        session.Disconnect(1);

        session.IsConnected(1).ShouldBeFalse();
        session.IsConnected(2).ShouldBeTrue();
        session.Mount.ShouldBeSameAs(mount);

        session.Disconnect(2);

        Should.Throw<MountNotConnectedException>(() => _ = session.Mount);
    }

    [Fact]
    public void A_client_that_never_connected_cannot_close_the_mount()
    {
        var session = Connected(1);

        session.Disconnect(2);

        session.IsConnected(1).ShouldBeTrue();
    }

    [Fact]
    public void Releasing_a_client_disconnects_it()
    {
        var session = Connected(1);

        session.Release(1);

        SessionHarness.Until(() => !session.IsOpen, "the mount to close");
    }

    [Fact]
    public async Task Connecting_is_reported_while_it_happens()
    {
        // The mount is not made until the test says so: the connection is still under way when it is asked about,
        // however long this computer takes to ask.
        using var held = new HeldSimulator();
        using var h = new SessionHarness(held);
        h.Configure(1, s => s with { DriverId = held.DriverId });
        var session = h.Session();

        var connecting = session.ConnectAsync(1);

        try
        {
            session.IsConnecting(1).ShouldBeTrue();
            session.IsConnected(1).ShouldBeFalse();
        }
        finally
        {
            // A failure above ends the test at once, not when the mount stops waiting.
            held.Release();
        }
        await connecting;
        session.IsConnecting(1).ShouldBeFalse();
        session.IsConnected(1).ShouldBeTrue();
    }

    /// <summary>The simulator, except that it makes no mount until it is released.</summary>
    private sealed class HeldSimulator : IMountDriverFactory, IDisposable
    {
        private readonly SimulatorDriverFactory _simulator = new();
        private readonly ManualResetEventSlim _released = new();

        public string DriverId => "Held";

        public bool UsesPort => false;

        public IDriverSettingsDescriptor Settings => _simulator.Settings;

        public void Validate(SlotSettings slot) => _simulator.Validate(slot);

        public void Release() => _released.Set();

        // The limit keeps a test that fails before the release from waiting for ever.
        public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter) =>
            _released.Wait(TimeSpan.FromSeconds(30))
                ? _simulator.Create(slot, clock, waiter)
                : throw new TimeoutException("The mount was not released to be made");

        public void Dispose() => _released.Dispose();
    }

    [Fact]
    public async Task Connect_and_disconnect_happen_in_the_order_asked()
    {
        var session = _h.Session();

        var first = session.ConnectAsync(1);
        var second = session.DisconnectAsync(1);
        var third = session.ConnectAsync(2);
        await Task.WhenAll(first, second, third);

        session.IsConnected(1).ShouldBeFalse();
        session.IsConnected(2).ShouldBeTrue();
    }

    [Fact]
    public void A_failed_connection_leaves_nothing_behind()
    {
        _h.Configure(1, s => s with { Site = null });
        var session = _h.Session();

        Should.Throw<SlotNotConfiguredException>(() => session.Connect(1)).Message.ShouldContain("has no site");
        session.IsConnected(1).ShouldBeFalse();
        session.IsOpen.ShouldBeFalse();

        _h.Configure(1);
        session.Connect(1);
        session.IsConnected(1).ShouldBeTrue();
    }

    [Fact]
    public void A_mount_whose_cable_is_out_is_said_on_its_page_and_connects_once_it_is_back()
    {
        var factory = new Unplugged(_h) { Gone = true };
        using var slots = new SlotManager(_h.Services with { Drivers = [factory] });
        var view = new MountDashboardViewModel(new SlotDirectory(slots, _h.Settings).Panel(1));

        view.ConnectCommand.Execute(null);

        view.ErrorMessage.ShouldBe("The port is not there");
        (slots[1].IsOpen, slots[1].IsConnecting(MountPanel.Client)).ShouldBe((false, false));

        factory.Gone = false;
        view.ConnectCommand.Execute(null);

        view.ErrorMessage.ShouldBeNull();
        slots[1].IsConnected(MountPanel.Client).ShouldBeTrue();
    }

    [Fact]
    public void A_connection_that_fails_is_caught_by_our_own_code()
    {
        using var slots = new SlotManager(_h.Services with { Drivers = [new Unplugged(_h) { Gone = true }] });

        var failed = Should.Throw<IOException>(() => slots[1].Connect(1));

        // One that gets as far as the thread pool has a debugger stop the whole server, as if it had crashed.
        failed.StackTrace.ShouldNotBeNull().ShouldNotContain("System.Threading.ExecutionContext");
        failed.StackTrace.ShouldNotContain("InnerInvoke");
    }

    [Fact]
    public void An_unknown_driver_is_named()
    {
        _h.Configure(1, s => s with { DriverId = "Nonesuch" });

        Should.Throw<SlotNotConfiguredException>(() => _h.Session().Connect(1)).Message.ShouldContain("Nonesuch");
    }

    [Fact]
    public void The_effect_of_a_command_can_be_read_straight_after_it()
    {
        var session = Connected();

        session.Command(layer => layer.Tracking = true);

        session.Mount.State.Read().Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_refused_command_throws_and_the_state_is_still_current()
    {
        var session = Connected();
        var before = session.Mount.State.Current.Version;

        Should.Throw<InvalidOperationException>(
            () => session.Command(layer => layer.SlewToCoordinates(new(1, 20))));

        session.Mount.State.Current.Version.ShouldBeGreaterThan(before);
    }

    [Fact]
    public async Task A_simulator_parked_when_left_starts_at_home_and_unparked()
    {
        var session = Connected();

        await session.Command(layer => layer.Park());
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved");
        session.Disconnect(1);
        session.Connect(1);

        var state = session.Mount.State.Read();
        state.AtPark.ShouldBeFalse();
        state.AtHome.ShouldBeTrue();
        _h.Settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
    }

    [Fact]
    public void The_connect_question_does_not_name_the_park_position_for_a_simulator_left_parked()
    {
        // A simulator is switched on afresh and stands at home, so the question stays about home.
        _h.Configure(1, s => s with { Park = s.Park with { AtPark = true } });
        var session = _h.Session();

        session.StartsAtHome.ShouldBeTrue();
        new GS.Mounts.LocalServer.Web.SlotDirectory(_h.Slots, _h.Settings).Panel(1).Read().Choices!.ParkedOnReturn.ShouldBeFalse();
    }
    [Fact]
    public void A_simulator_left_anywhere_else_starts_at_home()
    {
        var session = Connected();
        session.Command(layer => layer.MoveAxis(Axis.Axis2, -1));
        // At least so long: longer only moves the axis further from home.
        Thread.Sleep(300);
        session.Command(layer => layer.MoveAxis(Axis.Axis2, 0));
        session.Mount.State.ReadFreshPosition().Axis2Degrees.ShouldBeLessThan(89.9);

        session.Disconnect(1);
        session.Connect(1);

        session.Mount.State.Read().AtHome.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Default1")]
    // Not there any more, so it parked at Default.
    [InlineData("Gone", "Default1")]
    [InlineData("Roof", "Roof")]
    public void A_new_park_position_is_saved_under_the_selected_name(string? selected, string saved)
    {
        _h.Configure(1, s => s with
        {
            Park = new ParkSettings
            {
                Name = selected,
                Positions = [new ParkPosition("Wall", new(1, 2)), new ParkPosition("Roof", new(3, 4))]
            }
        });
        var session = Connected();
        session.Command(layer => layer.MoveAxis(Axis.Axis2, -1));
        // At least so long: longer only moves the axis further from where it began.
        Thread.Sleep(300);
        session.Command(layer => layer.MoveAxis(Axis.Axis2, 0));
        var here = session.Mount.State.Current.Axis2.Degrees;

        session.Command(layer => layer.SetPark());

        var slot = _h.Settings.GetSlot(1);
        slot.Park.Name.ShouldBe(saved);
        slot.Park.Positions.Single(p => p.Name == saved).Position.Axis2Degrees.ShouldBe(here, 0.01);
        slot.Park.Positions.Single(p => p.Name == "Wall").Position.ShouldBe(new AxisPosition(1, 2));
    }

    // Disconnecting must leave the mount still: the simulator it left is looked at, for a new connection starts at home.
    // On a slow connection the stops are still queued when the link is about to close.
    [Theory]
    [InlineData(2)]
    [InlineData(120)]
    [Trait("Category", "Slow")]
    public void Disconnecting_stops_the_mount(double latency)
    {
        _h.Configure(1, s => s with { DriverSettings = new() { ["latencyMilliseconds"] = latency } });
        var session = Connected();
        session.Command(layer => layer.MoveAxis(Axis.Axis2, -1));
        // At least so long: longer only moves the axis further from where it began.
        Thread.Sleep(300);

        var leaving = session.Mount.State.ReadFreshPosition().Axis2Degrees;
        session.Disconnect(1);
        // Long enough to tell: connecting stops a mount too, so it must not have moved in between.
        Thread.Sleep(3000);

        leaving.ShouldBeLessThan(89.9);
        _h.Simulator.Controller(1).Execute("axisstatus|2", _h.Clock.GetTimestamp()).ShouldStartWith("=False|True");
    }

    [Fact]
    public void A_serial_fault_stops_tracking_and_says_why()
    {
        var session = Connected();
        session.Command(layer => layer.Tracking = true);

        // Every request is lost until the link gives the line up as faulty, however long ten of them take to fail on
        // this computer, and the mount answers again from that moment, in time for the reopened line to be found good.
        // A silence of a fixed length was too short on a slow computer and too long for the reopening on a quick one.
        var faults = _h.Simulator.Faults(1);
        ((MountLink)session.Mount.Link).StateChanged += (_, now) =>
        {
            if (now == LinkState.SerialFault) faults.DropPercent = 0;
        };
        faults.DropSeconds = 0.01;
        faults.DropPercent = 100;

        // On a slow computer the mount is first stopped for having no good position, which says so in the same place:
        // the serial fault follows it and is what is waited for.
        SessionHarness.Until(() => session.IsOpen && session.Mount.Layer.Fault?.Contains("Serial fault") == true,
            "the serial fault", 30);
        session.Mount.Layer.Tracking.ShouldBeFalse();
        session.Mount.Layer.Fault.ShouldNotBeNull().ShouldContain("Serial fault");
        // The fault is set a moment before its entry is written, so the entry is waited for.
        SessionHarness.Until(() => _h.Monitor.Entries.Any(e => e.Type == MonitorType.Error && e.Slot == 1), "the error entry");
        // GSServer's entries: the fault, then the attempt to reopen and how it went.
        SessionHarness.Until(() => _h.Monitor.Records.Count(r => r.Method == "SerialRecovery") == 2, "the recovery");
        _h.Monitor.Records.Where(r => r.Method == "SerialRecovery").Select(r => r.Message)
            .ShouldBe(["Started|SerialIo|Serial fault", "SerialIoAttempt:1|Restored:True"]);
    }

    [Fact]
    public void Guide_pulses_reach_the_monitor()
    {
        var session = Connected();
        session.Command(layer => layer.Tracking = true);

        // Measured on the real clock: near the 100 asked for, with room above, but not so much that a wrong unit or a
        // doubled pulse goes unnoticed. A busy computer can be late in ending one pulse by any length of time, so a
        // pulse that ran long is given again: a wrong unit or a doubled pulse is long every time, and none is ever short.
        PulseEntry? pulse = null;
        for (var go = 1; go <= 10; go++)
        {
            session.Command(layer => layer.PulseGuide(GuideDirection.North, 100));

            SessionHarness.Until(() => _h.Monitor.Pulses.Count == go, "the pulse record", 30);
            pulse = _h.Monitor.Pulses.Last();
            pulse.Slot.ShouldBe(1);
            pulse.Axis.ShouldBe(Axis.Axis2);
            pulse.RequestedMilliseconds.ShouldBe(100);
            pulse.Rejected.ShouldBeFalse();
            pulse.ActualMilliseconds.ShouldBeGreaterThanOrEqualTo(90);
            if (pulse.ActualMilliseconds <= 250) break;
            SessionHarness.Until(() => !session.Mount.Layer.IsPulseGuiding, "the pulse to be over", 30);
        }

        pulse.ShouldNotBeNull().ActualMilliseconds.ShouldBeInRange(90, 250, "every pulse of ten ran long");
    }

    [Fact]
    public void Connections_are_logged()
    {
        Connected().Disconnect(1);

        _h.Monitor.Entries.ShouldContain(e => e.Slot == 1 && e.Message.Contains("Connected"));
        _h.Monitor.Entries.ShouldContain(e => e.Slot == 1 && e.Message.Contains("Disconnected"));
    }
}
