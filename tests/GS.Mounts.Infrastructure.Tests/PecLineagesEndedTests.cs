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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// What a slot's step count has counted from and no longer does, with what ended each
/// (<see cref="PecSettings.LineagesEnded"/>): kept with the slot's PEC settings, so that a curve is still told why it
/// is out of step at a later connection (docs/specs/pec.md).
/// </summary>
public sealed class PecLineagesEndedTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string FilePath => _folder.File("settings.json");
    private SettingsService Open() => new(_folder.Path, []);

    private void Content(string pec) => File.WriteAllText(FilePath,
        $$"""{ "schemaVersion": 3, "slots": [ { "slot": 2, "driverId": "SkyWatcher", "pec": {{pec}} } ] }""");

    private static PecLineageEnd End(string lineage, PecLineageEnding why) => new(lineage, why);

    // ---- The list ----------------------------------------------------------------------------------------

    [Fact]
    public void A_step_count_that_starts_afresh_notes_what_it_counted_from_and_what_ended_it()
    {
        var pec = new PecSettings { Model = "kept", Gain = 0.8, Lineage = "run:a", StepOffset = 1234 };

        var after = pec.CountingFrom("run:b", PecLineageEnding.Jumped)
            .CountingFrom("run:c", PecLineageEnding.NotParked);

        (after.Lineage, after.StepOffset).ShouldBe(("run:c", 0L));
        after.LineagesEnded.ShouldBe([End("run:a", PecLineageEnding.Jumped), End("run:b", PecLineageEnding.NotParked)]);
        after.EndedBy("run:a").ShouldBe(PecLineageEnding.Jumped);
        after.EndedBy("run:b").ShouldBe(PecLineageEnding.NotParked);
        // It counts from this now, and nothing was ever kept of that.
        after.EndedBy("run:c").ShouldBeNull();
        after.EndedBy("run:before").ShouldBeNull();
        // The owner's choices are as they were.
        (after.Model, after.Gain).ShouldBe(("kept", 0.8));
    }

    [Fact]
    public void A_count_that_counted_from_nothing_or_goes_on_from_the_same_ends_nothing()
    {
        new PecSettings().CountingFrom("run:first", PecLineageEnding.NotParked).LineagesEnded.ShouldBeEmpty();

        // An auto home after an auto home: the count is set from the sensor again, and no sync has moved it since.
        var again = new PecSettings { Lineage = "sensor:90,90", StepOffset = 55 }
            .CountingFrom("sensor:90,90", PecLineageEnding.AutoHome);
        again.LineagesEnded.ShouldBeEmpty();
        (again.Lineage, again.StepOffset).ShouldBe(("sensor:90,90", 0L));
    }

    // A count set from the home sensor comes to count from the same place again: while it does it is not listed as
    // ended, and when it ends again the last reason is the one kept, once.
    [Fact]
    public void A_count_that_ends_again_keeps_the_last_reason_only_and_none_while_it_is_counted_from()
    {
        var pec = new PecSettings { Lineage = "sensor:90,90" }.CountingFrom("run:a", PecLineageEnding.ReSync);
        pec.EndedBy("sensor:90,90").ShouldBe(PecLineageEnding.ReSync);

        pec = pec.CountingFrom("sensor:90,90", PecLineageEnding.AutoHome);
        pec.LineagesEnded.ShouldBe([End("run:a", PecLineageEnding.AutoHome)]);
        pec.EndedBy("sensor:90,90").ShouldBeNull();

        pec = pec.CountingFrom("run:b", PecLineageEnding.Jumped);
        pec.LineagesEnded.ShouldBe(
            [End("run:a", PecLineageEnding.AutoHome), End("sensor:90,90", PecLineageEnding.Jumped)]);
    }

    [Fact]
    public void The_oldest_are_forgotten_beyond_the_most_that_is_kept()
    {
        var pec = new PecSettings { Lineage = "run:0" };

        for (var i = 1; i <= PecSettings.MostLineagesEnded + 3; i++)
            pec = pec.CountingFrom($"run:{i}", PecLineageEnding.Jumped);

        pec.LineagesEnded.Count.ShouldBe(PecSettings.MostLineagesEnded);
        pec.LineagesEnded[0].Lineage.ShouldBe("run:3");
        pec.LineagesEnded[^1].Lineage.ShouldBe($"run:{PecSettings.MostLineagesEnded + 2}");
        pec.EndedBy("run:2").ShouldBeNull();
        pec.EndedBy("run:3").ShouldBe(PecLineageEnding.Jumped);
    }

    // They say what has happened to this mount's step count, and are no one's choice: settings brought in from a
    // file, and the defaults, leave them as they are, as they leave what the count counts from now.
    [Fact]
    public void Settings_from_elsewhere_and_the_defaults_keep_the_slot_s_own()
    {
        var standing = new PecSettings { Model = "kept", Gain = 0.5, Lineage = "run:a" }
            .CountingFrom("run:b", PecLineageEnding.Jumped);
        var other = new PecSettings { Model = "theirs", Lineage = "run:x" }
            .CountingFrom("run:y", PecLineageEnding.ReSync);

        other.WithStepCountOf(standing).LineagesEnded.ShouldBe([End("run:a", PecLineageEnding.Jumped)]);
        var defaults = PecSettings.Defaults(standing);
        defaults.LineagesEnded.ShouldBe([End("run:a", PecLineageEnding.Jumped)]);
        (defaults.Model, defaults.Gain, defaults.Lineage).ShouldBe(("kept", 1d, "run:b"));
    }

    // ---- The settings file -------------------------------------------------------------------------------

    [Fact]
    public void They_are_saved_with_the_slot_and_read_back_when_the_server_starts_again()
    {
        Content("""{ "model": "kept", "lineage": "run:a", "stepOffset": 7 }""");
        var settings = Open();
        // A file from before they were kept has none, and nothing is said of that.
        settings.GetSlot(2).Pec.LineagesEnded.ShouldBeEmpty();
        settings.LoadMessages.ShouldBeEmpty();

        settings.UpdateSlot(2, s => s with { Pec = s.Pec.CountingFrom("run:b", PecLineageEnding.NotParked) });
        settings.UpdateSlot(2, s => s with { Pec = s.Pec.CountingFrom("run:c", PecLineageEnding.AutoHome) });

        var saved = JsonNode.Parse(File.ReadAllText(FilePath))!["slots"]![0]!["pec"]!;
        JsonNode.DeepEquals(saved["lineagesEnded"], JsonNode.Parse("""
            [ { "lineage": "run:a", "why": "notParked" }, { "lineage": "run:b", "why": "autoHome" } ]
            """)).ShouldBeTrue(saved.ToJsonString());
        var again = Open();
        again.LoadMessages.ShouldBeEmpty();
        var pec = again.GetSlot(2).Pec;
        pec.LineagesEnded.ShouldBe([End("run:a", PecLineageEnding.NotParked), End("run:b", PecLineageEnding.AutoHome)]);
        (pec.Model, pec.Lineage).ShouldBe(("kept", "run:c"));
    }

    // What cannot be read goes alone: the curve chosen, and what the count counts from now, are not lost with it.
    [Theory]
    [InlineData("null", "pec.lineagesEnded: null -> []")]
    [InlineData("5", "pec.lineagesEnded: 5 -> []")]
    [InlineData("""[ { "lineage": "run:a", "why": "jumped" }, null ]""", "pec.lineagesEnded[1]: null -> removed")]
    [InlineData("""[ { "why": "jumped" }, { "lineage": "run:a", "why": "jumped" } ]""", "pec.lineagesEnded[0]:")]
    [InlineData("""[ { "lineage": "", "why": "jumped" }, { "lineage": "run:a", "why": "jumped" } ]""",
        "pec.lineagesEnded[0]:")]
    public void A_list_or_an_entry_that_cannot_be_read_is_dropped_alone(string list, string logged)
    {
        Content($$"""{ "model": "kept", "lineage": "run:now", "stepOffset": 7, "lineagesEnded": {{list}} }""");

        var settings = Open();

        var pec = settings.GetSlot(2).Pec;
        (pec.Model, pec.Lineage, pec.StepOffset).ShouldBe(("kept", "run:now", 7L));
        SettingsValidator.Validate(settings.GetSlot(2));
        pec.LineagesEnded.ShouldAllBe(e => e.Lineage == "run:a" && e.Why == PecLineageEnding.Jumped);
        pec.LineagesEnded.Count.ShouldBe(list.Contains("run:a") ? 1 : 0);
        settings.LoadMessages.ShouldContain(m => m.Contains("GS Mount 2 " + logged),
            string.Join("; ", settings.LoadMessages));
        settings.Warning.ShouldBeNull();
    }

    // A reason that a later version may add is not one this version can give: the entry claims none.
    [Fact]
    public void A_reason_this_version_does_not_know_is_no_reason()
    {
        Content("""
            { "lineage": "run:now", "lineagesEnded": [ { "lineage": "run:a", "why": "struckByLightning" },
              { "lineage": "run:b", "why": "reSync" } ] }
            """);

        var pec = Open().GetSlot(2).Pec;

        pec.Lineage.ShouldBe("run:now");
        pec.EndedBy("run:a").ShouldBeNull();
        pec.EndedBy("run:b").ShouldBe(PecLineageEnding.ReSync);
    }
}
