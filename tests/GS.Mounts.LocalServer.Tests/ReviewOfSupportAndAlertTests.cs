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
using System.Globalization;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of the alerts, the support work and the park positions limits use.</summary>
public sealed class ReviewOfSupportAndAlertTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-review-" + Guid.NewGuid().ToString("N"));

    public ReviewOfSupportAndAlertTests() => _alerts = new AlertService(_h.Monitor);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        if (File.Exists(_folder)) File.Delete(_folder);
    }

    private MountPanel Panel(SlotManager slots) => new(slots[1], _h.Settings, new PulseHistory());

    private Alert Of(string key) => _alerts.All().Single(a => a.Key == key);

    // ---- Park positions the limits use ------------------------------------------------------------------

    private void ParkAtSafe() => _h.Settings.UpdateSlot(1, s => s with
    {
        Park = s.Park with { Positions = [new ParkPosition("Safe", new AxisPosition(90, 60))] },
        LimitActions = new LimitActionSettings
        {
            Meridian = LimitAction.Park, MeridianPark = "Safe", Horizon = LimitAction.Park, HorizonPark = "Safe"
        }
    });

    [Fact]
    public void Renaming_a_park_position_carries_the_limits_and_the_watchdog_with_it_and_the_open_setup_page()
    {
        ParkAtSafe();
        _h.Settings.UpdateSlot(1, s => s with { Watchdog = new WatchdogSettings { ParkName = "Safe" } });
        var setup = new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers);
        var view = new SlotSetupViewModel(setup, 1);

        Panel(_h.Slots).SaveParkPosition("Safe", new ParkPosition("Safe 2", new AxisPosition(90, 60)));
        view.RefreshParks();

        var actions = _h.Settings.GetSlot(1).LimitActions;
        (actions.MeridianPark, actions.HorizonPark).ShouldBe(("Safe 2", "Safe 2"));
        (view.MeridianPark, view.HorizonPark, view.WatchdogPark).ShouldBe(("Safe 2", "Safe 2", "Safe 2"));
        view.Save().ShouldBeTrue(view.ErrorMessage);
    }

    [Fact]
    public void A_position_a_limit_parks_at_cannot_be_deleted_or_named_wrongly()
    {
        ParkAtSafe();

        Should.Throw<SettingsException>(() => Panel(_h.Slots).DeleteParkPosition("Safe")).Message
            .ShouldBe("The meridian limit parks at Safe: choose another position there first");
        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1,
            s => s with { LimitActions = s.LimitActions with { HorizonPark = "Elsewhere" } }));
    }

    [Fact]
    public void Deleting_a_position_clears_it_from_the_limits_and_the_watchdog_that_no_longer_park_there()
    {
        ParkAtSafe();
        _h.Settings.UpdateSlot(1, s => s with
        {
            LimitActions = s.LimitActions with { Meridian = LimitAction.StopTracking, Horizon = LimitAction.Nothing },
            Watchdog = new WatchdogSettings { GoneAction = GoneAction.StopTracking, ParkName = "Safe" }
        });

        Panel(_h.Slots).DeleteParkPosition("Safe");

        var slot = _h.Settings.GetSlot(1);
        slot.Park.Positions.ShouldBeEmpty();
        (slot.LimitActions.MeridianPark, slot.LimitActions.HorizonPark, slot.Watchdog.ParkName)
            .ShouldBe((null, null, null));
    }

    [Theory]
    [InlineData("horizon", "The horizon limit parks at Safe: choose another position there first")]
    [InlineData("watchdog", "The watchdog parks at Safe: choose another position there first")]
    public void A_refusal_to_delete_a_position_names_what_parks_there(string what, string said)
    {
        ParkAtSafe();
        _h.Settings.UpdateSlot(1, s => s with
        {
            LimitActions = s.LimitActions with
            {
                Meridian = LimitAction.StopTracking,
                Horizon = what == "horizon" ? LimitAction.Park : LimitAction.StopTracking
            },
            Watchdog = what == "watchdog"
                ? new WatchdogSettings { GoneAction = GoneAction.Park, ParkName = "Safe" }
                : s.Watchdog
        });

        Should.Throw<SettingsException>(() => Panel(_h.Slots).DeleteParkPosition("Safe")).Message.ShouldBe(said);

        _h.Settings.GetSlot(1).Park.Positions.ShouldHaveSingleItem();
    }

    // As an earlier version left it in the file.
    [Fact]
    public void The_setup_page_does_not_show_a_deleted_position_a_limit_still_names()
    {
        _h.Settings.UpdateSlot(1, s => s with
        {
            LimitActions = new LimitActionSettings { Meridian = LimitAction.StopTracking, MeridianPark = "Gone" }
        });

        new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1).MeridianPark.ShouldBeEmpty();
    }

    [Fact]
    public void A_file_that_names_a_missing_position_loads_with_a_warning_for_it()
    {
        var data = Directory.CreateDirectory(_folder).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), """
            { "schemaVersion": 2, "slots": [ { "slot": 1, "driverId": "Simulator",
              "limitActions": { "meridian": "park", "meridianPark": "Gone" } } ] }
            """);

        using var loaded = ServerData.Open(
            new DataLocation(data, null, null, null), [new SimulatorDriverFactory()]);
        loaded.RaiseLoadWarnings(_alerts);

        loaded.Settings.GetSlot(1).LimitActions.Meridian.ShouldNotBe(LimitAction.Park);
        _alerts.All().ShouldNotBeEmpty();
        _alerts.All().ShouldAllBe(a => a.Severity == AlertSeverity.Warning && a.Category == "Settings");
        _alerts.All().ShouldContain(a => a.Message.Contains("limitActions"));
    }

    [Fact]
    public void A_damaged_settings_file_is_an_error_and_is_not_also_a_load_warning()
    {
        var data = Directory.CreateDirectory(_folder).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), "damaged");
        using var loaded = ServerData.Open(
            new DataLocation(data, null, null, null), [new SimulatorDriverFactory()]);
        using var watcher = new AlertWatcher(_h.Slots, loaded.Settings, loaded.Sites, _alerts);

        loaded.RaiseLoadWarnings(_alerts);
        watcher.Look();

        Of("settings.file").Severity.ShouldBe(AlertSeverity.Error);
        _alerts.All().ShouldNotContain(a => a.Message == loaded.Settings.Warning && a.Key != "settings.file");
    }

    // The backup says that a mount is parked and has a site that cannot be used: more is said after each warning.
    [Fact]
    public void What_to_do_about_a_damaged_newer_backup_is_said_once_for_each_file_wherever_it_is_shown()
    {
        var data = Directory.CreateDirectory(_folder).FullName;
        foreach (var name in new[] { "settings", "sites" })
            File.WriteAllText(Path.Combine(data, name + ".json.bak"), "{ \"schemaVersion\": 99, torn");
        File.WriteAllText(Path.Combine(data, "settings.v2.bak"),
            """{ "schemaVersion": 3, "slots": [ { "slot": 1, "driverId": "Simulator", "park": { "atPark": true } } ] }""");
        File.WriteAllText(Path.Combine(data, "sites.v1.bak"),
            """{ "schemaVersion": 1, "nextId": 2, "sites": [ { "id": 1, "name": "bad", "latitudeDeg": 999 } ] }""");
        using var loaded = ServerData.Open(
            new DataLocation(data, null, null, null), [new SimulatorDriverFactory()]);
        using var watcher = new AlertWatcher(_h.Slots, loaded.Settings, loaded.Sites, _alerts);

        loaded.RaiseLoadWarnings(_alerts);
        watcher.Look();

        loaded.Settings.Warning.ShouldNotBeNull().ShouldContain("No longer taken to be parked");
        loaded.Sites.Warning.ShouldNotBeNull().ShouldContain("1 site in sites.json cannot be used");
        var shown = new SlotDirectory(_h.Slots, loaded.Settings, sites: loaded.Sites).Warning.ShouldNotBeNull();
        foreach (var name in new[] { "settings", "sites" })
        {
            var toDo = $"To save changes again, move {name}.json.bak to another folder";
            shown.Split(toDo).Length.ShouldBe(2);
            _alerts.All().Where(a => a.Message.Contains(toDo)).ShouldHaveSingleItem().Key.ShouldBe(name + ".file");
        }

        _alerts.All().Count(a => a.Message.Contains("No longer taken to be parked")).ShouldBe(1);
    }

    // ---- What resolves a mount's alerts -----------------------------------------------------------------

    private SlotManager Connected()
    {
        var slots = new SlotManager(_h.Services with { Alerts = _alerts });
        slots[1].Connect(MountPanel.Client);
        return slots;
    }

    [Fact]
    public void A_safety_alert_outlasts_disconnecting_and_clears_when_the_mount_tracks_again()
    {
        using var slots = Connected();
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        var key = AlertWatcher.FaultKey(1, "Limit");
        _alerts.Raise(key, AlertSeverity.Critical, 1, "Mount", "stopped");

        watcher.Look(); // at rest with no fault, but neither tracking nor parked
        Of(key).Resolved.ShouldBeFalse();
        slots[1].Disconnect(MountPanel.Client);
        watcher.Look();
        Of(key).Resolved.ShouldBeFalse();
        slots[1].Connect(MountPanel.Client);
        watcher.Look();
        Of(key).Resolved.ShouldBeFalse();
        Panel(slots).SetTracking(true);
        watcher.Look();

        Of(key).Resolved.ShouldBeTrue();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_park_s_alert_stays_while_the_mount_is_on_its_way()
    {
        using var slots = Connected();
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        var key = AlertWatcher.FaultKey(1, "Park");
        _alerts.Raise(key, AlertSeverity.Critical, 1, "Safety", "parking");
        _h.Settings.UpdateSlot(1, s => s with
        {
            Park = s.Park with { Name = "Far", Positions = [new ParkPosition("Far", new AxisPosition(90, 40))] }
        });
        slots[1].ApplySettings();

        Panel(slots).Park();
        watcher.Look();
        Of(key).Resolved.ShouldBeFalse();
        SessionHarness.Until(() => slots[1].Mount.Layer.AtPark && !slots[1].Mount.Layer.Slewing, "the park", 60);
        watcher.Look();

        Of(key).Resolved.ShouldBeTrue();
    }

    [Fact]
    public void A_failed_slew_s_alert_clears_when_the_mount_is_disconnected()
    {
        using var slots = new SlotManager(_h.Services with { Alerts = _alerts });
        using var watcher = new AlertWatcher(slots, _h.Settings, _h.Sites, _alerts);
        _alerts.Raise("slot1.slew", AlertSeverity.Error, 1, "Mount", "missed");

        watcher.Look();

        Of("slot1.slew").Resolved.ShouldBeTrue();
    }

    // ---- Being told -------------------------------------------------------------------------------------

    [Fact]
    public void The_tray_tells_of_what_went_wrong_before_it_started()
    {
        _alerts.Raise("server.ui", AlertSeverity.Error, null, "Server", "no web interface");

        new TrayNotices(_alerts, () => true, fromStart: true).New().ShouldHaveSingleItem().Key.ShouldBe("server.ui");
    }

    [Fact]
    public void An_alert_that_grows_worse_shows_again_and_a_critical_one_stays()
    {
        var time = new ManualTime();
        _alerts.Raise("old", AlertSeverity.Warning, 1, "Snap", "was here");
        var toasts = new ToastsViewModel(_alerts, time);
        _alerts.Raise("snap", AlertSeverity.Warning, 1, "Snap", "dither failed");
        toasts.Refresh();
        toasts.Shown.ShouldBeEmpty(); // warnings are off

        _alerts.Raise("snap", AlertSeverity.Error, 1, "Snap", "port failed");
        toasts.Refresh();
        toasts.Shown.ShouldHaveSingleItem().Until.ShouldNotBeNull();
        _alerts.Raise("snap", AlertSeverity.Critical, 1, "Snap", "port stuck on");
        _alerts.Raise("old", AlertSeverity.Critical, 1, "Snap", "now serious");
        toasts.Refresh();
        time.Now += TimeSpan.FromHours(1);
        toasts.Refresh();

        toasts.Shown.Select(t => t.Alert.Key).Order().ShouldBe(["old", "snap"]);
        toasts.Shown.ShouldAllBe(t => t.Until == null);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // ---- Starting without a log folder ------------------------------------------------------------------

    [Fact]
    public void A_log_folder_that_cannot_be_used_leaves_the_monitor_running_without_files()
    {
        // A file where the folder would be.
        File.WriteAllText(_folder, "in the way");

        using var monitor = new MountMonitor(_folder, _h.Clock, new MonitorSettings());
        monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 0, "still heard");

        monitor.Unusable!.ShouldContain("cannot be used");
        File.ReadAllText(_folder).ShouldBe("in the way");
    }

    [Fact]
    public void A_usable_folder_has_no_complaint_and_no_probe_left_behind()
    {
        using var monitor = new MountMonitor(_folder, _h.Clock, new MonitorSettings());

        monitor.Unusable.ShouldBeNull();
        Directory.GetFiles(_folder, ".write-*").ShouldBeEmpty();
    }

    // ---- Words ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("de-DE", "Stoppen")]
    [InlineData("fr-FR", "Arrêter")]
    [InlineData("it-IT", "Ferma")]
    [InlineData("zh-CN", "停止")]
    public void Stop_is_translated(string language, string word) =>
        new System.Resources.ResourceManager(typeof(Strings))
            .GetString("Stop", CultureInfo.GetCultureInfo(language)).ShouldBe(word);
}
