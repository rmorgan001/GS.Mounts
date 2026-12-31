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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Import from another mount or from a GS Mounts file (docs/specs/mount-import.md).</summary>
public sealed class MountImportTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly SettingsService _settings;
    private SettingsFiles _files;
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

    private SiteManager? _sites;

    private GsServerImport Import => new(
        _settings, new Log(_log), _ => _running, _folder.File("local"), [], [new Schema("Mirrored", true), new Schema("Simulator")],
        _sites, readFile: _files.ReadSlotOnto);

    private sealed class Schema(string id, bool mirrored = false) : IDriverSettingsSchema, IDriverSettingsDescriptor
    {
        public string DriverId => id;
        public IDriverSettingsDescriptor Settings => this;
        public IReadOnlyList<DriverSettingField> Fields => [];
        public bool NorthernDeclinationMirrored => mirrored;
        public void Validate(SlotSettings slot) { }
    }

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

    // ---- Positions on another mount -----------------------------------------------------------------------------

    private void Change(int slot, Func<SlotSettings, SlotSettings> change) => _settings.UpdateSlot(slot, change);

    private void Stands(int slot, double latitude) =>
        Change(slot, s => s with { Site = new ObservingSite(latitude, 0, 0) });

    private AxisPosition Position(string name, int slot = 1) =>
        _settings.GetSlot(slot).Park.Positions.Single(p => p.Name == name).Position;

    [Theory]
    [InlineData("Simulator", -33, "Simulator", 51, 170, 20)]
    [InlineData("Simulator", 51, "Simulator", -33, 170, 20)]
    [InlineData("Simulator", -33, "Simulator", -20, 10, 20)]
    [InlineData("Simulator", 51, "Simulator", 40, 10, 20)]
    [InlineData("Mirrored", 51, "Simulator", 51, 10, 160)]
    [InlineData("Simulator", 51, "Mirrored", 51, 10, 160)]
    [InlineData("Mirrored", 51, "Mirrored", 51, 10, 20)]
    public void Park_positions_are_turned_for_how_this_mount_counts_and_where_it_is(
        string fromDriver, double fromLatitude, string toDriver, double toLatitude, double x, double y)
    {
        Target(driver: toDriver);
        Source(driver: fromDriver);
        Stands(2, fromLatitude);
        Stands(1, toLatitude);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        Position("Roof").ShouldBe(new AxisPosition(x, y));
    }

    [Fact]
    public void Turned_park_positions_are_said_to_be()
    {
        Target(driver: "Mirrored");
        Source();
        Stands(1, 51);

        PreviewOf().Report.Notes.ShouldContain(n => n.Contains("turned"));
    }

    // The same angles as the source's would be right at the site, but the mount's own are still as made for the north.
    [Fact]
    public void Park_positions_saved_for_a_turn_the_mount_still_owes_are_said_to_be_turned()
    {
        Target();
        Source();
        Stands(2, -33);
        TargetWithItsOwn(51.5);
        Stands(1, -33);

        var preview = PreviewOf();

        Group(preview, ImportGroup.Park).Changes
            .ShouldContain(c => c.Field == "Park position Roof" && c.Imported == "170, 20");
        preview.Report.Notes.ShouldContain(n => n.Contains("turned"));
    }

    [Fact]
    public void Importing_park_positions_keeps_the_mounts_other_ones()
    {
        Target();
        Source();
        Change(1, s => s with { Park = new ParkSettings
        {
            Positions = [new ParkPosition("Shed", new AxisPosition(1, 2))], Name = "Shed", South = true
        } });

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        // Its own are as they were noted, made for the south, and the imported one is saved to go with them.
        _settings.GetSlot(1).Park.South.ShouldBe(true);
        _settings.GetSlot(1).Park.Positions.Select(p => p.Name).ShouldBe(["Shed", "Roof"]);
        Position("Shed").ShouldBe(new AxisPosition(1, 2));
        Position("Roof").ShouldBe(new AxisPosition(170, 20));
        _settings.GetSlot(1).Park.Name.ShouldBe("Roof");
        // Given a site in the north, where the source's is, the connection turns them together.
        Connected(51.5).Park.Positions.Select(p => p.Position).ShouldBe([new(179, 2), new(10, 20)]);
    }

    // The slot as its next connection would leave it at a latitude.
    private SlotSettings Connected(double latitude) => HemisphereTurn.Follow(_settings.GetSlot(1), latitude, false);

    private void TargetWithItsOwn(double latitude) => Change(1, s => s with
    {
        Site = new ObservingSite(latitude, 0, 0),
        HomePosition = new AxisPosition(30, 40),
        Park = new ParkSettings
        {
            Positions = [new ParkPosition("Own", new AxisPosition(10, 20))], Name = "Own", South = latitude < 0
        }
    });

    // The mount may be connected, and keeps its hemisphere until it next connects: nothing is turned under it.
    [Fact]
    public void A_site_and_park_positions_imported_together_across_the_equator_leave_the_turn_to_the_connection()
    {
        Target();
        Source();
        Stands(2, -33);
        TargetWithItsOwn(51.5);

        Import.Apply(PreviewOf(), [ImportGroup.Site, ImportGroup.Park]);

        var slot = _settings.GetSlot(1);
        slot.Site!.Custom!.LatitudeDeg.ShouldBe(-33);
        slot.Park.South.ShouldBe(false);
        // The imported position is saved as the mount's own are noted, so that one turn serves them all.
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(10, 20)), ("Roof", new AxisPosition(170, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(30, 40));
        slot = Connected(-33);
        slot.Park.South.ShouldBe(true);
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(170, 20)), ("Roof", new AxisPosition(10, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(150, 40));
    }

    // The wizard makes the turns in its draft itself, and saves it only with the mount disconnected.
    [Fact]
    public void Filling_the_wizards_draft_across_the_equator_still_turns_the_mounts_own_positions()
    {
        Target();
        Source();
        Stands(2, -33);
        TargetWithItsOwn(51.5);

        var (filled, _, _) = Import.Fill(_settings.GetSlot(1), Import.Mounts(1).Single());

        filled.Site!.Custom!.LatitudeDeg.ShouldBe(-33);
        filled.Park.South.ShouldBe(true);
        filled.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(170, 20)), ("Roof", new AxisPosition(10, 20))]);
        filled.HomePosition.ShouldBe(new AxisPosition(150, 40));
    }

    [Fact]
    public void Park_positions_imported_before_the_site_follow_it_across_the_equator()
    {
        Target();
        Source();
        Stands(2, -33);
        TargetWithItsOwn(51.5);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);
        Position("Roof").ShouldBe(new AxisPosition(170, 20));
        Import.Apply(PreviewOf(), [ImportGroup.Site]);

        var slot = Connected(-33);
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(170, 20)), ("Roof", new AxisPosition(10, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(150, 40));
    }

    [Fact]
    public void A_site_changed_after_an_import_of_park_positions_is_followed()
    {
        Target();
        Source();
        Stands(1, 51.5);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);
        Stands(1, -33);

        Connected(-33).Park.Positions.Single().Position.ShouldBe(new AxisPosition(170, 20));
    }

    [Fact]
    public void Park_positions_are_imported_with_a_turn_the_mount_already_owed()
    {
        Target();
        Source();
        TargetWithItsOwn(51.5);
        // Moved south since its positions were made, and not connected since.
        Stands(1, -33);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        // The turn is still owed, and the imported position waits for it with the mount's own.
        var slot = _settings.GetSlot(1);
        slot.Park.South.ShouldBe(false);
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(10, 20)), ("Roof", new AxisPosition(10, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(30, 40));
        slot = Connected(-33);
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(170, 20)), ("Roof", new AxisPosition(170, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(150, 40));
    }

    [Fact]
    public void A_source_that_still_owes_a_turn_is_read_as_it_would_park_once_turned()
    {
        Target();
        Source();
        // The source's positions were made in the north; it has moved south and not connected since.
        Change(2, s => s with { Site = new ObservingSite(-33, 0, 0), Park = s.Park with { South = false } });
        Stands(1, -33);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        Position("Roof").ShouldBe(new AxisPosition(170, 20));
    }

    // A fork's home is level toward the equator, so it depends on the latitude and not only on its side.
    private static AxisPosition Home(double latitude) => Core.Pointing.DefaultPositions.Home(
        new Core.Pointing.AxisGeometry(new Core.Pointing.GeometryOptions(AlignmentMode.Polar, latitude)));

    [Fact]
    public void A_forks_own_park_position_at_home_still_goes_home_at_the_connection_after_an_import()
    {
        Target("Polar");
        Source(type: "Polar");
        Stands(2, -60);
        Change(1, s => s with
        {
            Site = new ObservingSite(10, 0, 0),
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Home", Home(10))], Name = "Home", South = false, Latitude = 10
            }
        });
        // Moved south since its positions were made, and not connected since.
        Stands(1, -60);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        Position("Home").ShouldBe(Home(10));
        _settings.GetSlot(1).Park.Latitude.ShouldBe(10);
        var slot = Connected(-60);
        slot.Park.Positions.Single(p => p.Name == "Home").Position.ShouldBe(Home(-60));
        slot.Park.Latitude.ShouldBe(-60);
    }

    // A parked fork with no park position chosen stands at the usual one of the latitude noted, which is all that
    // says where: the next connection takes the mount to be there.
    [Fact]
    public void Park_positions_imported_onto_a_parked_fork_leave_the_latitude_it_was_parked_at()
    {
        Target("Polar");
        Source(type: "Polar");
        Change(2, s => s with { Park = s.Park with { Name = null } });
        Change(1, s => s with
        {
            Site = new ObservingSite(10, 0, 0),
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Home", Home(10))], South = false, Latitude = 10, AtPark = true
            }
        });
        // Its site has moved since it was parked, and it has not connected since.
        Stands(1, 60);

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        var slot = _settings.GetSlot(1);
        (slot.Park.AtPark, slot.Park.Latitude).ShouldBe((true, 10));
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Home", Home(10)), ("Roof", new AxisPosition(10, 20))]);
        HemisphereTurn.MadeAt(slot).ShouldBe(10);
    }

    // A parked mount has not moved: its own positions are the angles it stands at until it is unparked.
    [Fact]
    public void Park_positions_imported_onto_a_parked_mount_that_owes_a_turn_leave_its_own_as_they_were()
    {
        Target();
        Source();
        Change(2, s => s with { Park = s.Park with { Name = null } });
        TargetWithItsOwn(51.5);
        Stands(1, -33);
        Change(1, s => s with { Park = s.Park with { AtPark = true } });

        Import.Apply(PreviewOf(), [ImportGroup.Park]);

        var slot = _settings.GetSlot(1);
        (slot.Park.AtPark, slot.Park.South, slot.Park.Name).ShouldBe((true, false, "Own"));
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Own", new AxisPosition(10, 20)), ("Roof", new AxisPosition(10, 20))]);
        slot.HomePosition.ShouldBe(new AxisPosition(30, 40));
        // Unparked, or connected with the mount switched on afresh, the turn takes them all.
        Connected(-33).Park.Positions.Select(p => p.Position).ShouldBe([new(170, 20), new(170, 20)]);
    }

    [Fact]
    public void A_parked_mount_is_unparked_before_an_import_chooses_another_park_position()
    {
        Target();
        Source();
        TargetWithItsOwn(51.5);
        Stands(1, -33);
        Change(1, s => s with { Park = s.Park with { AtPark = true } });

        Should.Throw<SettingsException>(() => Import.Apply(PreviewOf(), [ImportGroup.Park]))
            .Message.ShouldContain("Unpark");

        _settings.GetSlot(1).Park.Positions.Select(p => p.Name).ShouldBe(["Own"]);
        _settings.GetSlot(1).Park.Name.ShouldBe("Own");
    }

    // ---- A position called Default ------------------------------------------------------------------------------

    // The second mount's file as a version from before the name was reserved wrote it: "Default" at (10, 20), chosen.
    private string OldFile(string? atTheLimit = null, double latitude = 51.5)
    {
        Source();
        Stands(2, latitude);
        var file = JsonNode.Parse(_files.ExportSlot(2))!;
        file["slot"]!["park"]!["positions"]![0]!["name"] = "Default";
        file["slot"]!["park"]!["name"] = "Default";
        if (atTheLimit is not null)
            file["slot"]!["limitActions"] = new JsonObject { ["meridian"] = "park", ["meridianPark"] = atTheLimit };
        return file.ToJsonString();
    }

    private void Own(string name, AxisPosition at) => Change(1, s => s with
    {
        Park = new ParkSettings { Positions = [new ParkPosition(name, at)], Name = name }
    });

    [Fact]
    public void A_files_Default_takes_a_number_free_on_the_mount_and_its_limit_follows()
    {
        Target();
        Own("Default1", new AxisPosition(1, 2));

        var preview = Import.PreviewFile(1, "old.json", OldFile("Default"));
        Group(preview, ImportGroup.Park).Changes.ShouldContain(c => c.Field == "Park position Default2");
        Import.Apply(preview, [ImportGroup.Park, ImportGroup.Limits]);

        var slot = _settings.GetSlot(1);
        slot.Park.Positions.ShouldBe([new("Default1", new(1, 2)), new("Default2", new(10, 20))]);
        slot.Park.Name.ShouldBe("Default2");
        (slot.LimitActions.Meridian, slot.LimitActions.MeridianPark).ShouldBe((LimitAction.Park, "Default2"));
    }

    [Theory]
    [InlineData(ImportGroup.Park)]
    [InlineData(ImportGroup.Limits)]
    public void A_file_is_refused_when_a_park_position_was_saved_since_its_preview(ImportGroup group)
    {
        Target();
        var preview = Import.PreviewFile(1, "old.json", OldFile("Default"));
        Own("Default1", new AxisPosition(1, 2));
        var before = _settings.GetSlot(1);

        Should.Throw<SettingsException>(() => Import.Apply(preview, [group])).Message
            .ShouldBe("The park positions of GS Mount 1 have changed since these settings were read: read them again");

        var slot = _settings.GetSlot(1);
        slot.Park.Positions.ShouldBe([new("Default1", new(1, 2))]);
        (slot.Park.Name, slot.LimitActions).ShouldBe(("Default1", before.LimitActions));
    }

    // The mount's driver counts its declination axis the other way, so the position is saved at other angles than the
    // file's: those are what it is known by the second time. So it is with a turn that the mount owes.
    [Theory]
    [InlineData("Mirrored", 51.5, 51.5, 10, 160)]
    [InlineData("Simulator", 51.5, -33, 170, 20)]
    public void The_same_file_twice_adds_nothing_though_its_positions_are_turned(
        string driver, double made, double stands, double x, double y)
    {
        Target(driver: driver);
        TargetWithItsOwn(made);
        Stands(1, stands);
        var file = OldFile(latitude: stands);

        for (var time = 0; time < 2; time++)
        {
            Import.Apply(Import.PreviewFile(1, "old.json", file), [ImportGroup.Site, ImportGroup.Park]);

            _settings.GetSlot(1).Park.Positions.ShouldBe([new("Own", new(10, 20)), new("Default1", new(x, y))]);
            _settings.GetSlot(1).Park.Name.ShouldBe("Default1");
        }
    }

    [Fact]
    public void A_source_with_Default_chosen_leaves_the_mounts_choice()
    {
        Target();
        Source();
        Change(2, s => s with { Park = s.Park with { Name = null } });
        Own("Wall", new AxisPosition(1, 2));

        var preview = PreviewOf();
        Import.Apply(preview, [ImportGroup.Park]);

        _settings.GetSlot(1).Park.Positions.Select(p => p.Name).ShouldBe(["Wall", "Roof"]);
        _settings.GetSlot(1).Park.Name.ShouldBe("Wall");
    }

    [Fact]
    public void The_preview_calls_the_built_in_position_Default()
    {
        Target();
        Source();

        Group(PreviewOf(), ImportGroup.Park).Changes.Single(c => c.Field == "Park position")
            .ShouldBe(new ImportChange("Park position", "Default", "Roof"));
    }

    // In a file that holds a saved Default, another spelling of it names none of its positions, as "Garage" does.
    [Theory]
    [InlineData("Garage")]
    [InlineData("default")]
    public void A_file_whose_limit_names_none_of_its_positions_is_refused(string named)
    {
        Target();
        var file = OldFile(named);

        Should.Throw<SettingsException>(() => Import.PreviewFile(1, "old.json", file)).Message
            .ShouldBe("The file cannot be used: "
                      + $"The meridian limit parks at {named}, which is not a saved park position");
    }

    // With none saved it is the built-in one, which is there on every mount.
    [Fact]
    public void A_limit_that_parks_at_the_built_in_Default_is_copied_without_the_positions()
    {
        Target();
        Source();
        Change(2, s => s with
        {
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Default" }
        });

        Import.Apply(PreviewOf(), [ImportGroup.Limits]);

        _settings.GetSlot(1).LimitActions.MeridianPark.ShouldBe("Default");
    }

    [Fact]
    public void Two_park_positions_of_one_name_are_not_imported()
    {
        Target();
        Source();
        Change(2, s => s with { Park = s.Park with
        {
            Positions = [.. s.Park.Positions, new ParkPosition("Roof", new AxisPosition(1, 2))]
        } });

        var preview = PreviewOf();

        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Park);
        preview.Report.Rejected.ShouldContain(r => r.Contains("same name"));
    }

    // ---- What is shown ----------------------------------------------------------------------------------------

    [Fact]
    public void Limits_copied_from_another_mount_bring_its_GoTo_side_with_them()
    {
        Target();
        Source();
        var theirs = new LimitSettings(12, 20, 25)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
        };
        Change(1, s => s with { Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.Shortest } });
        Change(2, s => s with
        {
            Limits = theirs, LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });

        Import.Apply(PreviewOf(), [ImportGroup.Limits]);

        _settings.GetSlot(1).Limits.ShouldBe(theirs);
        _settings.GetSlot(1).LimitActions.TrackingLimitMarginMinutes.ShouldBe(20);
    }

    [Fact]
    public void The_GoTo_side_its_small_move_and_the_margin_are_shown_and_logged()
    {
        Target();
        Source();
        Change(1, s => s with { Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.Shortest } });
        Change(2, s => s with
        {
            Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3 },
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });
        var preview = PreviewOf();
        var shown = Group(preview, ImportGroup.Limits).Changes;

        shown.ShouldContain(new ImportChange(
            "GoTo side near the meridian", "Shortest move", "Normal side, keep for small moves"));
        shown.ShouldContain(new ImportChange("Keep the side for moves under", "5", "3"));
        shown.ShouldContain(new ImportChange("Keep clear of the meridian limit by", "10", "20"));

        Import.Apply(preview, All);
        _log.ShouldContain(
            "Imported GoTo side near the meridian: Shortest move -> Normal side, keep for small moves");
        _log.ShouldContain("Imported Keep the side for moves under: 5 -> 3");
        _log.ShouldContain("Imported Keep clear of the meridian limit by: 10 -> 20");
    }

    // Such a file says nothing of the three, and its limits bring the defaults: a choice put back is seen beforehand.
    [Fact]
    public void A_file_from_before_the_GoTo_side_shows_the_choice_going_back_to_the_default()
    {
        Target();
        Source();
        var file = JsonNode.Parse(_files.ExportSlot(2))!;
        void Drop(string part, params string[] names)
        {
            foreach (var name in names) file["slot"]![part]!.AsObject().Remove(name).ShouldBeTrue(name);
        }
        Drop("limits", "gotoSideNearMeridian", "keepSideMaxMoveDegrees");
        Drop("limitActions", "trackingLimitMarginMinutes");
        Change(1, s => s with
        {
            Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.Normal, KeepSideMaxMoveDegrees = 3 },
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });

        var preview = Import.PreviewFile(1, "old.json", file.ToJsonString());

        var shown = Group(preview, ImportGroup.Limits).Changes;
        shown.ShouldContain(new ImportChange("GoTo side near the meridian", "Normal side", "Keep current side"));
        shown.ShouldContain(new ImportChange("Keep the side for moves under", "3", "5"));
        shown.ShouldContain(new ImportChange("Keep clear of the meridian limit by", "20", "10"));
        Import.Apply(preview, [ImportGroup.Limits]);
        _settings.GetSlot(1).Limits!.GotoSideNearMeridian.ShouldBe(GotoSide.KeepCurrent);
    }

    [Fact]
    public void Everything_the_limits_change_is_shown_and_logged()
    {
        Target();
        Source();
        Change(2, s => s with { LimitActions = new LimitActionSettings
        {
            Meridian = LimitAction.Park, MeridianPark = "Roof", Horizon = LimitAction.Park, HorizonPark = "Roof",
            TrackingLimitDegrees = 5, HorizonLimitsSlews = false
        } });
        var preview = PreviewOf();
        var shown = Group(preview, ImportGroup.Limits).Changes.Select(c => (c.Field, c.Imported)).ToList();

        shown.ShouldContain(("At the meridian limit", "Park at Roof"));
        shown.ShouldContain(("At the horizon limit", "Park at Roof"));
        shown.ShouldContain(("Tracking past the limit", "5"));
        shown.ShouldContain(("Horizon limit refuses slews", "Off"));

        Import.Apply(preview, All);
        _log.ShouldContain("Imported Tracking past the limit: 0 -> 5");
    }

    [Fact]
    public void What_the_other_mount_leaves_unset_is_said()
    {
        Target();
        Source();
        Change(1, s => s with { GuideRates = new GuideRateSettings(0.001, 0.001), Limits = new LimitSettings(0, 5, 5) });
        Change(2, s => s with { GuideRates = null, Limits = null });

        PreviewOf().Report.Notes.ShouldContain(n => n.Contains("keeps its own") && n.Contains("guide rates")
                                                    && n.Contains("limits"));
    }

    [Fact]
    public void A_port_another_mount_has_is_said()
    {
        Target();
        Source();

        PreviewOf().Report.Notes.ShouldContain(n => n.Contains("COM7") && n.Contains("GS Mount 2"));
    }

    private string Edited(string file, Action<JsonObject> change)
    {
        var root = (JsonObject)JsonNode.Parse(file)!;
        change((JsonObject)root["slot"]!);
        return root.ToJsonString();
    }

    [Fact]
    public void What_a_file_does_not_hold_is_not_offered()
    {
        Target();
        Source();
        var file = Edited(_files.ExportSlot(2), slot =>
        {
            foreach (var name in new[]
                     {
                         "limits", "syncLimitDegrees", "noSyncPastMeridian", "positionJumpAllowanceDegrees",
                         "axisTravel", "limitActions", "moveRates"
                     })
                slot.Remove(name);
        });

        var preview = Import.PreviewFile(1, "short.json", file);

        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Limits);
        Group(preview, ImportGroup.Guiding).Changes.ShouldNotContain(c => c.Field == "Move rates");
    }

    [Fact]
    public void A_mount_type_written_with_other_capitals_is_still_the_kind_of_mount()
    {
        Target();
        Source();
        var file = Edited(_files.ExportSlot(2), slot =>
            slot["driverSettings"] = new JsonObject { ["MountType"] = "AltAz", ["encoders"] = true });

        var preview = Import.PreviewFile(1, "odd.json", file);

        Group(preview, ImportGroup.Park).Blocked.ShouldNotBeNull();
        Import.Apply(preview, All);
        _settings.GetSlot(1).DriverSettings["mountType"]!.ToString().ShouldBe("GermanPolar");
    }

    [Fact]
    public void Driver_options_from_a_newer_driver_are_not_offered()
    {
        Target();
        Source();
        var file = Edited(_files.ExportSlot(2), slot => slot["driverSettings"]!["version"] = 9);

        var preview = Import.PreviewFile(1, "newer.json", file);

        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Driver);
        preview.Report.Notes.ShouldContain(n => n.Contains("newer"));
    }

    [Fact]
    public void A_file_naming_a_saved_site_offers_that_site()
    {
        _sites = new SiteManager(_folder.File("data"), _settings);
        var site = _sites.Create(new SiteInput("Field", 45, 7, 300, 10));
        _files = new SettingsFiles(_settings, ["Simulator"], _ => false, _sites);
        Target();
        Source();
        Change(2, s => s with { Site = SlotSite.LinkedTo(site.Id) });

        var preview = Import.PreviewFile(1, "linked.json", _files.ExportSlot(2));
        Import.Apply(preview, [ImportGroup.Site]);

        _settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(site.Id));
    }

    [Fact]
    public void A_mount_changed_after_the_preview_is_not_given_its_positions()
    {
        Target();
        Source();
        var import = Import;
        var preview = import.PreviewMount(1, import.Mounts(1).Single());
        Change(1, s => s with { DriverSettings = Type("AltAz") });

        Should.Throw<SettingsException>(() => import.Apply(preview, [ImportGroup.Park]));
    }

    // ---- Undo -------------------------------------------------------------------------------------------------

    private (GsServerImport, IImportPreview) Applied(params ImportGroup[] groups)
    {
        var import = Import;
        var preview = import.PreviewMount(1, import.Mounts(1).Single());
        import.Apply(preview, groups);
        return (import, preview);
    }

    [Fact]
    public void An_import_can_be_undone_leaving_what_was_changed_since()
    {
        Target();
        Source();
        var (import, preview) = Applied(ImportGroup.Limits, ImportGroup.Park, ImportGroup.Guiding);
        Change(1, s => s with { DisplayName = "Renamed" });

        import.Undo(preview);

        var now = _settings.GetSlot(1);
        now.Limits.ShouldBeNull();
        now.Park.Positions.ShouldNotContain(p => p.Name == "Roof");
        now.GuideRates.ShouldBeNull();
        now.SyncLimitDegrees.ShouldBe(30);
        now.DisplayName.ShouldBe("Renamed");
        _log.ShouldContain(l => l.StartsWith("Undone"));
    }

    // What the step count counts from is the mount's as it stands: neither an import nor its undo puts back an older one.
    [Fact]
    public void Neither_an_import_nor_its_undo_touches_what_the_step_count_counts_from()
    {
        Target();
        Source();
        Change(2, s => s with { Pec = Counting("run:source", 7, "run:theirs") });
        Change(1, s => s with { Pec = Counting("run:before", 100, "run:mine") });

        var (import, preview) = Applied(All.ToArray());

        var pec = _settings.GetSlot(1).Pec;
        (pec.Lineage, pec.StepOffset).ShouldBe(("run:before", 100L));
        pec.LineagesEnded.ShouldBe([new PecLineageEnd("run:mine", PecLineageEnding.Jumped)]);
        // Since the import: a sync, and a connection that was not parked.
        Change(1, s => s with
        {
            Pec = s.Pec.CountingFrom("run:after", PecLineageEnding.NotParked) with { StepOffset = 2500 }
        });

        import.Undo(preview);

        pec = _settings.GetSlot(1).Pec;
        (pec.Lineage, pec.StepOffset).ShouldBe(("run:after", 2500L));
        pec.LineagesEnded.ShouldBe([new PecLineageEnd("run:mine", PecLineageEnding.Jumped),
            new PecLineageEnd("run:before", PecLineageEnding.NotParked)]);
    }

    // A step count, with one count that a jump ended before it: what has happened to a mount's own counts.
    private static PecSettings Counting(string lineage, long offset, string ended) => new()
    {
        Lineage = lineage, StepOffset = offset, LineagesEnded = [new(ended, PecLineageEnding.Jumped)]
    };

    [Fact]
    public void A_file_s_step_count_is_not_imported()
    {
        Target();
        Source();
        Change(2, s => s with { Pec = Counting("run:file", 7, "run:theirs") });
        var file = _files.ExportSlot(2);
        Change(1, s => s with { Pec = Counting("run:now", 2500, "run:mine") });
        var import = Import;

        import.Apply(import.PreviewFile(1, "mount.json", file), All);

        var pec = _settings.GetSlot(1).Pec;
        (pec.Lineage, pec.StepOffset).ShouldBe(("run:now", 2500L));
        pec.LineagesEnded.ShouldBe([new PecLineageEnd("run:mine", PecLineageEnding.Jumped)]);
    }

    [Fact]
    public void An_import_is_not_undone_over_a_later_change_to_what_it_set()
    {
        Target();
        Source();
        var (import, preview) = Applied(ImportGroup.Limits);
        Change(1, s => s with { Limits = new LimitSettings(30, 1, 1) });

        Should.Throw<SettingsException>(() => import.Undo(preview)).Message.ShouldContain("changed since");

        _settings.GetSlot(1).Limits.ShouldBe(new LimitSettings(30, 1, 1));
        _log.ShouldContain(line => line.Contains("Undo of the import") && line.Contains("refused"));
    }

    // Whether the mount is parked is the mount's own: parking and unparking are no change to what was imported.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Undoing_an_import_leaves_the_mount_parked_or_not_as_it_is(bool parkedAtImport, bool parkedAtUndo)
    {
        Target();
        var roof = Source().Park.Positions.Single();
        var shed = new ParkPosition("Shed", new AxisPosition(1, 2));
        Change(2, s => s with { Park = s.Park with { Positions = [roof, shed] } });
        Change(1, s => s with { Park = new ParkSettings { Positions = [roof], Name = "Roof", AtPark = parkedAtImport } });
        var (import, preview) = Applied(ImportGroup.Park);
        Change(1, s => s with { Park = s.Park with { AtPark = parkedAtUndo } });

        import.Undo(preview);

        var park = _settings.GetSlot(1).Park;
        park.Positions.ShouldBe([roof]);
        park.AtPark.ShouldBe(parkedAtUndo);
    }

    // Another connection is another mount to the save, which drops the parked mark. The mount has not moved.
    [Fact]
    public void Undoing_an_import_brings_back_the_parked_mark_that_the_import_removed()
    {
        Target();
        Change(1, s => s with { Park = s.Park with { AtPark = true } });
        Source();
        var (import, preview) = Applied(ImportGroup.Connection);
        _settings.GetSlot(1).Park.AtPark.ShouldBeFalse("the import forgets the park");

        import.Undo(preview);

        _settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
    }

    // The undo would choose another park position, which a parked mount cannot have: it says so, and works after.
    [Fact]
    public void Undoing_a_park_position_asks_a_parked_mount_to_unpark_first()
    {
        Target();
        Source();
        var (import, preview) = Applied(ImportGroup.Park);
        Change(1, s => s with { Park = s.Park with { AtPark = true } });

        Should.Throw<SettingsException>(() => import.Undo(preview)).Message.ShouldContain("Unpark");
        _settings.GetSlot(1).Park.Name.ShouldBe("Roof");

        Change(1, s => s with { Park = s.Park with { AtPark = false } });
        import.Undo(preview);

        _settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
    }

    // A limit or the watchdog that parks the mount saves the position it parks at as the chosen one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_park_made_by_a_limit_or_the_watchdog_does_not_stop_the_undo(bool atLimit)
    {
        Target();
        Source();
        Change(1, s => s with
        {
            Park = new ParkSettings { Positions = [new ParkPosition("Own", new AxisPosition(5, 6))], Name = "Own" },
            LimitActions = atLimit
                ? new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Default" }
                : new LimitActionSettings(),
            Watchdog = atLimit ? new WatchdogSettings() : new WatchdogSettings { On = true, ParkName = "Default" }
        });
        var (import, preview) = Applied(ImportGroup.Park);
        // As such a park is saved, under the stored name of Default, and the mount then unparked.
        Change(1, s => s with { Park = s.Park with { Name = null } });

        import.Undo(preview);

        _settings.GetSlot(1).Park.Name.ShouldBe("Own");
    }

    [Fact]
    public void Another_park_position_chosen_since_an_import_stops_its_undo()
    {
        Target();
        Source();
        var (import, preview) = Applied(ImportGroup.Park);
        // Default, chosen by hand: no limit and no watchdog parks there.
        Change(1, s => s with { Park = s.Park with { Name = null } });

        Should.Throw<SettingsException>(() => import.Undo(preview)).Message.ShouldContain("changed since");
    }

    [Fact]
    public void Undoing_a_site_import_removes_the_site_it_made()
    {
        _sites = new SiteManager(_folder.File("data"), _settings);
        Target();
        Source();
        var before = _sites.GetAll().Count;
        var (import, preview) = Applied(ImportGroup.Site);

        import.Undo(preview);

        _sites.GetAll().Count.ShouldBe(before);
        _settings.GetSlot(1).Site.ShouldBeNull();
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
