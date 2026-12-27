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
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// PEC curve files say their format. One from a newer version of the program is left exactly as it is, and its name is
/// not taken; one from an older version is brought up to date (docs/specs/settings-backups.md).
/// </summary>
public sealed class PecFormatTests : IDisposable
{
    private const string Key = "slot1.pec.files";
    private static readonly DateTime LongAgo = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private sealed class Step(int from, Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => from;
        public void Apply(JsonObject root) => apply(root);
    }

    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly List<SlotManager> _starts = [];
    private readonly string _folder;

    public PecFormatTests()
    {
        _folder = Path.Combine(_h.Services.PecFolder!, LogFiles.FolderOf(1));
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        foreach (var slots in _starts) slots.Dispose();
        _h.Dispose();
    }

    // The engine as at a start of the server: the folder is read afresh.
    private PecEngine Fresh(SessionServices? services = null)
    {
        var slots = new SlotManager(services ?? _h.Services);
        _starts.Add(slots);
        return slots[1].Pec;
    }

    // The engine of a later build, which writes format 2.
    private PecEngine Later(params ISettingsMigration[] steps) =>
        Fresh(_h.Services with { PecFormat = 2, PecSteps = steps });

    private static string Text(string name, int? format = null)
    {
        var root = JsonNode.Parse(PecReviewTests.Curve(name))!.AsObject();
        root["createdUtc"] = LongAgo;
        root.Remove("formatVersion");
        if (format is { } number) root["formatVersion"] = number;
        return root.ToJsonString();
    }

    // A newer format, whose shape this build could not read either.
    private static string Newer(string name) =>
        $$"""{ "formatVersion": 2, "name": "{{name}}", "a": { "sine": [8] }, "b": "elsewhere" }""";

    // The same shape, the number written as FormatSteps does not take it for a format.
    private static string Odd(string property, string number) =>
        Newer("a").Replace("\"formatVersion\": 2", $"\"{property}\": {number}");

    private string Put(string file, string text)
    {
        var path = Path.Combine(_folder, file);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, LongAgo);
        return path;
    }

    private string[] Listing() => [.. Directory.GetFileSystemEntries(_folder).Select(p => Path.GetFileName(p)).Order()];

    private void ShouldBeAsPut(string file, string text)
    {
        var path = Path.Combine(_folder, file);
        File.ReadAllText(path).ShouldBe(text);
        File.GetLastWriteTimeUtc(path).ShouldBe(LongAgo);
    }

    private static string[] Names(PecEngine pec) => [.. pec.Read().Models.Select(m => m.Name).Order()];

    private Alert[] Raised() => [.. _h.Alerts!.All().Where(a => a.Key == Key)];

    private JsonObject Saved(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, file)))!.AsObject();

    [Fact]
    public void A_saved_curve_says_its_format()
    {
        var pec = Fresh();

        pec.Import(Text("a"));

        File.ReadAllText(Path.Combine(_folder, "a.json")).ShouldContain("\"formatVersion\": 1");
        pec.Export("a", pemPro: false).Contents.ShouldContain("\"formatVersion\": 1");
    }

    // It is not written again to add the number: a curve's file changes only when the curve is saved.
    [Fact]
    public void A_curve_file_with_no_format_number_is_the_first_format()
    {
        var text = Text("a");
        text.ShouldNotContain("formatVersion");
        Put("a.json", text);

        var pec = Fresh();

        Names(pec).ShouldBe(["a"]);
        Raised().ShouldBeEmpty();
        ShouldBeAsPut("a.json", text);
        Listing().ShouldBe(["a.json"]);
        pec.Rename("a", "b");
        Saved("b.json")["formatVersion"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public void A_curve_file_in_a_newer_format_is_left_where_it_is_and_said()
    {
        Put("a.json", Newer("a"));
        Put("mine.json", Text("mine", 1));

        Names(Fresh()).ShouldBe(["mine"]);

        ShouldBeAsPut("a.json", Newer("a"));
        Listing().ShouldBe(["a.json", "mine.json"]);
        var alert = Raised().ShouldHaveSingleItem();
        (alert.Severity, alert.Slot, alert.Resolved).ShouldBe((AlertSeverity.Warning, 1, false));
        alert.Message.ShouldBe(
            "The PEC curve file a.json was written by a newer version of GS.Mounts and is left as it is");
        _h.Monitor.Entries.ShouldContain(e => e.Type == MonitorType.Warning && e.Message.Contains(alert.Message));
    }

    [Fact]
    public void Several_curve_files_in_a_newer_format_are_all_named_in_one_alert()
    {
        foreach (var name in new[] { "c", "a", "b" }) Put(name + ".json", Newer(name));

        Names(Fresh()).ShouldBeEmpty();

        Raised().ShouldHaveSingleItem().Message.ShouldBe(
            "The PEC curve files a.json, b.json and c.json were written by a newer version of GS.Mounts and are left " +
            "as they are");
    }

    [Fact]
    public void The_alert_is_over_when_a_later_start_finds_no_such_file()
    {
        var path = Put("a.json", Newer("a"));
        Fresh().Read();
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeFalse();
        File.Delete(path);

        Fresh().Read();

        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_alert_is_over_when_a_later_start_finds_no_folder()
    {
        Put("a.json", Newer("a"));
        Fresh().Read();
        Directory.Delete(_folder, recursive: true);

        Fresh().Read();

        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void Files_that_are_not_curves_are_not_judged()
    {
        Put("notes.txt", Newer("notes"));
        Put("a.json.v1.bak", Newer("a"));

        Names(Fresh()).ShouldBeEmpty();

        Raised().ShouldBeEmpty();
        Listing().ShouldBe(["a.json.v1.bak", "notes.txt"]);
    }

    [Fact]
    public void A_damaged_curve_file_is_logged_and_left_out_and_raises_no_alert()
    {
        Put("a.json", "{ not json");

        Names(Fresh()).ShouldBeEmpty();

        _h.Monitor.Entries.ShouldContain(e => e.Message.StartsWith("PEC: a.json could not be read"));
        Raised().ShouldBeEmpty();
        ShouldBeAsPut("a.json", "{ not json");
        Listing().ShouldBe(["a.json"]);
    }

    // What it holds may be all there is of a curve, or be a newer one that cannot be told for one.
    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("""{ "name": "a" }""")]
    public void A_file_that_is_not_among_the_curves_is_not_written_over(string text)
    {
        Put("a.json", text);
        var pec = Fresh();

        pec.Import(Text("A")).ShouldBe("A 2");
        Should.Throw<InvalidOperationException>(() => pec.Rename("A 2", "a"));

        Names(pec).ShouldBe(["A 2"]);
        ShouldBeAsPut("a.json", text);
        Listing().ShouldBe(["A 2.json", "a.json"], ignoreOrder: true);
        Raised().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("formatVersion", "\"2\"")]
    [InlineData("FormatVersion", "2")]
    [InlineData("formatVersion", "2.5")]
    [InlineData("formatVersion", "3000000000")]
    public void A_newer_format_written_in_another_way_is_still_newer(string property, string number)
    {
        var text = Odd(property, number);
        text.ShouldContain($"\"{property}\": {number}");
        Put("a.json", text);
        var mine = Text("mine");
        Put("mine.json", mine);
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);

        pec.Import(Text("a")).ShouldBe("a 2");
        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "a"));

        Names(pec).ShouldBe(["a 2", "mine"]);
        ShouldBeAsPut("a.json", text);
        ShouldBeAsPut("mine.json", mine);
        Listing().ShouldBe(["a 2.json", "a.json", "mine.json"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("formatVersion", "\"2\"")]
    [InlineData("FormatVersion", "2")]
    [InlineData("formatVersion", "2.5")]
    [InlineData("formatVersion", "3000000000")]
    public void A_curve_s_own_file_is_left_when_it_has_become_one_that_cannot_be_read(string property, string number)
    {
        Put("mine.json", Text("mine"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        Put("mine.json", Odd(property, number));

        // Written over its own file, as a resync does.
        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "Mine"));
        pec.Delete("mine");

        Names(pec).ShouldBeEmpty();
        ShouldBeAsPut("mine.json", Odd(property, number));
        Listing().ShouldBe(["mine.json"]);
    }

    // The file can be read and not deleted: this shows only once the curve is written under its new name.
    [Fact]
    public void A_rename_whose_old_file_cannot_be_deleted_leaves_no_new_one_and_can_be_made_again()
    {
        Put("mine.json", Text("mine"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);

        using (new FileStream(Path.Combine(_folder, "mine.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Should.Throw<IOException>(() => pec.Rename("mine", "moved"));

        Listing().ShouldBe(["mine.json"]);
        Names(pec).ShouldBe(["mine"]);
        ShouldBeAsPut("mine.json", Text("mine"));
        pec.Rename("mine", "moved");
        Listing().ShouldBe(["moved.json"]);
        Names(pec).ShouldBe(["moved"]);
    }

    // Its format cannot be told while it is held, so nothing is done to it, nor begun and left half done.
    [Fact]
    public void A_curve_s_own_file_that_another_program_holds_is_not_written_over_or_deleted()
    {
        Put("mine.json", Text("mine"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        var path = Put("mine.json", Newer("mine"));

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Action[] refused =
                [() => pec.Rename("mine", "Mine"), () => pec.Rename("mine", "moved"), () => pec.Delete("mine")];
            foreach (var action in refused)
                Should.Throw<InvalidOperationException>(action).Message.ShouldContain("held by another program");
            Listing().ShouldBe(["mine.json"]);
        }

        Names(pec).ShouldBe(["mine"]);
        ShouldBeAsPut("mine.json", Newer("mine"));
    }

    // The number is judged however it is written, or a newer curve would be played as if it were this build's.
    [Theory]
    [InlineData("formatVersion", "\"2\"")]
    [InlineData("FormatVersion", "2")]
    public void A_newer_format_written_in_another_way_is_said_when_the_rest_can_be_read(string property, string number)
    {
        var text = Text("a")[..^1] + $", \"{property}\": {number} }}";
        Put("a.json", text);
        var pec = Fresh();

        Names(pec).ShouldBeEmpty();

        Raised().ShouldHaveSingleItem().Message.ShouldContain("a.json was written by a newer version");
        Should.Throw<InvalidOperationException>(() => pec.Import(text)).Message.ShouldContain("newer version");
        pec.Import(Text("a")).ShouldBe("a 2");
        ShouldBeAsPut("a.json", text);
    }

    // The number follows a space: brackets are not kept in a curve's name.
    [Theory]
    [InlineData("a")]
    [InlineData("A")]
    public void A_new_curve_does_not_take_the_name_of_a_newer_file(string name)
    {
        Put("a.json", Newer("a"));
        var pec = Fresh();

        pec.Import(Text(name)).ShouldBe(name + " 2");

        ShouldBeAsPut("a.json", Newer("a"));
        Names(pec).ShouldBe([name + " 2"]);
        Listing().ShouldBe([name + " 2.json", "a.json"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("A")]
    public void A_curve_cannot_be_renamed_onto_a_newer_file(string newName)
    {
        Put("a.json", Newer("a"));
        var mine = Text("mine", 1);
        Put("mine.json", mine);
        var pec = Fresh();

        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", newName));

        ShouldBeAsPut("a.json", Newer("a"));
        ShouldBeAsPut("mine.json", mine);
        Names(pec).ShouldBe(["mine"]);
        Listing().ShouldBe(["a.json", "mine.json"]);
    }

    [Fact]
    public void A_newer_file_cannot_be_reached_by_its_name()
    {
        Put("a.json", Newer("a"));
        var pec = Fresh();

        Should.Throw<KeyNotFoundException>(() => pec.Delete("a"));
        Should.Throw<KeyNotFoundException>(() => pec.Rename("a", "b"));
        Should.Throw<KeyNotFoundException>(() => pec.Select("a"));
        Should.Throw<KeyNotFoundException>(() => pec.Export("a", pemPro: false));

        ShouldBeAsPut("a.json", Newer("a"));
        Listing().ShouldBe(["a.json"]);
    }

    // Put there by hand, or by another version, while the server runs.
    [Fact]
    public void A_newer_file_that_comes_after_the_folder_was_read_is_left_as_it_is()
    {
        Put("mine.json", Text("mine"));
        Put("other.json", Text("other"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine", "other"]);
        Put("a.json", Newer("a"));
        Put("mine.json", Newer("mine"));

        pec.Import(Text("a")).ShouldBe("a 2");
        Should.Throw<InvalidOperationException>(() => pec.Rename("other", "a"));
        // Written over its own file, as a resync does.
        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "Mine"));
        pec.Rename("mine", "moved");
        ShouldBeAsPut("mine.json", Newer("mine"));
        pec.Import(Text("mine")).ShouldBe("mine 2");

        ShouldBeAsPut("a.json", Newer("a"));
        ShouldBeAsPut("mine.json", Newer("mine"));
        Listing().ShouldBe(["a 2.json", "a.json", "mine 2.json", "mine.json", "moved.json", "other.json"],
            ignoreOrder: true);
    }

    // Taken away by hand while the server runs: it is then as if it had never been there.
    [Theory]
    [InlineData("a")]
    [InlineData("A")]
    public void The_name_of_a_newer_file_that_has_been_removed_is_free_for_a_new_curve(string name)
    {
        var path = Put("a.json", Newer("a"));
        var pec = Fresh();
        Names(pec).ShouldBeEmpty();
        File.Delete(path);

        pec.Import(Text(name)).ShouldBe(name);

        Listing().ShouldBe([name + ".json"]);
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        // It is the program's own file now, to be deleted with its curve.
        pec.Delete(name);
        Listing().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a")]
    [InlineData("A")]
    public void A_curve_can_be_renamed_onto_a_newer_file_that_has_been_removed(string newName)
    {
        var path = Put("a.json", Newer("a"));
        Put("mine.json", Text("mine", 1));
        var pec = Fresh();
        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", newName));
        File.Delete(path);

        pec.Rename("mine", newName);

        Names(pec).ShouldBe([newName]);
        Listing().ShouldBe([newName + ".json"]);
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_name_of_a_newer_file_is_free_when_its_whole_folder_has_been_removed()
    {
        Put("a.json", Newer("a"));
        var pec = Fresh();
        Names(pec).ShouldBeEmpty();
        Directory.Delete(_folder, recursive: true);

        pec.Import(Text("a")).ShouldBe("a");

        Listing().ShouldBe(["a.json"]);
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_alert_names_only_the_newer_files_that_are_still_there_and_they_are_refused_as_before()
    {
        foreach (var name in new[] { "a", "b", "c" }) Put(name + ".json", Newer(name));
        Put("mine.json", Text("mine", 1));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        File.Delete(Path.Combine(_folder, "b.json"));

        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "a")).Message.ShouldBe(
            "There is already a PEC curve file a.json, which this version cannot use and leaves as it is");

        var alert = Raised().ShouldHaveSingleItem();
        alert.Resolved.ShouldBeFalse();
        alert.Message.ShouldBe(
            "The PEC curve files a.json and c.json were written by a newer version of GS.Mounts and are left as they " +
            "are");
        pec.Import(Text("c")).ShouldBe("c 2");
        ShouldBeAsPut("a.json", Newer("a"));
        ShouldBeAsPut("c.json", Newer("c"));
        Listing().ShouldBe(["a.json", "c 2.json", "c.json", "mine.json"], ignoreOrder: true);
    }

    // The list that was read is over; the shorter one is there to be seen, but is not news to be told again.
    [Fact]
    public void An_alert_that_was_read_does_not_go_on_naming_a_removed_file()
    {
        Put("a.json", Newer("a"));
        var path = Put("b.json", Newer("b"));
        var pec = Fresh();
        Names(pec).ShouldBeEmpty();
        var read = Raised().ShouldHaveSingleItem();
        _h.Alerts!.Acknowledge(read.Id);
        File.Delete(path);

        pec.Import(Text("b")).ShouldBe("b");

        Raised().Single(a => a.Id == read.Id).Resolved.ShouldBeTrue();
        var now = Raised().Where(a => !a.Resolved).ShouldHaveSingleItem();
        now.Message.ShouldBe(
            "The PEC curve file a.json was written by a newer version of GS.Mounts and is left as it is");
        now.Quiet.ShouldBeTrue();
    }

    [Fact]
    public void The_name_of_a_file_that_could_not_be_brought_up_to_date_is_free_once_it_is_removed()
    {
        var path = Put("a.json", Text("a"));
        Put("b.json", Newer("b").Replace("2", "3"));
        var pec = Later();
        Names(pec).ShouldBeEmpty();
        File.Delete(path);

        pec.Import(Text("a", 2)).ShouldBe("a");

        Listing().ShouldBe(["a.json", "b.json"]);
        Raised().ShouldHaveSingleItem().Message.ShouldBe(
            "The PEC curve file b.json was written by a newer version of GS.Mounts and is left as it is");
    }

    [Fact]
    public void A_newer_file_put_back_after_it_was_removed_is_refused_and_named_again()
    {
        var path = Put("a.json", Newer("a"));
        var mine = Text("mine", 1);
        Put("mine.json", mine);
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        File.Delete(path);
        pec.Import(Text("other"));
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        Put("a.json", Newer("a"));

        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "a")).Message.ShouldContain("cannot use");

        var alert = Raised().Where(a => !a.Resolved).ShouldHaveSingleItem();
        alert.Message.ShouldBe(
            "The PEC curve file a.json was written by a newer version of GS.Mounts and is left as it is");
        alert.Quiet.ShouldBeFalse();
        ShouldBeAsPut("a.json", Newer("a"));
        ShouldBeAsPut("mine.json", mine);
    }

    // Over the file of a curve in the list, and then the curve's own again.
    [Fact]
    public void A_newer_file_found_in_the_place_of_a_curve_s_own_is_named_until_the_curve_is_back()
    {
        Put("mine.json", Text("mine"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        Put("mine.json", Newer("mine"));

        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "Mine"));

        Raised().ShouldHaveSingleItem().Message.ShouldContain("mine.json was written by a newer version");
        ShouldBeAsPut("mine.json", Newer("mine"));
        Put("mine.json", Text("mine"));
        pec.Delete("mine");
        Listing().ShouldBeEmpty();
        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    // It is read into the list at the next start; until then its name is taken.
    [Fact]
    public void A_usable_curve_put_in_a_newer_file_s_place_is_not_called_newer()
    {
        Put("a.json", Newer("a"));
        var mine = Text("mine", 1);
        Put("mine.json", mine);
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        Put("a.json", Text("a", 1));

        Should.Throw<InvalidOperationException>(() => pec.Rename("mine", "a")).Message.ShouldBe(
            "There is already a PEC curve file a.json, which is not in the list until GS.Mounts is restarted: " +
            "nothing was changed");

        Raised().ShouldHaveSingleItem().Resolved.ShouldBeTrue();
        pec.Import(Text("a")).ShouldBe("a 2");
        ShouldBeAsPut("a.json", Text("a", 1));
        ShouldBeAsPut("mine.json", mine);
        Names(Fresh()).ShouldBe(["a", "a 2", "mine"]);
    }

    // Each is asked only whether it is still there: it may be on a slow disk, or held by another program for good.
    [Fact]
    public void Other_newer_files_that_another_program_holds_are_not_waited_for()
    {
        foreach (var name in new[] { "a", "b", "c" }) Put(name + ".json", Newer(name));
        Put("mine.json", Text("mine", 1));
        var waits = 0;
        var pec = Fresh(_h.Services with { PecWait = () => waits++ });
        Names(pec).ShouldBe(["mine"]);

        FileStream Hold(string name) => new(Path.Combine(_folder, name), FileMode.Open, FileAccess.Read, FileShare.None);
        using (Hold("a.json"))
        using (Hold("b.json"))
        using (Hold("c.json"))
        {
            pec.Rename("mine", "moved");
            waits.ShouldBe(0);
            // The one asked about is waited for, and its name stays taken.
            Should.Throw<InvalidOperationException>(() => pec.Rename("moved", "a")).Message.ShouldContain("cannot use");
            waits.ShouldBeGreaterThan(0);
        }

        Names(pec).ShouldBe(["moved"]);
        Raised().ShouldHaveSingleItem().Message.ShouldContain("a.json, b.json and c.json");
        foreach (var name in new[] { "a", "b", "c" }) ShouldBeAsPut(name + ".json", Newer(name));
    }

    // Half of a character that takes two, in the name of a property: JSON as it is written, and no text can be made of
    // it. The files are read in the order of their names.
    [Fact]
    public void A_curve_file_with_a_name_in_it_that_is_no_text_does_not_keep_the_others_out_of_the_list()
    {
        Put("a.json", Text("a", 1));
        var text = Put("b.json", Text("b", 1).Insert(1, "\"\\ud800\": 1, "));
        Put("c.json", Text("c", 1));

        Names(Fresh()).ShouldBe(["a", "c"]);

        File.ReadAllText(text).ShouldContain("ud800");
        _h.Monitor.Entries.ShouldContain(e => e.Message.StartsWith("PEC: b.json could not be read"));
    }

    // One made usable is known for that once its own name is asked about.
    [Fact]
    public void The_alert_goes_on_naming_the_files_still_newer_when_one_has_been_made_usable()
    {
        Put("a.json", Newer("a"));
        Put("b.json", Newer("b"));
        var pec = Fresh();
        Names(pec).ShouldBeEmpty();
        Put("a.json", Text("a"));

        pec.Import(Text("a")).ShouldBe("a 2");

        Raised().ShouldHaveSingleItem().Message.ShouldBe(
            "The PEC curve file b.json was written by a newer version of GS.Mounts and is left as it is");
    }

    // Still newer, or not to be told: it is left as it was named.
    [Theory]
    [InlineData("formatVersion", "\"2\"")]
    [InlineData("FormatVersion", "2")]
    [InlineData(null, null)]
    public void A_newer_file_replaced_by_one_not_known_to_be_usable_is_still_named(string? property, string? number)
    {
        Put("a.json", Newer("a"));
        var pec = Fresh();
        Names(pec).ShouldBeEmpty();
        var text = property is null ? "{ not json" : Text("a")[..^1] + $", \"{property}\": {number} }}";
        Put("a.json", text);

        pec.Import(Text("a")).ShouldBe("a 2");

        var alert = Raised().ShouldHaveSingleItem();
        (alert.Resolved, alert.Message.Contains("a.json was written by a newer")).ShouldBe((false, true));
        ShouldBeAsPut("a.json", text);
    }

    [Fact]
    public void Deleting_a_curve_whose_file_is_now_a_newer_one_leaves_the_file()
    {
        Put("mine.json", Text("mine"));
        var pec = Fresh();
        Names(pec).ShouldBe(["mine"]);
        Put("mine.json", Newer("mine"));

        pec.Delete("mine");

        Names(pec).ShouldBeEmpty();
        ShouldBeAsPut("mine.json", Newer("mine"));
    }

    // Its format is not known, so it may be a newer one.
    [Fact]
    public void A_new_curve_does_not_take_the_name_of_a_file_another_program_held_while_the_folder_was_read()
    {
        var path = Put("a.json", Text("a"));
        PecEngine pec;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            pec = Fresh();
            Names(pec).ShouldBeEmpty();
        }

        // The name in another case is the same file's.
        pec.Import(Text("A")).ShouldBe("A 2");

        ShouldBeAsPut("a.json", Text("a"));
        _h.Monitor.Entries.ShouldContain(e => e.Message.StartsWith("PEC: a.json could not be read"));
    }

    [Fact]
    public void A_curve_file_in_a_newer_format_is_refused_at_import()
    {
        var pec = Fresh();

        Should.Throw<InvalidOperationException>(() => pec.Import(Newer("a"), "a.json"))
            .Message.ShouldBe("That PEC curve file was written by a newer version of GS.Mounts");
        Should.Throw<InvalidOperationException>(() => pec.Import(Text("a", 2), "a.json"))
            .Message.ShouldContain("newer version");

        Names(pec).ShouldBeEmpty();
        Listing().ShouldBeEmpty();
    }

    [Fact]
    public void An_older_curve_file_is_brought_up_to_date_when_there_is_a_step()
    {
        var text = Text("a");
        Put("a.json", text);

        var pec = Later(new Step(1, root => root["source"] = "from the step"));

        Names(pec).ShouldBe(["a"]);
        pec.Read().Models.Single().Source.ShouldBe("from the step");
        Raised().ShouldBeEmpty();
        Saved("a.json")["formatVersion"]!.GetValue<int>().ShouldBe(2);
        File.ReadAllText(Path.Combine(_folder, "a.json.v1.bak")).ShouldBe(text);
        Listing().ShouldBe(["a.json", "a.json.v1.bak"]);
        // And this build then leaves what the later one wrote.
        Names(Fresh()).ShouldBeEmpty();
        Raised().ShouldHaveSingleItem();
    }

    [Fact]
    public void An_older_curve_file_with_no_step_is_left_where_it_is_and_said()
    {
        Put("a.json", Text("a"));
        Put("b.json", Newer("b").Replace("2", "3"));

        var pec = Later();

        Names(pec).ShouldBeEmpty();
        ShouldBeAsPut("a.json", Text("a"));
        Listing().ShouldBe(["a.json", "b.json"]);
        Raised().ShouldHaveSingleItem().Message.ShouldBe(
            "The PEC curve file b.json was written by a newer version of GS.Mounts and is left as it is. " +
            "The PEC curve file a.json could not be brought up to date and is left as it is");
        pec.Import(Text("a", 2)).ShouldBe("a 2");
        ShouldBeAsPut("a.json", Text("a"));
    }

    [Fact]
    public void An_older_curve_is_brought_up_to_date_as_it_is_imported()
    {
        var pec = Later(new Step(1, root => root["source"] = "from the step"));

        pec.Import(Text("a")).ShouldBe("a");

        pec.Read().Models.Single().Source.ShouldBe("from the step");
        Saved("a.json")["formatVersion"]!.GetValue<int>().ShouldBe(2);
        Listing().ShouldBe(["a.json"]);
    }

    [Fact]
    public void An_older_curve_with_no_step_is_refused_at_import()
    {
        var pec = Later();

        Should.Throw<InvalidOperationException>(() => pec.Import(Text("a")))
            .Message.ShouldBe("That PEC curve file could not be brought up to date");

        Listing().ShouldBeEmpty();
    }
}
