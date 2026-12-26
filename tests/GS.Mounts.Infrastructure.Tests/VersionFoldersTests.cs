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
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The sets of settings kept for each version (docs/specs/settings-backups.md).</summary>
public sealed class VersionFoldersTests : IDisposable
{
    private const string Sites = """{ "schemaVersion": 1, "sites": [ { "id": 1, "latitudeDeg": -33.9 } ] }""";

    private readonly TempDirectory _data = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly List<(bool Failed, string Message)> _log = [];

    public void Dispose() => _data.Dispose();

    private VersionFolders Folders(Func<string?>? ascom = null) => new(
        _data.Path, new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", ascom ?? (() => "7.1")), 3, 1,
        (failed, message) =>
        {
            lock (_log) _log.Add((failed, message));
        }, _time);

    private static BuildVersion V(string text)
    {
        BuildVersion.TryParse(text, out var version).ShouldBeTrue();
        return version;
    }

    private static JsonNode Json(string folder, string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;

    private void Live(string settings, string? sites = Sites)
    {
        File.WriteAllText(_data.File("settings.json"), settings);
        if (sites is null) File.Delete(_data.File("sites.json"));
        else File.WriteAllText(_data.File("sites.json"), sites);
    }

    private static string Port(int port) =>
        $$"""{ "schemaVersion": 3, "server": { "kestrelPort": {{port}} }, "slots": [] }""";

    private string Set(string version) => Path.Combine(_data.Path, "BackupSettings", "GSMounts-" + version);

    private string Earlier(int number) => Path.Combine(Set("0.1.14"), "Earlier", number.ToString("D"));

    private static int PortOf(string folder) =>
        Json(folder, "settings.json")["server"]!["kestrelPort"]!.GetValue<int>();

    private static int NumberOf(string folder) => Json(folder, "manifest.json")["sequence"]!.GetValue<int>();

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
        Directory.GetDirectories(folder).Select(Path.GetFileName).ShouldBeSubsetOf(["Earlier"]);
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

    [Theory]
    [InlineData("settings.json", "{ torn")]
    [InlineData("manifest.json", """{ "appVersion": "0.1.14" }""")]
    public void A_newest_set_that_cannot_be_read_is_not_written_over(string name, string content)
    {
        TwoSets();
        File.WriteAllText(Path.Combine(Set("0.1.14"), name), content);
        Live(Port(5003));

        Folders().Write(V("0.1.14"), "save").ShouldBeFalse();

        File.ReadAllText(Path.Combine(Set("0.1.14"), name)).ShouldBe(content);
        _log.ShouldContain(e => e.Failed);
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
}
