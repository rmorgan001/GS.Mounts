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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A mount's colour, from the mount to the health service through the watcher of alerts and what health reads of a
/// slot: nothing between them is stood in for (docs/specs/mount-health.md).
/// </summary>
public sealed class HealthEndToEndTests : IDisposable
{
    private const int SkyWatcherSlot = 6;

    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly AlertService _alerts;
    private readonly SlotManager _slots;
    private readonly AlertWatcher _watcher;

    // How busy this computer is must not colour the mount: these tests are of the notices and the colour they give,
    // so the checks of how quick the link is are given room that only a link that had stopped would use up. On a
    // loaded computer a mount with nothing wrong with it was amber for slow polls, and never green.
    private static readonly HealthSettings Unhurried = new()
    {
        FreshnessAmberIntervals = 100_000, FreshnessRedSeconds = 1_000_000,
        PollRateAmberPercent = 0.002, PollRateRedPercent = 0.001,
        RoundTripAmberFactor = 100_000, RoundTripRedFactor = 1_000_000,
        LinkErrorsAmber = 100_000, LinkErrorsRed = 1_000_000
    };

    public HealthEndToEndTests()
    {
        _alerts = new AlertService(_h.Monitor);
        _slots = new SlotManager(_h.Services with
        {
            Alerts = _alerts, Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)]
        });
        _h.Settings.UpdateSlot(1, s => s with { Health = Unhurried });
        _h.Settings.Save(SessionHarness.Simulated(SkyWatcherSlot) with { DriverId = "SkyWatcher", Health = Unhurried });
        _watcher = new AlertWatcher(_slots, _h.Settings, _h.Sites, _alerts);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _slots.Dispose();
        _alerts.Dispose();
        _h.Dispose();
    }

    // The watcher looks, then health is found afresh, as each does once a second in the server.
    private MountHealth Health(int slot)
    {
        _watcher.Look();
        return ((MountHealthService)_slots[slot].Health).Evaluate();
    }

    private static HealthCheckResult Check(MountHealth health, string name) => health.Checks.Single(c => c.Name == name);

    private Alert? Of(string key) => _alerts.All().SingleOrDefault(a => a.Key == key);

    private Alert? Looked(string key)
    {
        _watcher.Look();
        return Of(key);
    }

    // A colour is held for a while after what it was for is over, so the wait is for what is shown.
    private void UntilShown(int slot, OverallHealth colour, string what) =>
        SessionHarness.Until(() => Health(slot).Overall == colour, what, 60);

    [Fact]
    [Trait("Category", "Slow")]
    public void An_axis_moving_while_the_mount_says_it_is_still_turns_health_amber()
    {
        _slots[SkyWatcherSlot].Connect(MountPanel.Client);
        UntilShown(SkyWatcherSlot, OverallHealth.Green, "a connected mount to be green");

        // The declination axis creeps, a quarter of a degree a second, with nothing asked of it.
        using var stop = new CancellationTokenSource();
        var creeping = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _mount.Axis2.Position += 125;
                Thread.Sleep(20);
            }
        });
        creeping.Start();
        try
        {
            SessionHarness.Until(() => Looked(AlertCatalog.Motion(SkyWatcherSlot)) is { Resolved: false },
                "the notice of the motion", 30);

            var health = Health(SkyWatcherSlot);
            health.Overall.ShouldBe(OverallHealth.Amber);
            Check(health, HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
            Check(health, HealthCheckNames.Alerts).Explanation.ShouldContain("declination axis is moving");

            // A condition is not ended by being read. The check is asked, for the colour is held a while anyway.
            _alerts.AcknowledgeAll();
            Check(Health(SkyWatcherSlot), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
        }
        finally
        {
            stop.Cancel();
            creeping.Join();
        }
    }

    [Fact]
    public void A_serial_fault_that_leaves_the_mount_stopped_keeps_health_amber_after_the_link_is_back()
    {
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        UntilShown(1, OverallHealth.Green, "a tracking mount to be green");

        // As the connection reports it once the port has been reopened.
        session.Mount.Layer.ReportFault(
            "Serial fault: the connection failed. Stopping the mount and reopening the connection", FaultKind.Link);

        var health = Health(1);
        session.Mount.Link.State.ShouldBe(LinkState.Connected);
        session.Mount.Layer.Tracking.ShouldBeFalse();
        Of(AlertWatcher.FaultKey(1, nameof(FaultKind.Link))).ShouldNotBeNull().Resolved.ShouldBeFalse();
        Check(health, HealthCheckNames.Link).Status.ShouldBe(HealthStatus.Ok);
        Check(health, HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
        health.Overall.ShouldBe(OverallHealth.Amber);

        // Mark all read: the mount is still stopped, and so still amber.
        _alerts.AcknowledgeAll();
        health = Health(1);
        Check(health, HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
        health.Overall.ShouldBe(OverallHealth.Amber);
    }

    // The fault's own words are said as the recovery begins, so its end has to be said too, each time, read or not.
    [Fact]
    public void A_serial_fault_the_server_recovers_from_says_so_each_time()
    {
        var key = AlertCatalog.LinkRecovered(1);
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        // Every request is lost until the line is given up as faulty; the mount answers again from that moment.
        var faults = _h.Simulator.Faults(1);
        ((MountLink)session.Mount.Link).StateChanged += (_, now) =>
        {
            if (now == LinkState.SerialFault) faults.DropPercent = 0;
        };
        faults.DropSeconds = 0.01;

        for (var time = 1; time <= 2; time++)
        {
            faults.DropPercent = 100;
            SessionHarness.Until(() => _alerts.All().Any(a => a.Key == key && a.Unread), $"the word of recovery {time}");
            session.Mount.Link.State.ShouldBe(LinkState.Connected);
            _alerts.All().First(a => a.Key == key && a.Unread).Message
                .ShouldContain("is open again, and the mount was stopped");
            _alerts.AcknowledgeAll();
        }
    }

    // A nudge from the hand control clears the mount's own fault, but the mount it leaves is still not tracking.
    [Fact]
    public void A_nudge_does_not_end_a_serial_fault_that_left_the_mount_stopped()
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Link));
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        session.Mount.Layer.ReportFault(
            "Serial fault: the connection failed. Stopping the mount and reopening the connection", FaultKind.Link);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();

        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0.01));
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));

        session.Mount.Layer.Fault.ShouldBeNull();
        session.Mount.Link.State.ShouldBe(LinkState.Connected);
        session.Mount.Layer.Tracking.ShouldBeFalse();
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();
        Check(Health(1), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);

        // Tracking again is what the fault took away.
        session.Command(layer => layer.Tracking = true);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeTrue();
        Check(Health(1), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Ok);
    }

    [Fact]
    public void A_serial_fault_ends_once_the_mount_is_parked()
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Link));
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        session.Mount.Layer.ReportFault(
            "Serial fault: the connection failed. Stopping the mount and reopening the connection", FaultKind.Link);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();

        session.Command(layer => layer.Park());
        SessionHarness.Until(() => session.Mount.Layer.AtPark, "the mount to be parked", 60);

        SessionHarness.Until(() => Looked(key) is { Resolved: true }, "the fault to end once parked");
    }

    private const string SerialFault = "Serial fault: the connection failed. Stopping the mount and reopening the connection";

    // A nudge from the hand control, which clears the mount's own fault; over once the axis is at rest again.
    private static void Nudge(MountSession session)
    {
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0.01));
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
        SessionHarness.Until(() => !session.Mount.Layer.Slewing, "the nudge to be over");
        session.Mount.Layer.Fault.ShouldBeNull();
    }

    // Red while it lasts, and not a moment longer for being unread. A nudge does not end it.
    [Fact]
    public void A_limit_that_stopped_the_mount_colours_until_it_tracks_again_though_unread()
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Limit));
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        session.Mount.Layer.ReportFault("The west hour angle limit was passed; the mount was stopped", FaultKind.Limit);
        Nudge(session);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();
        Check(Health(1), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Error);

        session.Command(layer => layer.Tracking = true);

        Looked(key).ShouldNotBeNull().Unread.ShouldBeTrue();
        Check(Health(1), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Ok);
    }

    // Connecting stops both axes and waits until they are at rest: the last connection may have closed before that.
    [Fact]
    public void A_stop_that_was_not_confirmed_is_over_once_the_mount_is_connected_again()
    {
        var key = AlertCatalog.StopUnconfirmed(1);
        _alerts.Raise(key, AlertSeverity.Critical, 1, "Safety", "It may still be moving");

        _slots[1].Connect(MountPanel.Client);

        Of(key).ShouldNotBeNull().Resolved.ShouldBeTrue();
    }

    // A mount left not tracking was not stopped by the fault: with the fault cleared it is as it was.
    [Fact]
    public void A_serial_fault_on_a_mount_that_was_not_tracking_ends_once_its_fault_is_cleared()
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Link));
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        (session.Mount.Layer.Tracking, session.Mount.Layer.AtPark).ShouldBe((false, false));
        session.Mount.Layer.ReportFault(SerialFault, FaultKind.Link);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();

        Nudge(session);
        _alerts.AcknowledgeAll();

        session.Mount.Link.State.ShouldBe(LinkState.Connected);
        (session.Mount.Layer.Tracking, session.Mount.Layer.AtPark).ShouldBe((false, false));
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeTrue();
        Check(Health(1), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Ok);
    }

    // A poor cable: the second fault finds the mount already stopped by the first, which is what took tracking away.
    [Fact]
    public void A_second_serial_fault_after_a_nudge_does_not_end_the_one_that_stopped_the_mount()
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Link));
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        session.Mount.Layer.ReportFault(SerialFault, FaultKind.Link);
        Nudge(session);
        session.Mount.Layer.ReportFault(SerialFault, FaultKind.Link);

        Nudge(session);

        session.Mount.Link.State.ShouldBe(LinkState.Connected);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();
        session.Command(layer => layer.Tracking = true);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeTrue();
    }

    // What an earlier fault took away has been put back: a later one on the mount, by then left not tracking, took
    // nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_serial_fault_long_after_one_that_stopped_the_mount_is_judged_by_itself(bool parked)
    {
        var key = AlertWatcher.FaultKey(1, nameof(FaultKind.Link));
        // Unparked, the mount is left not tracking: it is the park that puts back what the fault took.
        _h.Settings.UpdateSlot(1, s => s with { Park = s.Park with { TrackAfterUnpark = false } });
        var session = _slots[1];
        session.Connect(MountPanel.Client);
        session.Command(layer => layer.Tracking = true);
        session.Mount.Layer.ReportFault(SerialFault, FaultKind.Link);
        Nudge(session);
        Looked(key).ShouldNotBeNull().Resolved.ShouldBeFalse();
        if (parked)
        {
            session.Command(layer => layer.Park());
            SessionHarness.Until(() => session.Mount.Layer.AtPark, "the mount to be parked", 60);
            SessionHarness.Until(() => Looked(key) is { Resolved: true }, "the fault to end once parked");
            session.Command(layer => layer.Unpark());
        }
        else
        {
            session.Command(layer => layer.Tracking = true);
            Looked(key).ShouldNotBeNull().Resolved.ShouldBeTrue();
        }
        session.Command(layer => layer.Tracking = false);
        (session.Mount.Layer.Tracking, session.Mount.Layer.AtPark).ShouldBe((false, false));

        // The fault that comes now has a notice of its own.
        session.Mount.Layer.ReportFault(SerialFault, FaultKind.Link);
        Alert Second()
        {
            _watcher.Look();
            return _alerts.All().Where(a => a.Key == key).MaxBy(a => a.Id)!;
        }
        Second().Resolved.ShouldBeFalse();
        Nudge(session);

        Second().Resolved.ShouldBeTrue();
    }

    // The controller's flag is seen once and the supply then reads well: the notice stays, the colour does not.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_low_supply_turns_health_amber_and_green_again_once_the_supply_reads_well()
    {
        var key = AlertCatalog.Voltage(SkyWatcherSlot);
        _mount.Axis1.Voltage = 1250;
        _mount.Axis1.LowVoltage = true;
        _slots[SkyWatcherSlot].Connect(MountPanel.Client);

        SessionHarness.Until(() => Looked(key) is { Resolved: false }, "the notice of the supply", 30);
        var health = Health(SkyWatcherSlot);
        health.Overall.ShouldBe(OverallHealth.Amber);
        Check(health, HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
        Check(health, HealthCheckNames.Alerts).Explanation.ShouldContain("low supply voltage");

        // Reading it does not end it: the supply has not been seen to be good.
        _alerts.AcknowledgeAll();
        Check(Health(SkyWatcherSlot), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);

        _mount.Axis1.LowVoltage = false;

        // The supply is asked every ten seconds.
        SessionHarness.Until(() => Looked(key) is { Resolved: true }, "the supply to be found good", 40);
        Check(Health(SkyWatcherSlot), HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Ok);
        // The notice is kept: it says what happened.
        Of(key).ShouldNotBeNull().Message.ShouldContain("low supply voltage");
        UntilShown(SkyWatcherSlot, OverallHealth.Green, "green once the supply is good");
    }

    // A supply that is still low is not ended by the controller's flag going out.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_supply_that_still_reads_low_stays_amber()
    {
        var key = AlertCatalog.Voltage(SkyWatcherSlot);
        _mount.Axis1.Voltage = 1050;
        _mount.Axis1.LowVoltage = true;
        _slots[SkyWatcherSlot].Connect(MountPanel.Client);
        SessionHarness.Until(() => Looked(key) is { Resolved: false }, "the notice of the supply", 30);

        _mount.Axis1.LowVoltage = false;
        var supply = _slots[SkyWatcherSlot].Mount.Supply;
        SessionHarness.Until(() => !ReferenceEquals(_slots[SkyWatcherSlot].Mount.Supply, supply), "the supply to be asked again", 40);
        supply = _slots[SkyWatcherSlot].Mount.Supply;
        SessionHarness.Until(() => !ReferenceEquals(_slots[SkyWatcherSlot].Mount.Supply, supply), "the supply to be asked again", 40);

        var health = Health(SkyWatcherSlot);
        Of(key).ShouldNotBeNull().Resolved.ShouldBeFalse();
        Check(health, HealthCheckNames.Alerts).Status.ShouldBe(HealthStatus.Warning);
        health.Overall.ShouldBe(OverallHealth.Amber);
    }

    [Fact]
    public void A_limit_reached_with_nothing_to_be_done_there_is_red_and_says_tracking_is_not_stopped_there()
    {
        // The simulator starts at the pole, 30 degrees up at this site: under a horizon limit of 45.
        _h.Configure(1, s => s with
        {
            Site = new ObservingSite(30, 0, 0), Limits = new LimitSettings(45, 20, 20),
            LimitActions = new LimitActionSettings { Horizon = LimitAction.Nothing }
        });
        _slots[1].Connect(MountPanel.Client);
        SessionHarness.Until(() => Check(Health(1), HealthCheckNames.Limits).Value is not null, "the limit to be measured");

        var health = Health(1);
        var limits = Check(health, HealthCheckNames.Limits);
        limits.Status.ShouldBe(HealthStatus.Error);
        limits.Explanation.ShouldBe("limit reached, tracking is not stopped there");
        health.Overall.ShouldBe(OverallHealth.Red);
        health.Reason.ShouldContain("tracking is not stopped there");
    }

    // The same limit with something done there does not say so.
    [Fact]
    public void A_limit_reached_that_stops_tracking_does_not_say_it_is_not_stopped()
    {
        _h.Configure(1, s => s with { Site = new ObservingSite(30, 0, 0), Limits = new LimitSettings(45, 20, 20) });
        _slots[1].Connect(MountPanel.Client);
        SessionHarness.Until(() => Check(Health(1), HealthCheckNames.Limits).Value is not null, "the limit to be measured");

        var limits = Check(Health(1), HealthCheckNames.Limits);
        limits.Status.ShouldBe(HealthStatus.Error);
        limits.Explanation.ShouldBe("limit reached");
    }
}
