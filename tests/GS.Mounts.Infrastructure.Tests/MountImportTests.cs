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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Import from another mount or from a GS Mounts file (docs/specs/mount-import.md).</summary>
public sealed class MountImportTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly SettingsService _settings;
    private readonly SettingsFiles _files;
    private readonly List<string> _log = [];
    private bool _running;

    public MountImportTests()
    {
        _settings = new SettingsService(_folder.File("data"));
        _files = new SettingsFiles(_settings, ["Simulator", "Other"], _ => false);
        _settings.WatchSessions(_ => _running);
    }

    public void Dispose() => _folder.Dispose();

    private sealed class Log(List<string> lines) : IMonitor
    {
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method) => lines.Add(message);
        public void Pulse(PulseEntry pulse) { }
    }

    private GsServerImport Import => new(
        _settings, new Log(_log), _ => _running, _folder.File("local"), [], readFile: _files.ReadSlot);

    private static JsonObject Type(string type) => new() { ["mountType"] = type };

    // A mount with things worth copying.
    private SlotSettings Source(int slot = 2, string type = "GermanPolar", string driver = "Simulator")
    {
        _settings.UpdateSlot(slot, new SlotSettings
        {
            Slot = slot, DriverId = driver, DisplayName = "Source",
            DriverSettings = new JsonObject { ["mountType"] = type, ["encoders"] = true },
            GuideRates = new GuideRateSettings(0.002, 0.003),
            Limits = new LimitSettings(12, 20, 25),
            SyncLimitDegrees = 40,
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Roof", new AxisPosition(10, 20))], Name = "Roof"
            },
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM7", Baud = 9600 },
            Site = new ObservingSite(51.5, -0.1, 30)
        });
        return _settings.GetSlot(slot);
    }

    private SlotSettings Target(string type = "GermanPolar", string driver = "Simulator")
    {
        _settings.UpdateSlot(1, new SlotSettings
        {
            Slot = 1, DriverId = driver, DisplayName = "Target", DriverSettings = Type(type)
        });
        return _settings.GetSlot(1);
    }

    private IImportPreview PreviewOf(int from = 2, int slot = 1) =>
        Import.PreviewMount(slot, Import.Mounts(slot).Single(m => m.Slot == from));

    private static ImportGroupPreview Group(IImportPreview preview, ImportGroup group) =>
        preview.Groups.Single(g => g.Group == group);

    private static IReadOnlyCollection<ImportGroup> All => Enum.GetValues<ImportGroup>();

    // ---- Which mounts ---------------------------------------------------------------------------------------

    private void SourceParksAtItsLimit() => _settings.UpdateSlot(2, slot => slot with
    {
        LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Roof" }
    });

    [Fact]
    public void Limit_actions_that_park_at_a_position_coming_with_them_are_imported()
    {
        Target();
        Source();
        SourceParksAtItsLimit();
        var preview = PreviewOf();

        preview.Report.Rejected.ShouldBeEmpty();
        preview.Report.Notes.ShouldContain(n => n.Contains("park positions together with the limits"));
        Import.Apply(preview, All);

        _settings.GetSlot(1).LimitActions.MeridianPark.ShouldBe("Roof");
    }

    [Fact]
    public void Such_limit_actions_without_their_park_positions_are_refused_and_nothing_is_saved()
    {
        var before = Target();
        Source();
        SourceParksAtItsLimit();
        var preview = PreviewOf();

        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Limits]))
            .Message.ShouldContain("not a saved park position");

        _settings.GetSlot(1).Limits.ShouldBe(before.Limits);
    }

    [Fact]
    public void Only_the_other_mounts_that_are_set_up_are_offered()
    {
        Target();
        Source(2);
        _settings.UpdateSlot(3, new SlotSettings { Slot = 3 });

        var offered = Import.Mounts(1);

        offered.Select(m => m.Slot).ShouldBe([2]);
        offered.Single().Path.ShouldContain("GS Mount 2");
    }

    [Fact]
    public void No_other_mount_set_up_offers_nothing() { Target(); Import.Mounts(1).ShouldBeEmpty(); }

    // ---- Copying ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_groups_of_another_mount_are_previewed_with_what_would_change()
    {
        Target();
        Source();

        var preview = PreviewOf();

        preview.Groups.Select(g => g.Group).ShouldBe(
            [ImportGroup.Site, ImportGroup.Park, ImportGroup.Guiding, ImportGroup.Connection, ImportGroup.Limits,
                ImportGroup.Driver]);
        Group(preview, ImportGroup.Limits).Changes.ShouldContain(c => c.Field == "Lowest altitude" && c.Imported == "12");
        Group(preview, ImportGroup.Connection).Changes.ShouldContain(c => c.Imported == "COM7");
        Target().Limits.ShouldBeNull(); // nothing is changed by a preview
    }

    [Fact]
    public void The_chosen_groups_are_copied_and_the_rest_left()
    {
        Target();
        Source();

        Import.Apply(PreviewOf(), [ImportGroup.Guiding, ImportGroup.Limits, ImportGroup.Park]);

        var now = _settings.GetSlot(1);
        now.GuideRates.ShouldBe(new GuideRateSettings(0.002, 0.003));
        now.Limits.ShouldBe(new LimitSettings(12, 20, 25));
        now.SyncLimitDegrees.ShouldBe(40);
        now.Park.Positions.Single().Name.ShouldBe("Roof");
        now.Park.Name.ShouldBe("Roof");
        now.Transport.ShouldBeNull();
        now.DisplayName.ShouldBe("Target");
        now.DriverId.ShouldBe("Simulator");
    }

    [Fact]
    public void Everything_may_be_copied_at_once()
    {
        Target();
        Source();

        Import.Apply(PreviewOf(), All.Where(g => g != ImportGroup.Connection).ToList());

        var now = _settings.GetSlot(1);
        now.Site!.Custom!.LatitudeDeg.ShouldBe(51.5);
        now.DriverSettings["encoders"]!.GetValue<bool>().ShouldBeTrue();
        now.DisplayName.ShouldBe("Target");
    }

    [Fact]
    public void A_connection_that_the_other_mount_has_may_be_copied_to_this_one()
    {
        Target();
        Source();

        var blocked = Group(PreviewOf(), ImportGroup.Connection).Blocked;

        blocked.ShouldBeNull();
    }

    [Fact]
    public void A_connection_in_a_file_may_be_taken_when_no_mount_has_it()
    {
        Target();
        Source();
        var file = _files.ExportSlot(2);
        _settings.UpdateSlot(2, _settings.GetSlot(2) with
        {
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM8", Baud = 9600 }
        });

        var preview = Import.PreviewFile(1, "old.json", file);

        Group(preview, ImportGroup.Connection).Blocked.ShouldBeNull();
        Import.Apply(preview, [ImportGroup.Connection]);
        _settings.GetSlot(1).Transport!.FallbackPort.ShouldBe("COM7");
    }

    [Fact]
    public void A_mount_connected_cannot_have_its_connection_changed()
    {
        Target();
        Source();
        var file = _files.ExportSlot(2);
        _settings.UpdateSlot(2, _settings.GetSlot(2) with
        {
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM8", Baud = 9600 }
        });
        _running = true;
        var preview = Import.PreviewFile(1, "old.json", file);

        Group(preview, ImportGroup.Connection).Blocked.ShouldNotBeNull();
        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Connection, ImportGroup.Guiding]));
        _settings.GetSlot(1).GuideRates.ShouldBeNull(); // the whole save was refused
    }

    [Fact]
    public void Positions_and_limits_of_another_kind_of_mount_are_blocked()
    {
        Target("GermanPolar");
        Source(type: "AltAz");

        var preview = PreviewOf();

        Group(preview, ImportGroup.Park).Blocked.ShouldNotBeNull().ShouldContain("AltAz");
        Group(preview, ImportGroup.Limits).Blocked.ShouldNotBeNull();
        Group(preview, ImportGroup.Guiding).Blocked.ShouldBeNull();
        Import.Apply(preview, All);
        _settings.GetSlot(1).Limits.ShouldBeNull();
        _settings.GetSlot(1).GuideRates.ShouldNotBeNull();
    }

    [Fact]
    public void Driver_options_come_only_from_a_mount_with_the_same_driver()
    {
        Target();
        Source(driver: "Other");

        PreviewOf().Groups.ShouldNotContain(g => g.Group == ImportGroup.Driver);
    }

    [Fact]
    public void The_log_says_where_the_settings_came_from_and_what_changed()
    {
        Target();
        Source();

        Import.Apply(PreviewOf(), [ImportGroup.Guiding]);

        _log.ShouldContain(l => l.StartsWith("Imported from GS Mount 2") && l.Contains("Guiding"));
        _log.ShouldContain(l => l.StartsWith("Imported RA guide rate"));
    }

    [Fact]
    public void A_site_is_copied_as_its_values_when_there_are_no_saved_sites_to_link()
    {
        Target();
        Source();

        Import.Apply(PreviewOf(), [ImportGroup.Site]);

        // Without the saved sites there is nothing to name, and the mount keeps the values.
        _settings.GetSlot(1).Site!.Custom!.LongitudeDeg.ShouldBe(-0.1);
    }

    // ---- A file -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_file_exported_from_a_mount_is_previewed_like_one_mount_is_from_another()
    {
        Target();
        Source();
        var file = _files.ExportSlot(2);

        var preview = Import.PreviewFile(1, "gs-mount-2-settings.json", file);

        preview.Source.Path.ShouldBe("gs-mount-2-settings.json");
        preview.Groups.Select(g => g.Group).ShouldBe(PreviewOf().Groups.Select(g => g.Group));
        Import.Apply(preview, [ImportGroup.Limits]);
        _settings.GetSlot(1).Limits.ShouldBe(new LimitSettings(12, 20, 25));
        _settings.GetSlot(1).DisplayName.ShouldBe("Target");
    }

    [Fact]
    public void A_file_of_the_servers_settings_is_refused()
    {
        Target();

        var refused = Should.Throw<SettingsException>(
            () => Import.PreviewFile(1, "server.json", _files.ExportServer()));

        refused.Message.ShouldContain("not a mount file");
    }

    [Fact]
    public void A_file_that_is_not_settings_is_refused()
    {
        Target();

        Should.Throw<SettingsException>(() => Import.PreviewFile(1, "odd.json", "not json"));
    }

    [Fact]
    public void A_file_leaves_the_mount_unchanged_until_applied()
    {
        Target();
        Source();

        Import.PreviewFile(1, "a.json", _files.ExportSlot(2));

        _settings.GetSlot(1).Limits.ShouldBeNull();
    }
}
