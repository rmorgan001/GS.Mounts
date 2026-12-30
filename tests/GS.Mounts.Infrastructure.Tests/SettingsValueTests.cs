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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the review of 2026-12-23 found about single values in the settings file.</summary>
public sealed class SettingsValueTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private string FilePath => _folder.File("settings.json");
    private SettingsService Open(params IDriverSettingsSchema[] drivers) => new(_folder.Path, drivers);

    // Takes its values as the Sky-Watcher driver does: some are no field of its own, and a wrong type stops them all.
    private sealed class Strict : IDriverSettingsSchema, IDriverSettingsDescriptor
    {
        public string DriverId => "Test";
        public int SettingsVersion => 1;
        public IReadOnlyList<ISettingsMigration> SettingsMigrations => [];
        public IDriverSettingsDescriptor Settings => this;
        public IReadOnlyList<DriverSettingField> Fields { get; } = [new("rate", SettingFieldType.Number, "Rate", 1, 10)];

        public void Validate(SlotSettings slot)
        {
            foreach (var key in new[] { "switch", "steps" })
                if (slot.DriverSettings[key] is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String)
                    throw new ArgumentException($"{key} cannot be read");
        }
    }

    private void Content(string slot) =>
        File.WriteAllText(FilePath, $$"""{ "schemaVersion": 3, "slots": [ {{slot}} ] }""");

    private static SlotSettings Slot(ParkSettings? park = null, AxisPosition? home = null, TransportSettings? transport = null) =>
        new()
        {
            Slot = 1, DriverId = "SkyWatcher", DisplayName = "EQ6", Park = park ?? new ParkSettings(), HomePosition = home,
            Transport = transport
        };

    private static ParkSettings Park(double axis1, double axis2, string name = "Roof") =>
        new() { Positions = [new ParkPosition("Roof", new AxisPosition(axis1, axis2))], Name = name };

    [Theory]
    [InlineData(450, 90)]
    [InlineData(90, -99999)]
    [InlineData(double.NaN, 0)]
    public void A_park_position_outside_a_turn_is_refused(double axis1, double axis2) =>
        Should.Throw<SettingsException>(() => Open().Save(Slot(Park(axis1, axis2))));

    [Fact]
    public void A_home_position_outside_a_turn_is_refused() =>
        Should.Throw<SettingsException>(() => Open().Save(Slot(home: new AxisPosition(5000, 0))));

    [Fact]
    public void A_chosen_park_position_that_is_not_saved_is_said_at_load()
    {
        Open().Save(Slot(Park(90, 90, "Shed")));

        var settings = Open();

        settings.GetSlot(1).Park.Name.ShouldBe("Shed");
        settings.LoadMessages.ShouldContain(m => m.Contains("Shed") && m.Contains("not a saved one"));
        settings.ResetSlots.ShouldBeEmpty();
    }

    [Fact]
    public void Positions_that_cannot_be_used_are_left_out_on_load_and_said_so()
    {
        Content("""
            { "slot": 1, "driverId": "SkyWatcher", "displayName": "EQ6", "homePosition": { "axis1Degrees": 5000, "axis2Degrees": 0 },
              "park": { "positions": [ { "name": "Far", "position": { "axis1Degrees": 99999, "axis2Degrees": 0 } },
                                       { "name": "Bare" },
                                       { "name": "Roof", "position": { "axis1Degrees": 60, "axis2Degrees": 70 } } ],
                        "name": "Roof" } }
            """);

        var settings = Open();
        var read = settings.GetSlot(1);

        read.DisplayName.ShouldBe("EQ6");
        read.HomePosition.ShouldBeNull();
        read.Park.Positions.Select(p => p.Name).ShouldBe(["Roof"]);
        settings.LoadMessages.ShouldContain(m => m.Contains("homePosition"));
        settings.LoadMessages.ShouldContain(m => m.Contains("park.positions"));
    }

    // ---- A position saved as Default, before that name was the built-in one's --------------------------

    private static string Position(string name, double axis1, double axis2) =>
        $$"""{ "name": "{{name}}", "position": { "axis1Degrees": {{axis1}}, "axis2Degrees": {{axis2}} } }""";

    private static readonly string SavedDefault = $$"""
        { "slot": 1, "driverId": "SkyWatcher", "displayName": "EQ6",
          "park": { "positions": [ {{Position("Default", 10, 20)}}, {{Position("Roof", 1, 2)}} ],
                    "name": "Default", "atPark": true },
          "limitActions": { "meridian": "park", "meridianPark": "Default" },
          "watchdog": { "parkName": "Default" } }
        """;

    [Fact]
    public void A_saved_Default_is_moved_with_all_that_names_it()
    {
        Content(SavedDefault);

        var read = Open().GetSlot(1);

        read.Park.Positions.ShouldBe([new("Default1", new(10, 20)), new("Roof", new(1, 2))]);
        read.Park.Name.ShouldBe("Default1");
        read.Park.AtPark.ShouldBeTrue();
        read.LimitActions.Meridian.ShouldBe(LimitAction.Park);
        read.LimitActions.MeridianPark.ShouldBe("Default1");
        read.Watchdog.ParkName.ShouldBe("Default1");
        WrittenAtConnection(read).ShouldBe(new AxisPosition(10, 20));
    }

    // Where a parked mount is taken to stand: connecting writes these angles into its counters.
    private static AxisPosition WrittenAtConnection(SlotSettings slot)
    {
        var options = PointingOptionsFactory.From(
            slot with { Site = new ObservingSite(51.5, -1.5, 100) }, AlignmentMode.GermanPolar,
            new MountCapabilities());
        options.AtPark.ShouldBeTrue();
        return options.ParkPosition;
    }

    // What begins with the mount's name marks it as reset to its defaults.
    [Fact]
    public void The_move_is_said_without_marking_the_mount_as_reset()
    {
        Content(SavedDefault);

        var settings = Open();

        settings.LoadMessages.ShouldBe(
        [
            "The saved park position Default of GS Mount 1 is now called Default1: Default is the name of the built-in "
            + "park position. Its angles are unchanged"
        ]);
        settings.ResetSlots.ShouldBeEmpty();
    }

    [Fact]
    public void Default_and_default_each_get_a_number_and_what_named_them_follows()
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher",
              "park": { "positions": [ {{Position("Default", 1, 1)}}, {{Position("default", 2, 2)}} ],
                        "name": "default", "atPark": true },
              "limitActions": { "horizon": "park", "horizonPark": "Default" } }
            """);

        var settings = Open();
        var read = settings.GetSlot(1);

        read.Park.Positions.ShouldBe([new("Default1", new(1, 1)), new("Default2", new(2, 2))]);
        read.Park.Name.ShouldBe("Default2");
        read.Park.AtPark.ShouldBeTrue();
        read.LimitActions.HorizonPark.ShouldBe("Default1");
        WrittenAtConnection(read).ShouldBe(new AxisPosition(2, 2));
        settings.LoadMessages.Count.ShouldBe(2);
        settings.LoadMessages[0].ShouldStartWith(
            "The saved park position Default of GS Mount 1 is now called Default1:");
        settings.LoadMessages[1].ShouldStartWith(
            "The saved park position default of GS Mount 1 is now called Default2:");
    }

    // A name that matched no position parked the mount at the built-in one, so that is where it stands. Following the
    // name to the saved one would write that one's angles into it at the next connection.
    [Fact]
    public void A_parked_mount_whose_chosen_name_matched_nothing_stays_at_the_built_in_Default()
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher",
              "park": { "positions": [ {{Position("Default", 10, 20)}} ], "name": "default", "atPark": true } }
            """);

        var settings = Open();
        var read = settings.GetSlot(1);

        read.Park.Name.ShouldBeNull();
        read.Park.AtPark.ShouldBeTrue();
        read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        WrittenAtConnection(read).ShouldBe(new AxisPosition(90, 90));
        settings.ResetSlots.ShouldBeEmpty();
    }

    // No name has always meant the built-in one, whatever is saved.
    [Fact]
    public void A_mount_parked_with_no_name_stays_at_the_built_in_Default_beside_a_saved_one()
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher",
              "park": { "positions": [ {{Position("Default", 10, 20)}} ], "name": null, "atPark": true } }
            """);

        var read = Open().GetSlot(1);

        read.Park.Name.ShouldBeNull();
        read.Park.AtPark.ShouldBeTrue();
        read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        WrittenAtConnection(read).ShouldBe(new AxisPosition(90, 90));
    }

    [Fact]
    public void A_chosen_Default_with_none_saved_reads_as_null()
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher",
              "park": { "positions": [ {{Position("Roof", 1, 2)}} ], "name": "Default" } }
            """);

        var settings = Open();

        settings.GetSlot(1).Park.Name.ShouldBeNull();
        settings.LoadMessages.ShouldNotContain(m => m.Contains("not a saved one"));
    }

    [Fact]
    public void A_limit_and_the_watchdog_may_name_Default_with_nothing_saved()
    {
        Content("""
            { "slot": 1, "driverId": "SkyWatcher",
              "limitActions": { "meridian": "park", "meridianPark": "default" },
              "watchdog": { "parkName": "DEFAULT" } }
            """);

        var settings = Open();
        var read = settings.GetSlot(1);

        read.LimitActions.Meridian.ShouldBe(LimitAction.Park);
        read.LimitActions.MeridianPark.ShouldBe("Default");
        read.Watchdog.ParkName.ShouldBe("Default");
        settings.LoadMessages.ShouldBeEmpty();
    }

    // A mount that used to stop must not start to slew by itself to a place its owner did not choose.
    [Fact]
    public void A_limit_and_the_watchdog_that_named_a_Default_too_damaged_to_read_do_not_park_at_the_built_in_one()
    {
        Content(NamingDefault(Position("Default", 450, 20), "Default"));

        var settings = Open();
        var read = settings.GetSlot(1);

        read.Park.Positions.ShouldBeEmpty();
        read.LimitActions.ShouldBe(new LimitActionSettings());
        read.LimitActions.Meridian.ShouldBe(LimitAction.StopTracking);
        read.LimitActions.Horizon.ShouldBe(LimitAction.StopTracking);
        read.Watchdog.ParkName.ShouldBeNull();
        read.Park.Name.ShouldBeNull();
        read.Park.AtPark.ShouldBeFalse("still parked, at angles that could not be used");
        settings.LoadMessages.ShouldContain(m => m.StartsWith("GS Mount 1 park.positions[0]"));
        settings.LoadMessages.ShouldContain(m => m.StartsWith("GS Mount 1 limitActions.meridianPark: \"Default\" -> "));
        settings.LoadMessages.ShouldContain(m => m.StartsWith("GS Mount 1 watchdog.parkName: \"Default\" -> "));
        settings.LoadMessages.ShouldContain(m => m.StartsWith("GS Mount 1 is no longer taken to be parked"));
        settings.ResetSlots.ShouldBe([1]);
    }

    [Theory]
    [InlineData("meridian")]
    [InlineData("horizon")]
    public void One_limit_alone_that_named_a_Default_too_damaged_to_read_stops(string limit)
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher", "park": { "positions": [ {{Position("Default", 450, 20)}} ] },
              "limitActions": { "{{limit}}": "park", "{{limit}}Park": "Default" } }
            """);

        Open().GetSlot(1).LimitActions.ShouldBe(new LimitActionSettings());
    }

    // Settings that hold a saved Default are from before the name was reserved, when another spelling of it named
    // nothing: the limit was reset, and must not start to park at the built-in one.
    [Fact]
    public void A_limit_and_the_watchdog_that_spelled_a_saved_Default_otherwise_do_not_park_at_the_built_in_one()
    {
        Content($$"""
            { "slot": 1, "driverId": "SkyWatcher", "park": { "positions": [ {{Position("Default", 10, 20)}} ] },
              "limitActions": { "meridian": "park", "meridianPark": "default" },
              "watchdog": { "parkName": "DEFAULT" } }
            """);

        var settings = Open();
        var read = settings.GetSlot(1);

        read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
        read.LimitActions.ShouldBe(new LimitActionSettings());
        read.Watchdog.ParkName.ShouldBeNull();
        settings.LoadMessages.ShouldContain("GS Mount 1 limitActions.meridianPark: \"default\" -> null");
        settings.LoadMessages.ShouldContain("GS Mount 1 watchdog.parkName: \"DEFAULT\" -> null");
        settings.LoadMessages.ShouldContain(m => m.StartsWith("The saved park position Default of GS Mount 1"));
        settings.ResetSlots.ShouldBe([1]);
    }

    [Fact]
    public void The_same_when_the_saved_Default_is_too_damaged_to_read()
    {
        Content(NamingDefault(Position("Default", 450, 20), "default"));

        var read = Open().GetSlot(1);

        read.Park.Positions.ShouldBeEmpty();
        read.LimitActions.ShouldBe(new LimitActionSettings());
        read.Watchdog.ParkName.ShouldBeNull();
    }

    [Fact]
    public void A_named_Default_with_none_saved_is_the_built_in_one_though_another_position_is_damaged()
    {
        Content(NamingDefault(Position("Roof", 450, 20), "Default"));

        var read = Open().GetSlot(1);

        read.Park.Positions.ShouldBeEmpty();
        (read.LimitActions.Meridian, read.LimitActions.MeridianPark).ShouldBe((LimitAction.Park, "Default"));
        (read.LimitActions.Horizon, read.LimitActions.HorizonPark).ShouldBe((LimitAction.Park, "Default"));
        read.Watchdog.ParkName.ShouldBe("Default");
    }

    // One position is saved, and everything that can name one gives the same name.
    private static string NamingDefault(string position, string named) => $$"""
        { "slot": 1, "driverId": "SkyWatcher",
          "park": { "positions": [ {{position}} ], "name": "{{named}}", "atPark": true },
          "limitActions": { "meridian": "park", "meridianPark": "{{named}}",
                            "horizon": "park", "horizonPark": "{{named}}" },
          "watchdog": { "parkName": "{{named}}" } }
        """;

    [Fact]
    public void Reading_again_gives_the_same_and_once_saved_says_nothing_more()
    {
        Content(SavedDefault);
        var first = Open().GetSlot(1).Park;
        first.Positions.Select(p => p.Name).ShouldBe(["Default1", "Roof"]);

        var again = Open();
        Same(again.GetSlot(1).Park);
        again.LoadMessages.Count.ShouldBe(1);
        again.UpdateSlot(1, s => s with { DisplayName = "EQ6 Pro" });

        var saved = Open();
        saved.GetSlot(1).DisplayName.ShouldBe("EQ6 Pro");
        Same(saved.GetSlot(1).Park);
        saved.LoadMessages.ShouldBeEmpty();

        void Same(ParkSettings park)
        {
            park.Positions.ShouldBe(first.Positions);
            park.Name.ShouldBe(first.Name);
        }
    }

    [Theory]
    [InlineData("\"switch\": \"yes\"", "switch")]
    [InlineData("\"steps\": \"many\", \"switch\": \"yes\"", "steps")]
    public void One_driver_value_that_cannot_be_read_is_reset_alone(string bad, string key)
    {
        Content($$"""{ "slot": 1, "driverId": "Test", "driverSettings": { "mountType": "AltAz", {{bad}}, "rate": 3 } }""");

        var settings = Open(new Strict());
        var read = settings.GetSlot(1).DriverSettings;

        read["mountType"]!.GetValue<string>().ShouldBe("AltAz");
        read["rate"]!.GetValue<int>().ShouldBe(3);
        read.ContainsKey(key).ShouldBeFalse();
        read.ContainsKey("switch").ShouldBeFalse();
        settings.LoadMessages.ShouldContain(m => m.Contains($"driverSettings.{key}"));
    }

    [Fact]
    public void A_driver_version_below_one_does_not_lose_the_settings()
    {
        Content("""{ "slot": 1, "driverId": "Test", "displayName": "EQ6", "driverSettings": { "version": -1, "rate": 3 } }""");

        var settings = Open(new Strict());

        settings.IsReadOnly.ShouldBeFalse();
        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).DriverSettings["rate"]!.GetValue<int>().ShouldBe(3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000000000)]
    public void A_speed_no_serial_port_runs_at_is_refused(int baud) =>
        Should.Throw<SettingsException>(() => Open().Save(Slot(transport: new TransportSettings
        {
            Kind = TransportKind.Serial, FallbackPort = "COM5", Baud = baud
        })));
}
