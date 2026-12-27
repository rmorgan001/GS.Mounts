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
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A file's format number, and the steps from an older format to the one this build writes.</summary>
public sealed class FormatStepsTests : IDisposable
{
    private const string Property = "schemaVersion";
    private const string Old = """{ "schemaVersion": 1, "name": "M31" }""";
    private static readonly DateTime LongAgo = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private sealed class Step(int from, Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => from;
        public void Apply(JsonObject root) => apply(root);
    }

    private readonly TempDirectory _folder = new();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);

    public void Dispose() => _folder.Dispose();

    private string X => _folder.File("x.json");

    private string Put(string text)
    {
        File.WriteAllText(X, text);
        File.SetLastWriteTimeUtc(X, LongAgo);
        return X;
    }

    private string[] Names() =>
        [.. Directory.GetFileSystemEntries(_folder.Path).Select(p => Path.GetFileName(p)).Order()];

    // Two steps, given out of order: each notes what it found, so the order they ran in shows.
    private static ISettingsMigration[] TwoSteps() =>
    [
        new Step(2, root => root["second"] = root.ContainsKey("first") ? "after the first" : "alone"),
        new Step(1, root => root["first"] = root[Property]!.GetValue<int>())
    ];

    [Theory]
    [InlineData("""{ "schemaVersion": 1 }""", FormatOf.Current, 1)]
    [InlineData("""{ }""", FormatOf.Current, 1)]
    [InlineData("""{ "schemaVersion": 2, "shape": ["changed"] }""", FormatOf.Newer, 2)]
    [InlineData("""{ "schemaVersion": 2, "shape": { "a": 1, "a": 2 } }""", FormatOf.Newer, 2)]
    [InlineData("""{ not json""", FormatOf.Unreadable, 0)]
    [InlineData("", FormatOf.Unreadable, 0)]
    public void A_file_s_format_is_told_without_reading_the_rest(string text, FormatOf expected, int found)
    {
        FormatSteps.Of(Put(text), Property, 1, out var format).ShouldBe(expected);
        format.ShouldBe(found);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": "1" }""")]
    [InlineData("""{ "schemaVersion": 1.5 }""")]
    [InlineData("""{ "schemaVersion": 0 }""")]
    [InlineData("""{ "schemaVersion": -2 }""")]
    [InlineData("""{ "schemaVersion": null }""")]
    [InlineData("""{ "schemaVersion": [1] }""")]
    [InlineData("""{ "schemaVersion": 1, "schemaVersion": 2 }""")]
    public void A_format_that_is_not_a_whole_number_of_one_or_more_is_unreadable(string text)
    {
        FormatSteps.Of(Put(text), Property, 1, out var format).ShouldBe(FormatOf.Unreadable);
        format.ShouldBe(0);
    }

    [Theory]
    [InlineData("""[ { "schemaVersion": 1 } ]""")]
    [InlineData("""3""")]
    [InlineData("""null""")]
    public void A_file_that_does_not_hold_an_object_is_unreadable(string text)
    {
        FormatSteps.Of(Put(text), Property, 1, out var format).ShouldBe(FormatOf.Unreadable);
        format.ShouldBe(0);
    }

    // Half of a character that takes two: no text can be made of that name.
    [Fact]
    public void A_file_with_a_name_that_is_no_text_is_unreadable()
    {
        var file = _folder.File("x.json");
        File.WriteAllText(file, "{ \"\\ud800\": 1, \"formatVersion\": 1 }");

        FormatSteps.Of(file, "formatVersion", 1, out var found).ShouldBe(FormatOf.Unreadable);
        found.ShouldBe(0);
    }

    [Fact]
    public void The_format_is_read_from_the_property_asked_for()
    {
        Put("""{ "schemaVersion": 1, "format": 2 }""");

        FormatSteps.Of(X, "format", 3, out var format).ShouldBe(FormatOf.Older);
        format.ShouldBe(2);
    }

    [Fact]
    public void A_file_that_is_not_there_is_missing()
    {
        FormatSteps.Of(X, Property, 1, out var format).ShouldBe(FormatOf.Missing);
        format.ShouldBe(0);
        FormatSteps.Of(Path.Combine(_folder.Path, "none", "x.json"), Property, 1, out _).ShouldBe(FormatOf.Missing);
    }

    // The store makes ten tries, so it waits nine times.
    [Fact]
    public void A_file_another_program_will_not_let_go_of_is_unreadable_after_every_try()
    {
        using var held = new FileStream(Put(Old), FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = 0;

        FormatSteps.Of(X, Property, 1, out var format, () => waits++).ShouldBe(FormatOf.Unreadable);

        format.ShouldBe(0);
        waits.ShouldBe(9);
    }

    [Fact]
    public void A_file_held_for_a_moment_is_tried_again()
    {
        using var held = new FileStream(Put(Old), FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = 0;

        var told = FormatSteps.Of(X, Property, 1, out _, () =>
        {
            waits++;
            held.Dispose();
        });

        told.ShouldBe(FormatOf.Current);
        waits.ShouldBe(1);
    }

    [Fact]
    public void An_older_file_is_brought_up_to_date_and_the_file_from_before_is_kept()
    {
        var before = File.ReadAllBytes(Put(Old));

        FormatSteps.BringUpToDate(X, Property, 3, TwoSteps());

        var now = JsonNode.Parse(File.ReadAllText(X))!.AsObject();
        now[Property]!.GetValue<int>().ShouldBe(3);
        now["first"]!.GetValue<int>().ShouldBe(1);
        now["second"]!.GetValue<string>().ShouldBe("after the first");
        now["name"]!.GetValue<string>().ShouldBe("M31");
        File.ReadAllBytes(_folder.File("x.json.v1.bak")).ShouldBe(before);
        Names().ShouldBe(["x.json", "x.json.v1.bak"]);
    }

    [Fact]
    public void A_file_with_no_format_number_is_brought_up_from_format_one()
    {
        Put("""{ "name": "M31" }""");

        FormatSteps.BringUpToDate(X, "format", 2, [new Step(1, root => root["first"] = true)]);

        var now = JsonNode.Parse(File.ReadAllText(X))!.AsObject();
        now["format"]!.GetValue<int>().ShouldBe(2);
        now["first"]!.GetValue<bool>().ShouldBeTrue();
        File.ReadAllText(_folder.File("x.json.v1.bak")).ShouldBe("""{ "name": "M31" }""");
    }

    [Fact]
    public void A_copy_already_kept_for_that_format_is_replaced()
    {
        Put(Old);
        File.WriteAllText(_folder.File("x.json.v1.bak"), "from another time");

        FormatSteps.BringUpToDate(X, Property, 3, TwoSteps());

        File.ReadAllText(_folder.File("x.json.v1.bak")).ShouldBe(Old);
    }

    // A second name for the old file still reads it if a new file took the first name, and would not if the old one
    // had been written over.
    [Fact]
    public void The_new_file_takes_the_old_one_s_place_whole()
    {
        var second = _folder.File("second-name");
        CreateHardLink(second, Put(Old), IntPtr.Zero).ShouldBeTrue();

        FormatSteps.BringUpToDate(X, Property, 3, TwoSteps());

        File.ReadAllText(second).ShouldBe(Old);
        File.ReadAllText(X).ShouldNotBe(Old);
    }

    [Fact]
    public void Files_that_differ_only_in_extension_keep_their_own_copies()
    {
        var other = _folder.File("x.txt");
        File.WriteAllText(other, """{ "schemaVersion": 1, "name": "M42" }""");
        Put(Old);

        FormatSteps.BringUpToDate(X, Property, 3, TwoSteps());
        FormatSteps.BringUpToDate(other, Property, 3, TwoSteps());

        File.ReadAllText(_folder.File("x.json.v1.bak")).ShouldBe(Old);
        File.ReadAllText(_folder.File("x.txt.v1.bak")).ShouldContain("M42");
        Names().ShouldBe(["x.json", "x.json.v1.bak", "x.txt", "x.txt.v1.bak"]);
    }

    // Written over in place, a stop part way would lose the earlier copy. A second name for it shows that it was not.
    [Fact]
    public void An_earlier_kept_copy_is_replaced_whole_and_never_written_over()
    {
        var kept = _folder.File("x.json.v1.bak");
        File.WriteAllText(kept, "from another time");
        var second = _folder.File("second-name");
        CreateHardLink(second, kept, IntPtr.Zero).ShouldBeTrue();
        Put(Old);

        FormatSteps.BringUpToDate(X, Property, 3, TwoSteps());

        File.ReadAllText(second).ShouldBe("from another time");
        File.ReadAllText(kept).ShouldBe(Old);
    }

    [Fact]
    public void A_copy_that_cannot_take_the_earlier_one_s_place_stops_the_upgrade_and_leaves_both()
    {
        var kept = _folder.File("x.json.v1.bak");
        File.WriteAllText(kept, "from another time");
        var before = File.ReadAllBytes(Put(Old));
        using (new FileStream(kept, FileMode.Open, FileAccess.Read, FileShare.Read))
            Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, TwoSteps()));

        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        File.ReadAllText(kept).ShouldBe("from another time");
        Names().ShouldBe(["x.json", "x.json.v1.bak"]);
    }

    // Windows will not rename over a read-only file. The kept copy must not be read-only, or it could not be replaced.
    [Fact]
    public void The_kept_copy_of_a_read_only_file_is_not_read_only()
    {
        Put(Old);
        File.SetAttributes(X, FileAttributes.ReadOnly);
        var kept = _folder.File("x.json.v1.bak");
        try
        {
            Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, TwoSteps()));

            File.ReadAllText(kept).ShouldBe(Old);
            File.GetAttributes(kept).HasFlag(FileAttributes.ReadOnly).ShouldBeFalse();
            File.ReadAllText(X).ShouldBe(Old);
            Names().ShouldBe(["x.json", "x.json.v1.bak"]);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(_folder.Path)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    [Fact]
    public void A_result_that_cannot_be_written_leaves_the_file_as_it_was()
    {
        var before = File.ReadAllBytes(Put(Old));

        var error = Should.Throw<SettingsException>(
            () => FormatSteps.BringUpToDate(X, Property, 2, [new Step(1, root => root["ratio"] = double.NaN)]));

        error.Message.ShouldContain("x.json");
        error.InnerException.ShouldBeOfType<ArgumentException>();
        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        Names().ShouldBe(["x.json", "x.json.v1.bak"]);
    }

    [Fact]
    public void A_file_that_cannot_be_replaced_is_left_as_it_was_and_no_temporary_file_stays()
    {
        var before = File.ReadAllBytes(Put(Old));
        using (new FileStream(X, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, TwoSteps()));
            error.Message.ShouldContain("x.json");
        }

        File.ReadAllBytes(X).ShouldBe(before);
        // The copy was made before the write was tried, and holds what the file still holds.
        Names().ShouldBe(["x.json", "x.json.v1.bak"]);
    }

    [Fact]
    public void A_step_that_fails_leaves_the_file_as_it_was()
    {
        var before = File.ReadAllBytes(Put(Old));
        ISettingsMigration[] steps =
        [
            new Step(1, root => root["first"] = true),
            new Step(2, _ => throw new InvalidOperationException("no good"))
        ];

        var error = Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, steps));

        error.Message.ShouldContain("x.json");
        error.Message.ShouldContain("the step from version 2 failed: no good");
        error.InnerException.ShouldNotBeNull();
        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        Names().ShouldBe(["x.json"]);
    }

    [Fact]
    public void A_missing_step_leaves_the_file_as_it_was()
    {
        var before = File.ReadAllBytes(Put(Old));

        var error = Should.Throw<SettingsException>(
            () => FormatSteps.BringUpToDate(X, Property, 3, [new Step(1, root => root["first"] = true)]));

        error.Message.ShouldContain("x.json");
        error.Message.ShouldContain("there is no step from version 2");
        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        Names().ShouldBe(["x.json"]);
    }

    [Fact]
    public void A_current_file_is_left_alone()
    {
        var before = File.ReadAllBytes(Put(Old));

        FormatSteps.BringUpToDate(X, Property, 1, TwoSteps());

        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        Names().ShouldBe(["x.json"]);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 4 }""")]
    [InlineData("""{ not json""")]
    [InlineData("""{ "schemaVersion": "1" }""")]
    [InlineData("""[]""")]
    public void A_newer_or_unreadable_file_is_refused_and_not_touched(string text)
    {
        var before = File.ReadAllBytes(Put(text));

        var error = Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, TwoSteps()));

        error.Message.ShouldContain("x.json");
        File.ReadAllBytes(X).ShouldBe(before);
        File.GetLastWriteTimeUtc(X).ShouldBe(LongAgo);
        Names().ShouldBe(["x.json"]);
    }

    [Fact]
    public void A_missing_file_is_refused_and_nothing_is_made()
    {
        var error = Should.Throw<SettingsException>(() => FormatSteps.BringUpToDate(X, Property, 3, TwoSteps()));

        error.Message.ShouldContain("x.json");
        Names().ShouldBeEmpty();
    }
}
