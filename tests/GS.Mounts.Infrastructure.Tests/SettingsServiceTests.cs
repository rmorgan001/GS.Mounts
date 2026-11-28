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
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The settings file (spec section 14.1).</summary>
public sealed class SettingsServiceTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private SettingsService Open() => new(_folder.Path);
    private string FilePath => _folder.File("settings.json");

    private static SlotSettings Serial(int slot, UsbAdapter? adapter = null, string? port = null) => new()
    {
        Slot = slot,
        DriverId = "SkyWatcher",
        Transport = new TransportSettings { Kind = TransportKind.Serial, Usb = adapter, FallbackPort = port }
    };

    private static SlotSettings Udp(int slot, string address, int port) => new()
    {
        Slot = slot,
        DriverId = "SkyWatcher",
        Transport = new TransportSettings { Kind = TransportKind.Udp, Udp = new UdpEndpoint(address, port) }
    };

    [Fact]
    public void Without_a_file_there_are_defaults_and_nothing_is_written()
    {
        var settings = Open();

        settings.Server.KestrelPort.ShouldBe(SettingsService.DefaultKestrelPort);
        settings.GetSlot(3).IsConfigured.ShouldBeFalse();
        settings.Warning.ShouldBeNull();
        File.Exists(FilePath).ShouldBeFalse();
    }

    [Fact]
    public void A_saved_slot_is_read_back_in_full()
    {
        var saved = Serial(2, new UsbAdapter(0x0403, 0x6001, "A10K3Z"), "COM5") with
        {
            DisplayName = "EQ6-R",
            PollIntervalActiveMs = 20,
            Site = new ObservingSite(51.5, -0.1, 30),
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Home", new AxisPosition(90, 90))], AtPark = true, Name = "Home",
                TrackAfterUnpark = false
            },
            Limits = new LimitSettings(10, 5, 15),
            GuideRates = new GuideRateSettings(0.002, 0.002),
            AllowRawCommands = true,
            SyncLimitDegrees = null,
            ControlMode = ControlMode.ApiExclusive,
            DriverSettings = new JsonObject { ["pPec"] = true }
        };

        Open().Save(saved);
        var read = Open().GetSlot(2);

        (read with { Park = saved.Park, DriverSettings = saved.DriverSettings }).ShouldBe(saved);
        read.Park.Positions.ShouldBe(saved.Park.Positions);
        (read.Park with { Positions = saved.Park.Positions }).ShouldBe(saved.Park);
        read.DriverSettings.ToJsonString().ShouldBe(saved.DriverSettings.ToJsonString());
    }

    [Fact]
    public void The_file_has_the_specified_shape()
    {
        var settings = Open();
        settings.Save(new SlotSettings { Slot = 1, DriverId = "Simulator", ControlMode = ControlMode.AscomOnly });

        var file = JsonNode.Parse(File.ReadAllText(FilePath))!;

        file["schemaVersion"]!.GetValue<int>().ShouldBe(1);
        file["server"]!["kestrelPort"].ShouldNotBeNull();
        file["slots"]![0]!["driverId"]!.GetValue<string>().ShouldBe("Simulator");
        file["slots"]![0]!["controlMode"]!.GetValue<string>().ShouldBe("ascomOnly");
        file["slots"]![0]!["pollIntervalActiveMs"].ShouldNotBeNull();
        file["slots"]![0]!["isConfigured"].ShouldBeNull();
    }

    [Fact]
    public void Server_settings_are_saved_and_announced()
    {
        var settings = Open();
        var announced = 0;
        settings.ServerChanged += (_, _) => announced++;

        settings.UpdateServer(settings.Server with { Language = "de-DE", KestrelPort = 6000 });

        announced.ShouldBe(1);
        Open().Server.Language.ShouldBe("de-DE");
        Open().Server.KestrelPort.ShouldBe(6000);
    }

    [Fact]
    public void Monitor_switches_are_saved_by_name()
    {
        var logging = new MonitorSettings
        {
            Devices = [MonitorDevice.Ui], Categories = [MonitorCategory.Alignment], Types = [MonitorType.Data],
            StartMonitor = true, LogMonitor = true, LogSession = false, LogPolls = true
        };
        Open().UpdateServer(new ServerSettings { KestrelPort = 5000, Logging = logging });

        var read = Open().Server.Logging;

        read.Devices.ShouldBe(logging.Devices);
        read.Categories.ShouldBe(logging.Categories);
        read.Types.ShouldBe(logging.Types);
        (read with { Devices = [], Categories = [], Types = [] })
            .ShouldBe(logging with { Devices = [], Categories = [], Types = [] });
        File.ReadAllText(FilePath).ShouldContain("\"alignment\"");
    }

    [Fact]
    public void Missing_monitor_lists_set_the_file_aside()
    {
        File.WriteAllText(FilePath,
            """{ "schemaVersion": 1, "server": { "kestrelPort": 6000, "logging": { "types": null } } }""");

        var settings = Open();

        settings.Warning.ShouldNotBeNull();
        settings.Server.Logging.Types.ShouldNotBeNull();
    }

    [Fact]
    public void Saving_a_slot_announces_its_number()
    {
        var settings = Open();
        var announced = new List<int>();
        settings.SlotChanged += (_, slot) => announced.Add(slot);

        settings.Save(new SlotSettings { Slot = 4 });

        announced.ShouldBe([4]);
    }

    [Fact]
    public void Saving_replaces_the_file_and_leaves_no_temporary_file()
    {
        var settings = Open();
        settings.Save(new SlotSettings { Slot = 1 });
        settings.Save(new SlotSettings { Slot = 2 });

        Directory.GetFiles(_folder.Path).ShouldBe([FilePath]);
    }

    [Fact]
    public void Changing_a_returned_object_does_not_change_the_stored_settings()
    {
        var settings = Open();
        var mine = new SlotSettings { Slot = 1, DriverSettings = new JsonObject { ["a"] = 1 } };
        settings.Save(mine);

        mine.DriverSettings["a"] = 2;
        settings.GetSlot(1).DriverSettings["a"] = 3;

        settings.GetSlot(1).DriverSettings["a"]!.GetValue<int>().ShouldBe(1);
    }

    [Theory]
    [InlineData(9, 250)]
    [InlineData(501, 250)]
    [InlineData(50, 9)]
    [InlineData(50, 501)]
    public void Poll_intervals_outside_10_to_500_ms_are_refused(int active, int idle)
    {
        var slot = new SlotSettings { Slot = 1, PollIntervalActiveMs = active, PollIntervalIdleMs = idle };

        Should.Throw<SettingsException>(() => Open().Save(slot));
        File.Exists(FilePath).ShouldBeFalse();
    }

    public static TheoryData<SlotSettings> Invalid => new()
    {
        new SlotSettings { Slot = 1, Site = new ObservingSite(91, 0, 0) },
        new SlotSettings { Slot = 1, Site = new ObservingSite(0, 181, 0) },
        new SlotSettings { Slot = 1, Limits = new LimitSettings(0, -1, 0) },
        new SlotSettings { Slot = 1, Limits = new LimitSettings(0, 0, -1) },
        new SlotSettings { Slot = 1, Limits = new LimitSettings(0, 90.1, 0) },
        new SlotSettings { Slot = 1, Limits = new LimitSettings(0, 0, 90.1) },
        new SlotSettings { Slot = 1, GuideRates = new GuideRateSettings(0, 0.002) },
        new SlotSettings { Slot = 1, SyncLimitDegrees = 0 },
        new SlotSettings { Slot = 1, SyncLimitDegrees = 181 },
        Serial(1),
        Udp(1, "", 11880),
        Udp(1, "192.168.4.1", 70000)
    };

    [Theory, MemberData(nameof(Invalid))]
    public void Impossible_values_are_refused(SlotSettings slot) =>
        Should.Throw<SettingsException>(() => Open().Save(slot));

    [Theory]
    [InlineData("xx-XX", 5000, false)]
    [InlineData("en-US", 0, false)]
    [InlineData("en-US", 5000, true)] // network access without an access code
    public void Impossible_server_values_are_refused(string language, int port, bool lan) =>
        Should.Throw<SettingsException>(() => Open().UpdateServer(
            new ServerSettings { Language = language, KestrelPort = port, LanEnabled = lan }));

    [Fact]
    public void An_adapter_used_by_another_slot_is_refused_by_name()
    {
        var settings = Open();
        var adapter = new UsbAdapter(0x0403, 0x6001, "A10K3Z");
        settings.Save(Serial(2, adapter));

        var error = Should.Throw<SettingsException>(() =>
            settings.Save(Serial(3, adapter with { Serial = "a10k3z" })));

        error.Message.ShouldBe("This adapter is already used by slot 2");
    }

    [Fact]
    public void A_port_used_by_another_slot_is_refused()
    {
        var settings = Open();
        settings.Save(Serial(1, new UsbAdapter(1, 2, "X"), "COM5"));

        Should.Throw<SettingsException>(() => settings.Save(Serial(2, port: "com5")))
            .Message.ShouldContain("slot 1");
    }

    [Fact]
    public void A_network_mount_used_by_another_slot_is_refused()
    {
        var settings = Open();
        settings.Save(Udp(1, "mount.local", 11880));

        Should.Throw<SettingsException>(() => settings.Save(Udp(2, "MOUNT.local", 11880)));
        Should.NotThrow(() => settings.Save(Udp(2, "mount.local", 11881)));
    }

    [Fact]
    public void A_slot_may_be_saved_again_and_simulators_may_share()
    {
        var settings = Open();
        var simulator = new TransportSettings { Kind = TransportKind.Simulated };
        settings.Save(Serial(1, port: "COM5"));

        Should.NotThrow(() =>
        {
            settings.Save(Serial(1, port: "COM5"));
            settings.Save(new SlotSettings { Slot = 2, DriverId = "Simulator", Transport = simulator });
            settings.Save(new SlotSettings { Slot = 3, DriverId = "Simulator", Transport = simulator });
        });
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("{ \"schemaVersion\": 0 }")]
    public void A_damaged_file_is_set_aside_and_defaults_are_used(string content)
    {
        File.WriteAllText(FilePath, content);

        var settings = Open();

        settings.Warning.ShouldNotBeNull();
        settings.GetSlot(1).IsConfigured.ShouldBeFalse();
        var kept = Directory.GetFiles(_folder.Path, "settings.json.invalid-*").ShouldHaveSingleItem();
        File.ReadAllText(kept).ShouldBe(content);
    }

    [Fact]
    public void One_bad_slot_does_not_lose_the_others()
    {
        File.WriteAllText(FilePath, """
            { "schemaVersion": 1, "server": { "kestrelPort": 6000 }, "slots": [
              { "slot": 1, "driverId": "Simulator" },
              { "slot": 9, "driverId": "Simulator" },
              { "slot": 3, "driverId": "Simulator", "pollIntervalActiveMs": 1 } ] }
            """);

        var settings = Open();

        settings.Server.KestrelPort.ShouldBe(6000);
        settings.GetSlot(1).IsConfigured.ShouldBeTrue();
        settings.GetSlot(3).IsConfigured.ShouldBeFalse();
        settings.Warning.ShouldNotBeNull();
        Directory.GetFiles(_folder.Path, "settings.json.invalid-*").ShouldHaveSingleItem();
    }

    [Fact]
    public void A_file_from_a_newer_version_is_left_alone()
    {
        const string content = """{ "schemaVersion": 99 }""";
        File.WriteAllText(FilePath, content);

        Should.Throw<SettingsException>(() => Open()).Message.ShouldContain("newer");
        File.ReadAllText(FilePath).ShouldBe(content);
    }

    [Fact]
    public void Older_files_are_migrated_on_load()
    {
        File.WriteAllText(FilePath, """{ "schemaVersion": 1, "server": { "port": 7000 }, "slots": [] }""");
        var migrations = new Dictionary<int, Action<JsonObject>>
        {
            [1] = file => file["server"] = new JsonObject { ["kestrelPort"] = file["server"]!["port"]!.GetValue<int>() }
        };

        var settings = new SettingsService(_folder.Path, currentVersion: 2, migrations);

        settings.Server.KestrelPort.ShouldBe(7000);
    }

    [Fact]
    public void Concurrent_saves_all_survive()
    {
        var settings = Open();

        Parallel.For(1, 7, slot =>
        {
            for (var i = 0; i < 10; i++) settings.Save(new SlotSettings { Slot = slot, DisplayName = $"{slot}-{i}" });
        });

        var read = Open();
        for (var slot = 1; slot <= 6; slot++) read.GetSlot(slot).DisplayName.ShouldBe($"{slot}-9");
    }
}