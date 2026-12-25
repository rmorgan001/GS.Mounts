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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The watchdog on a simulated slot, with real clients and a real mount (docs/specs/client-watchdog.md).</summary>
[Trait("Category", "Slow")]
public sealed class ClientWatchdogSessionTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public ClientWatchdogSessionTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 3 } });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private Telescope1 Connect()
    {
        var telescope = new Telescope1(_context);
        telescope.Connected = true;
        return telescope;
    }

    private MountSession Session => _h.Session(1);

    private double Rate => Session.Mount.Layer.MoveRate(Axis.Axis1);

    private static void Wait(Func<bool> condition, string what, int seconds = 30) =>
        SessionHarness.Until(condition, what, seconds);

    private IReadOnlyList<Alert> Alerts(string key) => [.. _h.Alerts!.All().Where(a => a.Key == key)];

    private void Unparked(Telescope1 telescope)
    {
        if (telescope.AtPark) telescope.Unpark();
    }

    [Fact]
    public void A_real_programs_exit_stops_the_axis_it_was_moving_and_names_it()
    {
        // A program that is not the caller's own is made the caller, so that it can be ended.
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 60 127.0.0.1")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        })!;
        try
        {
            var asChild = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock,
                new Com.WindowsProcessTable(), () => child.Id);
            var telescope = new Telescope1(asChild) { Connected = true };
            Unparked(telescope);
            Session.Clients.Snapshot().Single().Identity.ShouldNotBeNull().Pid.ShouldBe(child.Id);
            // The 3 second timeout would also stop it: the exit is what must do it, well before.
            _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 120 } });
            Session.ApplySettings();
            telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
            Rate.ShouldBe(1.0);

            child.Kill();
            child.WaitForExit();

            Wait(() => Rate == 0, "the axis to be stopped");
            Wait(() => Alerts(AlertCatalog.WatchdogExited(1)).Count > 0, "the exit to be said");
            Alerts(AlertCatalog.WatchdogExited(1)).ShouldHaveSingleItem().Message.ShouldContain("ping");
            Session.Clients.Contains(telescope.InstanceId).ShouldBeTrue();
        }
        finally
        {
            if (!child.HasExited) child.Kill();
        }
    }

    [Fact]
    public void The_session_asks_the_table_it_was_given_whether_a_program_still_runs()
    {
        var table = _h.Processes;
        table.Add(new ProcessIdentity(555, "NINA", 9));
        var asNina = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock, table, () => 555);
        var telescope = new Telescope1(asNina) { Connected = true };
        Unparked(telescope);
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 120 } });
        Session.ApplySettings();
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
        Rate.ShouldBe(1.0);

        table.Exit(555);

        Wait(() => Rate == 0, "the axis to be stopped");
        Alerts(AlertCatalog.WatchdogExited(1)).ShouldHaveSingleItem().Message.ShouldContain("NINA");
    }

    // NINA crashes while PHD2 stays: Windows may release NINA's object before the watchdog's next check.
    [Fact]
    public void A_program_whose_client_is_released_as_it_exits_is_told_of_while_another_keeps_the_mount_tracking()
    {
        var table = _h.Processes;
        table.Add(new ProcessIdentity(555, "NINA", 9));
        table.Add(new ProcessIdentity(556, "PHD2", 9));
        var nina = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock, table, () => 555))
        {
            Connected = true
        };
        var phd = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock, table, () => 556))
        {
            Connected = true
        };
        Unparked(nina);
        nina.Tracking = true;
        _ = phd.Tracking;

        table.Exit(555);
        Session.Release(nina.InstanceId);
        Wait(() => !Session.Clients.Contains(nina.InstanceId), "the client to be dropped");
        // PHD2 calls on, for three seconds and for as long after as both are still to be told of on this computer.
        var until = DateTime.UtcNow.AddSeconds(3);
        var longest = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until || (DateTime.UtcNow < longest
                   && (Alerts(AlertCatalog.WatchdogExited(1)).Count == 0 || Alerts(AlertCatalog.WatchdogExitedTracking(1)).Count == 0)))
        {
            _ = phd.RightAscension;
            Thread.Sleep(200);
        }

        Alerts(AlertCatalog.WatchdogExited(1)).ShouldHaveSingleItem().Message.ShouldContain("NINA");
        var warning = Alerts(AlertCatalog.WatchdogExitedTracking(1)).ShouldHaveSingleItem();
        warning.Count.ShouldBe(1);
        warning.Message.ShouldContain("NINA exited and the mount is still tracking");
        warning.Message.ShouldContain("another program keeps calling");
        Session.Mount.Layer.Tracking.ShouldBeTrue();
        GC.KeepAlive(nina);
    }

    [Fact]
    public void Closing_the_mount_stops_the_lookup_of_programs()
    {
        var telescope = Connect();
        Session.Clients.WatchProcesses.ShouldBeTrue();

        telescope.Connected = false;

        Wait(() => !Session.IsOpen, "the mount to close");
        Session.Clients.WatchProcesses.ShouldBeFalse();
    }

    [Fact]
    public void Watching_programs_follows_the_settings_while_connected()
    {
        var telescope = Connect();
        Session.Clients.WatchProcesses.ShouldBeTrue();

        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, WatchProcesses = false } });
        Session.ApplySettings();
        Session.Clients.WatchProcesses.ShouldBeFalse();

        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = false } });
        Session.ApplySettings();
        (Session.Clients.Enabled, Session.Clients.WatchProcesses).ShouldBe((false, false));
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void The_watchdog_lives_with_the_connection()
    {
        Session.Watchdog.ShouldBeNull();

        var telescope = Connect();
        Session.Watchdog.ShouldNotBeNull();

        telescope.Connected = false;
        Session.Watchdog.ShouldBeNull();
    }

    [Fact]
    public void An_ASCOM_MoveAxis_then_silence_stops_the_axis()
    {
        var telescope = Connect();
        Unparked(telescope);

        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
        Rate.ShouldBe(1.0);

        Wait(() => Rate == 0, "the axis to be stopped");
        // The alert follows the confirmation by two position reads, a second later.
        Wait(() => Alerts(AlertCatalog.WatchdogMoveAxis(1)).Count > 0, "the alert");
        Alerts(AlertCatalog.WatchdogMoveAxis(1)).ShouldHaveSingleItem().Message.ShouldContain($"client {telescope.InstanceId}");
    }

    [Fact]
    public void A_client_that_keeps_calling_keeps_its_move()
    {
        var telescope = Connect();
        Unparked(telescope);
        // It calls for seven seconds, more than twice the time allowed without a call. On a computer that kept it
        // from calling for nearly that time the move was rightly stopped, which shows nothing: it is moved again.
        int Told() => Alerts(AlertCatalog.WatchdogMoveAxis(1)).Sum(a => a.Count);
        var (kept, told) = (false, 0);
        for (var go = 1; go <= 5 && !kept; go++)
        {
            told = Told();
            telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
            var longest = TimeSpan.Zero;
            var whole = System.Diagnostics.Stopwatch.StartNew();
            var since = System.Diagnostics.Stopwatch.StartNew();
            while (whole.Elapsed < TimeSpan.FromSeconds(7))
            {
                _ = telescope.RightAscension;
                if (since.Elapsed > longest) longest = since.Elapsed;
                since.Restart();
                Thread.Sleep(300);
            }

            if (since.Elapsed > longest) longest = since.Elapsed;
            kept = longest < TimeSpan.FromSeconds(2);
            // A move that was stopped is told of a second later: before the next go, so as not to be taken for its own.
            if (!kept && Rate == 0) Wait(() => Told() > told, "the stop to be told of");
        }

        kept.ShouldBeTrue("this computer never let it call often enough");
        Rate.ShouldBe(1.0);
        Told().ShouldBe(told);

        telescope.MoveAxis(TelescopeAxes.axisPrimary, 0);
        Rate.ShouldBe(0);
    }

    [Fact]
    public void Another_client_polling_does_not_keep_it_alive()
    {
        var mover = Connect();
        var poller = Connect();
        Unparked(mover);
        mover.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        var until = DateTime.UtcNow.AddSeconds(15);
        while (Rate != 0 && DateTime.UtcNow < until)
        {
            _ = poller.RightAscension;
            Thread.Sleep(200);
        }

        Rate.ShouldBe(0);
    }

    [Fact]
    public void The_owner_disconnecting_stops_it_while_another_client_stays()
    {
        var mover = Connect();
        var other = Connect();
        Unparked(mover);
        mover.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        mover.Connected = false;

        // Well before the timeout of 3 seconds the stop is confirmed (it takes about a second).
        Wait(() => Rate == 0, "the axis to be stopped", seconds: 2);
        GC.KeepAlive(other);
    }

    [Fact]
    public void A_released_client_leaves_nothing_moving()
    {
        var mover = Connect();
        var other = Connect();
        Unparked(mover);
        mover.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        // What the finalizer of a client that went without disconnecting does.
        Session.Release(mover.InstanceId);

        Wait(() => Rate == 0, "the axis to be stopped", seconds: 2);
        GC.KeepAlive(other);
    }

    private Telescope1 Tracking()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        return telescope;
    }

    [Fact]
    public void A_released_last_client_leaves_a_tracking_mount_open_for_rule_2()
    {
        var telescope = Tracking();

        // What the finalizer of a client that crashed does: a crash is not a disconnect.
        Session.Release(telescope.InstanceId);

        // Said after the decision: only then is "still open" worth asserting.
        Wait(() => _h.Monitor.Entries.Any(e => e.Message.Contains("left open for the watchdog")), "the decision");
        Session.IsOpen.ShouldBeTrue();
        Session.Watchdog.ShouldNotBeNull();
        Session.Mount.Layer.Tracking.ShouldBeTrue();
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_mount_left_open_for_a_lost_client_is_closed_when_it_stops_tracking()
    {
        var telescope = Tracking();
        Session.Release(telescope.InstanceId);
        Wait(() => _h.Monitor.Entries.Any(e => e.Message.Contains("left open for the watchdog")), "the decision");

        // A limit, a fault or the user's own stop: Rule 2 has nothing left to do.
        Session.Command(layer => layer.Tracking = false);

        Wait(() => !Session.IsOpen, "the mount to close");
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void A_mount_left_open_for_a_lost_client_is_closed_when_the_watchdog_is_turned_off()
    {
        var telescope = Tracking();
        Session.Release(telescope.InstanceId);
        Wait(() => _h.Monitor.Entries.Any(e => e.Message.Contains("left open for the watchdog")), "the decision");

        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = false } });
        Session.ApplySettings();

        Wait(() => !Session.IsOpen, "the mount to close");
        GC.KeepAlive(telescope);
    }

    [Fact]
    public async Task The_target_closes_a_mount_nobody_is_connected_to()
    {
        var telescope = Tracking();
        var target = Target();
        Session.Release(telescope.InstanceId);
        Wait(() => !Session.Clients.Contains(telescope.InstanceId), "the client to be dropped");

        await target.CloseIfUnusedAsync();

        Session.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task The_target_leaves_a_mount_open_while_a_client_is_connected()
    {
        var telescope = Tracking();
        var other = Connect();

        await Target().CloseIfUnusedAsync();

        Session.IsOpen.ShouldBeTrue();
        GC.KeepAlive(telescope);
        GC.KeepAlive(other);
    }

    [Fact]
    public async Task A_target_of_a_mount_since_closed_closes_nothing_else()
    {
        var telescope = Tracking();
        var old = Target();
        telescope.Connected = false;
        Wait(() => !Session.IsOpen, "the mount to close");
        var next = Connect();

        await old.CloseIfUnusedAsync();

        Session.IsOpen.ShouldBeTrue();
        GC.KeepAlive(next);
    }

    [Fact]
    public void A_clean_disconnect_of_the_last_client_still_closes_a_tracking_mount()
    {
        var telescope = Tracking();

        telescope.Connected = false;

        Wait(() => !Session.IsOpen, "the mount to close");
    }

    [Fact]
    public void A_released_last_client_closes_a_parked_mount()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        telescope.Park();
        Wait(() => telescope.AtPark, "the mount to park");

        Session.Release(telescope.InstanceId);

        Wait(() => !Session.IsOpen, "the mount to close");
    }

    [Fact]
    public void A_released_last_client_closes_the_mount_when_the_watchdog_is_off()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = false } });
        var telescope = Tracking();

        Session.Release(telescope.InstanceId);

        Wait(() => !Session.IsOpen, "the mount to close");
    }

    [Fact]
    public void A_released_last_client_closes_the_mount_when_nothing_would_act_on_it()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true, GoneMinutes = null } });
        var telescope = Tracking();

        Session.Release(telescope.InstanceId);

        Wait(() => !Session.IsOpen, "the mount to close");
    }

    [Fact]
    public void A_move_by_the_pages_or_a_hand_control_is_not_watched()
    {
        var telescope = Connect();
        Unparked(telescope);

        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0.5));
        Thread.Sleep(7000);

        Rate.ShouldBe(0.5);
        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
    }

    [Fact]
    public void A_slot_with_the_watchdog_off_stops_nothing_and_keeps_no_stamps()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = false, MoveAxisTimeoutSeconds = 3 } });
        var telescope = Connect();
        Unparked(telescope);
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        Thread.Sleep(7000);

        Rate.ShouldBe(1.0);
        Session.Clients.Snapshot().ShouldBeEmpty();
        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
    }

    [Fact]
    public void A_panel_command_is_presence_and_a_read_is_not()
    {
        var telescope = Connect();
        var panel = new MountPanel(Session, _h.Settings, new PulseHistory());
        var watchdog = Session.Watchdog.ShouldNotBeNull();

        _ = panel.Read();
        watchdog.LastUiTouch.ShouldBe(0);
        panel.NoteHandStop(Axis.Axis1);
        watchdog.LastUiTouch.ShouldBe(0);
        panel.SaveSpiral(new SpiralSettings());

        watchdog.LastUiTouch.ShouldBeGreaterThan(0);
        GC.KeepAlive(telescope);
    }

    private WatchdogTarget Target() => new(Session, Session.Mount, name =>
        _h.Settings.GetSlot(1).Park.Positions.FirstOrDefault(p => p.Name == name)?.Position);

    [Fact]
    public async Task The_target_parks_a_tracking_mount_and_says_so()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        var target = Target();
        target.Tracking.ShouldBeTrue();
        target.Parked.ShouldBeFalse();

        (await target.ParkAsync(null)).ShouldBeTrue();

        target.Parked.ShouldBeTrue();
        target.Tracking.ShouldBeFalse();
    }

    // A park ends the same way for both; only a fault leaves one behind, and only that is a failed park.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_park_somebody_stops_is_told_apart_from_one_a_fault_ends(bool fault)
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.SlewToAltAz(90, 10);
        telescope.Tracking = true;
        var parking = Target().ParkAsync(null);
        Wait(() => Session.Mount.Layer.Slewing, "the park to start");

        if (fault) Session.Mount.Layer.ReportFault("Serial fault");
        else telescope.AbortSlew();

        if (fault) (await Should.ThrowAsync<InvalidOperationException>(parking)).Message.ShouldContain("Serial fault");
        else await Should.ThrowAsync<OperationCanceledException>(parking);
        Session.Mount.Layer.AtPark.ShouldBeFalse();
    }

    [Fact]
    public async Task The_target_parks_at_a_named_position()
    {
        _h.Configure(1, s => s with
        {
            Watchdog = new WatchdogSettings { On = true },
            Park = new ParkSettings { Positions = [new ParkPosition("Roof", new AxisPosition(0, 60))] }
        });
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;

        (await Target().ParkAsync("Roof")).ShouldBeTrue();

        Session.Mount.State.Refresh();
        Session.Mount.State.Read().Axis2.Degrees.ShouldBe(60, 1);
    }

    [Fact]
    public async Task A_park_at_another_position_is_saved_as_where_the_mount_stands()
    {
        _h.Configure(1, s => s with
        {
            Watchdog = new WatchdogSettings { On = true },
            Park = new ParkSettings
            {
                Name = "Home",
                Positions = [new ParkPosition("Home", new AxisPosition(0, 90)), new ParkPosition("Roof", new AxisPosition(0, 60))]
            }
        });
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;

        (await Target().ParkAsync("Roof")).ShouldBeTrue();

        // Else the next connection takes the counters to be at Home, 30 degrees from where the tube is.
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Roof");
    }

    [Fact]
    public async Task A_park_already_under_way_keeps_its_position()
    {
        _h.Configure(1, s => s with
        {
            Watchdog = new WatchdogSettings { On = true },
            Park = new ParkSettings
            {
                Name = "Home",
                Positions = [new ParkPosition("Home", new AxisPosition(0, 90)), new ParkPosition("Roof", new AxisPosition(0, 60))]
            }
        });
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        telescope.Park();

        await Target().ParkAsync("Roof");

        Session.Mount.State.Refresh();
        Session.Mount.State.Read().Axis2.Degrees.ShouldBe(90, 1);
        _h.Settings.GetSlot(1).Park.Name.ShouldBe("Home");
    }

    [Fact]
    public void Renaming_the_position_the_watchdog_parks_at_renames_it_there_too()
    {
        _h.Configure(1, s => s with
        {
            Watchdog = new WatchdogSettings { On = true, ParkName = "Roof" },
            Park = new ParkSettings { Positions = [new ParkPosition("Roof", new AxisPosition(0, 60))] }
        });
        var panel = new MountPanel(Session, _h.Settings, new PulseHistory());

        panel.SaveParkPosition("Roof", new ParkPosition("Shed", new AxisPosition(0, 60)));

        _h.Settings.GetSlot(1).Watchdog.ParkName.ShouldBe("Shed");
    }

    [Fact]
    public async Task The_target_refuses_a_position_that_is_not_saved()
    {
        var telescope = Connect();
        Unparked(telescope);

        await Should.ThrowAsync<InvalidOperationException>(() => Target().ParkAsync("Nowhere"));
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void The_target_stops_tracking()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;

        Target().StopTracking();

        Target().Tracking.ShouldBeFalse();
    }

    [Fact]
    public async Task The_target_has_nothing_to_stop_on_an_axis_not_moving_by_command()
    {
        var telescope = Connect();
        Unparked(telescope);
        Session.Command(layer => { _ = layer.Park(); });

        (await Target().StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        // The park was not cut short by it.
        Wait(() => Session.Mount.Layer.AtPark, "the park to finish");
        GC.KeepAlive(telescope);
    }

    [Fact]
    public async Task The_target_of_a_closed_mount_commands_nothing()
    {
        var telescope = Connect();
        Unparked(telescope);
        var old = Target();
        telescope.Connected = false;
        var other = Connect();

        await Should.ThrowAsync<InvalidOperationException>(() => old.ParkAsync(null));
        GC.KeepAlive(other);
    }

    [Fact]
    public async Task The_target_stops_a_moving_axis_and_confirms_it()
    {
        var telescope = Connect();
        Unparked(telescope);
        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 1.0));
        var target = Target();
        target.MoveRate(Axis.Axis1).ShouldBe(1.0);

        (await target.StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        target.MoveRate(Axis.Axis1).ShouldBe(0);
    }

    // What the target says of an auto home, a PEC capture and a drift alignment is in WatchdogHoldSessionTests.

    // A drift alignment that waits for a person is not one in hand: the person may have gone.
    [Theory]
    [InlineData(DriftPhase.Preparing, true)]
    [InlineData(DriftPhase.Slewing, true)]
    [InlineData(DriftPhase.Acquiring, true)]
    [InlineData(DriftPhase.Settling, true)]
    [InlineData(DriftPhase.Measuring, true)]
    [InlineData(DriftPhase.Reporting, true)]
    [InlineData(DriftPhase.Idle, false)]
    [InlineData(DriftPhase.AwaitingConfirm, false)]
    [InlineData(DriftPhase.Adjusting, false)]
    [InlineData(DriftPhase.Paused, false)]
    [InlineData(DriftPhase.Done, false)]
    [InlineData(DriftPhase.Failed, false)]
    public void A_drift_alignment_holds_the_watchdog_off_only_while_it_runs_by_itself(DriftPhase phase, bool holds) =>
        WatchdogTarget.Holds(phase).ShouldBe(holds);

    [Fact]
    public void A_slot_with_no_park_position_saved_has_none_to_offer()
    {
        var telescope = Connect();
        Target().HasParkPosition.ShouldBeFalse();

        _h.Configure(1, s => s with
        {
            Park = new ParkSettings { Positions = [new ParkPosition("Roof", new AxisPosition(0, 60))] }
        });

        Target().HasParkPosition.ShouldBeTrue();
        GC.KeepAlive(telescope);
    }

    // The watchdog's stop is tried again when an axis goes on moving; a slew begun meanwhile is not that move.
    [Fact]
    public async Task A_park_begun_just_after_the_stop_is_not_halted()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        var stopping = Target().StopAxisAsync(Axis.Axis1);
        Wait(() => Rate == 0, "the first stop");
        var parking = Session.Command(layer => layer.ParkAt(new AxisPosition(20, 20)));

        (await stopping).ShouldBeTrue();
        await parking;
        Session.Mount.Layer.AtPark.ShouldBeTrue();
    }

    [Fact]
    public async Task A_move_begun_just_after_the_stop_is_not_halted()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        var stopping = Target().StopAxisAsync(Axis.Axis1);
        Wait(() => Rate == 0, "the first stop");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 0.5);

        (await stopping).ShouldBeTrue();
        Rate.ShouldBe(0.5);
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 0);
    }

    // A move of an axis to an angle (the mount API's AxisGoTo) has no rate: it is a move begun since all the same.
    [Fact]
    public async Task A_move_to_an_angle_begun_just_after_the_stop_is_not_halted()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = true;
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        var stopping = Target().StopAxisAsync(Axis.Axis1);
        Wait(() => Rate == 0, "the first stop");
        Session.Mount.State.Refresh();
        var from = Session.Mount.State.Read().Axis1.Degrees;
        var moving = Session.Command(layer => layer.MoveAxisTo(Axis.Axis1, from + 30));

        (await stopping).ShouldBeTrue();
        moving.IsCanceled.ShouldBeFalse("the watchdog's stop ended a move begun after it");
        await moving.WaitAsync(TimeSpan.FromSeconds(60));
        Session.Mount.State.Refresh();
        Session.Mount.State.Read().Axis1.Degrees.ShouldBe(from + 30, 0.5);
    }

    // What became of the mount of a lost client, and why, is what is looked for afterwards.
    [Fact]
    public void Closing_the_mount_of_a_lost_client_says_why_it_was_not_kept()
    {
        var telescope = Connect();
        Unparked(telescope);
        telescope.Tracking = false;

        Session.Release(telescope.InstanceId);

        Wait(() => !Session.IsOpen, "the mount to close");
        _h.Monitor.Entries.ShouldContain(e => e.Message.Contains("was lost: closing the mount")
                                              && e.Message.Contains("not tracking or moving"));
        GC.KeepAlive(telescope);
    }

    [Fact]
    public async Task The_target_waits_for_a_held_slot_rather_than_failing()
    {
        var telescope = Connect();
        Unparked(telescope);
        Session.Suspend();

        await Should.ThrowAsync<MountSuspendedException>(() => Target().ParkAsync(null));

        await Session.ResumeAsync();
    }
}
