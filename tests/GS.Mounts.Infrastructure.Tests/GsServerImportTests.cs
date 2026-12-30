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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Import from GSServer (docs/specs/gsserver-import.md).</summary>
public sealed class GsServerImportTests : IDisposable
{
    private const double Sidereal = 15.0410671787 / 3600;

    private readonly TempDirectory _folder = new();
    private readonly SettingsService _settings;
    private readonly Log _log = new();
    private bool _running;
    private bool _slewing;

    public GsServerImportTests()
    {
        _settings = new SettingsService(_folder.File("data"));
        _settings.WatchSessions(_ => _running);
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Install);
        File.Copy(Fixture("GS.Server.exe.config"), Path.Combine(Install, "GS.Server.exe.config"));
        // Positions and limits are only imported to a slot whose driver is saved.
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DriverId = "SkyWatcher" });
    }

    public void Dispose() => _folder.Dispose();

    private sealed class Log : IMonitor
    {
        public List<string> Lines { get; } = [];
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method) => Lines.Add(message);
        public void Pulse(PulseEntry pulse) { }
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "GsServerFixtures", name);

    private string Local => _folder.File("local");
    private string Install => _folder.File("install");

    private GsServerImport Import =>
        new(_settings, _log, _ => _running, Local, [Install], isSlewing: _ => _slewing);

    // Puts a user.config where .NET Framework would.
    private string Put(string version, string url = "aaaa", string company = "GS_Server", int daysOld = 1,
        Func<string, string>? change = null)
    {
        var folder = Path.Combine(Local, company, "GS.Server.exe_Url_" + url, version);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "user.config");
        var text = File.ReadAllText(Fixture("user.config"));
        File.WriteAllText(file, change?.Invoke(text) ?? text);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-daysOld));
        return file;
    }

    private IImportPreview Preview(Func<string, string>? change = null, int slot = 1)
    {
        Put("1.0.0.0", change: change);
        return Import.Preview(slot, Import.Find().Single());
    }

    private static IReadOnlyCollection<ImportGroup> All => Enum.GetValues<ImportGroup>();

    private static ImportGroupPreview Group(IImportPreview preview, ImportGroup group) =>
        preview.Groups.Single(g => g.Group == group);

    private static string Without(string text, string setting)
    {
        var start = text.IndexOf($"<setting name=\"{setting}\"", StringComparison.Ordinal);
        var end = text.IndexOf("</setting>", start, StringComparison.Ordinal) + "</setting>".Length;
        return text.Remove(start, end - start);
    }

    // A setting the fixture does not have, among the SkyTelescope ones.
    private static string Added(string text, string setting, string value) => text.Replace(
        "<setting name=\"Latitude\"",
        $"<setting name=\"{setting}\" serializeAs=\"String\"><value>{value}</value></setting>\r\n      <setting name=\"Latitude\"",
        StringComparison.Ordinal);

    private static string With(string text, string setting, string value)
    {
        var start = text.IndexOf($"<setting name=\"{setting}\"", StringComparison.Ordinal);
        var from = text.IndexOf("<value>", start, StringComparison.Ordinal) + "<value>".Length;
        var to = text.IndexOf("</value>", from, StringComparison.Ordinal);
        return text[..from] + value + text[to..];
    }

    // ---- Filling the setup wizard's draft ------------------------------------------------------------------

    [Fact]
    public void Fill_puts_GSServers_values_in_the_draft()
    {
        Put("1.0.0.0");
        var draft = _settings.GetSlot(1) with { DriverId = "SkyWatcher" };

        var (filled, groups, _) = Import.Fill(draft, Import.Find().Single());

        groups.ShouldContain(ImportGroup.Site);
        filled.Site.ShouldNotBeNull().Mode.ShouldBe(SiteMode.Custom);
    }

    [Fact]
    public void Fill_saves_nothing_and_makes_no_site()
    {
        Put("1.0.0.0");
        var before = System.Text.Json.JsonSerializer.Serialize(_settings.GetSlot(1));

        Import.Fill(_settings.GetSlot(1) with { DriverId = "SkyWatcher" }, Import.Find().Single());

        System.Text.Json.JsonSerializer.Serialize(_settings.GetSlot(1)).ShouldBe(before);
    }

    [Fact]
    public void Fill_works_for_a_slot_with_no_driver()
    {
        Put("1.0.0.0");

        var (filled, groups, _) = Import.Fill(_settings.GetSlot(3), Import.Find().Single());

        groups.ShouldNotBeEmpty();
        filled.DriverId.ShouldBeNull();
    }

    [Fact]
    public void Fill_copies_another_mount()
    {
        _settings.UpdateSlot(2, s => s with { DriverId = "SkyWatcher", SyncLimitDegrees = 25 });
        var draft = _settings.GetSlot(1) with { DriverId = "SkyWatcher" };

        var (filled, groups, _) = Import.Fill(draft, Import.Mounts(1).Single());

        groups.ShouldNotBeEmpty();
        filled.Slot.ShouldBe(1);
        filled.SyncLimitDegrees.ShouldBe(25);
    }

    // ---- Finding the file ----------------------------------------------------------------------------------

    [Fact]
    public void The_highest_version_is_picked()
    {
        Put("1.9.0.0", daysOld: 1);
        var newest = Put("1.10.0.0", daysOld: 9);
        Put("1.0.0.0", daysOld: 0);
        Directory.CreateDirectory(Path.Combine(Local, "GS_Server", "GS.Server.exe_Url_aaaa", "2.0.0.0")); // empty

        var found = Import.Find().ShouldHaveSingleItem();

        found.Path.ShouldBe(newest);
        found.Version.ShouldBe("1.10.0.0");
    }

    [Fact]
    public void Each_install_is_offered_newest_first()
    {
        var older = Put("2.0.0.0", "aaaa", daysOld: 30);
        var newer = Put("1.0.0.0", "bbbb", company: "Someone_Else", daysOld: 2);

        Import.Find().Select(s => s.Path).ShouldBe([newer, older]);
    }

    [Fact]
    public void Nothing_is_found_where_there_is_nothing()
    {
        Directory.CreateDirectory(Path.Combine(Local, "GS_Server", "Another.exe_Url_x", "1.0.0.0"));

        Import.Find().ShouldBeEmpty();
    }

    // ---- Reading -------------------------------------------------------------------------------------------

    [Fact]
    public void The_current_profiles_values_are_previewed_against_the_slot()
    {
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, Site = new ObservingSite(1, 2, 3) });

        var preview = Preview();

        var site = Group(preview, ImportGroup.Site).Changes;
        site.ShouldContain(new ImportChange("Latitude", "1", "-33.5"));
        site.ShouldContain(new ImportChange("Longitude", "2", "151.25"));
        site.ShouldContain(new ImportChange("Elevation", "3", "42.5"));
    }

    [Fact]
    public void Guide_rates_are_previewed_as_percentages_with_degrees()
    {
        var rates = Group(Preview(), ImportGroup.Guiding).Changes;

        rates.ShouldContain(new ImportChange("RA guide rate", "not set", "50 % (0.002089 \u00b0/s)"));
        rates.ShouldContain(new ImportChange("Declination guide rate", "not set", "90 % (0.00376 \u00b0/s)"));
    }

    [Fact]
    public void Values_the_user_never_changed_come_from_the_program_config()
    {
        var preview = Preview(text => Without(Without(text, "Longitude"), "Port"));

        Import.Apply(preview, All);

        var slot = _settings.GetSlot(1);
        slot.Site!.Custom!.LongitudeDeg.ShouldBe(-5.85);
        slot.Transport!.FallbackPort.ShouldBe("COM1");
    }

    [Fact]
    public void A_file_that_is_not_xml_imports_nothing()
    {
        Put("1.0.0.0", change: _ => "<configuration><userSettings>");

        Should.Throw<SettingsException>(() => Import.Preview(1, Import.Find().Single()));

        _settings.GetSlot(1).Site.ShouldBeNull();
    }

    [Fact]
    public void A_chosen_file_is_read_the_same_way()
    {
        var preview = Import.PreviewContent(1, "user.config", File.ReadAllText(Fixture("user.config")));

        Group(preview, ImportGroup.Site).Changes.ShouldNotBeEmpty();
        Should.Throw<SettingsException>(() => Import.PreviewContent(1, "user.config", "<oops"));
    }

    [Fact]
    public void GSServers_files_are_left_as_they_were()
    {
        var file = Put("1.0.0.0");
        var before = (File.ReadAllText(file), File.GetLastWriteTimeUtc(file));

        Import.Apply(Import.Preview(1, Import.Find().Single()), All);

        (File.ReadAllText(file), File.GetLastWriteTimeUtc(file)).ShouldBe(before);
    }

    // ---- Mapping and applying ------------------------------------------------------------------------------

    private sealed class MirroredDriver : IDriverSettingsSchema
    {
        public string DriverId => "SkyWatcher";
        public IDriverSettingsDescriptor Settings { get; } = new NoSettings();
        public bool NorthernDeclinationMirrored => true;
        public void Validate(SlotSettings slot) { }
    }

    private sealed class NoSettings : IDriverSettingsDescriptor
    {
        public string DriverId => "SkyWatcher";
        public IReadOnlyList<DriverSettingField> Fields => [];
    }

    private sealed class St4Driver : IDriverSettingsSchema
    {
        public string DriverId => "SkyWatcher";
        public IDriverSettingsDescriptor Settings { get; } = new St4Settings();
        public bool NorthernDeclinationMirrored => false;
        public void Validate(SlotSettings slot) { }
    }

    private sealed class St4Settings : IDriverSettingsDescriptor
    {
        public string DriverId => "SkyWatcher";

        public IReadOnlyList<DriverSettingField> Fields { get; } =
            [new("st4GuideRate", SettingFieldType.Choice, "SkyWatcherSt4GuideRate")];
    }

    // GSServer keeps the ST-4 rate as 0 to 4 for 1, 0.75, 0.5, 0.25 and 0.125 of sidereal.
    [Theory]
    [InlineData("0", "1")]
    [InlineData("1", "0.75")]
    [InlineData("2", "0.5")]
    [InlineData("3", "0.25")]
    [InlineData("4", "0.125")]
    public void The_ST4_guide_rate_goes_to_a_driver_that_has_one_as_a_fraction_of_sidereal(string saved, string rate)
    {
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DriverId = "SkyWatcher" });
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new St4Driver()]);
        Put("1.0.0.0", change: text => Added(text, "St4Guiderate", saved));

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Driver]);

        _settings.GetSlot(1).DriverSettings["st4GuideRate"]!.ToString().ShouldBe(rate);
    }

    [Fact]
    public void An_ST4_guide_rate_the_controller_does_not_have_is_rejected_and_left_out()
    {
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DriverId = "SkyWatcher" });
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new St4Driver()]);
        Put("1.0.0.0", change: text => Added(text, "St4Guiderate", "7"));

        var preview = import.Preview(1, import.Find().Single());

        preview.Report.Rejected.ShouldContain(r => r.Contains("St4Guiderate"));
        import.Apply(preview, [ImportGroup.Driver]);
        _settings.GetSlot(1).DriverSettings["st4GuideRate"].ShouldBeNull();
    }

    [Fact]
    public void The_ST4_guide_rate_has_nowhere_to_go_for_a_driver_without_one()
    {
        Preview(text => Added(text, "St4Guiderate", "3")).Report.Unmapped.ShouldContain("SkyTelescope.St4Guiderate");
    }

    private void SouthernWithItsOwn() => _settings.UpdateSlot(1, new SlotSettings
    {
        Slot = 1, DriverId = "SkyWatcher", Site = new ObservingSite(-20, 0, 0),
        HomePosition = new AxisPosition(30, 40),
        Park = new ParkSettings { South = true, Positions = [new ParkPosition("Own", new AxisPosition(10, 20))] }
    });

    // The mount's own positions as a turn from 20 degrees south to 33.5 north leaves them.
    private static SlotSettings OwnTurnedNorth => HemisphereTurn.Move(
        new SlotSettings { Slot = 1, HomePosition = new AxisPosition(30, 40),
            Park = new ParkSettings { Positions = [new ParkPosition("Own", new AxisPosition(10, 20))] } },
        -20, 33.5, true);

    private static AxisPosition At(SlotSettings slot, string name) =>
        slot.Park.Positions.Single(p => p.Name == name).Position;

    // The mount may be connected, and keeps its hemisphere until it next connects: nothing is turned under it. One
    // note of the hemisphere serves everything saved, so the imported positions are saved as the mount's own are.
    [Fact]
    public void An_import_across_the_equator_leaves_the_turn_to_the_connection()
    {
        SouthernWithItsOwn();
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new MirroredDriver()]);
        Put("1.0.0.0", change: text => With(text, "Latitude", "33.5"));

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Site, ImportGroup.Park]);

        var saved = _settings.GetSlot(1);
        saved.Site!.Custom!.LatitudeDeg.ShouldBe(33.5);
        saved.Park.South.ShouldBe(true);
        At(saved, "Own").ShouldBe(new AxisPosition(10, 20));
        saved.HomePosition.ShouldBe(new AxisPosition(30, 40));
        At(saved, "Roof").ShouldNotBe(new AxisPosition(60, 110));
        // The turn the connection makes takes them all to what the north needs.
        var connected = HemisphereTurn.Follow(saved, 33.5, true);
        connected.Park.South.ShouldBe(false);
        At(connected, "Own").ShouldBe(At(OwnTurnedNorth, "Own"));
        At(connected, "Own").ShouldNotBe(new AxisPosition(10, 20));
        connected.HomePosition.ShouldBe(OwnTurnedNorth.HomePosition);
        At(connected, "Roof").ShouldBe(new AxisPosition(60, 110));
    }

    // The wizard makes the turns in its draft itself, and saves it only with the mount disconnected.
    [Fact]
    public void Filling_the_wizards_draft_across_the_equator_still_turns_the_mounts_own_positions()
    {
        SouthernWithItsOwn();
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new MirroredDriver()]);
        Put("1.0.0.0", change: text => With(text, "Latitude", "33.5"));

        var (filled, _, _) = import.Fill(_settings.GetSlot(1), import.Find().Single());

        filled.Site!.Custom!.LatitudeDeg.ShouldBe(33.5);
        filled.Park.South.ShouldBe(false);
        At(filled, "Own").ShouldBe(At(OwnTurnedNorth, "Own"));
        filled.HomePosition.ShouldBe(OwnTurnedNorth.HomePosition);
        At(filled, "Roof").ShouldBe(new AxisPosition(60, 110));
    }

    [Fact]
    public void A_site_imported_after_the_park_positions_is_followed_across_the_equator()
    {
        _settings.UpdateSlot(1, new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher", Site = new ObservingSite(33.5, 0, 0)
        });
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new MirroredDriver()]);
        Put("1.0.0.0");

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Park]);
        var north = _settings.GetSlot(1).Park.Positions.Single(p => p.Name == "Roof").Position;
        north.ShouldBe(new AxisPosition(60, 110));
        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Site]);

        // What importing both at once gives.
        HemisphereTurn.Follow(_settings.GetSlot(1), -33.5, true).Park.Positions.Single(p => p.Name == "Roof").Position
            .ShouldBe(new AxisPosition(120, 70));
    }

    [Fact]
    public void Park_positions_are_turned_for_a_mount_whose_declination_axis_is_mirrored()
    {
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DriverId = "SkyWatcher" });
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new MirroredDriver()]);
        Put("1.0.0.0", change: text => With(text, "Latitude", "33.5"));

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Site, ImportGroup.Park]);

        // GSServer's application angles (90, 90) and (60, 70), as a northern Sky-Watcher counts them.
        _settings.GetSlot(1).Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Default1", new AxisPosition(90, 90)), ("Roof", new AxisPosition(60, 110))]);
    }

    [Fact]
    public void Every_group_is_applied_in_one_save()
    {
        var preview = Preview();
        var saves = 0;
        _settings.SlotChanged += (_, _) => saves++;

        Import.Apply(preview, All);

        saves.ShouldBe(1);
        var slot = _settings.GetSlot(1);
        slot.Site.ShouldBe((SlotSite)new ObservingSite(-33.5, 151.25, 42.5));
        // South of the equator a German mount's first axis runs the other way round.
        slot.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Default1", new AxisPosition(90, 90)), ("Roof", new AxisPosition(120, 70))]);
        slot.Park.Name.ShouldBe("Roof");
        slot.Park.AtPark.ShouldBeFalse();
        slot.GuideRates!.RightAscensionDegreesPerSecond.ShouldBe(0.5 * Sidereal, 1e-12);
        slot.GuideRates.DeclinationDegreesPerSecond.ShouldBe(0.9 * Sidereal, 1e-12);
        slot.Transport.ShouldBe(new TransportSettings
        {
            Kind = TransportKind.Serial, FallbackPort = "COM7", Baud = 115200
        });
        slot.Limits.ShouldBe(new LimitSettings(8, 12, 12));
        slot.SyncLimitDegrees.ShouldBe(20);
        slot.AxisTravel.ShouldBeNull();
    }

    [Fact]
    public void Only_the_chosen_groups_are_applied()
    {
        Import.Apply(Preview(), [ImportGroup.Guiding]);

        var slot = _settings.GetSlot(1);
        slot.GuideRates.ShouldNotBeNull();
        slot.Site.ShouldBeNull();
        slot.Transport.ShouldBeNull();
    }

    [Fact]
    public void A_German_mount_s_home_sensor_positions_are_imported()
    {
        static string Setting(string name, string value) =>
            $"<setting name=\"{name}\" serializeAs=\"String\"><value>{value}</value></setting>";
        // GSServer writes them only once they differ from its defaults.
        Import.Apply(Preview(t => t.Replace("<setting name=\"SyncLimit\"",
            Setting("AutoHomeAxisX", "91.2") + Setting("AutoHomeAxisY", "88.5") + "<setting name=\"SyncLimit\"")), All);

        _settings.GetSlot(1).AutoHomeSensor.ShouldBe(new AxisPosition(91.2, 88.5));
    }

    [Fact]
    public void One_changed_home_sensor_position_is_imported_with_the_other_at_its_default()
    {
        Import.Apply(Preview(t => t.Replace("<setting name=\"SyncLimit\"",
            "<setting name=\"AutoHomeAxisX\" serializeAs=\"String\"><value>91.2</value></setting><setting name=\"SyncLimit\"")),
            All);

        _settings.GetSlot(1).AutoHomeSensor.ShouldBe(new AxisPosition(91.2, 90));
    }

    [Fact]
    public void A_sync_limit_switched_off_is_imported_as_none()
    {
        Import.Apply(Preview(t => With(t, "SyncLimitOn", "False")), All);

        _settings.GetSlot(1).SyncLimitDegrees.ShouldBeNull();
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33.5)]
    public void A_forks_park_positions_are_turned_from_the_sky_into_axis_angles(double latitude)
    {
        // The Polar profile's own positions: looking towards the equator, level and five degrees up.
        var preview = Preview(t => Regex.Replace(
            With(t, "Current", "algPolar"),
            "(SkyTelescope[.]algPolar>[^/]*?<value>)10<",
            FormattableString.Invariant($"${{1}}{latitude}<")));

        Import.Apply(preview, [ImportGroup.Site, ImportGroup.Park, ImportGroup.Limits]);

        var slot = _settings.GetSlot(1);
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, slot.Site!.Custom!.LatitudeDeg));
        var expected = DefaultPositions.Park(geometry);
        var level = slot.Park.Positions.Single(p => p.Name == "Default1").Position;
        level.Axis1Degrees.ShouldBe(expected.Axis1Degrees > 180
            ? expected.Axis1Degrees - 360 : expected.Axis1Degrees, 1e-6);
        level.Axis2Degrees.ShouldBe(expected.Axis2Degrees, 1e-6);
        slot.AxisTravel.ShouldBe(new AxisTravelSettings(115, -90, 90));
    }

    [Theory]
    [InlineData("192.168.4.1:11880", "192.168.4.1", 11880)]
    [InlineData("mount.local:12000", "mount.local", 12000)]
    public void A_network_address_becomes_a_network_connection(string port, string address, int number)
    {
        Import.Apply(Preview(t => With(t, "Port", port)), [ImportGroup.Connection]);

        _settings.GetSlot(1).Transport!.Udp.ShouldBe(new UdpEndpoint(address, number));
    }

    [Fact]
    public void The_connection_is_refused_while_the_slot_is_connected()
    {
        _running = true;
        var preview = Preview();

        Group(preview, ImportGroup.Connection).Blocked.ShouldNotBeNull().ShouldContain("Disconnect GS Mount 1");
        Group(preview, ImportGroup.Site).Blocked.ShouldBeNull();
        Should.Throw<SettingsException>(() => Import.Apply(preview, All));
        _settings.GetSlot(1).Site.ShouldBeNull();

        Import.Apply(preview, [ImportGroup.Site]);
        _settings.GetSlot(1).Site.ShouldNotBeNull();
    }

    [Fact]
    public void Settings_for_another_kind_of_mount_leave_positions_and_travel_alone()
    {
        _settings.UpdateSlot(1, new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", DriverSettings = new JsonObject { ["mountType"] = "AltAz" }
        });

        var preview = Preview();

        Group(preview, ImportGroup.Park).Blocked.ShouldNotBeNull();
        Group(preview, ImportGroup.Limits).Blocked.ShouldNotBeNull();
        Group(preview, ImportGroup.Site).Blocked.ShouldBeNull();
        Import.Apply(preview, All.Where(g => g != ImportGroup.Connection).ToList());
        _settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
        _settings.GetSlot(1).Limits.ShouldBeNull();
    }

    // A park under way would end somewhere other than the position then chosen.
    [Theory]
    [InlineData(ImportGroup.Park)]
    [InlineData(ImportGroup.Site)]
    public void Park_positions_and_the_site_wait_for_a_mount_to_stop(ImportGroup group)
    {
        var preview = Preview();
        _slewing = true;

        Should.Throw<SettingsException>(() => Import.Apply(preview, [group])).Message.ShouldContain("slewing");

        _settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
        _settings.GetSlot(1).Site.ShouldBeNull();
        _slewing = false;
        Import.Apply(preview, [group]);
    }

    [Fact]
    public void Other_groups_are_imported_while_a_mount_moves()
    {
        var preview = Preview();
        _slewing = true;

        Import.Apply(preview, [ImportGroup.Guiding]);

        _settings.GetSlot(1).GuideRates.ShouldNotBeNull();
    }

    // A fork's park angles depend on the latitude they are turned for.
    [Fact]
    public void The_preview_shows_the_angles_saved_when_the_site_is_left_out()
    {
        _settings.UpdateSlot(1, s => s with { Site = new ObservingSite(20, 0, 0) });
        var preview = Preview(t => With(t, "Current", "algPolar"));
        var park = Group(preview, ImportGroup.Park);

        Import.Apply(preview, [ImportGroup.Park]);

        var saved = _settings.GetSlot(1).Park.Positions;
        var shown = park.WithoutSite.ShouldNotBeNull();
        shown.Count.ShouldBe(park.Changes.Count);
        shown.Select(c => c.Imported).ShouldNotBe(park.Changes.Select(c => c.Imported));
        foreach (var position in saved)
        {
            var angle = Math.Round(position.Position.Axis2Degrees, 5).ToString(
                "0.##########", System.Globalization.CultureInfo.InvariantCulture);
            shown.ShouldContain(c => c.Imported.Contains(angle));
        }
    }

    // ---- What the review of 2026-12-23 found ---------------------------------------------------------------

    private sealed class Fields(params string[] keys) : IDriverSettingsSchema, IDriverSettingsDescriptor
    {
        public string DriverId => "SkyWatcher";
        public IDriverSettingsDescriptor Settings => this;
        IReadOnlyList<DriverSettingField> IDriverSettingsDescriptor.Fields { get; } =
            [.. keys.Select(k => new DriverSettingField(k, SettingFieldType.Integer, k))];
        public bool NorthernDeclinationMirrored => false;
        public void Validate(SlotSettings slot) { }
    }

    private static string Extra(string text, params (string Name, string Value)[] settings) =>
        settings.Aggregate(text, (t, s) => Added(t, s.Name, s.Value));

    private SlotSettings Imported(Func<string, string> change, params ImportGroup[] groups)
    {
        Import.Apply(Preview(change), groups.Length > 0 ? groups : [.. All]);
        return _settings.GetSlot(1);
    }

    [Fact]
    public void Park_positions_and_limits_wait_for_a_driver_to_be_saved()
    {
        var preview = Preview(slot: 3);

        Group(preview, ImportGroup.Park).Blocked.ShouldNotBeNull().ShouldContain("driver");
        Group(preview, ImportGroup.Limits).Blocked.ShouldNotBeNull().ShouldContain("driver");
        Group(preview, ImportGroup.Site).Blocked.ShouldBeNull();
        Import.Apply(preview, All);
        _settings.GetSlot(3).Park.Positions.ShouldBeEmpty();
        _settings.GetSlot(3).Limits.ShouldBeNull();
    }

    [Theory]
    [InlineData("Simulator", "GermanPolar")]
    [InlineData("SkyWatcher", "AltAz")]
    public void Positions_are_not_saved_if_the_driver_or_kind_changed_since_the_preview(string driver, string mode)
    {
        var preview = Preview();
        _settings.UpdateSlot(1, s => s with
        {
            DriverId = driver, DriverSettings = new JsonObject { ["mountType"] = mode }
        });

        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Park])).Message.ShouldContain("again");

        _settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
    }

    [Fact]
    public void Park_at_the_horizon_is_a_horizon_limit_that_parks()
    {
        var slot = Imported(t => Extra(With(t, "HzLimitTracking", "False"),
            ("HzLimitPark", "True"), ("ParkHzLimitName", "Roof"), ("HzLimitSlewing", "True")));

        slot.Limits!.MinimumAltitudeDegrees.ShouldBe(8);
        slot.LimitActions.Horizon.ShouldBe(LimitAction.Park);
        slot.LimitActions.HorizonPark.ShouldBe("Roof");
        slot.LimitActions.HorizonLimitsSlews.ShouldBeTrue();
    }

    [Fact]
    public void Park_at_the_meridian_limit_is_imported_with_how_far_tracking_may_go()
    {
        var slot = Imported(t => Extra(t,
            ("LimitPark", "True"), ("ParkLimitName", "Roof"), ("AxisTrackingLimit", "5")));

        slot.LimitActions.Meridian.ShouldBe(LimitAction.Park);
        slot.LimitActions.MeridianPark.ShouldBe("Roof");
        slot.LimitActions.TrackingLimitDegrees.ShouldBe(5);
    }

    [Fact]
    public void A_tracking_limit_over_fifteen_is_imported_as_fifteen_and_the_report_says_so()
    {
        var preview = Preview(t => Extra(t,
            ("LimitPark", "True"), ("ParkLimitName", "Roof"), ("AxisTrackingLimit", "20")));
        Import.Apply(preview, All);

        var slot = _settings.GetSlot(1);
        slot.LimitActions.Meridian.ShouldBe(LimitAction.Park);
        slot.LimitActions.MeridianPark.ShouldBe("Roof");
        slot.LimitActions.TrackingLimitDegrees.ShouldBe(15);
        Group(preview, ImportGroup.Limits).Changes
            .ShouldContain(c => c.Field == "Tracking past the limit" && c.Imported == "15");
        preview.Report.Notes.ShouldContain(
            "GSServer's tracking limit of 20° is more than GS.Mounts allows: it is imported as 15°");
    }

    [Fact]
    public void A_tracking_limit_of_fifteen_or_less_is_imported_as_it_is_with_nothing_said()
    {
        var preview = Preview(t => Extra(t,
            ("LimitPark", "True"), ("ParkLimitName", "Roof"), ("AxisTrackingLimit", "15")));
        Import.Apply(preview, All);

        _settings.GetSlot(1).LimitActions.TrackingLimitDegrees.ShouldBe(15);
        preview.Report.Notes.ShouldNotContain(n => n.Contains("tracking limit"));
    }

    [Fact]
    public void GSServers_limits_leave_the_GoTo_side_the_move_and_the_margin_as_the_slot_has_them()
    {
        _settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings(12, 15, 15)
            {
                GotoSideNearMeridian = GotoSide.Normal, KeepSideMaxMoveDegrees = 3
            },
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });

        // Its flip angles, its horizon limit and what it does at the meridian: every part that rebuilds the two.
        var slot = Imported(t => Extra(t,
            ("LimitPark", "True"), ("ParkLimitName", "Roof"), ("AxisTrackingLimit", "5"), ("HzLimitSlewing", "True")));

        slot.Limits.ShouldBe(new LimitSettings(8, 12, 12)
        {
            GotoSideNearMeridian = GotoSide.Normal, KeepSideMaxMoveDegrees = 3
        });
        slot.LimitActions.TrackingLimitDegrees.ShouldBe(5);
        slot.LimitActions.TrackingLimitMarginMinutes.ShouldBe(20);
    }

    [Fact]
    public void A_limit_that_GSServer_has_switched_off_does_not_loosen_the_slots_own()
    {
        _settings.UpdateSlot(1, s => s with { Limits = new LimitSettings(12, 15, 15) });

        var preview = Preview(t => Extra(With(t, "HzLimitTracking", "False"),
            ("LimitPark", "False"), ("LimitTracking", "False"), ("HzLimitSlewing", "False")));
        Import.Apply(preview, All);

        var slot = _settings.GetSlot(1);
        slot.Limits!.MinimumAltitudeDegrees.ShouldBe(12);
        slot.LimitActions.Horizon.ShouldBe(LimitAction.StopTracking);
        slot.LimitActions.Meridian.ShouldBe(LimitAction.StopTracking);
        slot.LimitActions.HorizonLimitsSlews.ShouldBeTrue();
        preview.Report.Notes.ShouldContain(n => n.Contains("horizon limit"));
    }

    [Fact]
    public void Custom_gearing_goes_to_a_driver_that_can_take_it()
    {
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install],
            [new Fields("customStepsAxis1", "customStepsAxis2")]);
        Put("1.0.0.0", change: t => Extra(t,
            ("CustomGearing", "True"), ("CustomRa360Steps", "9216000"), ("CustomDec360Steps", "4608000")));

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Driver]);

        var driver = _settings.GetSlot(1).DriverSettings;
        driver["customStepsAxis1"]!.GetValue<long>().ShouldBe(9216000);
        driver["customStepsAxis2"]!.GetValue<long>().ShouldBe(4608000);
    }

    [Fact]
    public void PPEC_goes_to_a_driver_that_has_it_though_it_is_no_setup_field()
    {
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install],
            [new Fields("alternatePPec")]);
        Put("1.0.0.0");

        import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Driver]);

        _settings.GetSlot(1).DriverSettings["pPec"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void Custom_gearing_with_nowhere_to_go_is_said_plainly()
    {
        var preview = Preview(t => Extra(t,
            ("CustomGearing", "True"), ("CustomRa360Steps", "9216000"), ("CustomDec360Steps", "4608000")));

        preview.Report.Notes.ShouldContain(n => n.Contains("custom gearing"));
    }

    [Fact]
    public void A_fork_in_Left_mode_imports_no_positions_or_limits()
    {
        var preview = Preview(t => With(t, "Current", "algPolar").Replace(
            "<setting name=\"Latitude\" serializeAs=\"String\"><value>10<",
            "<setting name=\"PolarMode\" serializeAs=\"String\"><value>Left</value></setting>"
            + "<setting name=\"ParkPositions\" serializeAs=\"String\"><value>[{\"Name\":\"A\",\"X\":10,\"Y\":20}]</value></setting>"
            + "<setting name=\"Latitude\" serializeAs=\"String\"><value>10<", StringComparison.Ordinal));

        Group(preview, ImportGroup.Park).Blocked.ShouldNotBeNull().ShouldContain("Left");
        preview.Report.Notes.ShouldContain(n => n.Contains("Left"));
    }

    [Fact]
    public void An_install_that_GSServer_signed_is_found()
    {
        var folder = Path.Combine(Local, "GS_Server", "GS.Server.exe_StrongName_abc", "1.2.0.0");
        Directory.CreateDirectory(folder);
        File.Copy(Fixture("user.config"), Path.Combine(folder, "user.config"));

        Import.Find().ShouldHaveSingleItem().Version.ShouldBe("1.2.0.0");
    }

    [Fact]
    public void A_newer_version_with_no_mount_settings_does_not_hide_an_older_one()
    {
        var older = Put("1.0.0.0");
        Put("2.0.0.0", change: _ => "<configuration><userSettings /></configuration>");

        Import.Find().ShouldHaveSingleItem().Path.ShouldBe(older);
    }

    [Fact]
    public void A_file_with_no_mount_settings_imports_nothing()
    {
        const string onlyServer = "<configuration><userSettings><GS.Server.Properties.Server>"
                                  + "<setting name=\"StartOnTop\" serializeAs=\"String\"><value>True</value></setting>"
                                  + "</GS.Server.Properties.Server></userSettings></configuration>";

        Should.Throw<SettingsException>(() => Import.PreviewContent(1, "user.config", onlyServer));
    }

    [Fact]
    public void Values_that_are_GSServers_own_defaults_are_said_to_be()
    {
        var preview = Preview(t => Without(t, "Port"));

        preview.Report.Notes.ShouldContain(n => n.Contains("defaults") && n.Contains("Port"));
    }

    [Fact]
    public void The_USB_adapter_is_kept_while_the_port_is_the_same_and_shown_when_it_is_not()
    {
        var adapter = new UsbAdapter(0x0403, 0x6001, "ABC123");
        TransportSettings On(string port) =>
            new() { Kind = TransportKind.Serial, FallbackPort = port, Usb = adapter, Baud = 9600 };
        _settings.UpdateSlot(1, s => s with { Transport = On("COM7") });

        Imported(t => t, ImportGroup.Connection).Transport.ShouldBe(On("COM7") with { Baud = 115200 });

        _settings.UpdateSlot(1, s => s with { Transport = On("COM3") });
        var changes = Group(Preview(), ImportGroup.Connection).Changes;
        changes.ShouldContain(c => c.Field == "USB adapter" && c.Current.Contains("ABC123") && c.Imported == "not set");
    }

    [Fact]
    public void Park_positions_GSServer_does_not_have_are_kept()
    {
        var wall = new ParkPosition("Wall", new AxisPosition(10, 20));
        _settings.UpdateSlot(1, s => s with { Park = s.Park with { Positions = [wall], Name = "Wall" } });

        var slot = Imported(t => With(t, "ParkName", "Nowhere"), ImportGroup.Park);

        slot.Park.Positions.Select(p => p.Name).ShouldBe(["Wall", "Default1", "Roof"]);
        slot.Park.Name.ShouldBe("Wall");
    }

    // ---- GSServer's own Default -----------------------------------------------------------------------------

    private static readonly ImportGroup[] ParkAndLimits = [ImportGroup.Park, ImportGroup.Limits];

    // GSServer parks at a position it chose, and at its meridian limit too.
    private static string ParkingAt(string text, string chosen, string atTheLimit) =>
        Extra(With(text, "ParkName", chosen), ("LimitPark", "True"), ("ParkLimitName", atTheLimit));

    private void Own(string name, AxisPosition at, string? chosen = null) => _settings.UpdateSlot(1, s => s with
    {
        Park = s.Park with { Positions = [new ParkPosition(name, at)], Name = chosen }
    });

    [Fact]
    public void A_limit_that_parks_at_GSServers_Default_follows_it()
    {
        var slot = Imported(t => ParkingAt(t, "Default", "Default"), ParkAndLimits);

        slot.LimitActions.Meridian.ShouldBe(LimitAction.Park);
        slot.LimitActions.MeridianPark.ShouldBe("Default1");
        slot.Park.Name.ShouldBe("Default1");
        At(slot, "Default1").ShouldBe(new AxisPosition(90, 90));
    }

    [Fact]
    public void GSServers_Default_does_not_write_over_the_mounts_own_Default1()
    {
        Own("Default1", new AxisPosition(10, 20), "Default1");

        var slot = Imported(t => ParkingAt(t, "Default", "Default"), ParkAndLimits);

        At(slot, "Default1").ShouldBe(new AxisPosition(10, 20));
        At(slot, "Default2").ShouldBe(new AxisPosition(90, 90));
        slot.LimitActions.MeridianPark.ShouldBe("Default2");
        slot.Park.Name.ShouldBe("Default2");
    }

    // Set park here makes a Default1 of the mount's own while the preview is open, which gives GSServer's Default that
    // name: saved after it, one would write over the other, or a limit would park at the wrong one.
    [Theory]
    [InlineData(ImportGroup.Park)]
    [InlineData(ImportGroup.Limits)]
    public void An_import_is_refused_when_a_park_position_was_saved_since_its_preview(ImportGroup group)
    {
        var preview = Preview(t => ParkingAt(t, "Default", "Default"));
        Own("Default1", new AxisPosition(10, 20), "Default1");
        var before = _settings.GetSlot(1);

        Should.Throw<SettingsException>(() => Import.Apply(preview, [group])).Message
            .ShouldBe("The park positions of GS Mount 1 have changed since these settings were read: read them again");

        var slot = _settings.GetSlot(1);
        slot.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        (slot.Park.Name, slot.LimitActions).ShouldBe(("Default1", before.LimitActions));
    }

    [Fact]
    public void An_import_is_refused_when_a_park_position_was_moved_since_its_preview()
    {
        Own("Roof", new AxisPosition(10, 20), "Roof");
        var preview = Preview();
        Own("Roof", new AxisPosition(10, 21), "Roof");

        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Park])).Message.ShouldContain("again");

        At(_settings.GetSlot(1), "Roof").ShouldBe(new AxisPosition(10, 21));
    }

    [Fact]
    public void What_else_has_changed_since_the_preview_refuses_no_import()
    {
        Own("Wall", new AxisPosition(10, 20), "Wall");
        var shelf = new ParkPosition("Shelf", new AxisPosition(1, 2));
        _settings.UpdateSlot(1, s => s with { Park = s.Park with { Positions = [.. s.Park.Positions, shelf] } });
        var preview = Preview();
        // The order of the positions is among it: one saved again at the same place goes to the end.
        _settings.UpdateSlot(1, s => s with
        {
            DisplayName = "Shed",
            Park = s.Park with { Name = null, AtPark = true, Positions = [.. s.Park.Positions.Reverse()] }
        });

        Import.Apply(preview, [ImportGroup.Limits]);

        _settings.GetSlot(1).Limits.ShouldNotBeNull();
        _settings.GetSlot(1).DisplayName.ShouldBe("Shed");
    }

    // The other groups take no park position, so a new one is nothing to them.
    [Fact]
    public void Groups_without_park_positions_are_imported_though_one_was_saved_since()
    {
        var preview = Preview();
        Own("Default1", new AxisPosition(10, 20), "Default1");

        Import.Apply(preview, [ImportGroup.Guiding]);

        _settings.GetSlot(1).GuideRates.ShouldNotBeNull();
    }

    // What the import itself saved or put back is no change of the user's.
    [Fact]
    public void One_preview_may_be_applied_group_by_group_and_again_after_it_is_undone()
    {
        var preview = Preview(t => ParkingAt(t, "Default", "Default"));

        for (var time = 0; time < 2; time++)
        {
            Import.Apply(preview, [ImportGroup.Park]);
            At(_settings.GetSlot(1), "Default1").ShouldBe(new AxisPosition(90, 90));
            Import.Undo(preview);
            _settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
        }
        Import.Apply(preview, [ImportGroup.Park]);
        Import.Apply(preview, [ImportGroup.Limits]);

        _settings.GetSlot(1).LimitActions.MeridianPark.ShouldBe("Default1");
    }

    // A group without positions says nothing of whether the names still hold, applied or undone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Importing_another_group_does_not_let_the_positions_through(bool undone)
    {
        var preview = Preview(t => ParkingAt(t, "Default", "Default"));
        if (undone) Import.Apply(preview, [ImportGroup.Guiding]);
        Own("Default1", new AxisPosition(10, 20), "Default1");
        if (undone) Import.Undo(preview);
        else Import.Apply(preview, [ImportGroup.Guiding]);

        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Limits])).Message
            .ShouldContain("park positions");
        Should.Throw<SettingsException>(() => Import.Apply(preview, [ImportGroup.Park])).Message
            .ShouldContain("park positions");

        At(_settings.GetSlot(1), "Default1").ShouldBe(new AxisPosition(10, 20));
    }

    // With another spelling it names none of GSServer's positions, as "Garage" does, and not the built-in one.
    [Theory]
    [InlineData("Garage")]
    [InlineData("default")]
    public void A_limit_that_names_none_of_GSServers_positions_only_stops(string named)
    {
        var slot = Imported(t => ParkingAt(t, "Roof", named), ParkAndLimits);

        slot.LimitActions.Meridian.ShouldBe(LimitAction.StopTracking);
        slot.LimitActions.MeridianPark.ShouldBeNull();
    }

    [Fact]
    public void The_same_import_twice_adds_nothing()
    {
        for (var time = 0; time < 2; time++)
            Imported(t => t, ImportGroup.Site, ImportGroup.Park).Park.Positions.Select(p => p.Name)
                .ShouldBe(["Default1", "Roof"]);
    }

    // They are saved turned back, for the turn the mount owes to take them with its own: that is where they are to be
    // looked for the second time.
    [Fact]
    public void The_same_import_twice_across_the_equator_adds_nothing()
    {
        SouthernWithItsOwn();
        var import = new GsServerImport(_settings, _log, _ => false, Local, [Install], [new MirroredDriver()]);
        Put("1.0.0.0", change: text => With(With(text, "Latitude", "33.5"), "ParkPositions",
            "[{\"Name\":\"Default\",\"X\":60,\"Y\":70}]"));
        List<ParkPosition> first = [];
        for (var time = 0; time < 2; time++)
        {
            import.Apply(import.Preview(1, import.Find().Single()), [ImportGroup.Site, ImportGroup.Park]);
            var saved = _settings.GetSlot(1).Park.Positions;
            saved.Select(p => p.Name).ShouldBe(["Own", "Default1"]);
            if (time == 0) first = [.. saved];
            else saved.ShouldBe(first);
        }
        first[1].Position.ShouldNotBe(new AxisPosition(60, 110));
    }

    [Fact]
    public void A_numbered_Default_of_the_mounts_at_the_same_place_keeps_its_own_spelling()
    {
        Own("default4", new AxisPosition(90, 90));

        var slot = Imported(t => ParkingAt(t, "Default", "Default"), ParkAndLimits);

        slot.Park.Positions.Select(p => p.Name).ShouldBe(["default4", "Roof"]);
        slot.Park.Name.ShouldBe("default4");
        slot.LimitActions.MeridianPark.ShouldBe("default4");
    }

    // Where a fork's Default is depends on the latitude. The mount's own site says which of its positions is the same
    // one, though GSServer's site comes with the import, and everything that names it gets that one name.
    [Fact]
    public void A_forks_Default_has_one_name_everywhere_though_its_site_is_imported_too()
    {
        static AxisPosition Usual(double latitude) =>
            DefaultPositions.Park(new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, latitude)));
        _settings.UpdateSlot(1, s => s with
        {
            DriverSettings = new JsonObject { ["mountType"] = "Polar" }, Site = new ObservingSite(40, 0, 0),
            Park = new ParkSettings { Positions = [new ParkPosition("Default1", Usual(40))] }
        });
        static string Fork(string text)
        {
            const string site = "<setting name=\"Latitude\" serializeAs=\"String\"><value>10</value></setting>";
            text.ShouldContain(site);
            var added = string.Concat(new (string Name, string Value)[]
            {
                ("Latitude", "51.5"), ("ParkName", "Default"),
                ("ParkPositions", "[{\"Name\":\"Default\",\"X\":180,\"Y\":0}]"),
                ("LimitPark", "True"), ("ParkLimitName", "Default"),
                ("HzLimitPark", "True"), ("ParkHzLimitName", "Default"), ("AxisHzTrackingLimit", "8")
            }.Select(s => $"<setting name=\"{s.Name}\" serializeAs=\"String\"><value>{s.Value}</value></setting>"));
            return With(text, "Current", "algPolar").Replace(site, added);
        }

        for (var time = 0; time < 2; time++)
        {
            var preview = Preview(Fork);
            Group(preview, ImportGroup.Park).Changes.Select(c => c.Field)
                .ShouldBe(["Park position", "Park position Default1"]);
            Import.Apply(preview, [ImportGroup.Site, ImportGroup.Park, ImportGroup.Limits]);

            var slot = _settings.GetSlot(1);
            slot.Site!.Custom!.LatitudeDeg.ShouldBe(51.5);
            slot.Park.Positions.Select(p => p.Name).ShouldBe(["Default1"]);
            slot.Park.Name.ShouldBe("Default1");
            (slot.LimitActions.MeridianPark, slot.LimitActions.HorizonPark).ShouldBe(("Default1", "Default1"));
            // Its next connection takes it to where GSServer has it.
            var at = At(HemisphereTurn.Follow(slot, 51.5, false), "Default1");
            at.Axis1Degrees.ShouldBe(Usual(51.5).Axis1Degrees, 1e-6);
            at.Axis2Degrees.ShouldBe(Usual(51.5).Axis2Degrees, 1e-6);
        }
    }

    [Fact]
    public void The_preview_calls_the_built_in_position_Default()
    {
        Group(Preview(), ImportGroup.Park).Changes.Single(c => c.Field == "Park position").Current
            .ShouldBe("Default");
    }

    [Fact]
    public void Filling_the_wizards_draft_gives_GSServers_Default_a_number()
    {
        Put("1.0.0.0", change: t => ParkingAt(t, "Default", "Default"));

        var (filled, _, _) = Import.Fill(_settings.GetSlot(1), Import.Find().Single());

        filled.Park.Positions.Select(p => p.Name).ShouldBe(["Default1", "Roof"]);
        filled.Park.Name.ShouldBe("Default1");
        filled.LimitActions.MeridianPark.ShouldBe("Default1");
    }

    [Theory]
    [InlineData("[{\"Name\":\"A\"}]")]
    [InlineData("[{\"Name\":\"A\",\"X\":90000,\"Y\":0}]")]
    [InlineData("[{\"Name\":\"A\",\"X\":1,\"Y\":2},{\"Name\":\"A\",\"X\":3,\"Y\":4}]")]
    [InlineData("[null]")]
    public void Damaged_park_positions_are_rejected(string stored)
    {
        var preview = Preview(t => With(t, "ParkPositions", stored));

        preview.Report.Rejected.ShouldContain(r => r.Contains("ParkPositions"));
        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Park);
        preview.Groups.ShouldContain(g => g.Group == ImportGroup.Site);
    }

    [Fact]
    public void Least_pulses_and_backlash_are_imported()
    {
        var slot = Imported(t => Extra(t, ("MinPulseDec", "30"), ("DecBacklash", "12")), ImportGroup.Guiding);

        slot.MinPulseRaMs.ShouldBe(25);
        slot.MinPulseDecMs.ShouldBe(30);
        slot.DecBacklashSteps.ShouldBe(12);
    }

    [Fact]
    public void A_sync_limit_that_cannot_be_used_does_not_take_the_meridian_rule_with_it()
    {
        var slot = Imported(t => Extra(With(t, "SyncLimit", "10"), ("NoSyncPastMeridian", "True")), ImportGroup.Limits);

        slot.NoSyncPastMeridian.ShouldBeTrue();
        slot.SyncLimitDegrees.ShouldBe(30);
    }

    [Fact]
    public void A_speed_GSServer_never_saved_is_its_default_of_9600()
    {
        File.Delete(Path.Combine(Install, "GS.Server.exe.config"));

        Imported(t => Without(t, "BaudRate"), ImportGroup.Connection).Transport!.Baud.ShouldBe(9600);
    }

    // ---- Reporting -----------------------------------------------------------------------------------------

    [Fact]
    public void Settings_with_nowhere_to_go_are_reported()
    {
        var report = Preview().Report;

        foreach (var name in new[]
                 {
                     "SkyTelescope.RaBacklash", "SkyTelescope.DecPulseToGoTo",
                     "SkyTelescope.PpecOn", "SkyTelescope.FocalLength", "Server.StartOnTop"
                 })
            report.Unmapped.ShouldContain(name);
        report.Unmapped.ShouldNotContain("SkyTelescope.Latitude");
    }

    [Fact]
    public void A_value_that_cannot_be_used_is_reported_and_left_out()
    {
        var preview = Preview(t => With(With(t, "Latitude", "95"), "HourAngleLimit", "wide"));

        preview.Report.Rejected.ShouldContain(r => r.Contains("Latitude"));
        preview.Report.Rejected.ShouldContain(r => r.Contains("HourAngleLimit"));
        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Site);

        Import.Apply(preview, All);

        _settings.GetSlot(1).Site.ShouldBeNull();
        _settings.GetSlot(1).GuideRates.ShouldNotBeNull();
    }

    [Fact]
    public void Part_of_a_setting_saved_without_the_program_config_is_reported()
    {
        File.Delete(Path.Combine(Install, "GS.Server.exe.config"));

        var preview = Preview(t => Without(Without(t, "Longitude"), "GuideRateOffsetY"));

        preview.Report.Rejected.ShouldContain(r => r.Contains("Longitude"));
        preview.Report.Rejected.ShouldContain(r => r.Contains("GuideRateOffsetY"));
        preview.Groups.ShouldNotContain(g => g.Group == ImportGroup.Site);
    }

    [Fact]
    public void The_import_is_logged()
    {
        var preview = Preview();

        Import.Apply(preview, [ImportGroup.Site]);

        var log = string.Join("\n", _log.Lines);
        log.ShouldContain(preview.Source.Path);
        log.ShouldContain("1.0.0.0");
        log.ShouldContain("Site");
        log.ShouldContain("Latitude: not set -> -33.5");
        log.ShouldContain("SkyTelescope.FocalLength");
    }
}
