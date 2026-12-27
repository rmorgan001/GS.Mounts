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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the review of 2026-12-23 found about the settings file and the record of a park.</summary>
public sealed class SettingsStorageTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string FilePath => _folder.File("settings.json");
    private string Backup => _folder.File("settings.json.bak");
    private SettingsService Open() => new(_folder.Path);

    private static SlotSettings Parked(string port = "COM5") => new()
    {
        Slot = 1,
        DriverId = "SkyWatcher",
        DisplayName = "EQ6",
        Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = port },
        Park = new ParkSettings
        {
            Positions = [new ParkPosition("Roof", new AxisPosition(60, 70))], Name = "Roof", AtPark = true
        }
    };

    // Saved twice, so that the backup holds the slot too.
    private void SaveTwice(SlotSettings slot)
    {
        var settings = Open();
        settings.Save(slot);
        settings.Save(slot);
    }

    [Fact]
    public void A_missing_file_with_a_backup_is_recovered_from_it()
    {
        SaveTwice(Parked());
        File.Delete(FilePath);

        var settings = Open();

        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.Warning.ShouldNotBeNull().ShouldContain("missing");
        settings.WarningIsError.ShouldBeTrue();
        settings.IsReadOnly.ShouldBeFalse();
        File.Exists(FilePath).ShouldBeTrue();
        // The record is one save old, so it is not trusted to say where the mount is.
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
    }

    // Held, as by an antivirus or a backup, for as long as the settings take to give it up: however long that is.
    [Fact]
    public void A_backup_that_cannot_be_read_just_now_is_not_written_over()
    {
        SaveTwice(Parked());
        File.Delete(FilePath);
        SettingsService settings;
        using (new FileStream(Backup, FileMode.Open, FileAccess.Read, FileShare.None))
            settings = Open();

        settings.IsReadOnly.ShouldBeTrue();
        Open().GetSlot(1).DisplayName.ShouldBe("EQ6");
    }

    // The file is let go when the settings are seen to wait for it, not after a time. They wait about a second: a
    // computer too busy to let go within that is given another go, which a file given up at once never passes.
    [Fact]
    public void A_file_held_for_a_moment_is_read_once_it_is_freed()
    {
        SaveTwice(Parked());
        SettingsService? read = null;
        for (var go = 1; go <= HeldFile.Goes && read is null; go++)
        {
            var settings = HeldFile.LetGoOnceWaitedFor(FilePath, FileShare.None, Open);
            if (!settings.IsReadOnly) read = settings;
        }

        read.ShouldNotBeNull("the file was given up each time");
        read.GetSlot(1).DisplayName.ShouldBe("EQ6");
    }

    [Fact]
    public void A_save_waits_for_another_program_to_let_go()
    {
        SaveTwice(Parked());
        var settings = Open();
        var saved = false;
        for (var go = 1; go <= HeldFile.Goes && !saved; go++)
        {
            saved = HeldFile.LetGoOnceWaitedFor(FilePath, FileShare.Read, () =>
            {
                try
                {
                    settings.Save(Parked() with { DisplayName = "Shed" });
                    return true;
                }
                catch (SettingsException)
                {
                    return false;
                }
            });
        }

        saved.ShouldBeTrue("the save gave the file up each time");
        Open().GetSlot(1).DisplayName.ShouldBe("Shed");
    }

    [Fact]
    public void A_file_recovered_from_damage_does_not_mark_a_mount_parked()
    {
        SaveTwice(Parked());
        File.WriteAllText(FilePath, "{ broken");

        var settings = Open();

        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
        settings.Warning.ShouldNotBeNull().ShouldContain("parked");
        Open().GetSlot(1).Park.AtPark.ShouldBeFalse();
    }

    [Fact]
    public void A_file_from_a_newer_version_does_not_mark_a_mount_parked()
    {
        SaveTwice(Parked());
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"schemaVersion\": 3", "\"schemaVersion\": 99"));

        var settings = Open();

        settings.IsReadOnly.ShouldBeTrue();
        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
        settings.Warning.ShouldNotBeNull().ShouldContain("parked");
    }

    private sealed class Step(int from, Action<System.Text.Json.Nodes.JsonObject> apply) : ISettingsMigration
    {
        public int From => from;
        public void Apply(System.Text.Json.Nodes.JsonObject root) => apply(root);
    }

    [Fact]
    public void A_failed_upgrade_that_falls_back_to_the_backup_does_not_mark_a_mount_parked()
    {
        SaveTwice(Parked());
        // The file says it was unparked since the backup was made, and cannot be brought up to date.
        File.WriteAllText(FilePath, File.ReadAllText(FilePath)
            .Replace("\"atPark\": true", "\"atPark\": false")
            .Replace("\"schemaVersion\": 3", "\"poison\": 1, \"schemaVersion\": 3"));
        File.ReadAllText(FilePath).ShouldContain("\"atPark\": false");
        File.ReadAllText(FilePath).ShouldContain("poison");

        var settings = new SettingsService(_folder.Path, [], 4,
        [
            new Step(3, root =>
            {
                if (root.ContainsKey("poison")) throw new InvalidOperationException("poisoned");
            })
        ]);

        settings.IsReadOnly.ShouldBeTrue();
        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
        settings.Warning.ShouldNotBeNull().ShouldContain("parked");
    }

    [Fact]
    public void A_mount_parked_at_a_position_that_loading_removes_is_no_longer_taken_to_be_parked()
    {
        SaveTwice(Parked());
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"axis1Degrees\": 60", "\"axis1Degrees\": 400"));
        File.ReadAllText(FilePath).ShouldContain("400");

        var settings = Open();

        settings.GetSlot(1).Park.Positions.ShouldBeEmpty();
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
        settings.LoadMessages.ShouldContain(m => m.StartsWith("GS Mount 1 ") && m.Contains("parked") && m.Contains("Roof"));
        settings.ResetSlots.ShouldContain(1);
    }

    // A number that cannot be read is dropped alone, which leaves the position at angles the mount does not stand at.
    [Fact]
    public void A_mount_parked_at_a_position_that_loading_alters_is_no_longer_taken_to_be_parked()
    {
        SaveTwice(Parked());
        File.WriteAllText(FilePath,
            File.ReadAllText(FilePath).Replace("\"axis1Degrees\": 60", "\"axis1Degrees\": \"sixty\""));
        File.ReadAllText(FilePath).ShouldContain("sixty");

        var settings = Open();

        settings.GetSlot(1).Park.Positions.Single().ShouldBe(new ParkPosition("Roof", new AxisPosition(0, 70)));
        settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
        settings.LoadMessages.ShouldContain(
            m => m.StartsWith("GS Mount 1 ") && m.Contains("parked") && m.Contains("Roof") && m.Contains("as it was"));
        settings.ResetSlots.ShouldContain(1);
    }

    [Fact]
    public void A_mount_stays_parked_when_loading_alters_a_position_it_is_not_parked_at()
    {
        var parked = Parked();
        SaveTwice(parked with
        {
            Park = parked.Park with
            {
                Positions = [.. parked.Park.Positions, new ParkPosition("Low", new AxisPosition(11, 12))]
            }
        });
        File.WriteAllText(FilePath,
            File.ReadAllText(FilePath).Replace("\"axis1Degrees\": 11", "\"axis1Degrees\": \"eleven\""));
        File.ReadAllText(FilePath).ShouldContain("eleven");

        var settings = Open();

        settings.GetSlot(1).Park.Positions.Select(p => p.Position).ShouldBe([new(60, 70), new(0, 12)]);
        settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_parked_at_one_position_stays_parked_when_loading_removes_another()
    {
        var parked = Parked();
        SaveTwice(parked with
        {
            Park = parked.Park with { Positions = [.. parked.Park.Positions, new ParkPosition("Low", new AxisPosition(11, 12))] }
        });
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"axis1Degrees\": 11", "\"axis1Degrees\": 400"));
        File.ReadAllText(FilePath).ShouldContain("400");

        var settings = Open();

        settings.GetSlot(1).Park.Positions.Select(p => p.Name).ShouldBe(["Roof"]);
        settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
    }

    [Fact]
    public void A_good_file_keeps_a_mount_parked()
    {
        SaveTwice(Parked());

        Open().GetSlot(1).Park.AtPark.ShouldBeTrue();
    }

    public static TheoryData<string, bool> Changes => new()
    {
        { "driver", false }, { "mount type", false }, { "port", false }, { "network", false },
        { "speed", true }, { "name", true }, { "same adapter, another port", true },
        // With an adapter's identity on one side only there is the port's name to go by, and that has not changed.
        { "the port's adapter now named", true }
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void The_park_is_forgotten_when_the_slot_is_given_another_mount(string change, bool stillParked)
    {
        var adapter = new UsbAdapter(0x0403, 0x6001, "A10K3Z");
        var saved = Parked();
        if (change.StartsWith("same", StringComparison.Ordinal))
            saved = saved with { Transport = saved.Transport! with { Usb = adapter } };
        var settings = Open();
        settings.Save(saved);
        var told = new List<int>();
        settings.ParkForgotten += (slot, _) => told.Add(slot);

        settings.UpdateSlot(1, s => change switch
        {
            "driver" => s with { DriverId = "Simulator" },
            "mount type" => s with { DriverSettings = new JsonObject { ["mountType"] = "AltAz" } },
            "port" => s with { Transport = s.Transport! with { FallbackPort = "COM9" } },
            "network" => s with
            {
                Transport = new TransportSettings { Kind = TransportKind.Udp, Udp = new UdpEndpoint("10.0.0.7", 11880) }
            },
            "speed" => s with { Transport = s.Transport! with { Baud = 9600 } },
            "name" => s with { DisplayName = "Shed" },
            "the port's adapter now named" => s with { Transport = s.Transport! with { Usb = adapter } },
            _ => s with { Transport = s.Transport! with { FallbackPort = "COM9" } }
        });

        settings.GetSlot(1).Park.AtPark.ShouldBe(stillParked);
        told.ShouldBe(stillParked ? [] : [1]);
    }

    // Another program holds the file, and the save waits for it: nobody reading the settings waits with it.
    // No fixed times are trusted: a read is asked for once the save is known to be under way, and must be back while
    // the save still waits. A computer too slow to show that within the save's patience is given another go.
    [Fact]
    public async Task Reading_does_not_wait_for_a_save_that_is_waiting_for_the_file()
    {
        var settings = Open();
        settings.Save(Parked());
        var shown = false;
        for (var go = 1; go <= 10 && !shown; go++)
        {
            var name = $"Shed {go}";
            var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task save;
            using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                save = Task.Run(() => settings.UpdateSlot(1, s =>
                {
                    begun.TrySetResult();
                    return s with { DisplayName = name };
                }));
                await begun.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var read = await Task.Run(() => (settings.GetSlot(1).DisplayName, settings.Server.KestrelPort));
                // A reader that had waited for the save would be back only as the save ends.
                var still = await Task.WhenAny(save, Task.Delay(100)) != save;
                // Not saved yet, so not yet so.
                shown = still && read.DisplayName != name;
            }

            // The save may have given the file up as held: either way it is over before the next go.
            try { await save.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (SettingsException) { }
        }

        shown.ShouldBeTrue("a reader waited for the save each time");
        settings.UpdateSlot(1, s => s with { DisplayName = "Shed" });
        settings.GetSlot(1).DisplayName.ShouldBe("Shed");
        Open().GetSlot(1).DisplayName.ShouldBe("Shed");
    }

    // ---- Mount entries that cannot be used ---------------------------------------------------------------

    private SettingsService OpenAs(string version) => new(_folder.Path, appVersion: version);

    private string[] Kept() =>
        [.. Directory.GetFiles(_folder.Path, "settings.dropped-*").Select(f => Path.GetFileName(f)).Order()];

    private static string With(string entry, string? version = null) => $$"""
        { "schemaVersion": {{SettingsService.CurrentVersion}}, {{(version is null ? "" : $"\"appVersion\": \"{version}\",")}}
          "slots": [ { "slot": 2, "displayName": "the first" }, {{entry}} ] }
        """;

    [Theory]
    [InlineData("""{ "slot": 2, "displayName": "EQ8-R" }""")]
    [InlineData("""{ "slot": 0, "displayName": "EQ8-R" }""")]
    [InlineData("""{ "slot": 7, "displayName": "EQ8-R" }""")]
    [InlineData("""{ "slot": "one", "displayName": "EQ8-R" }""")]
    [InlineData("""{ "displayName": "EQ8-R" }""")]
    public void A_mount_entry_the_start_s_save_leaves_out_is_kept_in_a_file_no_save_replaces(string entry)
    {
        var text = With(entry);
        File.WriteAllText(FilePath, text);

        var settings = OpenAs("0.1.14");

        settings.GetSlot(2).DisplayName.ShouldBe("the first");
        File.ReadAllText(FilePath).ShouldNotContain("EQ8-R"); // it was saved
        var kept = Kept().ShouldHaveSingleItem();
        kept.ShouldMatch(@"^settings\.dropped-\d{8}-\d{6}\.json$");
        settings.LoadMessages.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            m => m.ShouldContain("\"EQ8-R\""), m => m.ShouldContain(kept));
        settings.Warning.ShouldBeNull();
        foreach (var name in new[] { "a", "b", "c" }) settings.UpdateSlot(1, s => s with { DisplayName = name });
        OpenAs("0.1.15");
        File.ReadAllText(Backup).ShouldNotContain("EQ8-R");
        File.ReadAllText(_folder.File(kept)).ShouldBe(text);
        Kept().ShouldBe([kept]);
        Directory.GetFiles(_folder.Path, "*.tmp").ShouldBeEmpty();
    }

    // No value found in a file does this today: each can be taken out alone. So the check is one that names nothing.
    [Fact]
    public void A_mount_entry_that_is_reset_whole_is_kept_as_one_that_is_left_out()
    {
        var root = JsonNode.Parse(With("""{ "slot": 3, "displayName": "EQ8-R" }"""))!.AsObject();
        var reader = new SettingsReader([],
            slot => slot.DisplayName == "EQ8-R" ? [new SettingsProblem("nowhere", "It cannot be used")] : []);

        var read = reader.Read(root);

        read.Value.Slots[3].DisplayName.ShouldBeEmpty();
        read.Value.Slots[2].DisplayName.ShouldBe("the first");
        read.Messages.ShouldBeEmpty();
        // It begins with the mount's name, which is what marks the mount as reset.
        read.Dropped.ShouldNotBeNull().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            m => m.ShouldStartWith("GS Mount 3: "), m => m.ShouldContain("defaults are used"),
            m => m.ShouldContain("EQ8-R"));
    }

    [Theory]
    [InlineData("park", "latitude", "1e400")]
    [InlineData("park", "latitude", "-1e400")]
    [InlineData("pec", "harmonics", "1e30")]
    [InlineData("pec", "harmonics", "99999999999999999999")]
    [InlineData("health", "limitAmberDegrees", "1e400")]
    public void A_number_too_large_to_read_is_taken_out_alone(string part, string name, string number)
    {
        File.WriteAllText(FilePath, With($$"""
            { "slot": 3, "displayName": "EQ8-R", "{{part}}": { "{{name}}": {{number}} } }
            """));

        var settings = OpenAs("0.1.14");

        settings.GetSlot(2).DisplayName.ShouldBe("the first");
        settings.GetSlot(3).DisplayName.ShouldBe("EQ8-R");
        settings.LoadMessages.ShouldHaveSingleItem()
            .ShouldStartWith($"GS Mount 3 {part}.{name}: {number} -> ");
        settings.ResetSlots.ShouldBe([3]);
        settings.UpdateSlot(3, s => s with { DisplayName = "again" });
        Open().GetSlot(3).DisplayName.ShouldBe("again");
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("99999999999999999999")]
    public void A_mount_whose_number_is_too_large_to_read_is_left_out_and_the_file_kept(string number)
    {
        var text = With($$"""{ "slot": {{number}}, "displayName": "EQ8-R" }""");
        File.WriteAllText(FilePath, text);

        var settings = OpenAs("0.1.14");

        settings.GetSlot(2).DisplayName.ShouldBe("the first");
        var kept = Kept().ShouldHaveSingleItem();
        File.ReadAllText(_folder.File(kept)).ShouldBe(text);
        settings.LoadMessages.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            m => m.ShouldContain(number), m => m.ShouldContain(kept));
    }

    // Half of a character that takes two: JSON as it is written, and no text can be made of it.
    [Theory]
    [InlineData("{ \"slot\": 3, \"displayName\": \"\\ud800\" }", "")]
    [InlineData("{ \"slot\": 3, \"unknown\": [ { \"\\ud800\": 1 } ] }", "")]
    [InlineData("{ \"slot\": 3 }", "\"unknown\": \"\\ud800\", ")]
    public void Text_that_is_no_text_makes_the_file_a_damaged_one(string entry, string beside)
    {
        Open().UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "from the backup" });
        File.Copy(FilePath, Backup, overwrite: true);
        var text = With(entry).Replace("\"slots\"", beside + "\"slots\"");
        File.WriteAllText(FilePath, text);

        var settings = OpenAs("0.1.14");

        settings.GetSlot(2).DisplayName.ShouldBe("from the backup");
        settings.Warning.ShouldNotBeNull().ShouldContain("settings.json was damaged");
        File.ReadAllText(Directory.GetFiles(_folder.Path, "settings.corrupt-*").ShouldHaveSingleItem()).ShouldBe(text);
    }

    // Whatever else is wrong with it, the version that wrote it has its own way with that.
    [Theory]
    [InlineData("\"schemaVersion\": 99, \"unknown\": \"\\ud800\"")]
    [InlineData("\"unknown\": { \"\\ud800\": 1 }, \"schemaVersion\": 99")]
    [InlineData("\"\\ud800\": 1, \"schemaVersion\": 99")]
    [InlineData("\"schemaVersion\": 99, \"a\": 1, \"a\": 2")]
    [InlineData("\"schemaVersion\": 99, \"a\": { \"b\": 1, \"b\": 2 }")]
    [InlineData("\"schemaVersion\": 99, \"a\": { \"schemaVersion\": 1 }, torn")]
    public void A_damaged_file_of_a_newer_version_is_left_where_it_is(string inside)
    {
        var text = "{ " + inside + " }";
        File.WriteAllText(FilePath, text);

        var settings = OpenAs("0.1.14");
        settings.UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "in memory" });

        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldContain("newer version (schema 99)");
        File.ReadAllText(FilePath).ShouldBe(text);
        Directory.GetFiles(_folder.Path).ShouldHaveSingleItem();
    }

    // Nor is its backup written over, when the file itself is gone or damaged.
    [Fact]
    public void A_damaged_backup_of_a_newer_version_is_not_written_over_by_the_defaults()
    {
        const string text = "{ \"schemaVersion\": 99, \"unknown\": \"\\ud800\" }";
        File.WriteAllText(Backup, text);

        var settings = OpenAs("0.1.14");
        for (var save = 1; save <= 2; save++)
            settings.UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = $"in memory {save}" });

        settings.IsReadOnly.ShouldBeTrue();
        File.ReadAllText(Backup).ShouldBe(text);
        settings.Warning.ShouldNotBeNull().ShouldEndWith(
            " To save changes again, move settings.json.bak to another folder and restart GS.Mounts.");

        File.Move(Backup, _folder.File("elsewhere"));
        OpenAs("0.1.14").UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "saved" });
        OpenAs("0.1.14").GetSlot(2).DisplayName.ShouldBe("saved");
    }

    // The copy from before an upgrade is good, and is what is used.
    [Theory]
    [InlineData(null)]
    [InlineData("{ torn")]
    public void A_damaged_backup_of_a_newer_version_is_not_written_over_when_another_backup_is_used(string? file)
    {
        const string text = "{ \"schemaVersion\": 99, \"unknown\": \"\\ud800\" }";
        Open().UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "from before the upgrade" });
        File.Move(FilePath, _folder.File("settings.v2.bak"));
        File.WriteAllText(Backup, text);
        if (file is not null) File.WriteAllText(FilePath, file);

        var settings = OpenAs("0.1.14");
        settings.GetSlot(2).DisplayName.ShouldBe("from before the upgrade");
        for (var save = 1; save <= 2; save++)
            settings.UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = $"in memory {save}" });

        settings.IsReadOnly.ShouldBeTrue();
        File.ReadAllText(Backup).ShouldBe(text);
        settings.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
            w => w.ShouldContain("The contents come from settings.v2.bak"),
            w => w.ShouldContain("settings.json.bak was written by a newer version"),
            w => w.ShouldContain("won't be saved"));
        File.Exists(FilePath).ShouldBeFalse();
    }

    // The older backup alone would be passed over, as with a new installation: it has to take the place of the other.
    [Theory]
    [InlineData(null)]
    [InlineData("{ torn")]
    public void What_the_warning_of_a_damaged_newer_backup_says_to_do_has_the_mounts_back_and_changes_saved(string? file)
    {
        Open().UpdateSlot(2, new SlotSettings
        {
            Slot = 2, DisplayName = "from before the upgrade", Park = new ParkSettings { AtPark = true }
        });
        File.Move(FilePath, _folder.File("settings.v2.bak"));
        File.WriteAllText(Backup, "{ \"schemaVersion\": 99, torn");
        if (file is not null) File.WriteAllText(FilePath, file);

        var told = OpenAs("0.1.14");
        told.Warning.ShouldNotBeNull().ShouldContain(
            " To save changes again, move settings.json.bak to another folder, copy settings.v2.bak to a new "
            + "settings.json.bak, and restart GS.Mounts.");
        told.LoadMessages.Count(m => m.Contains("To save changes again")).ShouldBe(1);

        File.Move(Backup, _folder.File("elsewhere"));
        File.Copy(_folder.File("settings.v2.bak"), Backup);
        var settings = OpenAs("0.1.14");
        settings.IsReadOnly.ShouldBeFalse();
        settings.GetSlot(2).DisplayName.ShouldBe("from before the upgrade");
        settings.GetSlot(2).Park.AtPark.ShouldBeFalse(); // it may be out of date
        settings.UpdateSlot(2, s => s with { DisplayName = "saved" });
        var again = OpenAs("0.1.14");
        again.GetSlot(2).DisplayName.ShouldBe("saved");
        again.Warning.ShouldBeNull();
    }

    // Copied in the place of the damaged one it would be no more to be written over than that is.
    [Theory]
    [InlineData(null, true)]
    [InlineData("{ torn", true)]
    [InlineData(null, false)] // the previous save is good, and is what is used
    [InlineData("{ torn", false)]
    public void With_a_backup_of_a_newer_version_in_use_the_warning_says_that_nothing_is_saved_and_which_version_can(
        string? file, bool damaged)
    {
        const string good = """{ "schemaVersion": 98, "slots": [ { "slot": 2, "displayName": "from later on" } ] }""";
        const string torn = "{ \"schemaVersion\": 99, torn";
        var copy = _folder.File("settings.v98.bak");
        File.WriteAllText(Backup, damaged ? torn : good);
        if (damaged) File.WriteAllText(copy, good);
        if (file is not null) File.WriteAllText(FilePath, file);

        var settings = OpenAs("0.1.14");
        settings.GetSlot(2).DisplayName.ShouldBe("from later on");
        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldEndWith((damaged
                ? " The contents come from settings.v98.bak. That and settings.json.bak, which cannot be read, were "
                  + "written by a newer version, so changes won't be saved."
                : " The contents come from settings.json.bak. That was written by a newer version (schema 98), so "
                  + "changes won't be saved.")
            + " To save changes again, install the newest version of GS.Mounts that you have used.");
        settings.LoadMessages.Count(m => m.Contains("To save changes again")).ShouldBe(1);
        for (var save = 1; save <= 2; save++) settings.UpdateSlot(2, s => s with { DisplayName = $"in memory {save}" });
        File.Exists(FilePath).ShouldBeFalse();
        File.ReadAllText(Backup).ShouldBe(damaged ? torn : good);
        if (damaged) File.ReadAllText(copy).ShouldBe(good);

        // The version whose format is the highest of the two.
        SettingsService Newest() => new(_folder.Path, [], 99, [new From98()], appVersion: "9.9.9");
        var newest = Newest();
        newest.IsReadOnly.ShouldBeFalse();
        newest.GetSlot(2).DisplayName.ShouldBe("from later on");
        newest.UpdateSlot(2, s => s with { DisplayName = "saved" });
        Newest().GetSlot(2).DisplayName.ShouldBe("saved");
    }

    private sealed class From98 : ISettingsMigration
    {
        public int From => 98;

        public void Apply(JsonObject file)
        {
        }
    }

    // It is newer than the one used, and may well be read at the next start.
    [Fact]
    public void Nothing_is_to_be_copied_while_another_backup_is_held()
    {
        const string text = "{ \"schemaVersion\": 99, torn";
        Open().UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "older" });
        File.Move(FilePath, _folder.File("settings.v1.bak"));
        var held = _folder.File("settings.v2.bak");
        File.Copy(_folder.File("settings.v1.bak"), held);
        File.SetLastWriteTimeUtc(_folder.File("settings.v1.bak"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Backup, text);

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var settings = OpenAs("0.1.14");
            settings.IsReadOnly.ShouldBeTrue();
            settings.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
                w => w.ShouldContain("The contents come from settings.v1.bak."),
                w => w.ShouldEndWith("So that it is not written over, changes won't be saved."));
            for (var save = 1; save <= 2; save++)
                settings.UpdateSlot(2, s => s with { DisplayName = $"in memory {save}" });
        }

        File.ReadAllText(Backup).ShouldBe(text);
        OpenAs("0.1.14").Warning.ShouldNotBeNull().ShouldContain("copy settings.v2.bak to a new settings.json.bak");
    }

    // No save writes over a copy from before an upgrade.
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the defaults are used
    public void A_damaged_upgrade_copy_of_a_newer_version_does_not_stop_changes_being_saved(bool another)
    {
        const string text = "{ \"schemaVersion\": 99, torn";
        Open().UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "from before the upgrade" });
        if (another) File.Move(FilePath, _folder.File("settings.v2.bak"));
        else File.Delete(FilePath);
        File.WriteAllText(Backup, "{ \"schemaVersion\": 3, torn");
        var newer = _folder.File("settings.v98.bak");
        File.WriteAllText(newer, text);

        var settings = OpenAs("0.1.14");
        settings.IsReadOnly.ShouldBeFalse();
        settings.Warning.ShouldNotBeNull().ShouldNotContain("won't be saved");
        if (another) settings.GetSlot(2).DisplayName.ShouldBe("from before the upgrade");
        for (var save = 1; save <= 2; save++)
            settings.UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = $"saved {save}" });

        OpenAs("0.1.14").GetSlot(2).DisplayName.ShouldBe("saved 2");
        File.ReadAllText(newer).ShouldBe(text);
    }

    // The mounts are there to be used, and nothing on the disk changes: not the newer file, nor the backup.
    [Theory]
    [InlineData(3)]
    [InlineData(1)] // one that would be copied before it is brought up to date
    public void A_damaged_file_of_a_newer_version_leaves_the_settings_of_a_good_backup_in_use_and_nothing_is_written(
        int version)
    {
        const string text = "{ \"schemaVersion\": 99, \"slots\": [ torn";
        File.WriteAllText(FilePath, text);
        var backup = $$"""
            { "schemaVersion": {{version}}, "slots": [
                { "slot": 2, "displayName": "from the backup", "park": { "atPark": true } },
                { "slot": 2, "displayName": "one that is left out" } ] }
            """;
        File.WriteAllText(Backup, backup);

        var settings = OpenAs("0.1.14");

        settings.GetSlot(2).DisplayName.ShouldBe("from the backup");
        settings.GetSlot(2).Park.AtPark.ShouldBeFalse(); // it may be out of date
        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldSatisfyAllConditions(
            w => w.ShouldStartWith("settings.json was written by a newer version (schema 99); changes won't be saved."),
            w => w.ShouldContain("The contents come from settings.json.bak."));
        for (var save = 1; save <= 2; save++) settings.UpdateSlot(2, s => s with { DisplayName = $"in memory {save}" });
        settings.GetSlot(2).DisplayName.ShouldBe("in memory 2");
        Directory.GetFiles(_folder.Path).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)
            .ShouldBe(["settings.json", "settings.json.bak"]);
        File.ReadAllText(FilePath).ShouldBe(text);
        File.ReadAllText(Backup).ShouldBe(backup);
    }

    // Not one of these says a newer version for certain, so each is a damaged file as before.
    [Theory]
    [InlineData("\"a\": { \"schemaVersion\": 99 }, \"b\": \"\\ud800\"")]
    [InlineData("\"schemaVersion\": \"99\", \"b\": \"\\ud800\"")]
    [InlineData("\"schemaVersion\": 1, \"b\": \"\\ud800\"")]
    public void A_damaged_file_that_does_not_say_a_newer_version_is_moved_aside(string inside)
    {
        File.WriteAllText(FilePath, "{ " + inside + " }");

        OpenAs("0.1.14").IsReadOnly.ShouldBeFalse();

        File.ReadAllText(Directory.GetFiles(_folder.Path, "settings.corrupt-*").ShouldHaveSingleItem())
            .ShouldBe("{ " + inside + " }");
    }

    // No value found in a file does this today. A fault in the reading must still not stop the start.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_file_whose_reading_fails_in_a_way_nobody_foresaw_is_a_damaged_or_an_unread_one(int version)
    {
        var text = $$"""{ "schemaVersion": {{version}}, "name": "EQ8-R" }""";
        File.WriteAllText(FilePath, text);

        var store = new JsonStore<string>(_folder.Path, "settings", 1, [], "defaults",
            _ => throw new InvalidOperationException("unforeseen"), (file, _) => file);

        store.Value.ShouldBe("defaults");
        store.Failed.ShouldBeTrue();
        string.Join(" ", store.Messages).ShouldContain("unforeseen");
        // One a newer version wrote is left where it is.
        var kept = version == 1
            ? Directory.GetFiles(_folder.Path, "settings.corrupt-*").ShouldHaveSingleItem()
            : FilePath;
        File.ReadAllText(kept).ShouldBe(text);
        store.IsReadOnly.ShouldBe(version == 2);
    }

    // Held for good, and as long as the file is, so that it has to be compared.
    [Fact]
    public void A_file_kept_earlier_that_cannot_be_compared_does_not_stop_a_new_one()
    {
        var text = With("""{ "slot": 2, "displayName": "EQ8-R" }""");
        File.WriteAllText(FilePath, text);
        const string earlier = "settings.dropped-20260101-000000.json";
        File.WriteAllText(_folder.File(earlier), new string('x', text.Length));

        using (new FileStream(_folder.File(earlier), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var settings = OpenAs("0.1.14");
            settings.Warning.ShouldBeNull();
            settings.UpdateSlot(1, s => s with { DisplayName = "a" });
            var kept = Kept().Where(k => k != earlier).ShouldHaveSingleItem();
            File.ReadAllText(_folder.File(kept)).ShouldBe(text);
            settings.LoadMessages.ShouldHaveSingleItem().ShouldContain(kept);
        }
    }

    [Fact]
    public void Mounts_that_are_no_list_are_kept_too()
    {
        var text = $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}}, "slots": { "2": "EQ8-R" } }""";
        File.WriteAllText(FilePath, text);

        var settings = OpenAs("0.1.14");

        var kept = Kept().ShouldHaveSingleItem();
        File.ReadAllText(_folder.File(kept)).ShouldBe(text);
        settings.LoadMessages.ShouldHaveSingleItem().ShouldContain(kept);
    }

    // Edited by hand under one version: no start writes the file, and the first change would leave the entry out.
    [Fact]
    public void A_file_that_is_not_saved_at_the_start_is_kept_all_the_same_and_once()
    {
        var text = With("""{ "slot": 2, "displayName": "EQ8-R" }""", "0.1.14");
        File.WriteAllText(FilePath, text);

        OpenAs("0.1.14").LoadMessages.ShouldHaveSingleItem().ShouldContain("settings.dropped-");
        var again = OpenAs("0.1.14");

        File.ReadAllText(FilePath).ShouldBe(text);
        var kept = Kept().ShouldHaveSingleItem(); // the same file is not kept at each start
        again.LoadMessages.ShouldHaveSingleItem().ShouldContain(kept);
        again.UpdateSlot(1, s => s with { DisplayName = "a" });
        File.ReadAllText(_folder.File(kept)).ShouldBe(text);
        // Another one is, beside the first.
        var other = With("""{ "slot": 2, "displayName": "EQ8-R as well" }""", "0.1.14");
        File.WriteAllText(FilePath, other);
        OpenAs("0.1.14");
        Kept().Select(k => File.ReadAllText(_folder.File(k))).ShouldBe([text, other], ignoreOrder: true);
    }

    [Fact]
    public void Until_the_file_with_the_entry_can_be_kept_it_is_not_written()
    {
        var text = With("""{ "slot": 2, "displayName": "EQ8-R" }""");
        File.WriteAllText(FilePath, text);
        var refused = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var folder = new DirectoryInfo(_folder.Path);
        var access = folder.GetAccessControl();
        access.AddAccessRule(refused);
        folder.SetAccessControl(access);
        SettingsService settings;
        try
        {
            settings = OpenAs("0.1.14");
        }
        finally
        {
            access.RemoveAccessRule(refused);
            folder.SetAccessControl(access);
        }

        File.ReadAllText(FilePath).ShouldBe(text);
        Kept().ShouldBeEmpty();
        settings.LoadMessages.ShouldContain(m => m.Contains("\"EQ8-R\"") && m.Contains("could not be kept"));
        settings.IsReadOnly.ShouldBeFalse();

        settings.UpdateSlot(1, s => s with { DisplayName = "a" });

        File.ReadAllText(_folder.File(Kept().ShouldHaveSingleItem())).ShouldBe(text);
        File.ReadAllText(FilePath).ShouldNotContain("EQ8-R");
    }

    [Fact]
    public void An_entry_left_out_of_a_backup_that_was_recovered_from_is_kept_too()
    {
        var text = With("""{ "slot": 9, "displayName": "EQ8-R" }""");
        File.WriteAllText(Backup, text);
        File.WriteAllText(FilePath, "damaged");

        var settings = OpenAs("0.1.14");
        foreach (var name in new[] { "a", "b" }) settings.UpdateSlot(1, s => s with { DisplayName = name });

        var kept = Kept().ShouldHaveSingleItem();
        File.ReadAllText(_folder.File(kept)).ShouldBe(text);
        settings.LoadMessages.ShouldContain(m => m.Contains("\"EQ8-R\"") && m.Contains(kept));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_a_file_that_is_never_written_nothing_is_kept(bool memoryOnly)
    {
        var text = memoryOnly
            ? With("""{ "slot": 2, "displayName": "EQ8-R" }""")
            : """{ "schemaVersion": 99, "slots": [ { "slot": 9, "displayName": "EQ8-R" } ] }""";
        File.WriteAllText(FilePath, text);

        var settings = new SettingsService(_folder.Path, memoryOnly: memoryOnly, appVersion: "0.1.14");

        settings.LoadMessages.ShouldContain(m => m.Contains("\"EQ8-R\"") && !m.Contains("settings.dropped-"));
        Directory.GetFiles(_folder.Path).ShouldBe([FilePath]);
        File.ReadAllText(FilePath).ShouldBe(text);
    }
}
