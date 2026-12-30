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
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The observing sites manager (docs/specs/sites.md).</summary>
public sealed class SiteManagerTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 27, 20, 0, 0, TimeSpan.Zero));
    private readonly SettingsService _settings;

    public SiteManagerTests() => _settings = new SettingsService(_folder.Path);

    public void Dispose() => _folder.Dispose();

    private string FilePath => _folder.File("sites.json");

    private SiteManager Open() => new(_folder.Path, _settings, _time);

    private static SiteInput Input(string name = "Garden", double lat = 51.5, double lon = -1.5, double elevation = 100) =>
        new(name, lat, lon, elevation);

    private void Link(int slot, int site) =>
        _settings.UpdateSlot(slot, s => s with { Site = SlotSite.LinkedTo(site) });

    [Fact]
    public void A_site_is_created_with_the_next_number_and_its_times()
    {
        var sites = Open();

        var first = sites.Create(Input("  Garden  "));
        _time.Advance(TimeSpan.FromHours(1));
        var second = sites.Create(Input("Dark site"));

        first.Id.ShouldBe(1);
        second.Id.ShouldBe(2);
        first.Name.ShouldBe("Garden");
        first.CreatedUtc.ShouldBe(new DateTime(2026, 11, 27, 20, 0, 0, DateTimeKind.Utc));
        second.CreatedUtc.ShouldBe(first.CreatedUtc.AddHours(1));
        sites.GetAll().Select(s => s.Name).ShouldBe(["Dark site", "Garden"]);
        Open().Get(1).ShouldBe(first);
    }

    private static readonly HorizonPoint[] Trees = [new(180, 5), new(0, 12), new(90, 20)];

    [Fact]
    public void A_horizon_is_kept_sorted_and_survives_a_reopen()
    {
        var made = Open().Create(Input() with { Horizon = Trees });

        made.Horizon.ShouldBe([new HorizonPoint(0, 12), new HorizonPoint(90, 20), new HorizonPoint(180, 5)]);
        Open().Get(made.Id)!.Horizon.ShouldBe(made.Horizon);
    }

    [Fact]
    public void A_site_with_no_horizon_has_none_and_reads_flat()
    {
        var sites = Open();
        var made = sites.Create(Input());
        Link(1, made.Id);

        made.Horizon.ShouldBeNull();
        sites.HorizonAltitude(SlotSite.LinkedTo(made.Id), 90).ShouldBe(0);
    }

    [Fact]
    public void A_bad_horizon_is_refused_with_the_reason_under_its_own_field()
    {
        var sites = Open();

        var thrown = Should.Throw<SiteValidationException>(() => sites.Create(Input() with { Horizon = [new(10, 95)] }));

        thrown.Errors.ShouldContain(e => e.Field == nameof(SiteInput.Horizon) && e.Message.Contains("95"));
        sites.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Changing_the_place_without_a_horizon_keeps_the_one_it_had_and_an_empty_list_clears_it()
    {
        var sites = Open();
        var made = sites.Create(Input() with { Horizon = Trees });

        sites.Update(made.Id, Input("Garden", 52, -1.5, 100)).Horizon.ShouldNotBeNull().Count.ShouldBe(3);
        Open().Get(made.Id)!.Horizon!.Count.ShouldBe(3);

        sites.Update(made.Id, Input("Garden", 52, -1.5, 100) with { Horizon = [] }).Horizon.ShouldBeNull();
        Open().Get(made.Id)!.Horizon.ShouldBeNull();
        JsonNode.Parse(File.ReadAllText(FilePath))!["sites"]![0]!["horizon"].ShouldBeNull();
    }

    [Fact]
    public void The_horizon_at_a_slots_site_is_read_from_its_linked_site_only()
    {
        var sites = Open();
        var made = sites.Create(Input() with { Horizon = [new(90, 20), new(270, 4)] });

        sites.HorizonAltitude(SlotSite.LinkedTo(made.Id), 90).ShouldBe(20);
        sites.HorizonAltitude(SlotSite.LinkedTo(made.Id), 270).ShouldBe(4);
        sites.HorizonAltitude(SlotSite.LinkedTo(made.Id), 180).ShouldBe(12, 1e-9);
        sites.HorizonAltitude(SlotSite.LinkedTo(99), 90).ShouldBe(0);
        sites.HorizonAltitude(null, 90).ShouldBe(0);
        sites.HorizonAltitude(SlotSite.Of(CustomSite.From(new ObservingSite(1, 2, 3))), 90).ShouldBe(0);
    }

    [Fact]
    public void A_horizon_with_an_unusable_point_in_the_file_leaves_the_entry_alone_and_says_so()
    {
        var sites = Open();
        var made = sites.Create(Input() with { Horizon = Trees });
        var json = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
        json["sites"]![0]!["horizon"]![0]!["altitudeDegrees"] = 120;
        File.WriteAllText(FilePath, json.ToJsonString());

        var again = Open();

        again.GetAll().ShouldBeEmpty();
        again.LoadMessages.ShouldContain(m => m.Contains("120"));
        again.Warning.ShouldNotBeNull().ShouldContain("1 site in sites.json cannot be used");
        made.Id.ShouldBe(1);
    }

    [Fact]
    public void Updating_keeps_the_number_and_when_it_was_created()
    {
        var sites = Open();
        var made = sites.Create(Input());
        _time.Advance(TimeSpan.FromDays(1));

        var changed = sites.Update(made.Id, Input("Roof", 10, 20, 30));

        changed.ShouldBe(made with
        {
            Name = "Roof", LatitudeDeg = 10, LongitudeDeg = 20, ElevationM = 30,
            ModifiedUtc = made.ModifiedUtc.AddDays(1)
        });
        Open().Get(made.Id).ShouldBe(changed);
        sites.Update(made.Id, Input("ROOF", 10, 20, 30)).Name.ShouldBe("ROOF"); // its own name is not taken
    }

    [Fact]
    public void A_number_is_never_used_again()
    {
        var sites = Open();
        sites.Create(Input("a"));
        var second = sites.Create(Input("b"));
        sites.Delete(second.Id);

        sites.Create(Input("c")).Id.ShouldBe(3);
        sites.Delete(3);
        Open().Create(Input("d")).Id.ShouldBe(4);
    }

    [Fact]
    public void A_number_a_slot_still_links_to_is_not_given_out()
    {
        Link(1, 7);

        Open().Create(Input()).Id.ShouldBe(8);
    }

    // A program's push gave slot 1 its own copy, and Go back still wants the site it used before.
    [Fact]
    public void A_number_kept_as_the_site_before_is_not_given_out_again()
    {
        _settings.UpdateSlot(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 1, LongitudeDeg = 2 }) with { SiteBefore = 7 }
        });

        Open().Create(Input()).Id.ShouldBe(8);
    }

    [Theory]
    [InlineData("", 0, 0, 0, "Name")]
    [InlineData("   ", 0, 0, 0, "Name")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345", 0, 0, 0, "Name")]
    [InlineData("x", 90.01, 0, 0, "LatitudeDeg")]
    [InlineData("x", -90.01, 0, 0, "LatitudeDeg")]
    [InlineData("x", double.NaN, 0, 0, "LatitudeDeg")]
    [InlineData("x", 0, 180.01, 0, "LongitudeDeg")]
    [InlineData("x", 0, -180.01, 0, "LongitudeDeg")]
    [InlineData("x", 0, 0, -500.1, "ElevationM")]
    [InlineData("x", 0, 0, 10000.1, "ElevationM")]
    public void A_field_that_cannot_be_used_is_named(string name, double lat, double lon, double elevation, string field)
    {
        var sites = Open();

        var refused = Should.Throw<SiteValidationException>(() => sites.Create(Input(name, lat, lon, elevation)));

        refused.Errors.ShouldHaveSingleItem().Field.ShouldBe(field);
        sites.GetAll().ShouldBeEmpty();
        File.Exists(FilePath).ShouldBeFalse();
    }

    [Fact]
    public void Every_bad_field_is_reported_at_once()
    {
        var refused = Should.Throw<SiteValidationException>(() => Open().Create(Input("", 99, 999, 99999)));

        refused.Errors.Select(e => e.Field).ShouldBe(["Name", "LatitudeDeg", "LongitudeDeg", "ElevationM"]);
    }

    [Theory]
    [InlineData(-90, -180, -500)]
    [InlineData(90, 179.999, 10000)]
    public void The_ends_of_the_ranges_are_accepted(double lat, double lon, double elevation) =>
        Should.NotThrow(() => Open().Create(Input("x", lat, lon, elevation)));

    [Fact]
    public void East_180_is_stored_as_west_180() =>
        Open().Create(Input(lon: 180)).LongitudeDeg.ShouldBe(-180);

    [Fact]
    public void Names_are_unique_without_regard_to_case()
    {
        var sites = Open();
        sites.Create(Input("Garden"));
        var other = sites.Create(Input("Roof"));

        Should.Throw<SiteValidationException>(() => sites.Create(Input(" gARDEN ")))
            .Errors.ShouldHaveSingleItem().Field.ShouldBe("Name");
        Should.Throw<SiteValidationException>(() => sites.Update(other.Id, Input("garden")));
    }

    [Fact]
    public void A_site_that_is_not_there_cannot_be_changed_or_deleted()
    {
        var sites = Open();

        sites.Get(4).ShouldBeNull();
        Should.Throw<SettingsException>(() => sites.Update(4, Input()));
        Should.Throw<SettingsException>(() => sites.Delete(4));
    }

    [Fact]
    public void Changes_are_announced_by_kind_and_number()
    {
        var sites = Open();
        var seen = new List<SiteChange>();
        sites.Changed += (_, change) => seen.Add(change);

        var id = sites.Create(Input()).Id;
        sites.Update(id, Input("Roof"));
        sites.Delete(id);

        seen.ShouldBe([
            new(SiteChangeKind.Created, id), new(SiteChangeKind.Updated, id), new(SiteChangeKind.Deleted, id)
        ]);
    }

    [Fact]
    public void A_site_in_use_is_not_deleted_and_the_slots_are_listed()
    {
        var sites = Open();
        var id = sites.Create(Input()).Id;
        Link(2, id);
        Link(5, id);

        sites.SlotsUsing(id).ShouldBe([2, 5]);
        var refused = Should.Throw<SiteInUseException>(() => sites.Delete(id));

        refused.Slots.ShouldBe([2, 5]);
        refused.Message.ShouldContain("GS Mount 2, GS Mount 5");
        sites.Get(id).ShouldNotBeNull();
    }

    [Fact]
    public void Detaching_gives_each_linked_slot_its_own_copy()
    {
        var sites = Open();
        var id = sites.Create(Input("Garden", 10, 20, 30)).Id;
        Link(2, id);
        Link(5, id);

        sites.Delete(id, SiteDeleteMode.DetachSlotsToCustom);

        sites.Get(id).ShouldBeNull();
        foreach (var slot in new[] { 2, 5 })
        {
            _settings.GetSlot(slot).Site.ShouldBe(SlotSite.Of(new CustomSite
            {
                Name = "Garden", LatitudeDeg = 10, LongitudeDeg = 20, ElevationM = 30
            }));
        }
    }

    // An older version that saves over the file leaves the key it does not know beside its own link.
    [Fact]
    public void Detaching_gives_a_copy_to_a_linked_slot_that_still_names_a_site_used_before()
    {
        var sites = Open();
        var id = sites.Create(Input("Garden", 10, 20, 30)).Id;
        _settings.UpdateSlot(2, s => s with { Site = SlotSite.LinkedTo(id) with { SiteBefore = 7 } });

        sites.Delete(id, SiteDeleteMode.DetachSlotsToCustom);

        _settings.GetSlot(2).Site.ShouldBe(SlotSite.Of(new CustomSite
        {
            Name = "Garden", LatitudeDeg = 10, LongitudeDeg = 20, ElevationM = 30
        }));
    }

    [Fact]
    public void A_setting_resolves_to_the_sites_present_values()
    {
        var sites = Open();
        var id = sites.Create(Input("Garden", 10, 20, 30)).Id;

        sites.Resolve(SlotSite.LinkedTo(id)).ShouldBe(new ObservingSite(10, 20, 30));
        sites.Update(id, Input("Garden", 11, 21, 31));
        sites.Resolve(SlotSite.LinkedTo(id)).ShouldBe(new ObservingSite(11, 21, 31));
        sites.Resolve(SlotSite.LinkedTo(99)).ShouldBeNull();
        sites.Resolve(new ObservingSite(1, 2, 3)).ShouldBe(new ObservingSite(1, 2, 3));
        sites.Resolve(null).ShouldBeNull();
    }

    [Fact]
    public void Calls_are_handled_one_at_a_time()
    {
        var sites = Open();

        Parallel.For(0, 40, i => sites.Create(Input($"site {i}")));

        sites.GetAll().Select(s => s.Id).Order().ShouldBe(Enumerable.Range(1, 40));
        Open().GetAll().Count.ShouldBe(40);
    }

    // ---- The file ------------------------------------------------------------------------------------------

    [Fact]
    public void The_file_has_the_specified_shape_and_keeps_a_backup()
    {
        var sites = Open();
        sites.Create(Input("a"));
        var first = File.ReadAllText(FilePath);
        sites.Create(Input("b"));

        var file = JsonNode.Parse(File.ReadAllText(FilePath))!;
        file["schemaVersion"]!.GetValue<int>().ShouldBe(1);
        file["nextId"]!.GetValue<int>().ShouldBe(3);
        var site = file["sites"]![0]!.AsObject();
        site.Select(p => p.Key).ShouldBe(
            ["id", "name", "latitudeDeg", "longitudeDeg", "elevationM", "createdUtc", "modifiedUtc", "temperatureC", "horizon"],
            ignoreOrder: true);
        File.ReadAllText(FilePath + ".bak").ShouldBe(first);
        File.Exists(FilePath + ".tmp").ShouldBeFalse();
    }

    [Fact]
    public void A_write_that_fails_changes_nothing()
    {
        var sites = Open();
        sites.Create(Input("kept"));
        Directory.CreateDirectory(FilePath + ".tmp");

        Should.Throw<SettingsException>(() => sites.Create(Input("lost")));

        sites.GetAll().Select(s => s.Name).ShouldBe(["kept"]);
        Directory.Delete(FilePath + ".tmp");
        Open().Create(Input("next")).Id.ShouldBe(2);
    }

    [Fact]
    public void Unknown_fields_are_kept()
    {
        File.WriteAllText(FilePath, """
            { "schemaVersion": 1, "nextId": 2, "owner": "me", "sites": [ { "id": 1, "name": "a", "latitudeDeg": 1,
              "longitudeDeg": 2, "elevationM": 3, "sky": "dark" } ] }
            """);
        var sites = Open();

        sites.Update(1, Input("b"));

        var file = JsonNode.Parse(File.ReadAllText(FilePath))!;
        file["owner"]!.GetValue<string>().ShouldBe("me");
        file["sites"]![0]!["sky"]!.GetValue<string>().ShouldBe("dark");
        file["sites"]![0]!["name"]!.GetValue<string>().ShouldBe("b");
    }

    [Fact]
    public void An_entry_that_cannot_be_used_is_left_in_the_file_and_the_rest_read()
    {
        File.WriteAllText(FilePath, """
            { "schemaVersion": 1, "nextId": 1, "sites": [
              { "id": 4, "name": "bad", "latitudeDeg": 99, "longitudeDeg": 0, "elevationM": 0 },
              { "id": 2, "name": "good", "latitudeDeg": 1, "longitudeDeg": 180, "elevationM": 0 },
              { "id": 3, "name": "GOOD", "latitudeDeg": 1, "longitudeDeg": 0, "elevationM": 0 },
              "nonsense" ] }
            """);

        var sites = Open();

        sites.GetAll().Select(s => (s.Id, s.Name)).ShouldBe([(2, "good"), (3, "GOOD (2)")]);
        sites.Get(2)!.LongitudeDeg.ShouldBe(-180);
        sites.LoadMessages.ShouldNotBeEmpty();
        sites.Create(Input("new")).Id.ShouldBe(5); // after the bad one's number too
        File.ReadAllText(FilePath).ShouldContain("\"bad\"");
    }

    [Fact]
    public void A_corrupt_file_is_set_aside_and_the_backup_used()
    {
        var sites = Open();
        sites.Create(Input("a"));
        sites.Create(Input("b"));
        File.WriteAllText(FilePath, "{ broken");

        var again = Open();

        again.GetAll().Select(s => s.Name).ShouldBe(["a"]);
        again.Warning.ShouldNotBeNull().ShouldContain("sites.json");
        Directory.GetFiles(_folder.Path, "sites.corrupt-*.json").ShouldHaveSingleItem();
        Open().GetAll().Count.ShouldBe(1);
    }

    // The sites are there to be used, and neither file changes.
    [Fact]
    public void A_damaged_file_of_a_newer_version_leaves_the_sites_of_a_good_backup_in_use_and_nothing_is_written()
    {
        const string text = "{ \"schemaVersion\": 99, \"sites\": [ torn";
        Open().Create(Input("a"));
        File.Move(FilePath, _folder.File("sites.json.bak"), overwrite: true);
        var backup = File.ReadAllText(_folder.File("sites.json.bak"));
        File.WriteAllText(FilePath, text);
        var files = Directory.GetFiles(_folder.Path).Order(StringComparer.Ordinal).ToArray();

        var sites = Open();

        sites.GetAll().Select(s => s.Name).ShouldBe(["a"]);
        sites.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
            w => w.ShouldContain("newer version (schema 99)"),
            w => w.ShouldContain("The contents come from sites.json.bak"));
        foreach (var name in new[] { "b", "c" }) sites.Create(Input(name));
        Directory.GetFiles(_folder.Path).Order(StringComparer.Ordinal).ShouldBe(files);
        File.ReadAllText(FilePath).ShouldBe(text);
        File.ReadAllText(_folder.File("sites.json.bak")).ShouldBe(backup);
    }

    [Fact]
    public void The_warning_of_a_damaged_newer_backup_of_the_sites_says_how_to_save_changes_again()
    {
        const string text = "{ \"schemaVersion\": 99, torn";
        Open().Create(Input("a"));
        File.Move(FilePath, _folder.File("sites.v1.bak"));
        File.WriteAllText(_folder.File("sites.json.bak"), text);

        var sites = Open();

        sites.GetAll().Select(s => s.Name).ShouldBe(["a"]);
        sites.IsReadOnly.ShouldBeTrue();
        sites.Warning.ShouldNotBeNull().ShouldEndWith(
            " To save changes again, move sites.json.bak to another folder, copy sites.v1.bak to a new sites.json.bak, "
            + "and restart GS.Mounts.");
        File.ReadAllText(_folder.File("sites.json.bak")).ShouldBe(text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ torn")]
    public void With_a_backup_of_the_sites_of_a_newer_version_in_use_the_warning_says_that_no_site_is_saved(string? file)
    {
        const string text = """
            { "schemaVersion": 99, "nextId": 2,
              "sites": [ { "id": 1, "name": "a", "latitudeDeg": 51, "longitudeDeg": 0, "elevationM": 0 } ] }
            """;
        File.WriteAllText(_folder.File("sites.json.bak"), text);
        if (file is not null) File.WriteAllText(FilePath, file);

        var sites = Open();

        sites.GetAll().Select(s => s.Name).ShouldBe(["a"]);
        sites.IsReadOnly.ShouldBeTrue();
        sites.Warning.ShouldNotBeNull().ShouldEndWith(
            " The contents come from sites.json.bak. That was written by a newer version (schema 99), so changes won't "
            + "be saved. To save changes again, install the newest version of GS.Mounts that you have used.");
        foreach (var name in new[] { "b", "c" }) sites.Create(Input(name));
        File.Exists(FilePath).ShouldBeFalse();
        File.ReadAllText(_folder.File("sites.json.bak")).ShouldBe(text);
    }

    // An entry that cannot be used stays in the file. What is no list has no place in the file that is written.
    [Fact]
    public void Sites_that_are_no_list_are_kept_in_a_file_no_save_replaces()
    {
        const string text = """{ "schemaVersion": 1, "nextId": 4, "sites": { "id": 3, "name": "lost" } }""";
        File.WriteAllText(FilePath, text);

        var sites = new SiteManager(_folder.Path, _settings, _time, appVersion: "0.1.14");
        foreach (var name in new[] { "a", "b" }) sites.Create(Input(name));

        var kept = Directory.GetFiles(_folder.Path, "sites.dropped-*.json").ShouldHaveSingleItem();
        File.ReadAllText(kept).ShouldBe(text);
        sites.LoadMessages.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            m => m.ShouldContain("\"lost\""), m => m.ShouldContain(Path.GetFileName(kept)));
    }

    [Fact]
    public void A_site_whose_number_is_used_twice_stays_in_the_file_through_every_save()
    {
        File.WriteAllText(FilePath, """
            { "schemaVersion": 1, "sites": [
              { "id": 1, "name": "first", "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3 },
              { "id": 1, "name": "second", "latitudeDeg": 4, "longitudeDeg": 5, "elevationM": 6 } ] }
            """);

        var sites = new SiteManager(_folder.Path, _settings, _time, appVersion: "0.1.14");
        foreach (var name in new[] { "a", "b" }) sites.Create(Input(name));

        File.ReadAllText(FilePath).ShouldContain("\"second\"");
        sites.Warning.ShouldNotBeNull().ShouldContain("1 site in sites.json cannot be used");
        Directory.GetFiles(_folder.Path, "sites.dropped-*").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("latitudeDeg", "1e400")]
    [InlineData("elevationM", "-1e400")]
    [InlineData("id", "1e30")]
    [InlineData("id", "99999999999999999999")]
    [InlineData("horizon", "[ null ]")]
    [InlineData("horizon", """[ { "azimuthDegrees": 1e400, "altitudeDegrees": 1 } ]""")]
    public void A_site_with_a_value_that_cannot_be_read_stays_in_the_file_and_the_others_are_used(
        string name, string value)
    {
        var entry = new JsonObject
        {
            ["id"] = 1, ["name"] = "bad", ["latitudeDeg"] = 1, ["longitudeDeg"] = 2, ["elevationM"] = 3
        };
        entry[name] = "VALUE";
        File.WriteAllText(FilePath, $$"""
            { "schemaVersion": 1, "sites": [ {{entry.ToJsonString().Replace("\"VALUE\"", value)}},
              { "id": 2, "name": "good", "latitudeDeg": 4, "longitudeDeg": 5, "elevationM": 6 } ] }
            """);

        var sites = Open();

        sites.GetAll().Select(s => s.Name).ShouldBe(["good"]);
        sites.LoadMessages[0].ShouldContain(JsonNode.Parse(value)!.ToJsonString());
        sites.Create(Input()).Id.ShouldBe(3);
        File.ReadAllText(FilePath).ShouldContain("\"bad\"");
        Open().GetAll().Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("1", "2147483647")]
    [InlineData("2147483647", "1")]
    public void A_new_site_gets_a_free_number_when_the_highest_there_can_be_is_used(string id, string nextId)
    {
        File.WriteAllText(FilePath, $$"""
            { "schemaVersion": 1, "nextId": {{nextId}}, "sites": [
              { "id": {{id}}, "name": "first", "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3 },
              { "id": 2, "name": "second", "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3 } ] }
            """);
        var sites = Open();

        foreach (var name in new[] { "a", "b" }) sites.Create(Input(name));

        Open().GetAll().Count.ShouldBe(4);
        sites.GetAll().Select(s => s.Id).ShouldBeUnique();
    }

    [Fact]
    public void A_newer_file_is_read_but_never_written()
    {
        const string content = """{ "schemaVersion": 9, "nextId": 3, "sites": [] }""";
        File.WriteAllText(FilePath, content);
        var sites = Open();

        sites.Create(Input()).Id.ShouldBe(3);

        sites.IsReadOnly.ShouldBeTrue();
        sites.Warning.ShouldNotBeNull().ShouldContain("newer version");
        File.ReadAllText(FilePath).ShouldBe(content);
    }

    private sealed class Step(Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => 1;
        public void Apply(JsonObject root) => apply(root);
    }

    [Fact]
    public void An_older_file_is_backed_up_and_migrated()
    {
        const string old = """{ "schemaVersion": 1, "next": 5, "sites": [] }""";
        File.WriteAllText(FilePath, old);

        var sites = new SiteManager(_folder.Path, _settings, _time, 2,
            [new Step(root => root["nextId"] = root["next"]!.GetValue<int>())]);

        File.ReadAllText(_folder.File("sites.v1.bak")).ShouldBe(old);
        JsonNode.Parse(File.ReadAllText(FilePath))!["schemaVersion"]!.GetValue<int>().ShouldBe(2);
        sites.Create(Input()).Id.ShouldBe(5);
    }

    [Fact]
    public void The_two_files_keep_their_own_backups()
    {
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "one" });
        _settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "two" });
        File.WriteAllText(FilePath, "{ broken");

        var sites = Open();

        // Settings backups are not sites backups.
        sites.GetAll().ShouldBeEmpty();
        sites.Warning.ShouldNotBeNull().ShouldContain("Defaults");
    }
}
