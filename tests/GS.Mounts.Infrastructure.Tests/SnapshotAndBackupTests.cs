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
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Logging;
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

    private static readonly BuildVersion Running = new(1, 2, 3);

    private SnapshotEnvironment Computer(Func<string?>? ascom = null) =>
        new("1.2.3", "Windows test", ".NET test", ascom ?? (() => "7.1"));

    private void Logged(bool failed, string message)
    {
        lock (_log) _log.Add((failed, message));
    }

    // With the version's folders unless a test says otherwise, as the server is to have it.
    private SnapshotService Service(Func<string?>? ascom = null, bool versions = true, string? root = null) => new(
        _data.Path, root ?? _root.Path, Computer(ascom), Logged, _time,
        versions: versions
            ? new VersionFolders(_data.Path, Computer(ascom), SettingsService.CurrentVersion,
                Sites.SiteManager.CurrentVersion, Logged, _time)
            : null,
        version: versions ? Running : null);

    // The version's newest set, and the sets before it.
    private string Set => Path.Combine(_data.Path, "BackupSettings", "GSMounts-1.2.3");

    private string Earlier(int number) => Path.Combine(Set, "Earlier", number.ToString("D"));

    private static int NumberOf(string folder) => Json(folder, "manifest.json")["sequence"]!.GetValue<int>();

    private static string Trigger(string folder) => Json(folder, "manifest.json")["trigger"]!.GetValue<string>();

    private static double Gain(string folder) =>
        Json(folder, "settings.json")["slots"]![0]!["pec"]!["gain"]!.GetValue<double>();

    private int Said(string start) => _log.Count(e => e.Message.StartsWith(start, StringComparison.Ordinal));

    private void Curve(string name, string text)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_data.Path, "Pec")).FullName;
        File.WriteAllText(Path.Combine(folder, name), text);
    }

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

        var made = service.Take(trigger);

        made.ShouldBe(service.Latest);
        Directory.GetFiles(service.Latest).Select(Path.GetFileName).Order()
            .ShouldBe(["manifest.json", "settings.json", "sites.json"]);
        var manifest = Json(service.Latest, "manifest.json");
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

    [Theory]
    [InlineData("startup")]
    [InlineData("save")]
    [InlineData("migration")]
    [InlineData("shutdown")]
    [InlineData("support")]
    public void Whenever_Latest_is_written_the_version_s_set_is_written_too(string trigger)
    {
        Data();
        Curve("one.json", "a curve");
        using var service = Service();

        service.Take(trigger).ShouldNotBeNull();

        NumberOf(Set).ShouldBe(1);
        Trigger(Set).ShouldBe(trigger);
        Json(Set, "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(-33.9);
        File.ReadAllText(Path.Combine(Set, "Pec", "one.json")).ShouldBe("a curve");
        // Nothing dated is made beside them.
        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).ShouldBe(["LatestSettings"]);
    }

    [Fact]
    public void Latest_is_still_cleared_and_the_version_s_set_is_not()
    {
        Data(settings: """
            { "schemaVersion": 3, "server": { "accessCodeHash": "HASH",
              "phoneAlerts": { "on": true, "ntfy": { "topic": "my-topic" } } }, "slots": [] }
            """);
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        var cleared = File.ReadAllText(Path.Combine(service.Latest, "settings.json"));
        cleared.ShouldNotContain("HASH");
        cleared.ShouldNotContain("my-topic");
        Json(service.Latest, "settings.json")["server"]!["phoneAlerts"]!["on"]!.GetValue<bool>().ShouldBeFalse();
        var whole = Json(Set, "settings.json")["server"]!;
        whole["accessCodeHash"]!.GetValue<string>().ShouldBe("HASH");
        whole["phoneAlerts"]!["on"]!.GetValue<bool>().ShouldBeTrue();
        whole["phoneAlerts"]!["ntfy"]!["topic"]!.GetValue<string>().ShouldBe("my-topic");
    }

    [Fact]
    public void A_version_s_set_that_cannot_be_written_does_not_stop_Latest_and_is_said_once()
    {
        Data();
        File.WriteAllText(_data.File("BackupSettings"), "a file where the folder should be");
        using var service = Service();

        service.Take("startup").ShouldBe(service.Latest);

        Trigger(service.Latest).ShouldBe("startup");
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message.ShouldContain("(startup) not kept");
    }

    [Fact]
    public void With_no_version_folders_only_Latest_is_written_and_nothing_dated_is_removed()
    {
        Data();
        var dated = Dated("BackupSettings", "2026-12-25_193243_startup");
        var older = Dated("Snapshots", "2026-11-01_101010_save");
        using var service = Service(versions: false);

        service.Take("startup").ShouldBe(service.Latest);
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        service.Versions.ShouldBeNull();
        service.Version.ShouldBeNull();
        Directory.Exists(dated).ShouldBeTrue();
        Directory.Exists(older).ShouldBeTrue();
        Directory.GetFileSystemEntries(Path.Combine(_root.Path, "BackupSettings")).ShouldBe([dated]);
        Directory.Exists(Path.Combine(_data.Path, "BackupSettings")).ShouldBeFalse();
    }

    [Fact]
    public void The_access_code_hash_is_never_copied_and_site_coordinates_are()
    {
        Data();
        var before = File.ReadAllText(_data.File("settings.json"));
        using var service = Service();

        var made = service.Take("support")!;

        // Everything in the documents folder; the version's set is in the data folder, and is complete.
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
        Directory.Exists(service.Latest).ShouldBeFalse();
        Directory.Exists(Set).ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(1));

        Trigger(service.Latest).ShouldBe("save");
        Trigger(Set).ShouldBe("save");
        _time.Advance(TimeSpan.FromMinutes(1));
        Said("Snapshot (save) written").ShouldBe(1);
    }

    [Fact]
    public void A_save_still_waiting_is_snapshotted_as_the_server_closes()
    {
        Data();
        var service = Service();
        service.Saved();

        service.Dispose();

        Trigger(service.Latest).ShouldBe("save");
        Trigger(Set).ShouldBe("save");
    }

    [Fact]
    public void Nothing_is_taken_for_a_save_once_disposed()
    {
        Data();
        var service = Service();

        service.Dispose();
        service.Saved();
        _time.Advance(TimeSpan.FromMinutes(1));

        Directory.Exists(service.Latest).ShouldBeFalse();
        Directory.Exists(Set).ShouldBeFalse();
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

        Trigger(service.Latest).ShouldBe("startup");
        Trigger(Set).ShouldBe("startup");
        NumberOf(Set).ShouldBe(1);
    }

    [Fact]
    public void A_curve_saved_since_Latest_was_written_reaches_the_version_s_set()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        Curve("new.json", "a new curve");
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        File.ReadAllText(Path.Combine(Set, "Pec", "new.json")).ShouldBe("a new curve");
        NumberOf(Set).ShouldBe(1);
        Trigger(service.Latest).ShouldBe("startup");
    }

    [Fact]
    public void A_save_of_the_server_s_own_notes_reaches_the_version_s_set()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");

        Data(Kept(offset: 35930, atPark: true));
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        var slot = Json(Set, "settings.json")["slots"]![0]!;
        slot["pec"]!["stepOffset"]!.GetValue<long>().ShouldBe(35930);
        slot["park"]!["atPark"]!.GetValue<bool>().ShouldBeTrue();
        NumberOf(Set).ShouldBe(1);
        Directory.Exists(Path.Combine(Set, "Earlier")).ShouldBeFalse();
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

        Trigger(service.Latest).ShouldBe("save");
        // Brought up to date and no more: a snapshot taken whole says so.
        Said("Snapshot (save) written").ShouldBe(0);
        NumberOf(Set).ShouldBe(1);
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
        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).ShouldBe(["LatestSettings"]);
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

        Trigger(service.Latest).ShouldBe("save");
        Gain(service.Latest).ShouldBe(.8);
        NumberOf(Set).ShouldBe(2);
        Gain(Set).ShouldBe(.8);
        Gain(Earlier(1)).ShouldBe(1);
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

        Json(service.Latest, "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(51.5);
        NumberOf(Set).ShouldBe(2);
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
        NumberOf(Set).ShouldBe(1);
        Directory.Exists(Path.Combine(Set, "Earlier")).ShouldBeFalse();
        Said("Snapshot (save) written").ShouldBe(0);

        settings.UpdateSlot(1, s => s with { DisplayName = "second" });
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));
        NumberOf(Set).ShouldBe(2);
        Json(Earlier(1), "settings.json")["slots"]![0]!["displayName"]!.GetValue<string>().ShouldBe("first");
    }

    // ---- The dated folders of earlier versions -------------------------------------------------------------

    private string Dated(string parent, string name, string? root = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root ?? _root.Path, parent, name)).FullName;
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{}");
        return folder;
    }

    private static IEnumerable<string?> Within(string folder) =>
        Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal);

    [Fact]
    public void The_old_dated_folders_are_deleted_once_a_set_is_written_and_other_things_are_left()
    {
        Data();
        // One for each reason a released version gave a copy, and those it numbered for falling in one second.
        foreach (var name in new[] { "startup", "save", "migration", "shutdown", "support", "save_2", "startup_13" })
            Dated("BackupSettings", "2026-12-25_193243_" + name);
        Dated("Snapshots", "2026-11-01_101010_save");
        // Each is like a dated folder, or like a version's folder, and is neither made nor to be removed by this.
        string[] others =
        [
            "2026-12-25", "2026-12-25_19324_save", "2026-12-25_193243", "2026-12-25 193243_save",
            "kept 2026-12-25_193243_save", "GSMounts-0.1.14", "my own notes",
            // Names a user, or Explorer, gives a copy meant to be kept.
            "2026-12-25_193243_startup - Copy", "2026-12-25_193243_my notes", "2026-12-25_193243_startupx",
            "2026-12-25_193243_save before new gearbox", "2026-12-25_193243_save_2 - Copy", "2026-12-25_193243_save_1",
            "x2026-12-25_193243_startup"
        ];
        foreach (var name in others) Dated("BackupSettings", name);
        var backups = Path.Combine(_root.Path, "BackupSettings");
        File.WriteAllText(Path.Combine(backups, "mine.txt"), "mine");
        File.WriteAllText(Path.Combine(backups, "2026-12-25_193243_a file"), "a file, not a folder");
        // Only those two folders are looked in.
        var elsewhere = Dated("", "2026-12-25_193243_startup");
        var deeper = Dated(Path.Combine("BackupSettings", "my own notes"), "2026-12-25_193243_startup");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Within(backups).ShouldBe(
            others.Append("mine.txt").Append("2026-12-25_193243_a file").Order(StringComparer.Ordinal));
        Directory.Exists(Path.Combine(_root.Path, "Snapshots")).ShouldBeFalse();
        Directory.Exists(elsewhere).ShouldBeTrue();
        Directory.Exists(deeper).ShouldBeTrue();
    }

    [Theory]
    [InlineData("BackupSettings")]
    [InlineData("Snapshots")]
    public void A_folder_of_dated_folders_is_removed_once_it_is_empty(string parent)
    {
        Data();
        Dated(parent, "2026-12-25_193243_startup");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Directory.Exists(Path.Combine(_root.Path, parent)).ShouldBeFalse();
    }

    private const string Part = ".tmp-0123456789abcdef0123456789abcdef";

    // As 0.1.13 leaves one when it is stopped while it writes a dated copy, before each file and after the last.
    [Theory]
    [InlineData("BackupSettings", 0)]
    [InlineData("BackupSettings", 1)]
    [InlineData("BackupSettings", 2)]
    [InlineData("BackupSettings", 3)]
    [InlineData("Snapshots", 3)]
    public void A_dated_copy_an_earlier_version_was_stopped_in_goes_and_the_folder_with_it(string parent, int files)
    {
        Data();
        var part = Directory.CreateDirectory(Path.Combine(_root.Path, parent, Part)).FullName;
        foreach (var name in new[] { "settings.json", "sites.json", "manifest.json" }.Take(files))
            File.WriteAllText(Path.Combine(part, name), "{ half");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Directory.Exists(Path.Combine(_root.Path, parent)).ShouldBeFalse();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData(".tmp-")]
    [InlineData(".tmp-notes")]
    [InlineData(".tmp-0123456789abcdef0123456789abcde")]
    [InlineData(".tmp-0123456789abcdef0123456789abcdef0")]
    [InlineData(".tmp-0123456789ABCDEF0123456789ABCDEF")]
    [InlineData(".tmp-0123456789abcdef0123456789abcdeg")]
    [InlineData(".tmp-01234567-89ab-cdef-0123-456789abcdef")]
    [InlineData(".tmp-0123456789abcdef0123456789abcdef - Copy")]
    [InlineData("tmp-0123456789abcdef0123456789abcdef")]
    [InlineData("x.tmp-0123456789abcdef0123456789abcdef")]
    public void A_folder_named_nearly_as_a_stopped_copy_stays_with_what_is_in_it(string name)
    {
        Data();
        var near = Dated("BackupSettings", name);
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        File.ReadAllText(Path.Combine(near, "settings.json")).ShouldBe("{}");
    }

    [Theory]
    [InlineData("mine.txt")]
    [InlineData(@"mine\settings.json")]
    public void A_stopped_copy_that_someone_has_put_something_in_stays_whole(string name)
    {
        Data();
        var part = Dated("BackupSettings", Part);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(part, name))!);
        File.WriteAllText(Path.Combine(part, name), "mine");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        File.ReadAllText(Path.Combine(part, name)).ShouldBe("mine");
        File.ReadAllText(Path.Combine(part, "settings.json")).ShouldBe("{}");
    }

    [Fact]
    public void A_file_named_as_a_stopped_copy_stays_and_keeps_the_folder()
    {
        Data();
        Dated("BackupSettings", "2026-12-25_193243_startup");
        var file = Path.Combine(_root.Path, "BackupSettings", Part);
        File.WriteAllText(file, "a file, not a folder");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Within(Path.Combine(_root.Path, "BackupSettings")).ShouldBe([Part]);
        File.ReadAllText(file).ShouldBe("a file, not a folder");
    }

    [Fact]
    public void The_dated_folders_go_from_beside_the_version_folders_when_the_two_folders_are_one()
    {
        Data();
        var dated = Dated("BackupSettings", "2026-12-25_193243_startup", _data.Path);
        using var service = Service(root: _data.Path);

        service.Take("startup").ShouldNotBeNull();

        Directory.Exists(dated).ShouldBeFalse();
        NumberOf(Set).ShouldBe(1);
        Within(Path.Combine(_data.Path, "BackupSettings")).ShouldBe(["GSMounts-1.2.3", "written.txt"]);
    }

    [Theory]
    [InlineData("take")]
    [InlineData("save of a setting")]
    [InlineData("save of nothing")]
    public void The_old_dated_folders_are_deleted_again_at_a_later_take(string how)
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");
        // An earlier version run in between makes them again.
        var dated = Dated("BackupSettings", "2026-12-25_193243_startup");

        if (how == "take") service.Take("shutdown");
        else
        {
            if (how == "save of a setting") Data(Kept(gain: .8));
            service.Saved();
            _time.Advance(TimeSpan.FromSeconds(5));
        }

        Directory.Exists(dated).ShouldBeFalse();
    }

    [Fact]
    public void The_old_dated_folders_stay_if_no_set_could_be_written()
    {
        Data(Kept());
        File.WriteAllText(_data.File("BackupSettings"), "a file where the folder should be");
        var dated = Dated("BackupSettings", "2026-12-25_193243_startup");
        var older = Dated("Snapshots", "2026-11-01_101010_save");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Directory.Exists(dated).ShouldBeTrue();
        Directory.Exists(older).ShouldBeTrue();
    }

    [Fact]
    public void A_dated_folder_that_cannot_be_deleted_is_said_once_and_the_rest_are_deleted()
    {
        Data();
        var held = Dated("BackupSettings", "2026-01-01_000000_save");
        var next = Dated("BackupSettings", "2026-12-25_193243_startup");
        var older = Dated("Snapshots", "2026-11-01_101010_save");
        using var service = Service();

        using (File.Open(Path.Combine(held, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service.Take("startup").ShouldNotBeNull();
            service.Take("shutdown").ShouldNotBeNull();
        }

        Directory.Exists(held).ShouldBeTrue();
        Directory.Exists(next).ShouldBeFalse();
        Directory.Exists(older).ShouldBeFalse();
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message.ShouldContain("2026-01-01_000000_save");
    }

    private string[] MadeGood() =>
        [.. _log.Where(e => !e.Failed && e.Message.StartsWith(SnapshotService.MadeGood)).Select(e => e.Message)];

    private void SaveAndPause(SnapshotService service)
    {
        service.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("the set")]
    [InlineData("Latest")]
    public void A_failed_copy_is_said_to_be_made_good_once_though_the_next_save_found_nothing_to_write(string what)
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");
        var inTheWay = Path.Combine(what == "Latest" ? service.Latest : Set, "manifest.json");
        using (File.Open(inTheWay, FileMode.Open, FileAccess.Read, FileShare.None)) service.Take("save");
        _log.ShouldContain(e => e.Failed);
        MadeGood().ShouldBeEmpty();
        var written = Said("Snapshot (");

        SaveAndPause(service);
        SaveAndPause(service);

        Said("Snapshot (").ShouldBe(written); // nothing was written to Latest
        MadeGood().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_failed_copy_is_not_made_good_by_the_success_of_the_other_one()
    {
        Data();
        File.WriteAllText(_data.File("BackupSettings"), "a file where the folder should be");
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();
        service.Take("save").ShouldNotBeNull();
        MadeGood().ShouldBeEmpty();

        File.Delete(_data.File("BackupSettings"));
        service.Take("support");
        MadeGood().ShouldHaveSingleItem().ShouldContain("(support)");
    }

    [Fact]
    public void A_copy_with_a_file_left_out_is_a_failed_one_until_a_whole_one_is_made()
    {
        Data(sites: "damaged");
        using var service = Service(versions: false);
        service.Take("startup").ShouldNotBeNull();
        MadeGood().ShouldBeEmpty();

        Data();
        SaveAndPause(service);

        MadeGood().ShouldHaveSingleItem();
    }

    [Fact]
    public void With_nothing_failed_nothing_is_said_to_be_made_good()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");
        SaveAndPause(service);
        Data(Kept(gain: .8));
        SaveAndPause(service);
        // Not written while the user has the folder deleted, which is no failure.
        Directory.Delete(Set, true);
        service.Take("save");
        Directory.Exists(Set).ShouldBeFalse();
        Directory.CreateDirectory(Set);
        service.Take("shutdown");
        NumberOf(Set).ShouldBe(1);

        _log.ShouldNotContain(e => e.Failed);
        MadeGood().ShouldBeEmpty();
    }

    [Fact]
    public void Only_a_copy_that_could_not_be_written_is_said_as_one()
    {
        Data();
        using var service = Service();
        var held = Dated("BackupSettings", "2026-01-01_000000_save");
        using (File.Open(Path.Combine(held, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("startup");
        // Another version's settings that could not be filed are the change of version's to tell of.
        using (File.Open(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Versions!.Write(new BuildVersion(1, 2, 2), "version-change", own: false).ShouldBeFalse();
        var others = _log.Where(e => e.Failed).ToArray();
        others.Length.ShouldBe(2);
        others.ShouldAllBe(e => !service.IsFailedCopy(e.Message));
        _log.Clear();

        using (File.Open(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("save");

        var failed = _log.Where(e => e.Failed).ToArray();
        failed.Length.ShouldBe(2); // Latest and the version's set
        failed.ShouldAllBe(e => service.IsFailedCopy(e.Message));
    }

    [Fact]
    public void The_newest_copy_under_its_earlier_folder_name_is_not_left_behind()
    {
        Data();
        Directory.CreateDirectory(Path.Combine(_root.Path, "Latest"));
        using var service = Service();

        service.Take("startup").ShouldNotBeNull();

        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).ShouldBe(["LatestSettings"]);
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
        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).ShouldBe(["LatestSettings"]);
    }

    [Fact]
    public void A_Latest_that_cannot_be_replaced_stays_as_it_was_and_the_version_s_set_is_written()
    {
        Data(Kept());
        using var service = Service();
        service.Take("startup");
        var before = File.ReadAllText(Path.Combine(service.Latest, "manifest.json"));
        Data(Kept(gain: .8));

        using (File.Open(Path.Combine(service.Latest, "manifest.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("save").ShouldBeNull();

        File.ReadAllText(Path.Combine(service.Latest, "manifest.json")).ShouldBe(before);
        _log.ShouldContain(e => e.Failed && e.Message.StartsWith("Snapshot (save) failed"));
        Gain(Set).ShouldBe(.8);
        Directory.GetDirectories(_root.Path).Select(Path.GetFileName).ShouldBe(["LatestSettings"]);
    }

    [Fact]
    public void A_snapshot_that_fails_is_logged_leaves_nothing_and_throws_nothing()
    {
        Data();
        using var service = Service();
        using (File.Open(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            service.Take("save").ShouldBeNull();

        Directory.GetFileSystemEntries(_root.Path).ShouldBeEmpty();
        // The version's set failed before its folder was made.
        Directory.Exists(Set).ShouldBeFalse();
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

    [Fact]
    public void A_package_holds_what_gym_keeps_and_is_made_without_a_file_that_cannot_be_read()
    {
        Data();
        var gym = Directory.CreateDirectory(Path.Combine(_data.Path, "Gym")).FullName;
        foreach (var name in (string[])["runs1.json", "cable1.json", "map1.json"])
            File.WriteAllText(Path.Combine(gym, name), $"[\"{name}\"]");
        File.WriteAllText(Path.Combine(gym, "runs1.json.tmp"), "half");
        using var service = Service();
        using var logs = new TempDirectory();

        using var held = new FileStream(Path.Combine(gym, "map1.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        using var zip = ZipFile.OpenRead(service.Package(logs.Path));

        zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("Gym/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ShouldBe(["Gym/cable1.json", "Gym/runs1.json"]);
        using var reader = new StreamReader(zip.GetEntry("Gym/runs1.json")!.Open());
        reader.ReadToEnd().Trim().ShouldBe("[\"runs1.json\"]");
    }

    [Fact]
    public void A_package_is_as_before_and_holds_no_curves_or_models()
    {
        Data();
        Curve("one.json", "a curve");
        var models = Directory.CreateDirectory(Path.Combine(_data.Path, "PointingModels", "1")).FullName;
        File.WriteAllText(Path.Combine(models, "model.json"), "{}");
        using var service = Service();
        using var logs = new TempDirectory();

        using var zip = ZipFile.OpenRead(service.Package(logs.Path));

        zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ShouldBe(
            ["LatestSettings/manifest.json", "LatestSettings/settings.json", "LatestSettings/sites.json"]);
        using var reader = new StreamReader(zip.GetEntry("LatestSettings/settings.json")!.Open());
        reader.ReadToEnd().ShouldNotContain("SECRET");
        Within(service.Latest).ShouldBe(["manifest.json", "settings.json", "sites.json"]);
        // They are in the version's set, which is not packaged.
        File.Exists(Path.Combine(Set, "Pec", "one.json")).ShouldBeTrue();
        File.Exists(Path.Combine(Set, "PointingModels", "1", "model.json")).ShouldBeTrue();
        Trigger(Set).ShouldBe("support");
    }

    // ---- GotoSide.txt -----------------------------------------------------------------------------------

    // A line as the monitor writes one of the pointing layer's notes: the server's, in the mount's own folder.
    private string Noted(int slot, string method, string message) => LogFiles.Line(new MonitorEntry(
        _time.GetUtcNow().UtcDateTime, 0, 1, slot, MonitorDevice.Server, MonitorCategory.Server,
        MonitorType.Information, 7, method, message));

    private void MountLog(string logs, int slot, string name, double daysOld, IEnumerable<string> lines)
    {
        var folder = Directory.CreateDirectory(Path.Combine(logs, LogFiles.FolderOf(slot))).FullName;
        var file = Path.Combine(folder, name);
        File.WriteAllLines(file, lines, new UTF8Encoding(true));
        File.SetLastWriteTimeUtc(file, _time.GetUtcNow().UtcDateTime.AddDays(-daysOld));
    }

    [Fact]
    public void A_package_holds_each_mounts_GoTo_side_settings_and_its_last_fifty_decisions()
    {
        Data(settings: """{ "server": { "phoneAlerts": { "ntfy": { "topic": "my-topic" } } }, "slots": [] }""");
        using var service = Service();
        using var logs = new TempDirectory();
        string Decided(int slot, int id) => Noted(slot, "GotoSideDecision", $"Id|{id}|Caller|Page");
        IEnumerable<string> Decisions(int from, int count) =>
            Enumerable.Range(from, count).Select(id => Decided(1, id));
        var settings = Noted(1, "GotoSideSettings", "Option|Normal|Park|my-topic");
        var copied = Decided(1, 60);
        // Too old to be packaged, so its line is not gathered.
        MountLog(logs.Path, 3, "GSSessionLog3-2026-11-24-09.txt", 4, [Decided(3, 900)]);
        MountLog(logs.Path, 3, "GSSessionLog3-2026-11-28-09.txt", 0, [Decided(3, 901)]);
        MountLog(logs.Path, 1, "GSSessionLog1-2026-11-27-09.txt", 1,
            [Noted(1, "GotoSideSettings", "Option|KeepCurrent"), .. Decisions(1, 30)]);
        MountLog(logs.Path, 1, "GSSessionLog1-2026-11-28-09.txt", 0,
        [
            settings, .. Decisions(31, 29), copied,
            // Half a line, as the writer may leave at the end of a log it has not finished with.
            "2026-11-28 10:0",
            // Neither is a decision, though each has the word in it.
            Noted(1, "GotoSideMismatch", "Id|60"), Noted(1, "Quote", "GotoSideDecision|Id|99")
        ]);
        // The monitor log holds its own copy of a line that it was ticked for.
        MountLog(logs.Path, 1, "GSMonitorLog1-2026-11-28-09.txt", 0, [copied]);
        // Connected, and sent on no GoTo.
        var connected = Noted(2, "GotoSideSettings", "Option|Shortest");
        MountLog(logs.Path, 2, "GSSessionLog2-2026-11-28-09.txt", 0, [connected]);

        using var zip = ZipFile.OpenRead(service.Package(logs.Path));

        using var reader = new StreamReader(zip.GetEntry("GotoSide.txt").ShouldNotBeNull().Open());
        reader.ReadToEnd().Split("\r\n").ShouldBe(
        [
            "Mount1Logs", settings.Replace("my-topic", "…"), .. Decisions(11, 50), "",
            "Mount2Logs", connected, "",
            "Mount3Logs", Decided(3, 901), ""
        ]);
    }

    [Fact]
    public void With_no_such_lines_the_package_has_no_such_file()
    {
        Data();
        using var service = Service();
        using var logs = new TempDirectory();
        MountLog(logs.Path, 1, "GSSessionLog1-2026-11-28-09.txt", 0,
            [Noted(1, "set_Mount", "Simulator"), Noted(1, "Quote", "GotoSideDecision|Id|99")]);

        using var zip = ZipFile.OpenRead(service.Package(logs.Path));

        zip.GetEntry("Logs/GSSessionLog1-2026-11-28-09.txt").ShouldNotBeNull();
        zip.GetEntry("GotoSide.txt").ShouldBeNull();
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);

    // Written over in place, a stop part way would lose the earlier copy. A second name for it shows that it was not.
    [Fact]
    public void An_earlier_copy_for_an_upgrade_is_replaced_whole_and_never_written_over()
    {
        const string old = """{ "schemaVersion": 1, "mark": "old" }""";
        File.WriteAllText(_data.File("settings.v1.bak"), "from another time");
        // What a stop part way through an earlier one left.
        File.WriteAllText(_data.File("settings.v1.bak.tmp"), new string('x', 500));
        CreateHardLink(_data.File("second-name"), _data.File("settings.v1.bak"), IntPtr.Zero).ShouldBeTrue();
        File.WriteAllText(_data.File("settings.json"), old);
        var written = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_data.File("settings.json"), written);

        Upgraded(2);

        Text("second-name").ShouldBe("from another time");
        Text("settings.v1.bak").ShouldBe(old);
        // Backups are told apart by age.
        File.GetLastWriteTimeUtc(_data.File("settings.v1.bak")).ShouldBe(written);
        Directory.GetFiles(_data.Path, "*.tmp").ShouldBeEmpty();
    }

    // The copy comes first: made after the file had been replaced, it would fail too late.
    [Fact]
    public void An_upgrade_whose_copy_cannot_be_kept_changes_neither_the_file_nor_the_earlier_copy()
    {
        File.WriteAllText(_data.File("settings.json"), OldMount);
        File.WriteAllText(_data.File("settings.v1.bak"), "from another time");
        SettingsService settings;

        // Held however it is shared: Windows renames over no open file.
        using (new FileStream(_data.File("settings.v1.bak"), FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete))
            settings = Upgraded(2);

        // The user's mounts are there, for this run and in memory only.
        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
        settings.IsReadOnly.ShouldBeTrue();
        settings.WarningIsError.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
            w => w.ShouldContain("settings.v1.bak"), w => w.ShouldContain("settings.json itself is untouched"),
            w => w.ShouldContain("changes won't be saved"), w => w.ShouldNotContain("defaults"));
        settings.UpdateSlot(1, s => s with { DisplayName = "for now" });
        settings.GetSlot(1).DisplayName.ShouldBe("for now");
        Text("settings.json").ShouldBe(OldMount);
        Text("settings.v1.bak").ShouldBe("from another time");
        Directory.GetFiles(_data.Path).Length.ShouldBe(2);

        // The next start does it.
        Upgraded(2).IsReadOnly.ShouldBeFalse();
        Text("settings.v1.bak").ShouldBe(OldMount);
        Json(_data.Path, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(2);
    }

    private const string OldMount = """
        { "schemaVersion": 1, "slots": [ { "slot": 1, "displayName": "EQ6", "park": { "atPark": true } } ] }
        """;

    // As File.Copy made one of a read-only file, in versions before this.
    [Fact]
    public void A_read_only_copy_from_an_earlier_upgrade_is_replaced()
    {
        File.WriteAllText(_data.File("settings.json"), OldMount);
        File.WriteAllText(_data.File("settings.v1.bak"), "from another time");
        File.SetAttributes(_data.File("settings.v1.bak"), FileAttributes.ReadOnly);
        try
        {
            var settings = Upgraded(2);

            settings.IsReadOnly.ShouldBeFalse();
            settings.Warning.ShouldBeNull();
            Text("settings.v1.bak").ShouldBe(OldMount);
            Json(_data.Path, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(2);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(_data.Path)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    // The older file is then only in the .bak, which the second save after this replaces.
    [Theory]
    [InlineData(null)]
    [InlineData("damaged")]
    public void An_older_backup_that_is_recovered_from_is_kept_as_before_an_upgrade(string? live)
    {
        if (live is not null) File.WriteAllText(_data.File("settings.json"), live);
        File.WriteAllText(_data.File("settings.json.bak"), OldMount);

        var settings = Upgraded(2);
        foreach (var name in new[] { "a", "b" }) settings.UpdateSlot(1, s => s with { DisplayName = name });

        settings.Warning.ShouldNotBeNull().ShouldContain("settings.json.bak");
        Text("settings.v1.bak").ShouldBe(OldMount);
        Text("settings.json.bak").ShouldNotBe(OldMount);
    }

    [Fact]
    public void Without_that_copy_what_was_recovered_is_used_and_nothing_is_saved()
    {
        File.WriteAllText(_data.File("settings.json.bak"), OldMount);
        File.WriteAllText(_data.File("settings.v1.bak"), "from another time");
        SettingsService settings;
        using (new FileStream(_data.File("settings.v1.bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
            settings = Upgraded(2);

        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse(); // a backup may be out of date
        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
            w => w.ShouldContain("settings.v1.bak"), w => w.ShouldContain("changes won't be saved"));
        Backups().ShouldBe(["settings.json.bak", "settings.v1.bak"]);
        Text("settings.json.bak").ShouldBe(OldMount);
        File.Exists(_data.File("settings.json")).ShouldBeFalse();
        Upgraded(2).GetSlot(1).DisplayName.ShouldBe("EQ6");
        Text("settings.v1.bak").ShouldBe(OldMount);
    }

    // It may be the only file there is. Held as it is here, it can be read and not replaced, nor need it be.
    [Fact]
    public void The_copy_from_before_an_upgrade_that_is_itself_recovered_from_stays_as_it_is()
    {
        File.WriteAllText(_data.File("settings.json"), "damaged");
        File.WriteAllText(_data.File("settings.v1.bak"), OldMount);

        using (new FileStream(_data.File("settings.v1.bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Upgraded(2).GetSlot(1).DisplayName.ShouldBe("EQ6");

        Text("settings.v1.bak").ShouldBe(OldMount);
        Json(_data.Path, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(2);
    }

    // Windows renames over no read-only file: a copy that took the mark with it could not be replaced later.
    [Fact]
    public void The_copy_of_a_read_only_file_is_not_read_only()
    {
        File.WriteAllText(_data.File("settings.json"), """{ "schemaVersion": 1 }""");
        File.SetAttributes(_data.File("settings.json"), FileAttributes.ReadOnly);
        try
        {
            Upgraded(2);

            File.GetAttributes(_data.File("settings.v1.bak")).HasFlag(FileAttributes.ReadOnly).ShouldBeFalse();
        }
        finally
        {
            foreach (var file in Directory.GetFiles(_data.Path)) File.SetAttributes(file, FileAttributes.Normal);
        }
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
