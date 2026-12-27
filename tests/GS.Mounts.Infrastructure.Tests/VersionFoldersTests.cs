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
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using static GS.Mounts.Infrastructure.Tests.Fakes.SetFiles;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The sets of settings kept for each version (docs/specs/settings-backups.md).</summary>
public sealed class VersionFoldersTests : IDisposable
{
    private const string Sites = """{ "schemaVersion": 1, "sites": [ { "id": 1, "latitudeDeg": -33.9 } ] }""";

    private readonly TempDirectory _data = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly List<(bool Failed, string Message)> _log = [];

    public void Dispose() => _data.Dispose();

    private VersionFolders Folders(Func<string?>? ascom = null, Action? pause = null) => new(
        _data.Path, new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", ascom ?? (() => "7.1")), 3, 1,
        (failed, message) =>
        {
            lock (_log) _log.Add((failed, message));
        }, _time)
    {
        Pause = pause ?? (() => Thread.Sleep(100))
    };

    private void Live(string settings, string? sites = Sites)
    {
        File.WriteAllText(_data.File("settings.json"), settings);
        if (sites is null) File.Delete(_data.File("sites.json"));
        else File.WriteAllText(_data.File("sites.json"), sites);
    }

    private string Set(string version) => Path.Combine(_data.Path, "BackupSettings", "GSMounts-" + version);

    private string Earlier(int number) => Path.Combine(Set("0.1.14"), "Earlier", number.ToString("D"));

    private string[] EarlierNames() => Directory.Exists(Path.Combine(Set("0.1.14"), "Earlier"))
        ? [.. Directory.GetDirectories(Path.Combine(Set("0.1.14"), "Earlier")).Select(d => Path.GetFileName(d)!)
            .Order(StringComparer.Ordinal)]
        : [];

    // The newest set is there whole, and nothing is left of the work of putting it there.
    private void ShouldHoldAWholeSet(int number, int port)
    {
        var folder = Set("0.1.14");
        NumberOf(folder).ShouldBe(number);
        PortOf(folder).ShouldBe(port);
        Directory.GetFiles(folder).Select(Path.GetFileName).Order()
            .ShouldBe(["manifest.json", "settings.json", "sites.json"]);
        Directory.GetDirectories(folder).Select(Path.GetFileName)
            .ShouldBeSubsetOf(["Earlier", "Pec", "PointingModels"]);
    }

    // Two sets written: number 1 with port 5001 in Earlier, and number 2 with port 5002 as the newest.
    private void TwoSets()
    {
        foreach (var port in new[] { 5001, 5002 })
        {
            Live(Port(port));
            Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        }
    }

    [Fact]
    public void The_first_set_of_a_version_is_number_one_and_is_complete()
    {
        Live("""
            { "schemaVersion": 3, "server": { "lanEnabled": true, "accessCodeHash": "HASH",
              "phoneAlerts": { "on": true, "ntfy": { "topic": "my-topic" } } }, "slots": [] }
            """);

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        var folder = Path.Combine(_data.Path, "BackupSettings", "GSMounts-0.1.14");
        Json(folder, "manifest.json")["sequence"]!.GetValue<int>().ShouldBe(1);
        Json(folder, "manifest.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        var server = Json(folder, "settings.json")["server"]!;
        server["accessCodeHash"]!.GetValue<string>().ShouldBe("HASH"); // nothing cleared
        server["phoneAlerts"]!["on"]!.GetValue<bool>().ShouldBeTrue();
        server["phoneAlerts"]!["ntfy"]!["topic"]!.GetValue<string>().ShouldBe("my-topic");
        Json(folder, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        Json(folder, "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(-33.9);
        File.ReadAllLines(Path.Combine(_data.Path, "BackupSettings", "written.txt")).ShouldBe(["GSMounts-0.1.14"]);
        EarlierNames().ShouldBeEmpty();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void The_manifest_says_when_why_and_on_what_computer_the_set_was_written()
    {
        Live("""{ "schemaVersion": 3, "slots": [ { "slot": 2, "driverId": "SkyWatcher" } ] }""");

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        var manifest = Json(Set("0.1.14"), "manifest.json");
        manifest["trigger"]!.GetValue<string>().ShouldBe("startup");
        manifest["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T10:00:00");
        manifest["settingsSchemaVersion"]!.GetValue<int>().ShouldBe(3);
        manifest["sitesSchemaVersion"]!.GetValue<int>().ShouldBe(1);
        manifest["windowsVersion"]!.GetValue<string>().ShouldBe("Windows test");
        manifest["dotNetVersion"]!.GetValue<string>().ShouldBe(".NET test");
        manifest["ascomPlatformVersion"]!.GetValue<string>().ShouldBe("7.1");
        manifest["slots"]!.AsArray().Select(s => $"{s!["slot"]}:{s["driverId"]}").ShouldBe(["2:SkyWatcher"]);
    }

    [Fact]
    public void A_changed_setting_moves_the_set_before_it_to_Earlier_under_its_number()
    {
        TwoSets();

        ShouldHoldAWholeSet(2, 5002);
        EarlierNames().ShouldBe(["1"]);
        PortOf(Earlier(1)).ShouldBe(5001);
        NumberOf(Earlier(1)).ShouldBe(1);
        File.Exists(Path.Combine(Earlier(1), "sites.json")).ShouldBeTrue();
        File.ReadAllLines(Path.Combine(_data.Path, "BackupSettings", "written.txt")).ShouldBe(["GSMounts-0.1.14"]);
    }

    [Fact]
    public void A_changed_site_moves_the_number_too()
    {
        Live(Port(5001));
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        Live(Port(5001), Sites.Replace("-33.9", "51.5"));

        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5001);
        Json(Set("0.1.14"), "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(51.5);
        Json(Earlier(1), "sites.json")["sites"]![0]!["latitudeDeg"]!.GetValue<double>().ShouldBe(-33.9);
    }

    [Fact]
    public void Without_a_sites_file_the_set_has_none_though_the_set_before_it_had()
    {
        Live(Port(5001));
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        Live(Port(5001), sites: null);

        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();

        NumberOf(Set("0.1.14")).ShouldBe(2);
        File.Exists(Path.Combine(Set("0.1.14"), "sites.json")).ShouldBeFalse();
        File.Exists(Path.Combine(Earlier(1), "sites.json")).ShouldBeTrue();
    }

    [Fact]
    public void The_same_settings_written_again_keep_their_number()
    {
        Live(Port(5001));
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        // The live files gain the running version's line, which is no setting.
        Live(Port(5001).Replace("{ \"schemaVersion\"", "{ \"appVersion\": \"0.1.13\", \"schemaVersion\""),
            Sites.Replace("{ \"schemaVersion\"", "{ \"appVersion\": \"0.1.13\", \"schemaVersion\""));

        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        EarlierNames().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("atPark")]
    [InlineData("lineage")]
    [InlineData("stepOffset")]
    [InlineData("lineagesEnded")]
    public void The_server_s_own_notes_bring_the_newest_set_up_to_date_in_place(string what)
    {
        static string Notes(string changed)
        {
            string Is(string name, string before, string after) => name == changed ? after : before;
            return $$"""
                { "schemaVersion": 3, "server": { "kestrelPort": 5001 }, "slots": [ { "slot": 1,
                  "park": { "atPark": {{Is("atPark", "false", "true")}} },
                  "pec": { "lineage": "{{Is("lineage", "one", "two")}}",
                           "stepOffset": {{Is("stepOffset", "0", "42")}},
                           "lineagesEnded": [{{Is("lineagesEnded", "", "\"one\"")}}] } } ] }
                """;
        }

        Live(Notes(""));
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        _time.Advance(TimeSpan.FromHours(1));
        Live(Notes(what));

        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        EarlierNames().ShouldBeEmpty();
        JsonNode.DeepEquals(Json(Set("0.1.14"), "settings.json")["slots"], JsonNode.Parse(Notes(what))!["slots"])
            .ShouldBeTrue();
        var manifest = Json(Set("0.1.14"), "manifest.json");
        manifest["trigger"]!.GetValue<string>().ShouldBe("save");
        manifest["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T11:00:00");
    }

    [Fact]
    public void Five_earlier_sets_are_kept_and_numbers_are_never_used_again()
    {
        var folders = Folders();
        for (var i = 1; i <= 8; i++)
        {
            Live(Port(5000 + i));
            folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        }

        EarlierNames().ShouldBe(["3", "4", "5", "6", "7"]);
        ShouldHoldAWholeSet(8, 5008);

        Live(Port(5009));
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();

        EarlierNames().ShouldBe(["4", "5", "6", "7", "8"]);
        ShouldHoldAWholeSet(9, 5009);
        for (var i = 4; i <= 8; i++) PortOf(Earlier(i)).ShouldBe(5000 + i);
    }

    [Fact]
    public void Earlier_sets_are_ordered_as_numbers_and_other_folders_among_them_are_left_alone()
    {
        TwoSets();
        foreach (var name in new[] { "my copy", "007", "+8", "1 - Copy" })
            Directory.CreateDirectory(Path.Combine(Set("0.1.14"), "Earlier", name));

        for (var i = 3; i <= 11; i++)
        {
            Live(Port(5000 + i));
            Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        }

        EarlierNames().ShouldBe(["+8", "007", "1 - Copy", "10", "6", "7", "8", "9", "my copy"], ignoreOrder: true);
        ShouldHoldAWholeSet(11, 5011);
    }

    [Fact]
    public void A_number_in_Earlier_is_not_used_again_when_the_newest_set_has_been_deleted()
    {
        TwoSets();
        foreach (var file in Directory.GetFiles(Set("0.1.14"))) File.Delete(file);

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        PortOf(Earlier(1)).ShouldBe(5001);
    }

    [Fact]
    public void A_set_is_stamped_with_its_folder_s_version_whatever_the_live_file_says()
    {
        Live("""{ "schemaVersion": 3, "appVersion": "0.1.13-dev", "slots": [], "notKnown": { "a": 1.50 } }""",
            """{ "appVersion": "0.1.13-dev", "schemaVersion": 1, "sites": [], "notKnown": 7 }""");
        var before = File.ReadAllText(_data.File("settings.json"));

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        // Only that line differs: every other is as it was and where it was.
        File.ReadAllText(Path.Combine(Set("0.1.14"), "settings.json")).ReplaceLineEndings("\n").ShouldBe("""
            {
              "schemaVersion": 3,
              "appVersion": "0.1.14",
              "slots": [],
              "notKnown": {
                "a": 1.50
              }
            }
            """.ReplaceLineEndings("\n"));
        var sites = Json(Set("0.1.14"), "sites.json").AsObject();
        sites["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        sites.Select(p => p.Key).ShouldBe(["appVersion", "schemaVersion", "sites", "notKnown"]);
        File.ReadAllText(_data.File("settings.json")).ShouldBe(before);
    }

    [Theory]
    [InlineData("settings.json", """{ "schemaVersion": 3, """)]
    [InlineData("settings.json", "[]")]
    [InlineData("settings.json", """{ "server": { "kestrelPort": 1, "kestrelPort": 2 } }""")]
    [InlineData("sites.json", "")]
    public void A_live_file_that_cannot_be_read_writes_nothing_and_is_logged(string name, string content)
    {
        Live(Port(5001));
        File.WriteAllText(_data.File(name), content);

        Folders().Write(V("0.1.14"), "startup").ShouldBeFalse();

        Directory.Exists(Set("0.1.14")).ShouldBeFalse();
        Folders().WasWritten(V("0.1.14")).ShouldBeFalse();
        _log.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Failed.ShouldBeTrue(), e => e.Message.ShouldContain(name));
    }

    [Fact]
    public void Before_there_is_a_settings_file_nothing_is_written_and_nothing_is_said()
    {
        Folders().Write(V("0.1.14"), "startup").ShouldBeFalse();

        Directory.Exists(Path.Combine(_data.Path, "BackupSettings")).ShouldBeFalse();
        _log.ShouldBeEmpty();
    }

    [Fact]
    public void Each_version_has_its_own_folder_and_its_own_numbers()
    {
        TwoSets();

        Folders().Write(V("0.1.14-dev"), "startup").ShouldBeTrue();

        Folders().NewestNumber(V("0.1.14")).ShouldBe(2);
        Folders().NewestNumber(V("0.1.14-dev")).ShouldBe(1);
        Folders().NewestNumber(V("0.1.15")).ShouldBeNull();
        Json(Set("0.1.14-dev"), "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14-dev");
        File.ReadAllLines(Path.Combine(_data.Path, "BackupSettings", "written.txt"))
            .ShouldBe(["GSMounts-0.1.14", "GSMounts-0.1.14-dev"]);
    }

    [Fact]
    public void The_list_of_folders_written_is_read_with_blank_lines_and_either_line_ending()
    {
        Folders().WasWritten(V("0.1.14")).ShouldBeFalse(); // no list yet
        Directory.CreateDirectory(Path.Combine(_data.Path, "BackupSettings"));
        File.WriteAllText(Path.Combine(_data.Path, "BackupSettings", "written.txt"),
            "\n\r\nGSMounts-0.1.12\nGSMounts-0.1.13\r\n\nGSMounts-0.1.15");

        Folders().WasWritten(V("0.1.12")).ShouldBeTrue();
        Folders().WasWritten(V("0.1.13")).ShouldBeTrue();
        Folders().WasWritten(V("0.1.14")).ShouldBeFalse();
        Folders().WasWritten(V("0.1.15")).ShouldBeTrue();

        Live(Port(5001));
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        foreach (var version in new[] { "0.1.12", "0.1.13", "0.1.14", "0.1.15" })
            Folders().WasWritten(V(version)).ShouldBeTrue(version);
    }

    [Fact]
    public void A_folder_missing_from_the_list_of_those_written_is_added_at_the_next_write()
    {
        Live(Port(5001));
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        File.Delete(Path.Combine(_data.Path, "BackupSettings", "written.txt"));

        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();

        Folders().WasWritten(V("0.1.14")).ShouldBeTrue();
    }

    [Fact]
    public void A_set_that_cannot_be_moved_stays_whole_and_the_next_write_succeeds()
    {
        TwoSets();
        Live(Port(5003));

        // Another program lets it be read and not moved. It is the last file of a set to be moved.
        using (new FileStream(Path.Combine(Set("0.1.14"), "manifest.json"), FileMode.Open, FileAccess.Read,
                   FileShare.Read))
            Folders().Write(V("0.1.14"), "save").ShouldBeFalse();

        _log.ShouldContain(e => e.Failed);
        ShouldHoldAWholeSet(2, 5002);
        EarlierNames().ShouldBe(["1"]);
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        ShouldHoldAWholeSet(3, 5003);
        EarlierNames().ShouldBe(["1", "2"]);
    }

    [Fact]
    public void A_failure_once_the_new_files_are_in_place_puts_the_set_before_back()
    {
        TwoSets();
        Live(Port(5003));
        // The new set's manifest asks for this as the set is built: what is made here stops the old set being filed.
        string? InTheWay()
        {
            Directory.CreateDirectory(Earlier(2));
            return null;
        }

        Folders(InTheWay).Write(V("0.1.14"), "save").ShouldBeFalse();

        _log.ShouldContain(e => e.Failed);
        ShouldHoldAWholeSet(2, 5002);

        // Number 2 is taken now, so the set goes under the next, and the new one follows it.
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        ShouldHoldAWholeSet(4, 5003);
        PortOf(Earlier(3)).ShouldBe(5002);
    }

    [Fact]
    public void A_run_killed_while_the_old_set_was_moved_out_is_put_right()
    {
        TwoSets();
        var folder = Set("0.1.14");
        Directory.CreateDirectory(Path.Combine(folder, ".leaving"));
        File.Move(Path.Combine(folder, "settings.json"), Path.Combine(folder, ".leaving", "settings.json"));

        Folders().NewestNumber(V("0.1.14")).ShouldBe(2);

        ShouldHoldAWholeSet(2, 5002);
    }

    [Fact]
    public void A_run_killed_while_the_new_set_was_moved_in_is_put_right()
    {
        TwoSets();
        var folder = Set("0.1.14");
        Directory.CreateDirectory(Path.Combine(folder, ".left"));
        foreach (var name in new[] { "settings.json", "sites.json", "manifest.json" })
            File.Move(Path.Combine(folder, name), Path.Combine(folder, ".left", name));
        File.WriteAllText(Path.Combine(folder, "settings.json"), Port(5003));
        Live(Port(5003));

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldHoldAWholeSet(3, 5003);
        EarlierNames().ShouldBe(["1", "2"]);
        PortOf(Earlier(2)).ShouldBe(5002);
        File.Exists(Path.Combine(Earlier(2), "sites.json")).ShouldBeTrue();
    }

    [Fact]
    public void A_run_killed_while_its_first_set_was_moved_in_leaves_no_part_of_one()
    {
        var folder = Set("0.1.14");
        Directory.CreateDirectory(Path.Combine(folder, ".left"));
        File.WriteAllText(Path.Combine(folder, "settings.json"), Port(5001));
        Live(Port(5002));

        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();
        Directory.GetFileSystemEntries(folder).ShouldBeEmpty();
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5002);
        EarlierNames().ShouldBeEmpty();
    }

    [Fact]
    public void A_part_set_left_by_a_run_that_was_killed_is_removed_and_never_taken_for_a_set()
    {
        var left = Path.Combine(Set("0.1.14"), ".tmp-0123");
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, "settings.json"), Port(5001));
        File.WriteAllText(Path.Combine(left, "manifest.json"), """{ "sequence": 41 }""");
        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();
        Live(Port(5002));

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5002);
    }

    [Fact]
    public void A_failure_is_logged_and_never_thrown()
    {
        Live(Port(5001));
        File.WriteAllText(Path.Combine(_data.Path, "BackupSettings"), "a file where the folder should be");

        Folders().Write(V("0.1.14"), "startup").ShouldBeFalse();

        _log.ShouldHaveSingleItem().Failed.ShouldBeTrue();
        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();
        Folders().WasWritten(V("0.1.14")).ShouldBeFalse();
    }

    [Fact]
    public void An_ASCOM_Platform_that_cannot_be_asked_does_not_stop_the_set()
    {
        Live(Port(5001));

        Folders(() => throw new InvalidOperationException("no answer")).Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        _log.ShouldContain(e => e.Failed && e.Message.Contains("no answer"));
    }

    [Fact]
    public async Task Two_threads_writing_at_once_make_one_set_of_each_change()
    {
        const int changes = 40;
        var folders = Folders();
        using var together = new Barrier(2);
        for (var i = 1; i <= changes; i++)
        {
            Live(Port(5000 + i));
            bool Write()
            {
                together.SignalAndWait();
                return folders.Write(V("0.1.14"), "save");
            }

            // Each on a thread of its own, so that neither waits for a free one with the other at the barrier.
            var both = await Task.WhenAll(
                Task.Factory.StartNew(Write, CancellationToken.None, TaskCreationOptions.LongRunning,
                    TaskScheduler.Default),
                Task.Factory.StartNew(Write, CancellationToken.None, TaskCreationOptions.LongRunning,
                    TaskScheduler.Default));

            both.ShouldBe([true, true]);
            ShouldHoldAWholeSet(i, 5000 + i);
        }

        EarlierNames().ShouldBe(["35", "36", "37", "38", "39"]);
        for (var i = 35; i < changes; i++) PortOf(Earlier(i)).ShouldBe(5000 + i);
        _log.ShouldNotContain(e => e.Failed);
    }

    // --- Curves and models ---

    private bool WriteOwn(string trigger = "save") => Folders().Write(V("0.1.14"), trigger);

    [Fact]
    public void A_set_holds_the_curves_and_models_as_they_are()
    {
        Live(Port(5001));
        string[] names =
        [
            Curve, @"PointingModels\Mount1\deleted\x\old.json", @"PointingModels\Mount1\frame.json",
            @"PointingModels\Mount1\m.json", @"PointingModels\Mount1\m.points.jsonl"
        ];
        for (var i = 0; i < names.Length; i++) Put(_data.Path, names[i], "text of " + names[i], i);
        Directory.CreateDirectory(_data.File(@"Pec\Mount2Logs"));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        AllFiles(Set("0.1.14")).Where(f => f.Contains('\\')).ShouldBe(names, ignoreOrder: true);
        for (var i = 0; i < names.Length; i++)
        {
            Text(Set("0.1.14"), names[i]).ShouldBe("text of " + names[i]);
            File.GetLastWriteTimeUtc(Path.Combine(Set("0.1.14"), names[i])).ShouldBe(Night.AddMinutes(i));
        }
        Directory.Exists(Path.Combine(Set("0.1.14"), @"Pec\Mount2Logs")).ShouldBeTrue();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void A_new_curve_or_new_points_bring_the_newest_set_up_to_date_and_keep_its_number()
    {
        const string points = @"PointingModels\Mount1\m.points.jsonl";
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        Put(_data.Path, points, "one\n");
        WriteOwn("startup").ShouldBeTrue();
        _time.Advance(TimeSpan.FromHours(1));
        Put(_data.Path, @"Pec\Mount1Logs\b.json", "b");
        Put(_data.Path, points, "one\ntwo\n"); // longer, and of the same time
        Put(_data.Path, Curve, "A", minute: 5); // of the same length, and later

        WriteOwn().ShouldBeTrue();

        var set = Set("0.1.14");
        ShouldHoldAWholeSet(1, 5001);
        EarlierNames().ShouldBeEmpty();
        Text(set, @"Pec\Mount1Logs\b.json").ShouldBe("b");
        Text(set, points).ShouldBe("one\ntwo\n");
        Text(set, Curve).ShouldBe("A");
        // The manifest has the time and the reason of the last change.
        Json(set, "manifest.json")["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T11:00:00");
        Json(set, "manifest.json")["trigger"]!.GetValue<string>().ShouldBe("save");
    }

    [Fact]
    public void When_nothing_at_all_differs_nothing_is_written()
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        WriteOwn("startup").ShouldBeTrue();
        // Of the same length and time as the live one, so it stays if the curve is not copied again.
        Put(Set("0.1.14"), Curve, "z");
        var manifest = Text(Set("0.1.14"), "manifest.json");
        _time.Advance(TimeSpan.FromHours(1));

        WriteOwn().ShouldBeTrue();

        Text(Set("0.1.14"), Curve).ShouldBe("z");
        Text(Set("0.1.14"), "manifest.json").ShouldBe(manifest);
    }

    [Fact]
    public void An_earlier_set_keeps_the_curves_and_models_it_had()
    {
        const string model = @"PointingModels\Mount1\m.json";
        Live(Port(5001));
        Put(_data.Path, Curve, "old");
        Put(_data.Path, model, "model");
        WriteOwn().ShouldBeTrue();
        Live(Port(5002));
        Put(_data.Path, Curve, "new", minute: 5);

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        Text(Earlier(1), Curve).ShouldBe("old");
        Text(Earlier(1), model).ShouldBe("model");
        Text(Set("0.1.14"), Curve).ShouldBe("new");
        Text(Set("0.1.14"), model).ShouldBe("model");
    }

    [Fact]
    public void The_server_s_own_notes_brought_up_to_date_leave_the_curves_where_they_are()
    {
        static string Parked(string parked) =>
            $$"""
              { "schemaVersion": 3, "server": { "kestrelPort": 5001 },
                "slots": [ { "slot": 1, "park": { "atPark": {{parked}} } } ] }
              """;
        Live(Parked("false"));
        Put(_data.Path, Curve, "a");
        WriteOwn().ShouldBeTrue();
        // Known from a fresh copy by its text, its length and time being the live one's.
        Put(Set("0.1.14"), Curve, "z");
        Live(Parked("true"));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        Json(Set("0.1.14"), "settings.json")["slots"]![0]!["park"]!["atPark"]!.GetValue<bool>().ShouldBeTrue();
        Text(Set("0.1.14"), Curve).ShouldBe("z");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Files_being_written_are_left_out(bool intoAFirstSet)
    {
        Live(Port(5001));
        if (!intoAFirstSet) WriteOwn().ShouldBeTrue();
        Put(_data.Path, Curve, "a");
        Put(_data.Path, @"Pec\Mount1Logs\x.json.tmp", "part");
        Put(_data.Path, @"Pec\Mount1Logs\.write-123", "part");
        Put(_data.Path, @"PointingModels\.write-456\m.json", "part");

        WriteOwn().ShouldBeTrue();

        AllFiles(Set("0.1.14")).ShouldBe([Curve, "manifest.json", "settings.json", "sites.json"], ignoreOrder: true);
    }

    [Fact]
    public void A_points_file_open_for_adding_to_is_still_copied()
    {
        const string points = @"PointingModels\Mount1\m.points.jsonl";
        Live(Port(5001));
        Put(_data.Path, points, "");
        using (var adding = new FileStream(_data.File(points), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            adding.Write("one\ntw"u8);
            adding.Flush();
            WriteOwn().ShouldBeTrue();
            Text(Set("0.1.14"), points).ShouldBe("one\ntw"); // a torn last line is no error

            adding.Write("o\n"u8);
            adding.Flush();
            WriteOwn().ShouldBeTrue();
            Text(Set("0.1.14"), points).ShouldBe("one\ntwo\n");
        }

        File.ReadAllText(_data.File(points)).ShouldBe("one\ntwo\n");
        NumberOf(Set("0.1.14")).ShouldBe(1);
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void A_curve_removed_from_the_live_folder_is_removed_from_the_newest_set()
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        Put(_data.Path, @"Pec\Mount1Logs\b.json", "b");
        Put(_data.Path, @"Pec\Mount2Logs\c.json", "c");
        WriteOwn().ShouldBeTrue();
        File.Delete(_data.File(Curve));
        Directory.Delete(_data.File(@"Pec\Mount2Logs"), true);

        WriteOwn().ShouldBeTrue();

        AllFiles(Path.Combine(Set("0.1.14"), "Pec")).ShouldBe([@"Mount1Logs\b.json"]);
        Directory.Exists(Path.Combine(Set("0.1.14"), @"Pec\Mount2Logs")).ShouldBeFalse();
        NumberOf(Set("0.1.14")).ShouldBe(1);
    }

    [Fact]
    public void With_no_curves_or_models_folder_the_set_has_none_and_nothing_fails()
    {
        TwoSets();
        WriteOwn().ShouldBeTrue();

        foreach (var folder in new[] { Set("0.1.14"), Earlier(1) })
            foreach (var tree in new[] { "Pec", "PointingModels" })
                Directory.Exists(Path.Combine(folder, tree)).ShouldBeFalse();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData("Pec", false)]
    [InlineData("Pec", true)]
    [InlineData("PointingModels", false)]
    [InlineData("PointingModels", true)]
    public void A_live_folder_that_is_gone_takes_nothing_from_the_newest_set(string tree, bool noteChanged)
    {
        static string Parked(bool parked) =>
            $$"""
              { "schemaVersion": 3, "server": { "kestrelPort": 5001 },
                "slots": [ { "slot": 1, "park": { "atPark": {{(parked ? "true" : "false")}} } } ] }
              """;
        Live(Parked(false));
        Put(_data.Path, Curve, "curve of 5001");
        Put(_data.Path, @"PointingModels\Mount1\m.json", "model of 5001");
        WriteOwn("startup").ShouldBeTrue();
        var manifest = Text(Set("0.1.14"), "manifest.json");
        _time.Advance(TimeSpan.FromHours(1));
        Directory.Delete(_data.File(tree), true);
        Live(Parked(noteChanged));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        ShouldHaveCurvesOf(5001, Set("0.1.14"));
        EarlierNames().ShouldBeEmpty();
        Json(Set("0.1.14"), "settings.json")["slots"]![0]!["park"]!["atPark"]!.GetValue<bool>()
            .ShouldBe(noteChanged);
        // The folder that is gone is no difference of itself.
        (Text(Set("0.1.14"), "manifest.json") == manifest).ShouldBe(!noteChanged);
    }

    [Theory]
    [InlineData("Pec")]
    [InlineData(@"Pec\Mount1Logs")]
    public void What_cannot_be_reached_is_carried_over_from_the_set_before_and_so_outlasts_the_pruning(string part)
    {
        TwoSetsWithCurves();
        var outside = _data.File("outside");
        Directory.Move(_data.File(part), outside);
        using var link = new Junction(_data.File(part), outside);
        Directory.Move(outside, _data.File("away"));
        var folders = Folders();

        for (var port = 5003; port <= 5009; port++)
        {
            Live(Port(port));
            folders.Write(V("0.1.14"), "save", own: true, out var failed).ShouldBeTrue();
            failed.ShouldBeTrue();
        }

        // Each set that was written with the curve in reach has been removed.
        EarlierNames().ShouldBe(["4", "5", "6", "7", "8"]);
        ShouldHoldAWholeSet(9, 5009);
        foreach (var set in new[] { Set("0.1.14"), Earlier(4), Earlier(8) }) ShouldHaveCurvesOf(5002, set);

        Directory.Move(_data.File("away"), outside);
        Put(_data.Path, Curve, "changed", minute: 5);
        folders.Write(V("0.1.14"), "save", own: true, out var still).ShouldBeTrue();
        still.ShouldBeFalse();
        Text(Set("0.1.14"), Curve).ShouldBe("changed");
        ShouldHoldAWholeSet(9, 5009);
    }

    // Each would copy the sets into themselves, or read a set for the live curves.
    [Theory]
    [InlineData(@"Pec\link", "BackupSettings")]
    [InlineData(@"Pec\link", @"BackupSettings\GSMounts-0.1.14")]
    [InlineData(@"Pec\link", @"BackupSettings\GSMounts-0.1.14\Pec")]
    [InlineData(@"Pec\link", "")]
    [InlineData("Pec", "BackupSettings")]
    [InlineData("Pec", @"BackupSettings\GSMounts-0.1.14\Pec")]
    public void A_live_link_to_where_the_sets_are_is_not_followed_and_is_said_once(string at, string target)
    {
        TwoSetsWithCurves();
        if (at == "Pec") Directory.Delete(_data.File("Pec"), true);
        using var link = new Junction(_data.File(at), _data.File(target));
        Put(Set("0.1.14"), @"Pec\of the set.json", "in the set and not live");
        var folders = Folders();

        foreach (var port in new[] { 5002, 5003, 5003 })
        {
            Live(Port(port));
            folders.Write(V("0.1.14"), "save", own: true, out var failed).ShouldBeTrue();
            failed.ShouldBeTrue();
        }

        ShouldHoldAWholeSet(3, 5003);
        // A link in place of the whole folder says nothing of what is to go.
        AllFiles(Path.Combine(Set("0.1.14"), "Pec")).ShouldBe(at == "Pec"
            ? [@"Mount1Logs\a.json", "of the set.json"]
            : [@"Mount1Logs\a.json"]);
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message.ShouldSatisfyAllConditions(
            m => m.ShouldStartWith($"Settings of 0.1.14 (save) kept without {_data.File(at)}: "),
            m => m.ShouldContain("Remove the link"), m => m.ShouldNotContain("cannot be reached"));

        // Nor is it called out of reach when the live files are to be filed for another version.
        Folders().FileLive(V("0.1.15")).ShouldBeFalse();
        _log[^1].Message.ShouldSatisfyAllConditions(
            m => m.ShouldContain(_data.File(at)), m => m.ShouldContain("Remove the link"),
            m => m.ShouldNotContain("cannot be reached"));
    }

    [Fact]
    public void A_new_set_made_while_a_live_folder_is_gone_has_none_and_the_earlier_one_keeps_its_own()
    {
        TwoSetsWithCurves();
        Directory.Delete(_data.File("Pec"), true);
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(3, 5003);
        Directory.Exists(Path.Combine(Set("0.1.14"), "Pec")).ShouldBeFalse();
        Text(Set("0.1.14"), @"PointingModels\Mount1\m.json").ShouldBe("model of 5002");
        ShouldHaveCurvesOf(5002, Earlier(2));
    }

    [Fact]
    public void A_live_folder_that_is_there_and_empty_empties_the_newest_set_s()
    {
        TwoSetsWithCurves();
        Directory.Delete(_data.File("Pec"), true);
        Directory.CreateDirectory(_data.File("Pec"));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        Directory.GetFileSystemEntries(Path.Combine(Set("0.1.14"), "Pec")).ShouldBeEmpty();
        Text(Set("0.1.14"), @"PointingModels\Mount1\m.json").ShouldBe("model of 5002");
    }

    [Fact]
    public void A_mount_s_folder_that_cannot_be_reached_is_said_once_and_the_settings_are_still_kept()
    {
        var outside = _data.File("outside");
        Put(outside, "a.json", "a");
        using var link = new Junction(_data.File(@"Pec\Mount1Logs"), outside);
        Live(Port(5001));
        var folders = Folders();
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
        var manifest = Text(Set("0.1.14"), "manifest.json");
        _time.Advance(TimeSpan.FromHours(1));
        Directory.Move(outside, _data.File("away"));

        folders.Write(V("0.1.14"), "save").ShouldBeTrue();

        // Not a difference, so nothing is written for it.
        Text(Set("0.1.14"), Curve).ShouldBe("a");
        Text(Set("0.1.14"), "manifest.json").ShouldBe(manifest);

        Live(Port(5002));
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        Text(Set("0.1.14"), Curve).ShouldBe("a");
        Text(Earlier(1), Curve).ShouldBe("a");
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message.ShouldContain(_data.File(@"Pec\Mount1Logs"));

        Directory.Move(_data.File("away"), outside);
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        ShouldHoldAWholeSet(2, 5002);
        Text(Set("0.1.14"), Curve).ShouldBe("a");

        // Out of reach once more after it was back, it is said once more.
        Directory.Move(outside, _data.File("away"));
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        _log.Count(e => e.Failed).ShouldBe(2);
        Directory.Move(_data.File("away"), outside);
    }

    [Theory]
    [InlineData(@"Pec\Mount1Logs")]
    [InlineData("Pec")]
    public void A_set_that_lacks_what_cannot_be_reached_is_written_and_counts_as_failed(string part)
    {
        Directory.CreateDirectory(_data.File("outside"));
        using var link = new Junction(_data.File(part), _data.File("outside"));
        Directory.Move(_data.File("outside"), _data.File("away"));
        Live(Port(5001));
        var folders = Folders();

        for (var time = 1; time <= 2; time++)
        {
            folders.Write(V("0.1.14"), "save", own: true, out var failed).ShouldBeTrue();
            failed.ShouldBeTrue();
        }
        ShouldHoldAWholeSet(1, 5001);
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message
            .ShouldStartWith("Settings of 0.1.14 (save) kept without ");

        Directory.Move(_data.File("away"), _data.File("outside"));
        folders.Write(V("0.1.14"), "save", own: true, out var still).ShouldBeTrue();
        still.ShouldBeFalse();
    }

    [Theory]
    [InlineData("settings.json", true)]
    [InlineData("sites.json", true)]
    [InlineData("sites.json", false)] // gone for the instant in which it is replaced
    public void A_live_file_that_is_being_saved_is_waited_for(string name, bool held)
    {
        TwoSets();
        var stream = held
            ? new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.None)
            : null;
        if (!held) File.Move(_data.File(name), _data.File(name + ".bak"));

        Folders(pause: () =>
        {
            if (stream is not null) stream.Dispose();
            else File.Move(_data.File(name + ".bak"), _data.File(name));
        }).Write(V("0.1.14"), "save").ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData(5001)]
    [InlineData(5002)]
    public void A_live_folder_that_cannot_be_listed_is_not_taken_for_an_empty_one(int port)
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        WriteOwn().ShouldBeTrue();
        Live(Port(port));
        Directory.Delete(_data.File("Pec"), true);
        File.WriteAllText(_data.File("Pec"), "a file cannot be listed");

        Folders().Write(V("0.1.14"), "save", own: true, out var failed).ShouldBeTrue();

        failed.ShouldBeTrue();
        _log.ShouldContain(e => e.Failed && e.Message.Contains(_data.File("Pec")));
        ShouldHoldAWholeSet(port == 5001 ? 1 : 2, port);
        Text(Set("0.1.14"), Curve).ShouldBe("a");
        // To file them for another version, all must be there.
        Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeFalse();
    }

    [Theory]
    [InlineData(5001, 1)]
    [InlineData(5002, 2)]
    public void A_curve_that_cannot_be_opened_stops_nothing_else_and_the_next_write_brings_it_up_to_date(
        int port, int number)
    {
        const string held = @"Pec\Mount1Logs\b.json";
        const string never = @"Pec\Mount1Logs\c.json";
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        Put(_data.Path, held, "b");
        WriteOwn("startup").ShouldBeTrue();
        _time.Advance(TimeSpan.FromHours(1));
        Live(Port(port));
        Put(_data.Path, Curve, "changed");
        Put(_data.Path, held, "b changed");
        Put(_data.Path, never, "in no set yet");
        var folders = Folders();

        using (new FileStream(_data.File(held), FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(_data.File(never), FileMode.Open, FileAccess.Read, FileShare.None))
            for (var time = 1; time <= 2; time++)
            {
                folders.Write(V("0.1.14"), "save", own: true, out var failed).ShouldBeTrue();
                failed.ShouldBeTrue();
            }

        // Each is said once, in words that raise the alert.
        _log.Where(e => e.Failed).Select(e => e.Message).ShouldSatisfyAllConditions(
            m => m.Count().ShouldBe(2),
            m => m.ShouldAllBe(s => s.StartsWith("Settings of 0.1.14 (save) kept without ")),
            m => m.ShouldContain(s => s.Contains(_data.File(held))),
            m => m.ShouldContain(s => s.Contains(_data.File(never))));
        ShouldHoldAWholeSet(number, port);
        Text(Set("0.1.14"), Curve).ShouldBe("changed");
        Text(Set("0.1.14"), held).ShouldBe("b");
        File.Exists(Path.Combine(Set("0.1.14"), never)).ShouldBeFalse();

        folders.Write(V("0.1.14"), "save", own: true, out var still).ShouldBeTrue();

        still.ShouldBeFalse();
        ShouldHoldAWholeSet(number, port);
        Text(Set("0.1.14"), held).ShouldBe("b changed");
        Text(Set("0.1.14"), never).ShouldBe("in no set yet");
        Json(Set("0.1.14"), "manifest.json")["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T11:00:00");
    }

    // What is filed for another version may be deleted next, and must be all there.
    [Fact]
    public void A_curve_that_cannot_be_opened_still_stops_the_filing_for_another_version()
    {
        TwoSetsWithCurves();

        using (new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.None))
            Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeFalse();

        _log.ShouldContain(e => e.Failed && e.Message.Contains("a.json"));
    }

    [Fact]
    public void A_run_killed_before_the_manifest_had_the_time_of_a_new_curve_is_made_good()
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        WriteOwn("startup").ShouldBeTrue();
        _time.Advance(TimeSpan.FromHours(1));
        // The curve is in the set already; only the mark says that the manifest is behind it.
        Put(_data.Path, @"Pec\Mount1Logs\b.json", "b");
        Put(Set("0.1.14"), @"Pec\Mount1Logs\b.json", "b");
        File.WriteAllText(Path.Combine(Set("0.1.14"), ".updating"), "");

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        Json(Set("0.1.14"), "manifest.json")["createdUtc"]!.GetValue<string>().ShouldStartWith("2026-11-28T11:00:00");
    }

    [Fact]
    public void A_mark_left_on_a_set_goes_when_a_new_set_takes_its_place()
    {
        TwoSets();
        File.WriteAllText(Path.Combine(Set("0.1.14"), ".updating"), "");
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(3, 5003);
    }

    // --- Stopped part way ---

    // Set 1 with a curve in Earlier, and set 2 with another as the newest. The live files are set 2's.
    private void TwoSetsWithCurves()
    {
        foreach (var port in new[] { 5001, 5002 })
        {
            Live(Port(port));
            Put(_data.Path, Curve, $"curve of {port}");
            Put(_data.Path, @"PointingModels\Mount1\m.json", $"model of {port}");
            WriteOwn().ShouldBeTrue();
        }
    }

    private static void ShouldHaveCurvesOf(int port, string folder)
    {
        AllFiles(Path.Combine(folder, "Pec")).ShouldBe([@"Mount1Logs\a.json"]);
        AllFiles(Path.Combine(folder, "PointingModels")).ShouldBe([@"Mount1\m.json"]);
        Text(folder, Curve).ShouldBe($"curve of {port}");
        Text(folder, @"PointingModels\Mount1\m.json").ShouldBe($"model of {port}");
    }

    private static readonly string[] SetParts =
        ["settings.json", "sites.json", "manifest.json", "Pec", "PointingModels"];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_run_killed_while_a_set_with_curves_was_moved_out_is_put_right(int moved)
    {
        TwoSetsWithCurves();
        var folder = Set("0.1.14");
        Directory.CreateDirectory(Path.Combine(folder, ".leaving"));
        foreach (var part in SetParts.Take(moved))
            Directory.Move(Path.Combine(folder, part), Path.Combine(folder, ".leaving", part));

        Folders().NewestNumber(V("0.1.14")).ShouldBe(2);

        ShouldHoldAWholeSet(2, 5002);
        ShouldHaveCurvesOf(5002, folder);
        ShouldHaveCurvesOf(5001, Earlier(1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_run_killed_while_a_set_with_curves_was_moved_in_is_put_right(int moved)
    {
        TwoSetsWithCurves();
        var folder = Set("0.1.14");
        var left = Path.Combine(folder, ".left");
        Directory.CreateDirectory(left);
        foreach (var part in SetParts) Directory.Move(Path.Combine(folder, part), Path.Combine(left, part));
        var made = Path.Combine(folder, ".tmp-0123");
        foreach (var name in SetParts.Take(3)) Put(made, name, """{ "sequence": 3 }""");
        Put(made, @"Pec\Mount1Logs\new.json", "new");
        Put(made, @"PointingModels\Mount1\new.json", "new");
        foreach (var part in SetParts.Take(moved)) Directory.Move(Path.Combine(made, part), Path.Combine(folder, part));

        Folders().NewestNumber(V("0.1.14")).ShouldBe(2);

        ShouldHoldAWholeSet(2, 5002);
        ShouldHaveCurvesOf(5002, folder);
    }

    [Theory]
    [InlineData(".leaving-files", 1)]
    [InlineData(".left-files", 0)]
    [InlineData(".left-files", 1)]
    public void A_run_killed_while_only_the_files_were_exchanged_keeps_the_curves(string name, int inPlace)
    {
        TwoSetsWithCurves();
        var folder = Set("0.1.14");
        // The set's are now the only copies.
        Directory.Delete(_data.File("Pec"), true);
        Directory.Delete(_data.File("PointingModels"), true);
        var aside = Path.Combine(folder, name);
        Directory.CreateDirectory(aside);
        var moved = name == ".leaving-files" ? SetParts.Take(inPlace) : SetParts.Take(3);
        foreach (var part in moved) File.Move(Path.Combine(folder, part), Path.Combine(aside, part));
        if (name == ".left-files" && inPlace > 0) File.WriteAllText(Path.Combine(folder, "settings.json"), Port(9));

        Folders().NewestNumber(V("0.1.14")).ShouldBe(2);

        ShouldHoldAWholeSet(2, 5002);
        ShouldHaveCurvesOf(5002, folder);
    }

    [Fact]
    public void A_set_with_a_curve_held_open_stays_whole_and_the_next_write_succeeds()
    {
        TwoSetsWithCurves();
        Live(Port(5003));

        // No folder can be renamed while a file in it is open, however it is shared.
        using (new FileStream(Path.Combine(Set("0.1.14"), Curve), FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete))
        {
            WriteOwn().ShouldBeFalse();

            _log.ShouldContain(e => e.Failed);
            ShouldHoldAWholeSet(2, 5002);
            ShouldHaveCurvesOf(5002, Set("0.1.14"));
        }

        WriteOwn().ShouldBeTrue();
        ShouldHoldAWholeSet(3, 5003);
        ShouldHaveCurvesOf(5002, Set("0.1.14"));
        ShouldHaveCurvesOf(5002, Earlier(2));
    }

    [Fact]
    public void A_folder_held_for_a_moment_is_renamed_at_another_try()
    {
        TwoSetsWithCurves();
        Live(Port(5003));
        using var held = new FileStream(Path.Combine(Set("0.1.14"), Curve), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        var pauses = 0;

        // Let go in the pause before the second try, not after a time.
        Folders(pause: () =>
        {
            pauses++;
            held.Dispose();
        }).Write(V("0.1.14"), "save").ShouldBeTrue();

        pauses.ShouldBeGreaterThan(0);
        ShouldHoldAWholeSet(3, 5003);
        ShouldHaveCurvesOf(5002, Earlier(2));
    }

    // --- Sets that are set aside ---

    [Theory]
    [InlineData("{ not json", true)]
    [InlineData("{ not json", false)]
    [InlineData("[]", true)]
    public void A_newest_set_that_cannot_be_read_is_set_aside_and_a_new_one_follows_it(string content, bool own)
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        WriteOwn().ShouldBeTrue();
        File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), content);
        // Known as the damaged set's own by its text.
        Put(Set("0.1.14"), Curve, "z");

        Folders().Write(V("0.1.14"), "save", own).ShouldBeTrue();

        EarlierNames().ShouldBe(["1"]);
        Text(Earlier(1), "settings.json").ShouldBe(content);
        Text(Earlier(1), Curve).ShouldBe("z");
        File.Exists(Path.Combine(Earlier(1), "manifest.json")).ShouldBeTrue();
        ShouldHoldAWholeSet(2, 5001);
        Text(Set("0.1.14"), Curve).ShouldBe("a");
        _log.ShouldContain(e => e.Failed && e.Message.Contains("damaged"));

        // Once is enough.
        Folders().Write(V("0.1.14"), "save", own).ShouldBeTrue();
        ShouldHoldAWholeSet(2, 5001);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void A_newest_set_with_another_version_s_line_is_set_aside_in_the_same_way(string name)
    {
        TwoSets();
        var file = Json(Set("0.1.14"), name);
        file["appVersion"] = "0.1.15";
        File.WriteAllText(Path.Combine(Set("0.1.14"), name), file.ToJsonString());

        WriteOwn().ShouldBeTrue();

        EarlierNames().ShouldBe(["1", "2"]);
        Json(Earlier(2), name)["appVersion"]!.GetValue<string>().ShouldBe("0.1.15");
        ShouldHoldAWholeSet(3, 5002);
        Json(Set("0.1.14"), name)["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
    }

    [Fact]
    public void A_newest_set_with_no_version_line_is_given_it_and_keeps_its_number()
    {
        TwoSets();
        Live(Port(5002));
        File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), Port(5002));

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(2, 5002);
        EarlierNames().ShouldBe(["1"]);
        Json(Set("0.1.14"), "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
    }

    [Theory]
    [InlineData("sites.json", "{ torn")]
    [InlineData("manifest.json", "{ torn")]
    [InlineData("manifest.json", """{ "appVersion": "0.1.14" }""")]
    [InlineData("settings.json", null)]
    public void A_newest_set_with_any_part_unreadable_is_set_aside_as_it_is(string name, string? content)
    {
        TwoSets();
        var path = Path.Combine(Set("0.1.14"), name);
        if (content is null) File.Delete(path);
        else File.WriteAllText(path, content);

        WriteOwn().ShouldBeTrue();

        EarlierNames().ShouldBe(["1", "2"]);
        if (content is null) File.Exists(Path.Combine(Earlier(2), name)).ShouldBeFalse();
        else Text(Earlier(2), name).ShouldBe(content);
        ShouldHoldAWholeSet(3, 5002);
    }

    [Fact]
    public void Curves_left_in_a_folder_whose_files_are_gone_are_set_aside_and_not_deleted()
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        WriteOwn().ShouldBeTrue();
        foreach (var file in Directory.GetFiles(Set("0.1.14"))) File.Delete(file);
        Directory.Delete(_data.File("Pec"), true);

        WriteOwn().ShouldBeTrue();

        Text(Earlier(1), Curve).ShouldBe("a");
        ShouldHoldAWholeSet(2, 5001);
    }

    [Fact]
    public void A_newest_set_held_by_another_program_is_not_taken_for_a_damaged_one()
    {
        TwoSets();

        // Its file cannot be read, and that says nothing of what is in it. If it were being set aside, there would be
        // a pause as the folder is renamed, the file would be let go, and it would be done.
        using (var held = new FileStream(Path.Combine(Set("0.1.14"), "settings.json"), FileMode.Open, FileAccess.Read,
                   FileShare.Delete))
            Folders(pause: held.Dispose).Write(V("0.1.14"), "save").ShouldBeFalse();

        ShouldHoldAWholeSet(2, 5002);
        EarlierNames().ShouldBe(["1"]);
        WriteOwn().ShouldBeTrue();
        ShouldHoldAWholeSet(2, 5002);
    }

    [Fact]
    public void With_no_number_to_go_by_the_next_follows_the_highest_in_Earlier()
    {
        Live(Port(5001));
        WriteOwn().ShouldBeTrue();
        File.Delete(Path.Combine(Set("0.1.14"), "manifest.json"));
        Directory.CreateDirectory(Earlier(4));
        Directory.CreateDirectory(Earlier(6));

        WriteOwn().ShouldBeTrue();

        EarlierNames().ShouldBe(["4", "6", "7"]);
        PortOf(Earlier(7)).ShouldBe(5001);
        ShouldHoldAWholeSet(8, 5001);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("\"5\"")]
    [InlineData("1000000001")]
    [InlineData("2147483647")]
    [InlineData("99999999999")]
    public void A_sequence_that_is_no_usable_number_counts_as_none(string sequence)
    {
        TwoSets();
        File.WriteAllText(Path.Combine(Set("0.1.14"), "manifest.json"), $$"""{ "sequence": {{sequence}} }""");
        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        EarlierNames().ShouldBe(["1", "2"]);
        PortOf(Earlier(2)).ShouldBe(5002);
        ShouldHoldAWholeSet(3, 5003);
    }

    [Fact]
    public void A_sequence_lower_than_a_number_in_Earlier_is_not_used_again()
    {
        TwoSets();
        Directory.CreateDirectory(Earlier(5));
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        EarlierNames().ShouldBe(["1", "5", "6"]);
        PortOf(Earlier(6)).ShouldBe(5002);
        ShouldHoldAWholeSet(7, 5003);
    }

    [Fact]
    public void A_file_named_as_a_number_in_Earlier_does_not_stop_a_set_being_filed()
    {
        TwoSets();
        File.WriteAllText(Earlier(2), "a file");
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        File.ReadAllText(Earlier(2)).ShouldBe("a file");
        PortOf(Earlier(3)).ShouldBe(5002);
        ShouldHoldAWholeSet(4, 5003);
    }

    [Theory]
    [InlineData(1_000_000_001)]
    [InlineData(int.MaxValue)]
    public void A_number_in_Earlier_too_high_to_be_one_of_ours_is_ignored(int number)
    {
        TwoSets();
        Directory.CreateDirectory(Earlier(number));
        Live(Port(5003));

        WriteOwn().ShouldBeTrue();

        PortOf(Earlier(2)).ShouldBe(5002);
        ShouldHoldAWholeSet(3, 5003);
        Directory.Exists(Earlier(number)).ShouldBeTrue();
    }

    [Fact]
    public void A_newest_set_whose_number_cannot_be_read_is_logged_and_none_at_all_is_not()
    {
        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();
        _log.ShouldBeEmpty();
        TwoSets();
        _log.Clear();
        File.WriteAllText(Path.Combine(Set("0.1.14"), "manifest.json"), "{ torn");

        Folders().NewestNumber(V("0.1.14")).ShouldBeNull();

        _log.ShouldHaveSingleItem().Failed.ShouldBeTrue();
    }

    // --- When nothing is written ---

    [Theory]
    [InlineData(4, 1)]
    [InlineData(3, 2)]
    public void Nothing_is_written_while_the_live_file_is_in_a_format_this_build_cannot_save(int settings, int sites)
    {
        Live(Port(5001).Replace("\"schemaVersion\": 3", $"\"schemaVersion\": {settings}"),
            Sites.Replace("\"schemaVersion\": 1", $"\"schemaVersion\": {sites}"));
        var folders = Folders();

        folders.Write(V("0.1.14"), "startup").ShouldBeFalse();
        folders.Write(V("0.1.14"), "save").ShouldBeFalse();

        Directory.Exists(Path.Combine(_data.Path, "BackupSettings")).ShouldBeFalse();
        _log.ShouldHaveSingleItem(); // said once, not at every save

        // Filed to the version that wrote them, they are kept.
        folders.Write(V("0.1.15"), "version-change", own: false).ShouldBeTrue();
        PortOf(Set("0.1.15")).ShouldBe(5001);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_deleted_while_the_server_runs_is_not_made_again(bool allOfThem)
    {
        var folders = Folders();
        Live(Port(5001));
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
        Directory.Delete(allOfThem ? Path.Combine(_data.Path, "BackupSettings") : Set("0.1.14"), true);
        Live(Port(5002));

        folders.Write(V("0.1.14"), "save").ShouldBeFalse();

        Directory.Exists(Set("0.1.14")).ShouldBeFalse();
        _log.ShouldNotContain(e => e.Failed);

        // Files filed to a version go to its folder whether it was there or not.
        folders.Write(V("0.1.14"), "version-change", own: false).ShouldBeTrue();
        ShouldHoldAWholeSet(1, 5002);
    }

    [Fact]
    public void A_folder_in_the_list_in_another_case_counts_as_written()
    {
        Live(Port(5001));
        Directory.CreateDirectory(Path.Combine(_data.Path, "BackupSettings"));
        var list = Path.Combine(_data.Path, "BackupSettings", "written.txt");
        File.WriteAllLines(list, ["gsmounts-0.1.14"]);

        Folders().WasWritten(V("0.1.14")).ShouldBeTrue();
        WriteOwn().ShouldBeFalse();
        Directory.Exists(Set("0.1.14")).ShouldBeFalse();

        Directory.CreateDirectory(Set("0.1.14"));
        WriteOwn().ShouldBeTrue();
        File.ReadAllLines(list).ShouldBe(["gsmounts-0.1.14"]);
    }

    [Fact]
    public void Filing_to_another_version_does_not_judge_its_set()
    {
        string Later(int port) => Port(port).Replace("\"schemaVersion\": 3", "\"schemaVersion\": 4");
        var folder = Set("0.1.15");
        Live(Later(5001));
        Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeTrue();
        // Not even by its line.
        var settings = Json(folder, "settings.json");
        settings["appVersion"] = "0.1.16";
        File.WriteAllText(Path.Combine(folder, "settings.json"), settings.ToJsonString());

        Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeTrue();

        NumberOf(folder).ShouldBe(1);
        Directory.Exists(Path.Combine(folder, "Earlier")).ShouldBeFalse();

        Live(Later(5002));
        Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeTrue();

        NumberOf(folder).ShouldBe(2);
        PortOf(folder).ShouldBe(5002);
        PortOf(Path.Combine(folder, "Earlier", "1")).ShouldBe(5001);
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void A_live_file_gone_with_its_backup_there_is_being_saved_and_nothing_is_numbered(string name)
    {
        TwoSets();
        File.Move(_data.File(name), _data.File(name + ".bak"));

        WriteOwn().ShouldBeFalse();
        _log.ShouldContain(e => e.Failed && e.Message.Contains(name)); // not taken for no settings yet

        ShouldHoldAWholeSet(2, 5002);
        EarlierNames().ShouldBe(["1"]);
        File.Move(_data.File(name + ".bak"), _data.File(name));
        WriteOwn().ShouldBeTrue();
        ShouldHoldAWholeSet(2, 5002);
    }

    // --- Choosing a set ---

    // A version's set written from live files with that port, and with a curve and a model of it.
    private void SetOf(string version, int port)
    {
        Live(Port(port));
        Put(_data.Path, Curve, $"curve of {port}");
        Put(_data.Path, @"PointingModels\Mount1\m.json", $"model of {port}");
        Folders().Write(V(version), "save").ShouldBeTrue();
    }

    [Fact]
    public void A_set_can_be_used_when_it_reads_carries_its_folder_s_version_and_is_no_newer_in_format()
    {
        SetOf("0.1.14", 5001);
        SetOf("0.1.14", 5002);
        var older = Json(Set("0.1.14"), "settings.json");
        older["schemaVersion"] = 1;
        File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), older.ToJsonString());

        var set = Folders().Usable(V("0.1.14"), out var why);

        set.ShouldBe(new KeptSet(V("0.1.14"), Set("0.1.14"), 2, _time.GetUtcNow()));
        why.ShouldBeNull();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData("{ not json", "cannot be read")]
    [InlineData("[]", "cannot be read")]
    [InlineData("""{ "schemaVersion": 3, "appVersion": "0.1.15", "server": {}, "slots": [] }""", "0.1.15")]
    [InlineData("""{ "schemaVersion": 3, "appVersion": "0.1.14-dev", "server": {}, "slots": [] }""", "0.1.14-dev")]
    [InlineData("""{ "schemaVersion": 3, "appVersion": 14, "server": {}, "slots": [] }""", "14")]
    [InlineData("""{ "schemaVersion": 3, "server": {}, "slots": [] }""", "which version")]
    [InlineData("""{ "schemaVersion": 4, "appVersion": "0.1.14", "server": {}, "slots": [] }""", "format")]
    [InlineData("""{ "schemaVersion": 0, "appVersion": "0.1.14", "server": {}, "slots": [] }""", "format")]
    [InlineData("""{ "schemaVersion": "3", "appVersion": "0.1.14", "server": {}, "slots": [] }""", "format")]
    [InlineData("""{ "appVersion": "0.1.14", "server": {}, "slots": [] }""", "format")]
    [InlineData(null, "no settings.json")]
    public void A_set_that_cannot_be_used_says_why(string? settings, string said)
    {
        SetOf("0.1.14", 5001);
        var path = Path.Combine(Set("0.1.14"), "settings.json");
        if (settings is null) File.Delete(path);
        else File.WriteAllText(path, settings);

        Folders().Usable(V("0.1.14"), out var why).ShouldBeNull();

        // The rest of the sentence, for the folder's own name may have the words.
        why.ShouldNotBeNull().ShouldContain(Set("0.1.14"));
        why.Replace(Set("0.1.14"), "").ShouldContain(said);
    }

    [Fact]
    public void A_sites_file_in_a_newer_format_makes_the_set_unusable()
    {
        SetOf("0.1.14", 5001);
        var sites = Json(Set("0.1.14"), "sites.json");
        sites["schemaVersion"] = 2;
        File.WriteAllText(Path.Combine(Set("0.1.14"), "sites.json"), sites.ToJsonString());

        Folders().Usable(V("0.1.14"), out var why).ShouldBeNull();

        why.ShouldNotBeNull().ShouldContain("sites.json is in format 2");
    }

    [Fact]
    public void A_set_with_no_sites_file_can_be_used()
    {
        Live(Port(5001), sites: null);
        WriteOwn().ShouldBeTrue();

        Folders().Usable(V("0.1.14"), out var why).ShouldNotBeNull();

        why.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_no_folder_or_no_set_in_it_there_is_no_set_and_no_reason(bool folder)
    {
        if (folder) Directory.CreateDirectory(Path.Combine(Set("0.1.14"), "Earlier", "1"));

        Folders().Usable(V("0.1.14"), out var why).ShouldBeNull();

        why.ShouldBeNull();
        Directory.Exists(Set("0.1.14")).ShouldBe(folder);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ torn")]
    public void A_set_whose_manifest_says_nothing_can_be_used_and_has_the_time_of_its_settings(string? manifest)
    {
        SetOf("0.1.14", 5001);
        if (manifest is null) File.Delete(Path.Combine(Set("0.1.14"), "manifest.json"));
        else File.WriteAllText(Path.Combine(Set("0.1.14"), "manifest.json"), manifest);
        File.SetLastWriteTimeUtc(Path.Combine(Set("0.1.14"), "settings.json"), Night);

        Folders().Usable(V("0.1.14"), out _)
            .ShouldBe(new KeptSet(V("0.1.14"), Set("0.1.14"), 0, new DateTimeOffset(Night)));
    }

    [Fact]
    public void A_set_is_put_right_before_it_is_judged()
    {
        TwoSetsWithCurves();
        var left = Path.Combine(Set("0.1.14"), ".left");
        Directory.CreateDirectory(left);
        foreach (var part in SetParts) Directory.Move(Path.Combine(Set("0.1.14"), part), Path.Combine(left, part));
        File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), "{ torn");

        Folders().Usable(V("0.1.14"), out var why).ShouldNotBeNull().Number.ShouldBe(2);

        why.ShouldBeNull();
        ShouldHoldAWholeSet(2, 5002);
    }

    [Fact]
    public void A_set_that_cannot_be_put_right_or_read_for_now_is_not_taken_for_none()
    {
        TwoSetsWithCurves();
        var leaving = Path.Combine(Set("0.1.14"), ".leaving");
        Directory.CreateDirectory(leaving);
        // The whole set is out, so nothing of one is in the folder.
        foreach (var part in SetParts) Directory.Move(Path.Combine(Set("0.1.14"), part), Path.Combine(leaving, part));

        using (new FileStream(Path.Combine(leaving, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Folders(pause: () => { }).Usable(V("0.1.14"), out var why).ShouldBeNull();
            why.ShouldNotBeNull().ShouldContain(Set("0.1.14"));
        }

        Folders().Usable(V("0.1.14"), out _).ShouldNotBeNull();
        var held = new FileStream(Path.Combine(Set("0.1.14"), "settings.json"), FileMode.Open, FileAccess.Read,
            FileShare.None);
        using (held)
        {
            Folders(pause: () => { }).Usable(V("0.1.14"), out var why).ShouldBeNull();
            why.ShouldNotBeNull().ShouldContain(Set("0.1.14"));
            // Let go in the pause before another try.
            Folders(pause: held.Dispose).Usable(V("0.1.14"), out _).ShouldNotBeNull();
        }
    }

    [Fact]
    public void The_nearest_set_is_the_highest_version_below()
    {
        foreach (var version in new[] { "0.1.9", "0.1.12", "0.1.13", "0.1.13-dev", "0.1.14", "0.1.15" })
            SetOf(version, 5001);

        Folders().Nearest(V("0.1.14")).ShouldNotBeNull().Version.ShouldBe(V("0.1.13-dev"));
        Folders().Nearest(V("0.1.12")).ShouldNotBeNull().Version.ShouldBe(V("0.1.9"));
    }

    [Fact]
    public void With_none_below_the_nearest_is_the_lowest_above()
    {
        foreach (var version in new[] { "0.1.14", "0.1.16", "0.1.15", "0.1.100" }) SetOf(version, 5001);

        Folders().Nearest(V("0.1.14")).ShouldNotBeNull().Version.ShouldBe(V("0.1.15"));
    }

    [Theory]
    [InlineData("0.1.13", "0.1.12")]
    [InlineData("0.1.12,0.1.13", "0.1.15")]
    [InlineData("0.1.12,0.1.13,0.1.15", null)]
    public void A_folder_whose_set_cannot_be_used_is_passed_over(string damaged, string? found)
    {
        foreach (var version in new[] { "0.1.12", "0.1.13", "0.1.15" }) SetOf(version, 5001);
        foreach (var version in damaged.Split(','))
            File.WriteAllText(Path.Combine(Set(version), "settings.json"), "{ torn");

        (Folders().Nearest(V("0.1.14"))?.Version.ToString()).ShouldBe(found);

        foreach (var version in damaged.Split(','))
            _log.ShouldContain(e => e.Failed && e.Message.Contains(Set(version))); // and it is said
    }

    [Fact]
    public void A_folder_named_otherwise_is_passed_over()
    {
        SetOf("0.1.13", 5001);
        foreach (var name in new[] { "GSMounts-0.1.13 - Copy", "0.1.12", "GSMounts-0.1.012", "GSMounts-0.1.12.0" })
            Directory.Move(Copied("0.1.13"), _data.File(Path.Combine("BackupSettings", name)));
        Directory.Delete(Set("0.1.13"), true);
        Folders().Nearest(V("0.1.14")).ShouldBeNull();

        // Its case does not matter.
        SetOf("0.1.11", 5001);
        Directory.Move(Set("0.1.11"), _data.File("aside"));
        Directory.Move(_data.File("aside"), _data.File(@"BackupSettings\gsmounts-0.1.11"));
        Folders().Nearest(V("0.1.14")).ShouldNotBeNull().Version.ShouldBe(V("0.1.11"));
        _log.ShouldNotContain(e => e.Failed);

        string Copied(string version)
        {
            var copy = _data.File("copy");
            FolderMirror.Update(Set(version), copy, () => { }, _ => { });
            return copy;
        }
    }

    [Fact]
    public void Looking_for_the_nearest_changes_nothing_in_a_folder_it_has_no_need_to_read()
    {
        foreach (var version in new[] { "0.1.12", "0.1.13", "0.1.14", "0.1.15" })
        {
            SetOf(version, 5001);
            Directory.CreateDirectory(Path.Combine(Set(version), ".tmp-0123"));
        }

        Folders().Nearest(V("0.1.14")).ShouldNotBeNull().Version.ShouldBe(V("0.1.13"));

        foreach (var version in new[] { "0.1.12", "0.1.14", "0.1.15" })
            Directory.Exists(Path.Combine(Set(version), ".tmp-0123")).ShouldBeTrue(version);
        Directory.Exists(Path.Combine(Set("0.1.13"), ".tmp-0123")).ShouldBeFalse();
    }

    [Fact]
    public void Before_there_are_any_folders_there_is_no_nearest_set_and_nothing_is_said()
    {
        Folders().Nearest(V("0.1.14")).ShouldBeNull();

        _log.ShouldBeEmpty();
    }

    // --- Putting a set in place ---

    private KeptSet UsableSet(string version) => Folders().Usable(V(version), out _).ShouldNotBeNull();

    [Fact]
    public void A_set_put_in_place_replaces_the_settings_sites_curves_and_models()
    {
        SetOf("0.1.14", 5001);
        Put(Set("0.1.14"), @"Pec\Mount1Logs\b.json", "b");
        Put(Set("0.1.14"), "sites.json", Sites.Replace("{ ", """{ "appVersion": "0.1.14", """, StringComparison.Ordinal)
            .Replace("-33.9", "51.5"));
        SetOf("0.1.15", 5002);
        var kept = AllText(Set("0.1.14"));

        Folders().PutInPlace(UsableSet("0.1.14")).ShouldBeTrue();

        // As they are in the set, the version's line too.
        foreach (var name in new[] { "settings.json", "sites.json" })
            File.ReadAllBytes(_data.File(name)).ShouldBe(File.ReadAllBytes(Path.Combine(Set("0.1.14"), name)));
        PortOf(_data.Path).ShouldBe(5001);
        AllFiles(_data.File("Pec")).ShouldBe([@"Mount1Logs\a.json", @"Mount1Logs\b.json"]);
        Text(_data.Path, Curve).ShouldBe("curve of 5001");
        Text(_data.Path, @"PointingModels\Mount1\m.json").ShouldBe("model of 5001");
        Text(_data.Path, "settings.json.bak").ShouldBe(Port(5002));
        AllText(Set("0.1.14")).ShouldBe(kept);
        ShouldHaveCurvesOf(5002, Set("0.1.15"));
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void Sites_the_set_does_not_hold_are_left_and_curves_and_models_it_does_not_hold_go()
    {
        Live(Port(5001), sites: null);
        WriteOwn().ShouldBeTrue();
        SetOf("0.1.15", 5002);

        Folders().PutInPlace(UsableSet("0.1.14")).ShouldBeTrue();

        PortOf(_data.Path).ShouldBe(5001);
        Text(_data.Path, "sites.json").ShouldBe(Sites);
        File.Exists(_data.File("sites.json.bak")).ShouldBeFalse();
        foreach (var tree in new[] { "Pec", "PointingModels" }) Directory.Exists(_data.File(tree)).ShouldBeFalse();
        ShouldHaveCurvesOf(5002, Set("0.1.15"));
    }

    [Fact]
    public void A_set_that_cannot_be_put_in_place_leaves_everything_as_it_was()
    {
        SetOf("0.1.14", 5001);
        SetOf("0.1.15", 5002);
        var before = AllText(_data.Path);
        var set = UsableSet("0.1.14");

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Folders().PutInPlace(set).ShouldBeFalse();

        AllText(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed);
    }

    [Theory]
    [InlineData("settings.json", "{ torn")]
    [InlineData("settings.json", """{ "schemaVersion": 4, "appVersion": "0.1.14" }""")]
    [InlineData("sites.json", "{ torn")]
    public void A_set_spoiled_since_it_was_found_usable_is_not_put_in_place(string name, string content)
    {
        SetOf("0.1.14", 5001);
        SetOf("0.1.15", 5002);
        var before = AllText(_data.Path);
        var set = UsableSet("0.1.14");
        File.WriteAllText(Path.Combine(set.Folder, name), content);

        Folders().PutInPlace(set).ShouldBeFalse();

        AllText(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed && e.Message.Contains(set.Folder) && e.Message.Contains(name));
    }

    [Fact]
    public void Live_files_left_part_replaced_are_put_right_when_asked_and_first_of_all()
    {
        SetOf("0.1.14", 5001);
        SetOf("0.1.15", 5002);
        var before = AllText(_data.Path);

        StopAPutPartWay(_data.Path);
        Folders().MendLive(out _);
        AllText(_data.Path).ShouldBe(before);

        StopAPutPartWay(_data.Path);
        Folders().BeginAgain(V("0.1.16"), UsableSet("0.1.14")).ShouldNotBeNull();
        AllText(_data.Path).ShouldBe(before);
        ShouldHaveCurvesOf(5002, Path.Combine(Set("0.1.16"), "Earlier", "1"));

        StopAPutPartWay(_data.Path);
        Folders().PutInPlace(UsableSet("0.1.14")).ShouldBeTrue();
        ShouldHaveCurvesOf(5001, _data.Path);
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void Mending_says_whether_the_live_files_are_whole()
    {
        SetOf("0.1.14", 5001);
        var before = AllText(_data.Path);
        Folders().MendLive(out _).ShouldBeTrue(); // nothing to mend

        StopAPutPartWay(_data.Path);
        // The set's curve, in place: its folder cannot be taken out again while it is open.
        using (new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Folders(pause: () => { }).MendLive(out _).ShouldBeFalse();
            _log.ShouldContain(e => e.Failed);
        }

        Folders().MendLive(out var putAside).ShouldBeTrue();
        putAside.ShouldBeNull(); // nothing was written meanwhile
        AllText(_data.Path).ShouldBe(before);
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
        Folders().MendLive(out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("sites.json")]
    [InlineData("settings.json")]
    [InlineData(Curve)]
    public void Mending_says_where_what_was_written_meanwhile_is_kept(string name)
    {
        SetOf("0.1.14", 5001);
        var before = AllText(_data.Path);
        Folders().MendLive(out var none).ShouldBeTrue();
        none.ShouldBeNull();

        StopAPutPartWay(_data.Path);
        var work = _data.File(".gsmounts-put-0123");
        foreach (var file in new[] { "settings.json", "sites.json" })
            File.Copy(_data.File(file), Path.Combine(work, "was", file));
        Put(_data.Path, name, "written meanwhile", minute: 60);
        using (new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Folders(pause: () => { }).MendLive(out var failed).ShouldBeFalse();
            failed.ShouldBeNull();
        }

        Folders().MendLive(out var kept).ShouldBeTrue();

        kept.ShouldBe(Directory.GetDirectories(_data.Path, ".gsmounts-kept-*").ShouldHaveSingleItem());
        AllText(kept!).ShouldContain(l => l.EndsWith(name + " = written meanwhile"));
        AllText(_data.Path).Where(l => !l.StartsWith('.')).ShouldBe(before);

        Folders().MendLive(out var again).ShouldBeTrue(); // told once
        again.ShouldBeNull();
    }

    [Fact]
    public void Live_files_that_are_part_replaced_are_kept_as_no_version_s_set()
    {
        SetOf("0.1.14", 5001);
        StopAPutPartWay(_data.Path);

        Folders().Write(V("0.1.14"), "version-change", own: false).ShouldBeFalse();
        Folders().Write(V("0.1.15"), "save").ShouldBeFalse();

        ShouldHaveCurvesOf(5001, Set("0.1.14"));
        Directory.Exists(Set("0.1.15")).ShouldBeFalse();
        Folders().MendLive(out _);
        Folders().Write(V("0.1.15"), "save").ShouldBeTrue();
        ShouldHaveCurvesOf(5001, Set("0.1.15"));
    }

    [Fact]
    public void A_read_only_file_in_a_set_is_replaced_and_removed_as_any_other()
    {
        Live(Port(5001));
        Put(_data.Path, Curve, "a");
        Put(_data.Path, @"Pec\Mount1Logs\b.json", "b");
        Put(_data.Path, @"Pec\Mount1Logs\c", "c");
        WriteOwn().ShouldBeTrue();
        foreach (var file in Directory.GetFiles(Set("0.1.14"), "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.ReadOnly);
        Put(_data.Path, Curve, "changed");
        File.Delete(_data.File(@"Pec\Mount1Logs\b.json"));
        File.Delete(_data.File(@"Pec\Mount1Logs\c"));
        Put(_data.Path, @"Pec\Mount1Logs\c\d.json", "d"); // a folder where the set has a file

        WriteOwn().ShouldBeTrue();

        ShouldHoldAWholeSet(1, 5001);
        AllFiles(Path.Combine(Set("0.1.14"), "Pec")).ShouldBe([@"Mount1Logs\a.json", @"Mount1Logs\c\d.json"]);
        Text(Set("0.1.14"), Curve).ShouldBe("changed");
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void An_earlier_set_with_read_only_files_is_still_removed_when_its_turn_comes()
    {
        TwoSetsWithCurves();
        foreach (var file in Directory.GetFiles(Earlier(1), "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.ReadOnly);

        for (var port = 5003; port <= 5007; port++)
        {
            Live(Port(port));
            WriteOwn().ShouldBeTrue();
        }

        EarlierNames().ShouldBe(["2", "3", "4", "5", "6"]);
        ShouldHoldAWholeSet(7, 5007); // nothing is left of it under another name
        _log.ShouldNotContain(e => e.Failed);
    }

    // --- Beginning a folder again ---

    [Fact]
    public void Beginning_again_keeps_what_was_live_as_set_one_and_the_set_brought_forward_as_two()
    {
        SetOf("0.1.13", 5001);
        SetOf("0.1.14", 5002);
        Directory.Delete(Set("0.1.14"), true);
        var before = AllText(_data.Path);
        var from = AllText(Set("0.1.13"));

        var kept = Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13"));

        kept.ShouldBe(Earlier(1));
        // Marked as one that is still to be put in place, until it is.
        File.Exists(Path.Combine(Set("0.1.14"), ".bring-forward")).ShouldBeTrue();
        Folders().EndForward(V("0.1.14"));
        ShouldHoldAWholeSet(2, 5001);
        ShouldHaveCurvesOf(5001, Set("0.1.14"));
        PortOf(Earlier(1)).ShouldBe(5002);
        NumberOf(Earlier(1)).ShouldBe(1);
        ShouldHaveCurvesOf(5002, Earlier(1));
        foreach (var folder in new[] { Set("0.1.14"), Earlier(1) })
            foreach (var name in new[] { "settings.json", "sites.json", "manifest.json" })
                Json(folder, name)["appVersion"]!.GetValue<string>().ShouldBe("0.1.14");
        // Neither the live files nor the set it comes from is changed.
        AllText(_data.Path).ShouldBe(before);
        AllText(Set("0.1.13")).ShouldBe(from);
        Directory.GetFileSystemEntries(_data.File("BackupSettings")).Select(Path.GetFileName)
            .ShouldBe(["GSMounts-0.1.13", "GSMounts-0.1.14", "written.txt"], ignoreOrder: true);
        _log.ShouldNotContain(e => e.Failed);

        // It is then put in place as any other.
        Folders().PutInPlace(UsableSet("0.1.14")).ShouldBeTrue();
        PortOf(_data.Path).ShouldBe(5001);
        ShouldHaveCurvesOf(5001, _data.Path);
    }

    // What was live then is in no other set, and may hold a night's work.
    [Fact]
    public void The_set_of_the_files_replaced_when_a_folder_is_begun_again_stays_beside_five_others()
    {
        SetOf("0.1.13", 5001);
        SetOf("0.1.14", 5002);
        Directory.Delete(Set("0.1.14"), true);
        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldBe(Earlier(1));
        Folders().EndForward(V("0.1.14"));
        var kept = Bytes(Earlier(1));
        kept.ShouldContain(f => f.StartsWith(Curve, StringComparison.Ordinal));

        for (var port = 5003; port <= 5008; port++)
        {
            Live(Port(port));
            // Made anew, as after a restart: only what is on the disk can say which set it is.
            Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        }

        EarlierNames().ShouldBe(["1", "3", "4", "5", "6", "7"]);
        Bytes(Earlier(1)).ShouldBe(kept);
        ShouldHoldAWholeSet(8, 5008);
        // Filing to it from another version keeps it too.
        Live(Port(5009));
        Folders().Write(V("0.1.14"), "version-change", own: false).ShouldBeTrue();
        EarlierNames().ShouldBe(["1", "4", "5", "6", "7", "8"]);
        Bytes(Earlier(1)).ShouldBe(kept);
        _log.ShouldNotContain(e => e.Failed);
    }

    // Each file with all that is in it.
    private static string[] Bytes(string folder) =>
        [.. AllFiles(folder).Select(f => $"{f}: {Convert.ToHexString(File.ReadAllBytes(Path.Combine(folder, f)))}")];

    [Fact]
    public void Beginning_again_lists_the_folder_as_written_once()
    {
        SetOf("0.1.13", 5001);

        var folders = Folders();
        folders.BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldNotBeNull();
        File.ReadAllLines(_data.File(@"BackupSettings\written.txt")).ShouldBe(["GSMounts-0.1.13", "GSMounts-0.1.14"]);

        // Deleted while the server runs, it is not made again, as any other that was written.
        Directory.Delete(_data.File("BackupSettings"), true);
        folders.Write(V("0.1.14"), "save").ShouldBeFalse();
    }

    [Fact]
    public void Beginning_again_with_the_folder_there_fails_and_changes_nothing()
    {
        SetOf("0.1.13", 5001);
        SetOf("0.1.14", 5002);
        var before = AllText(Set("0.1.14"));

        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldBeNull();

        AllText(Set("0.1.14")).ShouldBe(before);
        EarlierNames().ShouldBeEmpty();
        _log.ShouldContain(e => e.Failed && e.Message.Contains($"{Set("0.1.14")} is there"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Beginning_again_that_fails_leaves_no_folder(bool liveHeld)
    {
        SetOf("0.1.13", 5001);
        Put(_data.Path, @"PointingModels\Mount1\n.json", "n");
        var from = UsableSet("0.1.13");

        using (new FileStream(liveHeld
                       ? _data.File(@"PointingModels\Mount1\n.json")
                       : Path.Combine(Set("0.1.13"), @"PointingModels\Mount1\m.json"),
                   FileMode.Open, FileAccess.Read, FileShare.None))
            Folders().BeginAgain(V("0.1.14"), from).ShouldBeNull();

        Directory.GetFileSystemEntries(_data.File("BackupSettings")).Select(Path.GetFileName)
            .ShouldBe(["GSMounts-0.1.13", "written.txt"], ignoreOrder: true);
        Folders().WasWritten(V("0.1.14")).ShouldBeFalse();
        _log.ShouldContain(e => e.Failed);
    }

    [Fact]
    public void Beginning_again_fails_when_a_live_folder_may_not_be_listed_and_not_for_a_link_to_nowhere()
    {
        SetOf("0.1.13", 5001);
        var from = UsableSet("0.1.13");
        Directory.CreateDirectory(_data.File("x"));
        using var link = new Junction(_data.File(@"Pec\Mount2Logs"), _data.File("x"));
        Directory.Delete(_data.File("x"));
        var folder = new DirectoryInfo(_data.File(@"Pec\Mount1Logs"));
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(refused);
        folder.SetAccessControl(access);
        try
        {
            Folders().BeginAgain(V("0.1.14"), from).ShouldBeNull();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            new DirectoryInfo(folder.FullName).SetAccessControl(access);
        }

        Directory.Exists(Set("0.1.14")).ShouldBeFalse();
        Folders().BeginAgain(V("0.1.14"), from).ShouldNotBeNull();
        ShouldHaveCurvesOf(5001, Earlier(1));
    }

    [Theory]
    [InlineData(@"Pec\Mount2Logs")]
    [InlineData("Pec")]
    public void Beginning_again_fails_when_part_of_the_set_to_bring_forward_cannot_be_reached(string part)
    {
        SetOf("0.1.13", 5001);
        FolderMirror.Remove(Path.Combine(Set("0.1.13"), part));
        Directory.CreateDirectory(_data.File("x"));
        using var link = new Junction(Path.Combine(Set("0.1.13"), part), _data.File("x"));
        Directory.Delete(_data.File("x"));

        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldBeNull();

        Directory.Exists(Set("0.1.14")).ShouldBeFalse();
        _log.ShouldContain(e => e.Failed && e.Message.Contains(Path.Combine(Set("0.1.13"), part)));
    }

    [Fact]
    public void Beginning_again_with_the_live_curves_a_link_to_nowhere_says_so_and_goes_on()
    {
        SetOf("0.1.13", 5001);
        Directory.Delete(_data.File("Pec"), true);
        Directory.CreateDirectory(_data.File("x"));
        using var link = new Junction(_data.File("Pec"), _data.File("x"));
        Directory.Delete(_data.File("x"));

        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldNotBeNull();

        ShouldHaveCurvesOf(5001, Set("0.1.14"));
        _log.ShouldContain(e => e.Failed && e.Message.Contains(_data.File("Pec")));
    }

    [Fact]
    public void Beginning_again_does_not_follow_a_live_link_to_where_the_sets_are()
    {
        SetOf("0.1.13", 5001);
        using var link = new Junction(_data.File(@"Pec\link"), _data.File("BackupSettings"));
        var lacking = new List<string>();

        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13"), lacking).ShouldNotBeNull();

        lacking.ShouldBeEmpty(); // what is behind it is where it was
        _log.Where(e => e.Failed).ShouldHaveSingleItem().Message.ShouldContain(_data.File(@"Pec\link"));
        ShouldHaveCurvesOf(5001, Earlier(1));
        // To file the live files for another version, all must be there.
        Folders().Write(V("0.1.15"), "version-change", own: false).ShouldBeFalse();
    }

    [Fact]
    public void What_a_stopped_beginning_left_is_removed_by_the_next()
    {
        SetOf("0.1.13", 5001);
        Put(_data.File(@"BackupSettings\.tmp-0123"), @"Earlier\1\settings.json", "{}");

        Folders().Nearest(V("0.1.14")).ShouldNotBeNull().Version.ShouldBe(V("0.1.13"));
        Folders().BeginAgain(V("0.1.14"), UsableSet("0.1.13")).ShouldNotBeNull();

        Directory.Exists(_data.File(@"BackupSettings\.tmp-0123")).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_forgotten_is_written_again_and_others_stay_in_the_list()
    {
        var list = _data.File(@"BackupSettings\written.txt");
        var folders = Folders();
        folders.Forget(V("0.1.14")); // no list yet
        Directory.Exists(_data.File("BackupSettings")).ShouldBeFalse();
        Live(Port(5001));
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        File.WriteAllLines(list, ["GSMounts-0.1.13", "gsmounts-0.1.14", "GSMounts-0.1.14-dev"]);
        Directory.Delete(Set("0.1.14"), true);
        folders.Write(V("0.1.14"), "save").ShouldBeFalse();

        folders.Forget(V("0.1.15"));
        File.ReadAllLines(list).Length.ShouldBe(3);
        folders.Forget(V("0.1.14"));

        File.ReadAllLines(list).ShouldBe(["GSMounts-0.1.13", "GSMounts-0.1.14-dev"]);
        folders.WasWritten(V("0.1.14")).ShouldBeFalse();
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        _log.ShouldNotContain(e => e.Failed);
    }
}
