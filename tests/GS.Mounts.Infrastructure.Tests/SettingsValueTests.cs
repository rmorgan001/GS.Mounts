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
