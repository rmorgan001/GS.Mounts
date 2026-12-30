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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The owner's rules for the settings file (docs/specs/settings.md).</summary>
public sealed class SettingsSpecTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string FilePath => _folder.File("settings.json");
    private string Backup => _folder.File("settings.json.bak");

    private SettingsService Open(params IDriverSettingsSchema[] drivers) => new(_folder.Path, drivers);

    private SettingsService Open(int version, params ISettingsMigration[] migrations) =>
        new(_folder.Path, [], version, migrations);

    private void Content(string json) => File.WriteAllText(FilePath, json);

    private JsonNode Saved => JsonNode.Parse(File.ReadAllText(FilePath))!;

    // ---- Versions and fixtures ---------------------------------------------------------------------------

    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "SettingsFixtures");

    public static TheoryData<string> Released =>
        [.. Enumerable.Range(1, SettingsService.CurrentVersion).Select(v => $"v{v}.json")];

    // Every leaf of the expected tree is in the actual one, with the same value.
    private static void Survives(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case JsonObject o:
                var other = actual.ShouldBeOfType<JsonObject>(path);
                foreach (var (name, value) in o) Survives(value, other[name], $"{path}.{name}");
                break;
            case JsonArray a:
                var list = actual.ShouldBeOfType<JsonArray>(path);
                list.Count.ShouldBe(a.Count, path);
                for (var i = 0; i < a.Count; i++) Survives(a[i], list[i], $"{path}[{i}]");
                break;
            case null:
                actual.ShouldBeNull(path);
                break;
            default:
                JsonNode.DeepEquals(expected, actual).ShouldBeTrue($"{path}: {expected} became {actual}");
                break;
        }
    }

    [Theory, MemberData(nameof(Released))]
    public void Every_released_file_loads_and_keeps_every_value(string fixture)
    {
        var original = File.ReadAllText(Path.Combine(Fixtures, fixture));
        Content(original);

        var settings = Open();
        settings.Warning.ShouldBeNull();
        settings.LoadMessages.ShouldBeEmpty();
        for (var slot = 1; slot <= SlotSettings.SlotCount; slot++)
        {
            var read = settings.GetSlot(slot);
            if (read.IsConfigured) settings.UpdateSlot(slot, read);
        }
        settings.UpdateServer(settings.Server);

        var expected = JsonNode.Parse(original)!.AsObject();
        // Version 2 moved a slot's site into values of the slot's own, under new names.
        if (expected["schemaVersion"]!.GetValue<int>() == 1)
        {
            foreach (var slot in expected["slots"]!.AsArray().OfType<JsonObject>())
            {
                if (slot["site"] is not JsonObject old) continue;
                slot["site"] = new JsonObject
                {
                    ["mode"] = "Custom",
                    ["custom"] = new JsonObject
                    {
                        ["latitudeDeg"] = old["latitudeDegrees"]!.DeepClone(),
                        ["longitudeDeg"] = old["longitudeDegrees"]!.DeepClone(),
                        ["elevationM"] = old["elevationMetres"]!.DeepClone()
                    }
                };
            }
        }
        expected["schemaVersion"] = SettingsService.CurrentVersion;
        Survives(expected, Saved, "$");
    }

    // ---- Writing -----------------------------------------------------------------------------------------

    [Fact]
    public void The_previous_file_is_kept_as_a_backup()
    {
        var settings = Open();
        settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "first" });
        var first = File.ReadAllText(FilePath);

        settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "second" });

        File.ReadAllText(Backup).ShouldBe(first);
        Directory.GetFiles(_folder.Path).Order().ShouldBe([FilePath, Backup]);
    }

    [Fact]
    public void A_write_that_fails_changes_nothing()
    {
        var settings = Open();
        settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "kept" });
        var before = File.ReadAllText(FilePath);
        var announced = 0;
        settings.SlotChanged += (_, _) => announced++;
        Directory.CreateDirectory(FilePath + ".tmp"); // the temporary file cannot be made

        Should.Throw<SettingsException>(() =>
            settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "lost" }));

        File.ReadAllText(FilePath).ShouldBe(before);
        settings.GetSlot(1).DisplayName.ShouldBe("kept");
        announced.ShouldBe(0);
    }

    [Fact]
    public void A_slot_is_saved_only_under_its_own_number() =>
        Should.Throw<ArgumentException>(() => Open().UpdateSlot(2, new SlotSettings { Slot = 3 }));

    [Fact]
    public void Changes_made_in_one_step_are_not_lost_to_each_other()
    {
        var settings = Open();

        Parallel.For(0, 60, _ => settings.UpdateSlot(1, s => s with { DisplayName = s.DisplayName + "x" }));

        settings.GetSlot(1).DisplayName.Length.ShouldBe(60);
    }

    [Fact]
    public void A_listener_sees_the_new_value_and_may_save()
    {
        var settings = Open();
        var seen = new List<string>();
        settings.SlotChanged += (_, slot) =>
        {
            seen.Add(settings.GetSlot(slot).DisplayName);
            if (slot == 1) settings.UpdateSlot(2, new SlotSettings { Slot = 2, DisplayName = "after" });
        };

        settings.UpdateSlot(1, new SlotSettings { Slot = 1, DisplayName = "now" });

        seen.ShouldBe(["now", "after"]);
    }

    [Fact]
    public void Unknown_fields_are_kept()
    {
        Content("""
            { "schemaVersion": 3, "future": { "a": 1 }, "server": { "kestrelPort": 6000, "theme": "dark",
              "logging": { "colour": "red" } },
              "slots": [ { "slot": 1, "driverId": "SkyWatcher", "nickname": "n",
                "transport": { "kind": "serial", "usb": { "vid": 1, "pid": 2, "serial": "S", "hub": 3 }, "dtr": true },
                "site": { "mode": "Custom", "extra": 1,
                  "custom": { "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3, "note": "n" } },
                "park": { "positions": [ { "name": "Roof", "position": { "axis1Degrees": 1, "axis2Degrees": 2 },
                  "icon": "r" } ], "note": "p" } } ] }
            """);
        var original = Saved;
        var settings = Open();

        settings.UpdateSlot(1, s => s with { DisplayName = "changed" });
        settings.UpdateServer(settings.Server with { KestrelPort = 6001 });

        var expected = original.AsObject();
        expected["server"]!["kestrelPort"] = 6001;
        Survives(expected, Saved, "$");
        Saved["slots"]![0]!["displayName"]!.GetValue<string>().ShouldBe("changed");
    }

    [Fact]
    public void A_removed_value_does_not_come_back_from_the_old_file()
    {
        Content("""
            { "schemaVersion": 1, "slots": [ { "slot": 1, "driverId": "SkyWatcher",
              "site": { "latitudeDegrees": 1, "longitudeDegrees": 2, "elevationMetres": 3 },
              "driverSettings": { "pec": true } } ] }
            """);
        var settings = Open();

        settings.UpdateSlot(1, s => s with { Site = null, DriverSettings = new JsonObject() });

        var read = Open().GetSlot(1);
        read.Site.ShouldBeNull();
        read.DriverSettings.ContainsKey("pec").ShouldBeFalse();
    }

    // ---- Bad values --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("\"pollIntervalActiveMs\": 1", "pollIntervalActiveMs: 1 -> 50")]
    [InlineData("\"pollIntervalActiveMs\": \"fast\"", "pollIntervalActiveMs: \"fast\" -> 50")]
    [InlineData("\"syncLimitDegrees\": 500", "syncLimitDegrees: 500 -> 30")]
    [InlineData("\"controlMode\": \"mine\"", "controlMode: \"mine\" -> \"ascomOnly\"")]
    [InlineData("\"controlMode\": 99", "controlMode: 99 -> \"ascomOnly\"")]
    [InlineData("\"displayName\": null", "displayName: null -> \"\"")]
    [InlineData("\"park\": null", "park: null ->")]
    [InlineData("\"optics\": null", "optics: null ->")]
    [InlineData("\"spiral\": null", "spiral: null ->")]
    [InlineData("\"can\": null", "can: null ->")]
    [InlineData("\"site\": { \"latitudeDegrees\": 99, \"longitudeDegrees\": 0, \"elevationMetres\": 0 }", "site:")]
    [InlineData("\"limits\": { \"hourAngleLimitEastDegrees\": 500 }", "limits.hourAngleLimitEastDegrees: 500 -> 15")]
    [InlineData("\"limits\": { \"keepSideMaxMoveDegrees\": 20 }", "limits.keepSideMaxMoveDegrees: 20 -> 5")]
    [InlineData("\"limits\": { \"gotoSideNearMeridian\": 1 }", "limits.gotoSideNearMeridian: 1 -> \"keepCurrent\"")]
    [InlineData("\"limitActions\": { \"trackingLimitMarginMinutes\": 61 }",
        "limitActions.trackingLimitMarginMinutes: 61 -> 10")]
    [InlineData("\"guideRates\": { \"rightAscensionDegreesPerSecond\": -1 }", "guideRates:")]
    [InlineData("\"transport\": { \"kind\": \"serial\" }", "transport:")]
    [InlineData("\"driverSettings\": 5", "driverSettings:")]
    [InlineData("\"park\": { \"positions\": [ { \"name\": null } ] }", "park.positions[0]")]
    public void A_bad_value_is_reset_and_logged_and_the_rest_kept(string field, string logged)
    {
        Content($$"""
            { "schemaVersion": 1, "server": { "kestrelPort": 6000 }, "slots": [
              { "slot": 3, "driverId": "SkyWatcher", "pollIntervalIdleMs": 300, {{field}} } ] }
            """);

        var settings = Open();

        var slot = settings.GetSlot(3);
        slot.DriverId.ShouldBe("SkyWatcher");
        slot.PollIntervalIdleMs.ShouldBe(300);
        SettingsValidator.Validate(slot);
        settings.Server.KestrelPort.ShouldBe(6000);
        settings.LoadMessages.ShouldContain(m => m.Contains("GS Mount 3 " + logged), string.Join("; ", settings.LoadMessages));
        settings.Warning.ShouldBeNull();
    }

    // From a later version, or typed wrongly.
    [Theory]
    [InlineData("\"nearestStar\"")]
    [InlineData("null")]
    [InlineData("{ \"side\": 1 }")]
    public void An_option_this_version_does_not_know_leaves_the_slot_with_the_default_and_the_rest_as_it_was(
        string option)
    {
        Content($$"""
            { "schemaVersion": 3, "slots": [ { "slot": 3, "driverId": "SkyWatcher", "displayName": "Shed",
              "limits": { "minimumAltitudeDegrees": 12, "gotoSideNearMeridian": {{option}},
                "hourAngleLimitEastDegrees": 7, "hourAngleLimitWestDegrees": 8, "keepSideMaxMoveDegrees": 3 },
              "limitActions": { "trackingLimitDegrees": 6, "trackingLimitMarginMinutes": 20 } } ] }
            """);

        var settings = Open();

        var slot = settings.GetSlot(3);
        slot.Limits.ShouldBe(new LimitSettings(12, 7, 8) { KeepSideMaxMoveDegrees = 3 });
        slot.Limits!.GotoSideNearMeridian.ShouldBe(GotoSide.KeepCurrent);
        slot.LimitActions.ShouldBe(
            new LimitActionSettings { TrackingLimitDegrees = 6, TrackingLimitMarginMinutes = 20 });
        (slot.DriverId, slot.DisplayName).ShouldBe(("SkyWatcher", "Shed"));
        settings.LoadMessages.ShouldHaveSingleItem()
            .ShouldContain("GS Mount 3 limits.gotoSideNearMeridian: ");
        settings.LoadMessages[0].ShouldEndWith(" -> \"keepCurrent\"");
        settings.Warning.ShouldBeNull();
    }

    [Fact]
    public void A_null_webhook_header_name_does_not_stop_the_settings_loading()
    {
        Content("""{ "schemaVersion": 1, "server": { "phoneAlerts": { "webhook": { "headerNames": [null] } } } }""");

        var settings = Open();

        settings.Server.KestrelPort.ShouldBe(5050);
        settings.Server.PhoneAlerts.Webhook.HeaderNames.ShouldNotContain(n => n == null);
    }

    [Theory]
    [InlineData("\"language\": \"xx\"", "server language: \"xx\" -> \"en-US\"")]
    [InlineData("\"kestrelPort\": 0", "server kestrelPort: 0 -> 5050")]
    [InlineData("\"lanEnabled\": true", "server lanEnabled: true -> false")]
    [InlineData("\"logging\": { \"types\": null }", "server logging.types:")]
    public void A_bad_server_value_is_reset(string field, string logged)
    {
        Content($$"""{ "schemaVersion": 1, "server": { {{field}} } }""");

        var settings = Open();

        SettingsValidator.Validate(settings.Server);
        settings.LoadMessages.ShouldContain(m => m.Contains(logged), string.Join("; ", settings.LoadMessages));
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 1, "server": "x", "slots": 4 }""")]
    [InlineData("""{ "schemaVersion": 1, "slots": [ 4, null, {}, { "slot": 9 }, { "slot": "one" }, { "slot": 2, "driverId": "d" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "slots": [ { "slot": 2, "driverId": "d" }, { "slot": 2, "driverId": "e" } ] }""")]
    public void Nonsense_never_stops_the_server(string json)
    {
        Content(json);

        var settings = Open();

        settings.LoadMessages.ShouldNotBeEmpty();
        settings.Server.KestrelPort.ShouldBe(5050);
    }

    [Fact]
    public void A_connection_two_slots_claim_stays_with_both()
    {
        Content("""
            { "schemaVersion": 1, "slots": [
              { "slot": 1, "driverId": "d", "transport": { "kind": "serial", "fallbackPort": "COM5" } },
              { "slot": 2, "driverId": "d", "displayName": "two",
                "transport": { "kind": "serial", "fallbackPort": "com5" } } ] }
            """);

        var settings = Open();

        settings.GetSlot(1).Transport.ShouldNotBeNull();
        settings.GetSlot(2).Transport.ShouldNotBeNull();
        settings.GetSlot(2).DisplayName.ShouldBe("two");
    }

    // ---- Newer, corrupt, unreadable ----------------------------------------------------------------------

    [Fact]
    public void A_file_from_a_newer_version_is_read_but_never_written()
    {
        const string content = """
            { "schemaVersion": 99, "server": { "kestrelPort": 6000 }, "slots": [ { "slot": 1, "driverId": "d" } ] }
            """;
        Content(content);

        var settings = Open();

        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull().ShouldContain("newer version");
        settings.Warning.ShouldContain("won't be saved");
        settings.Server.KestrelPort.ShouldBe(6000);
        settings.GetSlot(1).DriverId.ShouldBe("d");
        settings.UpdateSlot(1, s => s with { DisplayName = "for now" });
        settings.GetSlot(1).DisplayName.ShouldBe("for now");
        File.ReadAllText(FilePath).ShouldBe(content);
        Directory.GetFiles(_folder.Path).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"schemaVersion\": 0 }")]
    [InlineData("{ \"schemaVersion\": \"one\" }")]
    public void A_corrupt_file_is_renamed_and_defaults_used(string content)
    {
        Content(content);

        var settings = Open();

        settings.Warning.ShouldNotBeNull();
        settings.IsReadOnly.ShouldBeFalse();
        settings.LoadMessages.ShouldNotBeEmpty();
        settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        File.Exists(FilePath).ShouldBeFalse();
        var kept = Directory.GetFiles(_folder.Path).ShouldHaveSingleItem();
        Path.GetFileName(kept).ShouldMatch(@"^settings\.corrupt-\d{8}-\d{6}\.json$");
        File.ReadAllText(kept).ShouldBe(content);
    }

    [Fact]
    public void A_corrupt_file_gives_way_to_the_newest_good_backup()
    {
        static string Named(string name) =>
            $$"""{ "schemaVersion": 1, "slots": [ { "slot": 1, "driverId": "d", "displayName": "{{name}}" } ] }""";
        void Put(string file, string content, int age)
        {
            File.WriteAllText(_folder.File(file), content);
            File.SetLastWriteTimeUtc(_folder.File(file), DateTime.UtcNow.AddHours(-age));
        }
        Content("{ broken");
        Put("settings.v1.bak", Named("older"), 5);
        Put("settings.json.bak", Named("newer"), 2);
        Put("settings.v0.bak", "{ also broken", 1);

        var settings = Open();

        settings.GetSlot(1).DisplayName.ShouldBe("newer");
        settings.Warning.ShouldNotBeNull().ShouldContain("settings.json.bak");
        // Written at once, or a restart would find no file and forget it all.
        Open().GetSlot(1).DisplayName.ShouldBe("newer");
    }

    // ---- Migration ---------------------------------------------------------------------------------------

    private sealed class Step(int from, Action<JsonObject> apply) : ISettingsMigration
    {
        public int From => from;
        public void Apply(JsonObject root) => apply(root);
    }

    private const string Old = """{ "schemaVersion": 1, "server": { "port": 7000 }, "slots": [] }""";

    private static Step Rename => new(1, root => root["server"] = new JsonObject
    {
        ["port"] = null, ["kestrelPort"] = root["server"]!["port"]!.GetValue<int>()
    });

    [Fact]
    public void Steps_run_in_order_after_a_backup_and_the_result_is_saved()
    {
        Content(Old);
        var order = new List<int>();

        var settings = Open(3,
            new Step(2, root => { order.Add(2); root["server"]!["kestrelPort"]!.GetValue<int>().ShouldBe(7000); }),
            new Step(1, root => { order.Add(1); Rename.Apply(root); }));

        order.ShouldBe([1, 2]);
        settings.Server.KestrelPort.ShouldBe(7000);
        File.ReadAllText(_folder.File("settings.v1.bak")).ShouldBe(Old);
        Saved["schemaVersion"]!.GetValue<int>().ShouldBe(3);
        Saved["server"]!["kestrelPort"]!.GetValue<int>().ShouldBe(7000);
        Saved["server"]!["language"]!.GetValue<string>().ShouldBe("en-US");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_step_that_fails_leaves_the_file_as_it_was(bool missing)
    {
        Content(Old);
        var steps = missing
            ? new ISettingsMigration[] { Rename }
            : [Rename, new Step(2, root => { root["half"] = true; throw new InvalidOperationException("broken"); })];

        var settings = Open(3, steps);

        File.ReadAllText(FilePath).ShouldBe(Old);
        settings.IsReadOnly.ShouldBeTrue();
        settings.Warning.ShouldNotBeNull();
        settings.Server.KestrelPort.ShouldBe(5050);
        settings.UpdateServer(settings.Server with { KestrelPort = 8000 });
        File.ReadAllText(FilePath).ShouldBe(Old);
    }

    [Fact]
    public void A_step_that_fails_falls_back_to_a_usable_backup()
    {
        Content(Old);
        File.WriteAllText(_folder.File("settings.json.bak"),
            """{ "schemaVersion": 2, "server": { "kestrelPort": 7500 } }""");

        var settings = Open(2, new Step(1, _ => throw new InvalidOperationException("broken")));

        settings.Server.KestrelPort.ShouldBe(7500);
        File.ReadAllText(FilePath).ShouldBe(Old);
    }

    // ---- Drivers' own settings ---------------------------------------------------------------------------

    private sealed class Driver : IDriverSettingsSchema, IDriverSettingsDescriptor
    {
        public string DriverId => "Test";
        public int SettingsVersion { get; init; } = 1;
        public IReadOnlyList<ISettingsMigration> SettingsMigrations { get; init; } = [];
        public IDriverSettingsDescriptor Settings => this;
        public IReadOnlyList<DriverSettingField> Fields { get; } =
        [
            new("rate", SettingFieldType.Number, "Rate", 1, 10, LockedWhileConnected: false),
            new("type", SettingFieldType.Text, "Type")
        ];

        public void Validate(SlotSettings slot)
        {
            if (slot.DriverSettings["type"]?.ToString() == "bad") throw new ArgumentException("No such type");
        }
    }

    private static string Slot(string driverSettings) =>
        $$"""{ "schemaVersion": 1, "slots": [ { "slot": 1, "driverId": "Test", "driverSettings": {{driverSettings}} } ] }""";

    [Fact]
    public void A_drivers_settings_carry_its_version()
    {
        var settings = Open(new Driver { SettingsVersion = 4 });

        settings.UpdateSlot(1, new SlotSettings { Slot = 1, DriverId = "Test" });

        Saved["slots"]![0]!["driverSettings"]!["version"]!.GetValue<int>().ShouldBe(4);
    }

    [Fact]
    public void A_drivers_own_steps_bring_its_settings_up_to_date()
    {
        Content(Slot("""{ "version": 1, "speed": 3 }"""));
        var driver = new Driver
        {
            SettingsVersion = 2,
            SettingsMigrations = [new Step(1, o => { o["rate"] = o["speed"]!.DeepClone(); o.Remove("speed"); })]
        };

        var read = Open(driver).GetSlot(1).DriverSettings;

        read["rate"]!.GetValue<int>().ShouldBe(3);
        read.ContainsKey("speed").ShouldBeFalse();
        read["version"]!.GetValue<int>().ShouldBe(2);
        Saved["slots"]![0]!["driverSettings"]!["rate"]!.GetValue<int>().ShouldBe(3);
        File.Exists(_folder.File("settings.v1.bak")).ShouldBeTrue();
    }

    [Fact]
    public void A_drivers_bad_value_is_reset_alone()
    {
        Content(Slot("""{ "rate": 50, "type": "good" }"""));

        var settings = Open(new Driver());

        var read = settings.GetSlot(1).DriverSettings;
        read.ContainsKey("rate").ShouldBeFalse();
        read["type"]!.GetValue<string>().ShouldBe("good");
        settings.LoadMessages.ShouldContain(m => m.Contains("driverSettings.rate: 50 ->"));
    }

    [Fact]
    public void Settings_a_driver_cannot_use_are_reset_whole()
    {
        Content(Slot("""{ "type": "bad" }"""));

        var settings = Open(new Driver());

        settings.GetSlot(1).DriverSettings.ContainsKey("type").ShouldBeFalse();
        settings.GetSlot(1).DriverId.ShouldBe("Test");
    }

    [Fact]
    public void An_update_a_driver_cannot_use_is_refused()
    {
        var settings = Open(new Driver());

        foreach (var values in new[] { new JsonObject { ["rate"] = 50 }, new JsonObject { ["type"] = "bad" } })
            Should.Throw<SettingsException>(() => settings.UpdateSlot(1,
                new SlotSettings { Slot = 1, DriverId = "Test", DriverSettings = values }));
    }

    // ---- Connected slots ---------------------------------------------------------------------------------

    private static SlotSettings Connected() => new()
    {
        Slot = 1, DriverId = "Test",
        Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM5" },
        DriverSettings = new JsonObject { ["type"] = "a", ["rate"] = 2 }
    };

    public static TheoryData<string, Func<SlotSettings, SlotSettings>> Connection => new()
    {
        { "driver", s => s with { DriverId = "Other" } },
        { "no transport", s => s with { Transport = null } },
        { "kind", s => s with { Transport = s.Transport! with { Kind = TransportKind.Simulated } } },
        { "port", s => s with { Transport = s.Transport! with { FallbackPort = "COM6" } } },
        { "adapter", s => s with { Transport = s.Transport! with { Usb = new UsbAdapter(1, 2, "S") } } },
        { "baud", s => s with { Transport = s.Transport! with { Baud = 9600 } } },
        { "locked driver field", s => s with { DriverSettings = new JsonObject { ["type"] = "b", ["rate"] = 2 } } }
    };

    [Theory, MemberData(nameof(Connection))]
    public void The_connection_cannot_change_while_the_mount_is_connected(
        string what, Func<SlotSettings, SlotSettings> change)
    {
        var settings = Open(new Driver());
        settings.UpdateSlot(1, Connected());
        var running = true;
        settings.WatchSessions(slot => running && slot == 1);

        var refused = Should.Throw<SettingsException>(() => settings.UpdateSlot(1, change), what);

        refused.Message.ShouldContain("Disconnect GS Mount 1");
        settings.GetSlot(1).Transport!.FallbackPort.ShouldBe("COM5");
        running = false;
        Should.NotThrow(() => settings.UpdateSlot(1, change));
    }

    [Fact]
    public void Other_fields_can_change_while_the_mount_is_connected()
    {
        var settings = Open(new Driver());
        settings.UpdateSlot(1, Connected());
        settings.WatchSessions(_ => true);

        settings.UpdateSlot(1, s => s with
        {
            DisplayName = "n", Site = new ObservingSite(1, 2, 3), PollIntervalIdleMs = 100,
            DriverSettings = new JsonObject { ["type"] = "a", ["rate"] = 5 }
        });

        settings.GetSlot(1).DisplayName.ShouldBe("n");
    }
}
