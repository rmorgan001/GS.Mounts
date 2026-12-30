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
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A mount's settings and the server's, written to JSON files and read back.</summary>
public sealed class SettingsFilesTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly SettingsService _settings;
    private readonly SiteManager _sites;
    private readonly HashSet<int> _connected = [];

    public SettingsFilesTests()
    {
        _settings = new SettingsService(_folder.File("data"));
        _sites = new SiteManager(_folder.File("data"), _settings);
    }

    public void Dispose() => _folder.Dispose();

    private SettingsFiles Files => new(_settings, ["Simulator"], _connected.Contains, _sites);

    private static SlotSettings Mount(int slot) => new()
    {
        Slot = slot, DriverId = "Simulator", DisplayName = "EQ6-R", Site = new ObservingSite(-33.5, 151.25, 42),
        Voice = true, VoiceName = "George", VoiceVolume = 70, SyncLimitDegrees = 20,
        MoveRates = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1],
        Park = new ParkSettings
        {
            Name = "Roof", Positions = [new ParkPosition("Roof", new(10, 20))], AtPark = false
        },
        ControlMode = ControlMode.Shared,
        DriverSettings = new JsonObject { ["maximumRate"] = 6 }
    };

    private static string Without(SlotSettings s) =>
        s.DisplayName + s.VoiceName + s.VoiceVolume + s.SyncLimitDegrees + string.Join(',', s.MoveRates)
        + s.Park.Name + string.Join(',', s.Park.Positions.Select(p => p.Name + p.Position)) + s.ControlMode
        + s.Site?.Custom?.LatitudeDeg + s.DriverSettings["maximumRate"];

    // ---- A mount ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_mount_s_file_gives_any_slot_the_same_settings(int target)
    {
        _settings.UpdateSlot(1, Mount(1));
        var original = Without(_settings.GetSlot(1));
        var file = Files.ExportSlot(1);
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1 });

        Files.ImportSlot(target, file);

        var read = _settings.GetSlot(target);
        read.Slot.ShouldBe(target);
        Without(read).ShouldBe(original);
        (read.DisplayName, read.VoiceVolume, read.DriverId).ShouldBe(("EQ6-R", 70, "Simulator"));
        read.Park.Positions.Single().Position.ShouldBe(new AxisPosition(10, 20));
        read.Site!.Custom!.LatitudeDeg.ShouldBe(-33.5);
        ((int)read.DriverSettings["maximumRate"]!).ShouldBe(6);
    }

    [Fact]
    public void The_file_says_what_it_is()
    {
        _settings.UpdateSlot(2, Mount(2));

        var file = JsonNode.Parse(Files.ExportSlot(2))!;

        ((string)file["type"]!).ShouldBe("GreenSwampMounts.Mount");
        ((int)file["version"]!).ShouldBe(1);
        ((string)file["slot"]!["displayName"]!).ShouldBe("EQ6-R");
    }

    // Its positions were made for the site that comes with them. Noted at once, as the server does when it starts: a
    // site changed before the next start or connection would otherwise be taken as the one they were made for.
    [Theory]
    [InlineData("GermanPolar", null)]
    [InlineData("Polar", -33.5)]
    public void A_file_that_does_not_say_which_side_of_the_equator_its_positions_are_for_has_it_noted(
        string type, double? latitude)
    {
        _settings.UpdateSlot(1, Mount(1) with { DriverSettings = new JsonObject { ["mountType"] = type } });
        var file = Files.ExportSlot(1);
        JsonNode.Parse(file)!["slot"]!["park"]!["south"].ShouldBeNull();

        Files.ImportSlot(2, file);

        var read = _settings.GetSlot(2);
        (read.Park.South, read.Park.Latitude).ShouldBe((true, latitude));
        // Moved north on the Setup page, the turn is owed.
        HemisphereTurn.Owed(read with { Site = new ObservingSite(40, 151.25, 42) }, 40).ShouldBeTrue();
        HemisphereTurn.MadeFor(read, 40).ShouldBeLessThan(0);
    }

    [Fact]
    public void A_file_that_says_which_side_its_positions_are_for_keeps_what_it_says()
    {
        // Made in the north, moved south, and not connected since: the turn it owes is still owed.
        _settings.UpdateSlot(1, Mount(1) with { Park = Mount(1).Park with { South = false } });

        Files.ImportSlot(2, Files.ExportSlot(1));

        _settings.GetSlot(2).Park.South.ShouldBe(false);
    }

    // Whether a mount is parked is where it is now, not a choice to be carried about.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Whether_the_mount_is_parked_stays_as_it_is(bool now, bool inFile)
    {
        _settings.UpdateSlot(1, Mount(1) with { Park = Mount(1).Park with { AtPark = inFile } });
        var file = Files.ExportSlot(1);
        _settings.UpdateSlot(1, s => s with { Park = s.Park with { AtPark = now } });

        Files.ImportSlot(1, file);

        _settings.GetSlot(1).Park.AtPark.ShouldBe(now);
    }

    // The review of 2026-12-24: what the step count counts from, and how far syncs have moved it, say how the mount
    // stands now. A file's are from when it was written, and would put an old curve in step at the wrong phase. What
    // has ended this mount's step counts is its own as well: the file's happened to the mount it was written from.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void What_the_step_count_counts_from_stays_as_it_is(int target)
    {
        _settings.UpdateSlot(1, Mount(1) with
        {
            Pec = new PecSettings
            {
                Model = "Mine", Gain = 0.8, Lineage = "run:file", StepOffset = 100,
                LineagesEnded = [new("run:theirs", PecLineageEnding.ReSync)]
            }
        });
        var file = Files.ExportSlot(1);
        // Since the file was written: syncs, and a connection that was not parked.
        _settings.UpdateSlot(target, s => s with
        {
            Pec = s.Pec with
            {
                Lineage = "run:now", StepOffset = 2500, Gain = 1,
                LineagesEnded = [new("run:mine", PecLineageEnding.NotParked)]
            }
        });

        Files.ImportSlot(target, file);

        var pec = _settings.GetSlot(target).Pec;
        (pec.Lineage, pec.StepOffset).ShouldBe(("run:now", 2500L));
        pec.LineagesEnded.ShouldBe([new PecLineageEnd("run:mine", PecLineageEnding.NotParked)]);
        // The choices are the file's.
        (pec.Model, pec.Gain).ShouldBe(("Mine", 0.8));
    }

    // ---- A position called Default, from before the name was the built-in one's --------------------------------

    private string OldFile(Action<JsonNode>? change = null)
    {
        _settings.UpdateSlot(1, Mount(1));
        var file = JsonNode.Parse(Files.ExportSlot(1))!;
        file["slot"]!["park"]!["positions"]![0]!["name"] = "Default";
        file["slot"]!["park"]!["name"] = "Default";
        change?.Invoke(file["slot"]!);
        return file.ToJsonString();
    }

    [Fact]
    public void A_whole_file_with_a_saved_Default_is_moved()
    {
        Files.ImportSlot(2, OldFile(slot =>
        {
            slot["limitActions"] = new JsonObject { ["meridian"] = "park", ["meridianPark"] = "Default" };
            slot["watchdog"] = new JsonObject { ["parkName"] = "Default" };
        }));

        var read = _settings.GetSlot(2);
        read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        read.Park.Name.ShouldBe("Default1");
        read.LimitActions.MeridianPark.ShouldBe("Default1");
        read.Watchdog.ParkName.ShouldBe("Default1");
    }

    [Fact]
    public void A_parked_mounts_own_older_file_is_taken()
    {
        var file = OldFile();
        _settings.UpdateSlot(1, Mount(1) with
        {
            Park = new ParkSettings { Positions = [new("Default1", new(10, 20))], Name = "Default1", AtPark = true }
        });

        Files.ImportSlot(1, file);

        var read = _settings.GetSlot(1);
        read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        read.Park.Name.ShouldBe("Default1");
        read.Park.AtPark.ShouldBeTrue();
    }

    // Another spelling names none of the file's positions, as "Garage" does, and not the built-in one.
    [Theory]
    [InlineData("Garage")]
    [InlineData("default")]
    public void A_whole_file_whose_limit_or_watchdog_names_none_of_its_positions_is_refused(string named)
    {
        var limit = OldFile(slot => slot["limitActions"] = new JsonObject
        {
            ["horizon"] = "park", ["horizonPark"] = named
        });
        var watchdog = OldFile(slot => slot["watchdog"] = new JsonObject { ["parkName"] = named });

        Should.Throw<SettingsException>(() => Files.ImportSlot(2, limit)).Message.ShouldContain(
            $"The horizon limit parks at {named}, which is not a saved park position");
        Should.Throw<SettingsException>(() => Files.ImportSlot(2, watchdog)).Message.ShouldContain(
            $"The watchdog parks at {named}, which is not a saved park position");
        _settings.GetSlot(2).IsConfigured.ShouldBeFalse();
    }

    private int Roof() => _sites.Create(new SiteInput("Observatory", -33.5, 151.25, 42, 20)).Id;

    [Fact]
    public void A_saved_site_travels_as_its_values_and_is_linked_again_where_it_matches()
    {
        var id = Roof();
        _settings.UpdateSlot(1, Mount(1) with { Site = SlotSite.LinkedTo(id) });
        var file = Files.ExportSlot(1);
        JsonNode.Parse(file)!["savedSite"]!.ToString().ShouldBe("Observatory");

        Files.ImportSlot(2, file);

        _settings.GetSlot(2).Site.ShouldBe(SlotSite.LinkedTo(id));
    }

    [Fact]
    public void A_site_unknown_here_becomes_the_mount_s_own_values()
    {
        var id = Roof();
        _settings.UpdateSlot(1, Mount(1) with { Site = SlotSite.LinkedTo(id) });
        var file = Files.ExportSlot(1).Replace("\"savedSite\": \"Observatory\"", "\"savedSite\": \"Elsewhere\"");

        Files.ImportSlot(2, file);

        var site = _settings.GetSlot(2).Site!;
        site.Mode.ShouldBe(SiteMode.Custom);
        (site.Custom!.LatitudeDeg, site.Custom.ElevationM).ShouldBe((-33.5, 42));
        site.Custom.Name.ShouldBe("Elsewhere");
    }

    [Fact]
    public void A_site_unknown_here_brings_its_horizon()
    {
        var id = _sites.Create(new SiteInput("Observatory", -33.5, 151.25, 42, Horizon: [new(90, 20)])).Id;
        _settings.UpdateSlot(1, Mount(1) with { Site = SlotSite.LinkedTo(id) });
        var file = Files.ExportSlot(1).Replace("\"savedSite\": \"Observatory\"", "\"savedSite\": \"Elsewhere\"");

        Files.ImportSlot(2, file);

        _sites.HorizonAltitude(_settings.GetSlot(2).Site, 90).ShouldBe(20);
    }

    // A horizon that cannot be used goes alone: the place stays.
    [Fact]
    public void A_horizon_that_cannot_be_used_is_named_apart_from_the_site()
    {
        var slot = Mount(1) with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 48, LongitudeDeg = 11, Horizon = [new(90, 120)] })
        };

        SettingsValidator.Check(slot).ShouldHaveSingleItem().Path.ShouldBe("site.custom.horizon");
    }

    [Fact]
    public void Nothing_is_imported_into_a_connected_mount()
    {
        _settings.UpdateSlot(1, Mount(1));
        var file = Files.ExportSlot(1);
        _connected.Add(2);

        Should.Throw<SettingsException>(() => Files.ImportSlot(2, file)).Message.ShouldContain("Disconnect GS Mount 2");

        _settings.GetSlot(2).IsConfigured.ShouldBeFalse();
    }

    [Theory]
    [InlineData("not json", "cannot be read")]
    [InlineData("[1,2]", "not a GS Mounts")]
    [InlineData("{\"type\":\"GreenSwampMounts.Server\",\"version\":1,\"server\":{}}", "not a mount")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":2,\"slot\":{}}", "newer")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1}", "no settings")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"voiceVolume\":\"loud\"}}", "cannot be read")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"voiceVolume\":500}}", "volume")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"park\":null}}", "park")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"driverId\":\"Unheard\"}}", "not installed")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"park\":{\"positions\":[{\"name\":\"Roof\",\"position\":{\"axis1Degrees\":3600}}]}}}", "within 360")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{\"homePosition\":{\"axis2Degrees\":-361}}}", "within 360")]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{},\"savedSite\":5}", "not text")]
    public void A_file_that_cannot_be_used_changes_nothing_and_says_why(string file, string why)
    {
        _settings.UpdateSlot(1, Mount(1));
        var before = Files.ExportSlot(1);

        Should.Throw<SettingsException>(() => Files.ImportSlot(1, file)).Message.ShouldContain(why);

        Files.ExportSlot(1).ShouldBe(before);
    }

    // A driver whose settings once called the maximum rate "speed".
    private sealed class Renamed : IDriverSettingsSchema
    {
        private sealed class Step : ISettingsMigration
        {
            public int From => 1;

            public void Apply(JsonObject settings)
            {
                settings["maximumRate"] = settings["speed"]!.DeepClone();
                settings.Remove("speed");
            }
        }

        private sealed class NoFields : IDriverSettingsDescriptor
        {
            public string DriverId => "Simulator";
            public IReadOnlyList<DriverSettingField> Fields => [];
        }

        public string DriverId => "Simulator";
        public IDriverSettingsDescriptor Settings { get; } = new NoFields();
        public void Validate(SlotSettings slot) { }
        public int SettingsVersion => 2;
        public IReadOnlyList<ISettingsMigration> SettingsMigrations => [new Step()];
    }

    [Fact]
    public void An_older_file_s_driver_settings_are_brought_up_to_date()
    {
        _settings.UpdateSlot(1, Mount(1) with { DriverSettings = new JsonObject { ["version"] = 1, ["speed"] = 7 } });
        var file = Files.ExportSlot(1);

        new SettingsFiles(_settings, ["Simulator"], _connected.Contains, _sites, [new Renamed()]).ImportSlot(2, file);

        var read = _settings.GetSlot(2).DriverSettings;
        ((int)read["maximumRate"]!, (int)read["version"]!, read.ContainsKey("speed")).ShouldBe((7, 2, false));
    }

    // ---- The site before a program's push ----------------------------------------------------------------

    private static SlotSite Copy(int? before) =>
        SlotSite.Of(new CustomSite { LatitudeDeg = 48, LongitudeDeg = 11 }) with { SiteBefore = before };

    // Read as a restart reads it: by a new service, from the file.
    private int? SiteBeforeAfterARestart() => new SettingsService(_folder.File("data")).GetSlot(1).Site!.SiteBefore;

    [Fact]
    public void The_site_before_a_push_survives_a_restart()
    {
        _settings.UpdateSlot(1, Mount(1) with { Site = Copy(7) });
        SiteBeforeAfterARestart().ShouldBe(7);

        _settings.UpdateSlot(1, s => s with { Site = Copy(null) });

        SiteBeforeAfterARestart().ShouldBeNull();
    }

    [Fact]
    public void A_file_without_a_site_before_reads_as_none()
    {
        _settings.UpdateSlot(1, Mount(1) with { Site = Copy(null) });
        var path = Path.Combine(_folder.File("data"), "settings.json");
        var file = JsonNode.Parse(File.ReadAllText(path))!;
        var site = file["slots"]!.AsArray().Single(s => (int)s!["slot"]! == 1)!["site"]!.AsObject();
        site.Remove("siteBefore");
        File.WriteAllText(path, file.ToJsonString());

        SiteBeforeAfterARestart().ShouldBeNull();
    }

    // A saved site's number means nothing elsewhere.
    [Fact]
    public void A_mount_file_does_not_carry_the_number_of_the_site_before()
    {
        _settings.UpdateSlot(1, Mount(1) with { Site = Copy(7) });

        var file = JsonNode.Parse(Files.ExportSlot(1))!;

        file["slot"]!["site"]!["siteBefore"].ShouldBeNull();
        file["slot"]!["site"]!["siteBefore"] = 7;
        Files.ImportSlot(2, file.ToJsonString());
        _settings.GetSlot(2).Site!.SiteBefore.ShouldBeNull();
    }

    // ---- The server ------------------------------------------------------------------------------------

    [Fact]
    public void The_server_s_file_gives_its_settings_back_without_the_access_code()
    {
        _settings.UpdateServer(_settings.Server with
        {
            Language = "de-DE", KestrelPort = 6001, AccessCodeHash = "secret-hash",
            Logging = new MonitorSettings { Types = [MonitorType.Debug], LogMonitor = true }
        });
        var file = Files.ExportServer();
        file.ShouldNotContain("secret-hash");
        _settings.UpdateServer(_settings.Server with
        {
            Language = "en-US", KestrelPort = 5050, AccessCodeHash = "kept", Logging = new MonitorSettings()
        });

        Files.ImportServer(file);

        var server = _settings.Server;
        (server.Language, server.KestrelPort, server.AccessCodeHash).ShouldBe(("de-DE", 6001, "kept"));
        server.Logging.LogMonitor.ShouldBeTrue();
        server.Logging.Types.ShouldBe([MonitorType.Debug]);
    }

    [Theory]
    [InlineData("{\"type\":\"GreenSwampMounts.Mount\",\"version\":1,\"slot\":{}}", "not the server")]
    [InlineData("{\"type\":\"GreenSwampMounts.Server\",\"version\":1,\"server\":{\"kestrelPort\":0}}", "port")]
    [InlineData("{\"type\":\"GreenSwampMounts.Server\",\"version\":1,\"server\":{\"logging\":null}}", "monitor")]
    public void A_server_file_that_cannot_be_used_changes_nothing(string file, string why)
    {
        Should.Throw<SettingsException>(() => Files.ImportServer(file)).Message.ShouldContain(why);

        _settings.Server.KestrelPort.ShouldBe(5050);
    }
}
