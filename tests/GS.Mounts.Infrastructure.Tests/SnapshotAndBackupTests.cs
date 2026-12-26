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
using System.IO.Compression;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Support snapshots (spec section 14.1.5) and the settings backups (14.1.2).</summary>
public sealed class SnapshotAndBackupTests : IDisposable
{
    private sealed class Step(int from) : ISettingsMigration
    {
        public int From => from;
        public void Apply(JsonObject root) { }
    }

    private readonly TempDirectory _data = new();
    private readonly TempDirectory _root = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly List<(bool Failed, string Message)> _log = [];

    public void Dispose()
    {
        _data.Dispose();
        _root.Dispose();
    }

    private SnapshotService Service(Func<string?>? ascom = null) => new(
        _data.Path, _root.Path,
        new SnapshotEnvironment("1.2.3", "Windows test", ".NET test", ascom ?? (() => "7.1")),
        (failed, message) =>
        {
            lock (_log) _log.Add((failed, message));
        }, _time);

    private void Data(string settings = """
        { "schemaVersion": 2, "server": { "kestrelPort": 5050, "accessCodeHash": "SECRET" },
          "slots": [ { "slot": 1, "driverId": "Simulator", "site": { "latitudeDeg": 51.5 } },
                     { "slot": 3, "driverId": "SkyWatcher", "extra": { "AccessCodeHash": "SECRET2" } } ] }
        """, string sites = """{ "schemaVersion": 1, "sites": [ { "id": 1, "latitudeDeg": -33.9 } ] }""")
    {
        File.WriteAllText(_data.File("settings.json"), settings);
        File.WriteAllText(_data.File("sites.json"), sites);
    }

    private static JsonNode Json(string folder, string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;

    private string[] Taken() => [.. Directory.GetDirectories(Path.Combine(_root.Path, "BackupSettings"))
        .Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("startup")]
    [InlineData("save")]
    [InlineData("migration")]
    [InlineData("shutdown")]
    [InlineData("support")]
    public void A_snapshot_holds_the_files_and_a_manifest_and_is_copied_to_Latest(string trigger)
    {
        Data();
        using var service = Service();

        var made = service.Take(trigger)!;

        var stamp = _time.GetLocalNow().ToString("yyyy-MM-dd_HHmmss");
        Path.GetFileName(made).ShouldBe($"{stamp}_{trigger}");
        foreach (var folder in new[] { made, service.Latest })
        {
            Directory.GetFiles(folder).Select(Path.GetFileName).Order()
                .ShouldBe(["manifest.json", "settings.json", "sites.json"]);
            var manifest = Json(folder, "manifest.json");
            manifest["appVersion"]!.GetValue<string>().ShouldBe("1.2.3");
            manifest["settingsSchemaVersion"]!.GetValue<int>().ShouldBe(2);
            manifest["sitesSchemaVersion"]!.GetValue<int>().ShouldBe(1);
            manifest["trigger"]!.GetValue<string>().ShouldBe(trigger);
            manifest["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T10:00:00");
            manifest["windowsVersion"]!.GetValue<string>().ShouldBe("Windows test");
            manifest["dotNetVersion"]!.GetValue<string>().ShouldBe(".NET test");
            manifest["ascomPlatformVersion"]!.GetValue<string>().ShouldBe("7.1");
            manifest["slots"]!.AsArray().Select(s => $"{s!["slot"]}:{s["driverId"]}")
                .ShouldBe(["1:Simulator", "3:SkyWatcher"]);
        }
    }

    [Fact]
    public void The_access_code_hash_is_never_copied_and_site_coordinates_are()
    {
        Data();
        var before = File.ReadAllText(_data.File("settings.json"));
        using var service = Service();

        var made = service.Take("support")!;

        foreach (var file in Directory.GetFiles(_root.Path, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            text.ShouldNotContain("SECRET", Case.Sensitive, file);
            text.ShouldNotContain("accessCodeHash", Case.Insensitive, file);
        }
        Json(made, "settings.json")["slots"]![0]!["site"]!["latitudeDeg"]!.GetValue<double>().ShouldBe(51.5);
        Json(made, "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(-33.9);
        File.ReadAllText(_data.File("settings.json")).ShouldBe(before);
    }

    [Fact]
    public void A_file_that_cannot_be_cleared_of_the_code_is_left_out()
    {
        Data(settings: """{ "server": { "accessCodeHash": "SECRET" """);
        using var service = Service();

        var made = service.Take("startup")!;

        File.Exists(Path.Combine(made, "settings.json")).ShouldBeFalse();
        File.Exists(Path.Combine(made, "sites.json")).ShouldBeTrue();
        _log.ShouldContain(e => e.Failed && e.Message.Contains("settings.json is left out"));
    }

    [Fact]
    public void Saves_are_snapshotted_once_when_they_pause_for_five_seconds()
    {
        Data();
        using var service = Service();

        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(4));
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(4));
        Directory.Exists(service.Snapshots).ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(1));

        Taken().ShouldHaveSingleItem().ShouldEndWith("_save");
        _time.Advance(TimeSpan.FromMinutes(1));
        Taken().Length.ShouldBe(1);
    }

    [Fact]
    public void A_save_still_waiting_is_snapshotted_as_the_server_closes()
    {
        Data();
        var service = Service();
        service.Saved();

        service.Dispose();

        Taken().ShouldHaveSingleItem().ShouldEndWith("_save");
    }

    [Fact]
    public void Nothing_is_taken_for_a_save_once_disposed()
    {
        Data();
        var service = Service();

        service.Dispose();
        service.Saved();
        _time.Advance(TimeSpan.FromMinutes(1));

        Directory.Exists(service.Snapshots).ShouldBeFalse();
    }

    // The owner's first run of ConformU, 2026-12-25, used up 16 of the 20 copies in 40 minutes: one for each
    // connection, sync, park and unpark, which the server saves for its own bookkeeping, and four for saves that
    // altered nothing.
    private static string Kept(
        double gain = 1, string lineage = "run:one", long offset = 0, string ended = "", bool atPark = false) => $$"""
        { "schemaVersion": 3, "server": { "kestrelPort": 5050, "accessCodeHash": "SECRET" },
          "slots": [ { "slot": 1, "driverId": "Simulator",
            "park": { "name": "Park Home", "atPark": {{(atPark ? "true" : "false")}} },
            "pec": { "gain": {{gain.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
                     "lineage": "{{lineage}}", "stepOffset": {{offset}}, "lineagesEnded": [{{ended}}] } } ] }
        """;

    [Fact]
    public void A_save_that_altered_nothing_takes_no_copy()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Taken().ShouldHaveSingleItem().ShouldEndWith("_startup");
        Json(service.Latest, "manifest.json")["trigger"]!.GetValue<string>().ShouldBe("startup");
    }

    [Theory]
    [InlineData("offset")]
    [InlineData("lineage")]
    [InlineData("parked")]
    public void A_save_of_the_server_s_own_bookkeeping_takes_no_copy_and_brings_Latest_up_to_date(string what)
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        Data(what switch
        {
            "offset" => Kept(offset: 35930),
            "lineage" => Kept(lineage: "run:two", ended: """{ "lineage": "run:one", "why": "notParked" }"""),
            _ => Kept(atPark: true)
        });
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Taken().ShouldHaveSingleItem().ShouldEndWith("_startup");
        var slot = Json(service.Latest, "settings.json")["slots"]![0]!;
        var seen = what switch
        {
            "offset" => slot["pec"]!["stepOffset"]!.GetValue<long>() == 35930,
            "lineage" => slot["pec"]!["lineage"]!.GetValue<string>() == "run:two"
                         && slot["pec"]!["lineagesEnded"]!.AsArray().Count == 1,
            _ => slot["park"]!["atPark"]!.GetValue<bool>()
        };
        seen.ShouldBeTrue();
        Json(service.Latest, "settings.json")["server"]!["accessCodeHash"].ShouldBeNull();
        Directory.GetDirectories(service.Snapshots, ".tmp-*").ShouldBeEmpty();
    }

    [Fact]
    public void A_save_of_a_setting_is_copied_whatever_bookkeeping_went_with_it()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        Data(Kept(gain: .8, offset: 35930, atPark: true));
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Taken().Length.ShouldBe(2);
        Taken()[1].ShouldEndWith("_save");
        Json(service.Latest, "settings.json")["slots"]![0]!["pec"]!["gain"]!.GetValue<double>().ShouldBe(.8);
    }

    [Fact]
    public void A_change_of_the_sites_is_copied()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        Data(Kept(), """{ "schemaVersion": 1, "sites": [ { "id": 1, "latitudeDeg": 51.5 } ] }""");
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Taken().Length.ShouldBe(2);
    }

    // With the file as the server itself writes it: the names it gives the bookkeeping are the names left out.
    [Fact]
    public void What_the_server_saves_of_a_sync_a_connection_and_a_park_takes_no_copy()
    {
        var settings = new SettingsService(_data.Path, []);
        settings.Save(new SlotSettings { Slot = 1, DisplayName = "first", Pec = new PecSettings { Lineage = "run:one" } });
        using var service = Service();
        service.Take("startup");

        settings.UpdateSlot(1, s => s with
        {
            Pec = s.Pec.CountingFrom("run:two", PecLineageEnding.NotParked) with { StepOffset = 35930 },
            Park = s.Park with { AtPark = !s.Park.AtPark }
        });
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));
        Taken().ShouldHaveSingleItem().ShouldEndWith("_startup");

        settings.UpdateSlot(1, s => s with { DisplayName = "second" });
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));
        Taken().Length.ShouldBe(2);
    }

    [Fact]
    public void The_last_twenty_are_kept_and_other_folders_are_left()
    {
        Data();
        using var service = Service();
        var other = Directory.CreateDirectory(Path.Combine(service.Snapshots, "my own notes")).FullName;

        for (var i = 0; i < SnapshotService.Kept + 3; i++)
        {
            service.Take("save").ShouldNotBeNull();
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        var kept = Taken().Where(n => n.EndsWith("_save")).ToArray();
        kept.Length.ShouldBe(20);
        kept[0].ShouldContain(_time.GetLocalNow().AddSeconds(-20).ToString("HHmmss"));
        Directory.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void Copies_kept_under_the_earlier_folder_name_are_moved_to_the_new_one()
    {
        Data();
        Directory.CreateDirectory(Path.Combine(_root.Path, "Snapshots", "2026-01-01_000000_save"));
        Directory.CreateDirectory(Path.Combine(_root.Path, "Latest"));
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Taken().ShouldContain("2026-01-01_000000_save");
        Directory.Exists(Path.Combine(_root.Path, "Snapshots")).ShouldBeFalse();
        Directory.Exists(Path.Combine(_root.Path, "Latest")).ShouldBeFalse();
    }

    [Fact]
    public void Two_in_one_second_are_both_kept()
    {
        Data();
        using var service = Service();

        service.Take("save");
        service.Take("save");

        Taken().Length.ShouldBe(2);
    }

    [Fact]
    public void Latest_is_replaced_whole()
    {
        Data();
        using var service = Service();
        service.Take("startup");
        File.WriteAllText(Path.Combine(service.Latest, "stale.txt"), "from before");
        File.Delete(_data.File("sites.json"));

        service.Take("save");

        Directory.GetFiles(service.Latest).Select(Path.GetFileName).Order()
            .ShouldBe(["manifest.json", "settings.json"]);
        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).Order().ShouldBe(["BackupSettings", "LatestSettings"]);
    }

    [Fact]
    public void A_Latest_that_cannot_be_replaced_stays_as_it_was_and_the_snapshot_stands()
    {
        Data();
        using var service = Service();
        service.Take("startup");
        var before = File.ReadAllText(Path.Combine(service.Latest, "manifest.json"));

        using (File.Open(Path.Combine(service.Latest, "manifest.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("save").ShouldNotBeNull();

        File.ReadAllText(Path.Combine(service.Latest, "manifest.json")).ShouldBe(before);
        _log.ShouldContain(e => e.Failed && e.Message.Contains("newest copy"));
    }

    [Fact]
    public void A_snapshot_that_fails_is_logged_leaves_nothing_and_throws_nothing()
    {
        Data();
        using var service = Service();
        using (File.Open(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("save").ShouldBeNull();

        Taken().ShouldBeEmpty();
        _log.ShouldContain(e => e.Failed && e.Message.StartsWith("Snapshot (save) failed"));
    }

    [Fact]
    public void An_ASCOM_version_that_cannot_be_read_does_not_stop_the_snapshot()
    {
        Data();
        using var service = Service(() => throw new UnauthorizedAccessException("no"));

        var made = service.Take("startup")!;

        Json(made, "manifest.json")["ascomPlatformVersion"].ShouldBeNull();
    }

    [Fact]
    public void A_package_holds_Latest_and_two_days_of_logs_the_live_view_s_among_them()
    {
        Data();
        using var service = Service();
        using var logs = new TempDirectory();
        void Log(string name, double daysOld)
        {
            File.WriteAllText(logs.File(name), name);
            File.SetLastWriteTimeUtc(logs.File(name), _time.GetUtcNow().UtcDateTime.AddDays(-daysOld));
        }
        Log("GSSessionLog2026-11-28-10.txt", 0);
        Log("GSErrorLog2026-11-27-09.txt", 1.5);
        Log("GSLiveLog2026-11-28-09.txt", 0.5);
        Log("GSLiveLog2026-11-25-09.txt", 3);
        Log("notes.txt", 0);

        string path;
        // The log of this run is still being written.
        using (new FileStream(logs.File("GSSessionLog2026-11-28-10.txt"), FileMode.Append, FileAccess.Write,
                   FileShare.Read))
            path = service.Package(logs.Path);

        Path.GetDirectoryName(path).ShouldBe(_root.Path);
        Path.GetFileName(path)
            .ShouldBe($"GS.Mounts-Support-{_time.GetLocalNow():yyyyMMdd-HHmmss}.zip");
        using var zip = ZipFile.OpenRead(path);
        zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ShouldBe(
        [
            "LatestSettings/manifest.json", "LatestSettings/settings.json", "LatestSettings/sites.json",
            "Logs/GSErrorLog2026-11-27-09.txt", "Logs/GSLiveLog2026-11-28-09.txt", "Logs/GSSessionLog2026-11-28-10.txt"
        ]);
        using var reader = new StreamReader(zip.GetEntry("LatestSettings/settings.json")!.Open());
        reader.ReadToEnd().ShouldNotContain("SECRET");
    }

    // ---- The version line -------------------------------------------------------------------------------

    private string Text(string name) => File.ReadAllText(_data.File(name));

    [Fact]
    public void A_save_writes_the_running_version_beside_the_format_number()
    {
        var settings = new SettingsService(_data.Path, appVersion: "0.1.14");
        // A file is not made only to carry the line.
        File.Exists(_data.File("settings.json")).ShouldBeFalse();

        settings.UpdateServer(settings.Server with { KestrelPort = 5051 });

        Json(_data.Path, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        Json(_data.Path, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(SettingsService.CurrentVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData(""", "appVersion": "0.1.13" """)]
    [InlineData(""", "appVersion": 14 """)]
    public void A_file_that_carries_another_version_carries_this_one_after_a_start(string line)
    {
        var old = $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}}{{line}}, "mark": "kept" }""";
        File.WriteAllText(_data.File("settings.json"), old);
        var upgrades = 0;

        _ = new SettingsService(_data.Path, upgrading: () => upgrades++, appVersion: "0.1.14");

        Json(_data.Path, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        Json(_data.Path, "settings.json")["mark"]!.GetValue<string>().ShouldBe("kept");
        // No change of format, so nothing is kept as before an upgrade.
        upgrades.ShouldBe(0);
        Backups().ShouldBe(["settings.json.bak"]);
        Text("settings.json.bak").ShouldBe(old);
    }

    [Fact]
    public void A_file_that_already_carries_this_version_is_not_written_at_a_start()
    {
        // Written on one line, which no save does, and with no backup, which every save of a file leaves.
        var text = $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}}, "appVersion": "0.1.14" }""";
        File.WriteAllText(_data.File("settings.json"), text);

        _ = new SettingsService(_data.Path, appVersion: "0.1.14");

        Text("settings.json").ShouldBe(text);
        Backups().ShouldBeEmpty();
    }

    [Fact]
    public void A_file_in_a_newer_format_keeps_the_version_line_it_has()
    {
        var text = $$"""{ "schemaVersion": {{SettingsService.CurrentVersion + 1}}, "appVersion": "9.0.0" }""";
        File.WriteAllText(_data.File("settings.json"), text);

        var settings = new SettingsService(_data.Path, appVersion: "0.1.14");

        settings.IsReadOnly.ShouldBeTrue();
        Text("settings.json").ShouldBe(text);
        Backups().ShouldBeEmpty();
    }

    [Fact]
    public void A_file_recovered_from_its_backup_carries_the_running_version()
    {
        File.WriteAllText(_data.File("settings.json"), "{ not json");
        File.WriteAllText(_data.File("settings.json.bak"),
            $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}}, "appVersion": "0.1.13", "mark": "backup" }""");

        _ = new SettingsService(_data.Path, appVersion: "0.1.14");

        Json(_data.Path, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        // Only the backup held this, so it is the backup that was recovered and not the defaults.
        Json(_data.Path, "settings.json")["mark"]!.GetValue<string>().ShouldBe("backup");
    }

    [Fact]
    public void With_no_version_given_no_line_is_written()
    {
        var text = $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}} }""";
        File.WriteAllText(_data.File("settings.json"), text);

        var settings = new SettingsService(_data.Path);

        Text("settings.json").ShouldBe(text);
        Backups().ShouldBeEmpty();

        settings.UpdateServer(settings.Server with { KestrelPort = 5051 });

        Json(_data.Path, "settings.json")["appVersion"].ShouldBeNull();
    }

    [Fact]
    public void The_sites_file_carries_the_line_too()
    {
        var settings = new SettingsService(_data.Path, appVersion: "0.1.14");
        var old = """{ "schemaVersion": 1, "appVersion": "0.1.13", "sites": [] }""";
        File.WriteAllText(_data.File("sites.json"), old);

        var sites = new Sites.SiteManager(_data.Path, settings, appVersion: "0.1.14");

        Json(_data.Path, "sites.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        Backups().ShouldBe(["sites.json.bak"]);
        sites.Create(new Abstractions.Sites.SiteInput("Here", 51, 0, 10, 10));
        Json(_data.Path, "sites.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        Json(_data.Path, "sites.json")["schemaVersion"]!.GetValue<int>().ShouldBe(Sites.SiteManager.CurrentVersion);
    }

    // ---- Backups ----------------------------------------------------------------------------------------

    private SettingsService Upgraded(int to, Action? upgrading = null) => new(
        _data.Path, [], to, [.. Enumerable.Range(1, to - 1).Select(v => (ISettingsMigration)new Step(v))], upgrading);

    private string[] Backups() => [.. Directory.GetFiles(_data.Path, "*.bak").Select(f => Path.GetFileName(f)!)
        .Order(StringComparer.Ordinal)];

    [Fact]
    public void The_json_bak_is_the_previous_save_and_a_save_leaves_the_upgrade_copy_alone()
    {
        File.WriteAllText(_data.File("settings.json"), """{ "schemaVersion": 1, "mark": "old" }""");
        var settings = Upgraded(2);
        var upgrade = File.ReadAllText(_data.File("settings.v1.bak"));

        settings.Save(new SlotSettings { Slot = 1, DisplayName = "first" });
        var first = File.ReadAllText(_data.File("settings.json"));
        settings.Save(new SlotSettings { Slot = 1, DisplayName = "second" });

        File.ReadAllText(_data.File("settings.json.bak")).ShouldBe(first);
        File.ReadAllText(_data.File("settings.v1.bak")).ShouldBe(upgrade);
        upgrade.ShouldContain("\"schemaVersion\": 1");
    }

    [Fact]
    public void An_upgrade_is_announced_before_the_file_changes()
    {
        const string old = """{ "schemaVersion": 1 }""";
        File.WriteAllText(_data.File("settings.json"), old);
        var seen = new List<string>();

        Upgraded(2, () => seen.Add(File.ReadAllText(_data.File("settings.json"))));
        Upgraded(2, () => seen.Add("again"));

        seen.ShouldBe([old]);
    }

    [Fact]
    public void Only_the_last_three_upgrade_copies_are_kept()
    {
        File.WriteAllText(_data.File("settings.json"), """{ "schemaVersion": 1 }""");

        for (var version = 2; version <= 6; version++) Upgraded(version);

        Backups().Where(n => n.StartsWith("settings.v"))
            .ShouldBe(["settings.v3.bak", "settings.v4.bak", "settings.v5.bak"]);
        Backups().ShouldContain("settings.json.bak");
    }

    [Fact]
    public void The_copy_just_made_is_kept_even_if_older_ones_have_higher_numbers()
    {
        foreach (var n in new[] { 7, 8, 9 }) File.WriteAllText(_data.File($"settings.v{n}.bak"), "{}");
        File.WriteAllText(_data.File("settings.json"), """{ "schemaVersion": 1 }""");

        Upgraded(2);

        Backups().Where(n => n.StartsWith("settings.v"))
            .ShouldBe(["settings.v1.bak", "settings.v8.bak", "settings.v9.bak"]);
    }

    [Fact]
    public void A_damaged_file_is_recovered_from_the_previous_save_before_any_upgrade_copy()
    {
        File.WriteAllText(_data.File("settings.json.bak"),
            """{ "schemaVersion": 2, "slots": [ { "slot": 1, "displayName": "previous" } ] }""");
        File.SetLastWriteTimeUtc(_data.File("settings.json.bak"), DateTime.UtcNow.AddDays(-5));
        File.WriteAllText(_data.File("settings.v1.bak"),
            """{ "schemaVersion": 2, "slots": [ { "slot": 1, "displayName": "upgrade" } ] }""");
        File.WriteAllText(_data.File("settings.json"), "damaged");

        new SettingsService(_data.Path).GetSlot(1).DisplayName.ShouldBe("previous");
    }

    [Fact]
    public void Held_in_memory_nothing_in_the_folder_changes()
    {
        File.WriteAllText(_data.File("settings.json"), """{ "schemaVersion": 1 }""");
        File.WriteAllText(_data.File("sites.json"), "damaged");
        string[] Contents() => [.. Directory.GetFileSystemEntries(_data.Path).Order()
            .Select(f => $"{Path.GetFileName(f)}:{File.ReadAllText(f)}")];
        var before = Contents();

        var settings = new SettingsService(_data.Path, [], null, memoryOnly: true);
        var sites = new Sites.SiteManager(_data.Path, settings, memoryOnly: true);
        settings.Save(new SlotSettings { Slot = 1, DisplayName = "changed" });
        sites.Create(new Abstractions.Sites.SiteInput("Here", 51, 0, 10, 10));

        settings.GetSlot(1).DisplayName.ShouldBe("changed");
        sites.GetAll().ShouldHaveSingleItem();
        Contents().ShouldBe(before);
    }
}
