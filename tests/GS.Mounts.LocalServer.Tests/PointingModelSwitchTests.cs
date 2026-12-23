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
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The server's pointing model switch (docs/specs/pointing-model.md, section 12.4): off by default, and a service per connected mount when on.</summary>
public sealed class PointingModelSwitchTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public PointingModelSwitchTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private void Switch(bool on) => _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = on });

    // Held for the test: a telescope that is collected disconnects its mount.
    private readonly List<ITelescopeV4> _held = [];

    private ITelescopeV4 Connected()
    {
        var telescope = new Telescope1(_context);
        telescope.Connected = true;
        _held.Add(telescope);
        return telescope;
    }

    private static readonly string[] Five = ["gs.linkstatistics", "gs.pulsetimings", "gs.health", "gs.process", "gs.metrics.reset"];

    [Fact]
    public void The_switch_is_off_by_default()
    {
        new ServerSettings().PointingModel.ShouldBeFalse();
        _h.Settings.Server.PointingModel.ShouldBeFalse();
    }

    [Fact]
    public void With_the_switch_off_the_actions_are_exactly_the_five_and_the_pointing_action_is_not_implemented()
    {
        var telescope = Connected();

        telescope.SupportedActions.Cast<string>().ShouldBe(Five);
        Should.Throw<ActionNotImplementedException>(() => telescope.Action("gs.pointingmodel", ""));
        PerformanceFigures.ActionNamesFor(false).ShouldBe(PerformanceFigures.ActionNames);
    }

    [Fact]
    public void With_the_switch_on_the_pointing_action_is_listed_last_and_answers()
    {
        Switch(true);
        var telescope = Connected();

        telescope.SupportedActions.Cast<string>().ShouldBe([.. Five, "gs.pointingmodel"]);
        var json = JsonDocument.Parse(telescope.Action("GS.PointingModel", "")).RootElement;
        json.GetProperty("correctionEligible").GetBoolean().ShouldBeFalse();
        json.GetProperty("integrity").GetString().ShouldBe("valid");
        json.GetProperty("included").GetInt32().ShouldBe(0);
        json.GetProperty("status").GetString().ShouldBe("collecting");
    }

    [Fact]
    public async Task A_counter_write_the_pointing_layer_never_saw_is_caught_by_the_rate_test_and_the_frame_goes_uncertain()
    {
        Switch(true);
        var telescope = Connected();
        var model = _h.Slots[1].Mount.PointingModel!;
        await model.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        model.Result!.Integrity.ShouldBe(FrameIntegrity.Valid);

        // The controller loses power: its counters read zero where the axes are, and nothing came through the layer.
        _h.Simulator.Controller(1).SlipClutch(1, 0); // makes sure the controller is advanced to now
        _h.Simulator.Controller(1).LosePower();
        var until = DateTime.UtcNow.AddSeconds(15);
        while (model.Result!.Integrity == FrameIntegrity.Valid && DateTime.UtcNow < until) await Task.Delay(100);

        model.Result!.Integrity.ShouldBe(FrameIntegrity.Uncertain);
        GC.KeepAlive(telescope);
    }

    [Fact]
    public async Task Delete_all_points_moves_the_files_aside_and_the_running_model_starts_again_from_nothing()
    {
        Switch(true);
        var telescope = Connected();
        var before = _h.Slots[1].Mount.PointingModel!;
        await before.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        var mountFolder = Path.Combine(Folder, "PointingModels", "Mount1");
        File.Exists(Path.Combine(mountFolder, "frame.json")).ShouldBeTrue();
        var oldFrame = before.Result!.FrameId;
        var directory = new SlotDirectory(_h.Slots, _h.Settings);

        directory.DeletePointingModels().ShouldBe(1);

        var kept = Directory.GetDirectories(Path.Combine(Folder, "PointingModels", "deleted")).ShouldHaveSingleItem();
        File.Exists(Path.Combine(kept, "Mount1", "frame.json")).ShouldBeTrue();
        var after = _h.Slots[1].Mount.PointingModel;
        after.ShouldNotBeNull();
        after.ShouldNotBeSameAs(before);
        await after.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        after.Result!.FrameId.ShouldNotBe(oldFrame);
        File.Exists(Path.Combine(mountFolder, "frame.json")).ShouldBeTrue("the new model saves its own frame");
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void The_overview_row_carries_the_pointing_model_only_while_there_is_one()
    {
        var directory = new SlotDirectory(_h.Slots, _h.Settings);
        var telescope = Connected();
        directory.Overview()[0].Pointing.ShouldBeNull();
        telescope.Connected = false;

        Switch(true);
        var again = Connected();

        directory.Overview()[0].Pointing.ShouldNotBeNull().Enabled.ShouldBeTrue();
        directory.Overview()[1].Pointing.ShouldBeNull("a slot with no mount connected has no model");
        GC.KeepAlive(again);
    }

    [Fact]
    public void Delete_all_points_with_nothing_saved_moves_nothing()
    {
        var directory = new SlotDirectory(_h.Slots, _h.Settings);

        directory.DeletePointingModels().ShouldBe(0);
    }

    [Fact]
    public void Switching_off_again_takes_the_action_away_at_once()
    {
        Switch(true);
        var telescope = Connected();
        Switch(false);

        telescope.SupportedActions.Count.ShouldBe(5);
        Should.Throw<ActionNotImplementedException>(() => telescope.Action("gs.pointingmodel", ""));
    }

    [Fact]
    public void A_mount_connected_with_the_switch_off_has_no_model_and_no_files()
    {
        Connected();

        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
        Directory.Exists(Path.Combine(Folder, "PointingModels")).ShouldBeFalse();
    }

    [Fact]
    public async Task The_models_are_managed_from_the_panel_and_the_chosen_one_is_kept_in_the_mounts_settings()
    {
        Switch(true);
        var telescope = Connected();
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        var service = _h.Slots[1].Mount.PointingModel!;
        async Task<PointingModelState> State()
        {
            await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
            return panel.ReadPointingModel();
        }

        var first = await State();
        panel.PointingNewModel("Esprit 100", "Esprit");
        var made = await State();
        panel.PointingChangeModel(made.ModelId, "Esprit on EQ6", "Esprit", "with flattener", permanentPier: true);
        panel.PointingCopyModel(made.ModelId, "Spare");
        var changed = await State();

        first.ModelName.ShouldBe("Model 1a");
        changed.ModelName.ShouldBe("Esprit on EQ6");
        changed.Models.Select(m => m.Name).ShouldBe(["Model 1a", "Esprit on EQ6", "Spare"], ignoreOrder: true);
        changed.Models.Single(m => m.Id == changed.ModelId).Note.ShouldBe("with flattener");
        changed.Models.Single(m => m.Name == "Spare").PermanentPier.ShouldBeTrue();
        _h.Settings.GetSlot(1).Polar.PointingModel.ActiveModel.ShouldBe(changed.ModelId);

        // Saving the card's other settings from a copy taken earlier keeps the model chosen since.
        var view = new PolarTabViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);
        view.OpenPointing();
        panel.PointingSelectModel(first.ModelId);
        await State();
        view.SavePointing().ShouldBeTrue();
        _h.Settings.GetSlot(1).Polar.PointingModel.ActiveModel.ShouldBe(first.ModelId);

        panel.PointingSelectModel(changed.ModelId);
        await State();
        telescope.Connected = false;
        telescope.Connected = true;
        service = _h.Slots[1].Mount.PointingModel!;
        (await State()).ModelName.ShouldBe("Esprit on EQ6");

        panel.PointingDeleteModel(changed.ModelId);
        var deleted = await State();
        panel.PointingUndoDelete(changed.ModelId);
        var back = await State();

        deleted.ModelId.ShouldNotBe(changed.ModelId);
        deleted.DeletedModels.ShouldHaveSingleItem().Name.ShouldBe("Esprit on EQ6");
        back.Models.Count.ShouldBe(3);
        back.DeletedModels.ShouldBeEmpty();
    }

    // A model file holding one series: twelve syncs spread over both pier sides.
    private static string ModelFile(Guid id, Guid series)
    {
        var records = Enumerable.Range(0, 12).Select(i =>
        {
            var flipped = i % 2 == 1;
            var declination = (-20 + i * 7) * Math.PI / 180;
            var at = new EquatorialCoordinates(12, 0);
            return new MeasurementRecord
            {
                Id = Guid.NewGuid(), Utc = new DateTimeOffset(2026, 12, 1, 20, i, 0, TimeSpan.Zero), FrameId = series,
                Client = at, Topocentric = at, HourAngle = (-4 + i * 0.75) * Math.PI / 12 + (flipped ? Math.PI : 0),
                Declination = flipped ? Math.PI - declination : declination, Flipped = flipped, PierSide = flipped ? 1 : 0,
                UncertaintyArcsec = 10, Inclusion = Inclusion.Included, PredictionArcsec = [10, 10],
            };
        }).ToList();
        return JsonSerializer.Serialize(new { SchemaVersion = 1, Id = id, Name = "Imported", Telescope = "", Note = "", Measurements = records });
    }

    [Fact]
    public async Task A_series_is_copied_forward_and_the_copy_given_up_from_the_panel()
    {
        Switch(true);
        var telescope = Connected();
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        var service = _h.Slots[1].Mount.PointingModel!;
        async Task<PointingModelState> State()
        {
            await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
            return panel.ReadPointingModel();
        }

        await State();
        var (model, series) = (Guid.NewGuid(), Guid.NewGuid());
        panel.PointingImportModel(ModelFile(model, series));
        panel.PointingSelectModel(model);
        var before = await State();
        panel.PointingCopyForward(series);
        var copying = await State();
        panel.PointingCancelCopyForward();
        var cancelled = await State();

        before.Frames.Single(f => f.Id == series).CanCopy.ShouldBeTrue();
        copying.Copying.ShouldNotBeNull().ShouldSatisfyAllConditions(c => c.Syncs.ShouldBe(12), c => c.Have.ShouldBe(0), c => c.Needed.ShouldBe(3));
        copying.SeriesReason.ShouldBe("copyForward");
        cancelled.Copying.ShouldBeNull();
        GC.KeepAlive(telescope);
    }

    private string Folder => (string)typeof(SessionHarness).GetField("_folder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(_h)!;

    [Fact]
    public void A_mount_connected_with_the_switch_on_gets_a_model_in_its_own_folder()
    {
        Switch(true);
        Connected();

        var service = _h.Slots[1].Mount.PointingModel;
        service.ShouldNotBeNull();
        service.Result.ShouldNotBeNull();
        File.Exists(Path.Combine(Folder, "PointingModels", "Mount1", "frame.json")).ShouldBeTrue();
    }

    [Fact]
    public void Switching_on_while_connected_starts_a_model_with_a_new_frame_and_switching_off_stops_it_and_retires_the_frame()
    {
        Connected();
        Switch(true);

        var service = _h.Slots[1].Mount.PointingModel;
        service.ShouldNotBeNull();
        var frame = Path.Combine(Folder, "PointingModels", "Mount1", "frame.json");

        Switch(false);

        _h.Slots[1].Mount.PointingModel.ShouldBeNull();
        File.ReadAllText(frame).ShouldContain("\"Integrity\":\"Invalid\"");
    }

    [Fact]
    public async Task A_sync_to_coordinates_makes_a_measurement_while_the_switch_is_on()
    {
        Switch(true);
        var telescope = Connected();
        telescope.Tracking = true;
        // Away from the pole, where the mount starts and a sync is not fitted whatever it says.
        telescope.SlewToCoordinates((telescope.SiderealTime + 22) % 24, 40);
        var (ra, dec) = (telescope.RightAscension, telescope.Declination);

        // A little way from where the mount points: a sync is refused beyond 30 degrees.
        telescope.SyncToCoordinates(ra + 0.001, Math.Clamp(dec - 0.02, -89.9, 89.9));

        var service = _h.Slots[1].Mount.PointingModel!;
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        (await service.Measurements()).Count.ShouldBe(1);
        // The mount woke with its counters at zero; the raw frame took its zero from the home position then written.
        service.Result!.Included.ShouldBe(1);
    }

    [Fact]
    public async Task Saving_the_cards_back_reaches_the_running_model_at_once()
    {
        Switch(true);
        var telescope = Connected();
        telescope.Tracking = true;
        var service = _h.Slots[1].Mount.PointingModel!;

        _h.Settings.UpdateSlot(1, s => s with { Polar = s.Polar with { PointingModel = new GS.Mounts.Abstractions.Settings.PointingModelSettings { RecordMeasurements = false } } });
        telescope.SyncToCoordinates(telescope.RightAscension + 0.001, Math.Clamp(telescope.Declination - 0.02, -89.9, 89.9));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        (await service.Measurements()).Count.ShouldBe(0, "recording is off for this mount");

        _h.Settings.UpdateSlot(1, s => s with { Polar = s.Polar with { PointingModel = new GS.Mounts.Abstractions.Settings.PointingModelSettings() } });
        telescope.SyncToCoordinates(telescope.RightAscension + 0.001, Math.Clamp(telescope.Declination - 0.02, -89.9, 89.9));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(10));
        (await service.Measurements()).Count.ShouldBe(1);
    }

    [Fact]
    public void Connecting_a_simulated_mount_again_starts_a_new_setup_as_after_a_power_cut()
    {
        Switch(true);
        var telescope = Connected();
        var first = _h.Slots[1].Mount.PointingModel!.Result!.FrameId;

        telescope.Connected = false;
        var again = Connected();

        // A simulated controller starts afresh each time, its counters at zero.
        _h.Slots[1].Mount.PointingModel!.Result!.FrameId.ShouldNotBe(first);
        again.Connected.ShouldBeTrue();
    }

    [Fact]
    public void The_settings_view_saves_the_switch()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.PointingModel.ShouldBeFalse();

        view.PointingModel = true;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.PointingModel.ShouldBeTrue();
    }

    [Fact]
    public async Task The_server_settings_page_has_the_switch_unticked()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port), settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));

        Regex.IsMatch(page, "<input type=\"checkbox\" name=\"PointingModel\"(?![^>]*checked)").ShouldBeTrue();
    }

    private sealed class Profile : IAscomProfile
    {
        public string? Description(string progId) => null;

        public void Register(string progId, string description)
        {
        }

        public void Unregister(string progId)
        {
        }
    }
}
