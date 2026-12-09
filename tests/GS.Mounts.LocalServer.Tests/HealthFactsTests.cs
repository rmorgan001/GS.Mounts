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
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Health;
using System.ServiceProcess;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What health needs to know of a session, the settings, pulses and the clock.</summary>
public sealed class HealthFactsTests : IDisposable
{
    private sealed class Clock : IClockSync
    {
        public bool? SourceKnown { get; set; }
    }

    private readonly SessionHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-facts-" + Guid.NewGuid().ToString("N"));

    public HealthFactsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_connected_mount_says_since_when_and_a_disconnected_one_does_not()
    {
        var session = _h.Session();
        session.ConnectedSinceUtc.ShouldBeNull();

        session.Connect(1);
        session.ConnectedSinceUtc.ShouldNotBeNull().ShouldBe(DateTime.UtcNow, TimeSpan.FromSeconds(30));
        session.LostToFault.ShouldBeFalse();

        session.Disconnect(1);
        session.ConnectedSinceUtc.ShouldBeNull();
        session.LostToFault.ShouldBeFalse();
    }

    [Fact]
    public void A_connection_that_fails_is_a_fault_until_one_succeeds()
    {
        var factory = new Unplugged(_h) { Gone = true };
        using var session = new MountSession(1, _h.Services with { Drivers = [factory] });

        Should.Throw<Exception>(() => session.Connect(1));
        session.LostToFault.ShouldBeTrue();

        factory.Gone = false;
        session.Connect(1);
        session.LostToFault.ShouldBeFalse();
    }

    [Fact]
    public void The_owners_disconnect_ends_the_fault_and_a_clients_does_not()
    {
        var factory = new Unplugged(_h) { Gone = true };
        using var session = new MountSession(1, _h.Services with { Drivers = [factory] });
        Should.Throw<Exception>(() => session.Connect(1));

        session.Disconnect(1);
        session.LostToFault.ShouldBeTrue();
        session.Disconnect(MountPanel.Client);

        session.LostToFault.ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_link_given_up_is_a_fault()
    {
        var factory = new Unplugged(_h);
        using var session = new MountSession(1, _h.Services with { Drivers = [factory] });
        session.Connect(1);

        factory.Gone = true;
        var faults = _h.Simulator.Faults(1);
        faults.DropSeconds = 3;
        faults.DropPercent = 100;

        SessionHarness.Until(() => !session.IsOpen, "the slot to disconnect", 30);
        session.LostToFault.ShouldBeTrue();
    }

    [Fact]
    public void A_slot_whose_value_was_reset_on_loading_is_known_until_it_is_saved()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """
            { "schemaVersion": 3, "slots": [ { "slot": 1, "voiceVolume": 500 }, { "slot": 2 } ] }
            """);
        var settings = new SettingsService(_folder);

        settings.ResetSlots.ShouldBe([1]);
        settings.UpdateSlot(2, s => s with { DisplayName = "two" });
        settings.ResetSlots.ShouldBe([1]);
        settings.UpdateSlot(1, s => s with { DisplayName = "one" });

        settings.ResetSlots.ShouldBeEmpty();
    }

    [Fact]
    public void Pulses_since_a_time_are_told_and_the_chart_still_has_the_last_hundred()
    {
        var pulses = new PulseHistory();
        var start = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 400; i++)
            pulses.Add(new PulseEntry(1, 0, start.AddSeconds(i), i, i, 0.002, false));

        pulses.Of(1).Count.ShouldBe(100);
        pulses.Of(1)[0].RequestedMilliseconds.ShouldBe(300);
        pulses.Since(1, start.AddSeconds(100)).Count.ShouldBe(300);
        pulses.Since(2, start).ShouldBeEmpty();
    }

    // Windows leaves the time service stopped between synchronisations on most home computers.
    [Theory]
    [InlineData(ServiceStartMode.Manual, "NTP", true)]
    [InlineData(ServiceStartMode.Automatic, "NT5DS", true)]
    [InlineData(ServiceStartMode.Manual, null, true)]
    [InlineData(ServiceStartMode.Disabled, "NTP", false)]
    [InlineData(ServiceStartMode.Manual, "NoSync", false)]
    public void The_clock_has_a_source_unless_synchronising_is_switched_off(
        ServiceStartMode start, string? type, bool known) =>
        WindowsClockSync.HasSource(start, type).ShouldBe(known);

    [Fact]
    public void A_clock_with_no_source_is_an_alert_until_it_has_one()
    {
        var clock = new Clock();
        using var alerts = new AlertService(_h.Monitor);
        using var watcher = new AlertWatcher(_h.Slots, _h.Settings, _h.Sites, alerts, clock);

        watcher.Look();
        alerts.All().ShouldBeEmpty();
        clock.SourceKnown = false;
        watcher.Look();

        var raised = alerts.All().ShouldHaveSingleItem();
        (raised.Key, raised.Slot, raised.Resolved).ShouldBe((AlertCatalog.ServerClock, null, false));
        clock.SourceKnown = true;
        watcher.Look();
        alerts.All().Single().Resolved.ShouldBeTrue();
    }
}
