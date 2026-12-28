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
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The data folder override and simulating every mount (spec sections 14.1.2 and 11.2).</summary>
public sealed class DataFolderTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-data-" + Guid.NewGuid().ToString("N"));
    private readonly SessionHarness _h = new();
    private readonly string _normal;
    private readonly string _logs;
    private readonly string _support;

    public DataFolderTests()
    {
        _normal = Directory.CreateDirectory(Path.Combine(_base, "normal")).FullName;
        _logs = Path.Combine(_base, "documents");
        _support = Directory.CreateDirectory(Path.Combine(_base, "support copy")).FullName;
    }

    public void Dispose()
    {
        _h.Dispose();
        FolderCleanUp.Delete(_base);
    }

    private DataLocation Resolve(params string[] arguments) =>
        DataLocation.Resolve(CommandLine.Parse(arguments), _normal, _logs);

    private static ServerData Open(DataLocation location, Func<string, SnapshotService>? take = null) =>
        ServerData.Open(location, [new SimulatorDriverFactory()], take);

    private SupportChoices Choices => new(_normal);

    private static string[] Everything(string folder) => !Directory.Exists(folder)
        ? []
        :
        [
            .. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order()
                .Select(f => $"{Path.GetRelativePath(folder, f)}:{File.ReadAllText(f)}")
        ];

    private SnapshotService Taking(string folder) => new(
        folder, _logs, new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

    private static void Fill(string folder, string name, string driver = "Simulator")
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""
            { "schemaVersion": 2, "slots": [ { "slot": 1, "driverId": "{{driver}}", "displayName": "{{name}}" } ] }
            """);
        File.WriteAllText(Path.Combine(folder, "sites.json"), "{ \"schemaVersion\": 1, \"sites\": [] }");
    }

    [Theory]
    [InlineData("/datadir")]
    [InlineData("-datadir")]
    [InlineData("/DataDir")]
    public void The_command_line_takes_a_folder(string option)
    {
        var line = CommandLine.Parse([option, @"C:\a folder", "/simulate-all", "-Embedding"]);

        (line.DataDirectory, line.SimulateAll, line.Embedding).ShouldBe((@"C:\a folder", true, true));
    }

    [Fact]
    public void Without_an_override_the_usual_folders_are_used()
    {
        var location = Resolve();

        location.ShouldBe(new DataLocation(_normal, _logs, null, null));
        location.Overridden.ShouldBeFalse();
    }

    [Fact]
    public void Datadir_moves_everything_into_the_folder()
    {
        var location = Resolve("/datadir", _support);

        location.ShouldBe(new DataLocation(_support, Path.Combine(_support, "Logs"), _support, null));
    }

    [Theory]
    [InlineData("-Embedding")]
    [InlineData("/en")]
    public void The_override_file_counts_for_every_start(string argument)
    {
        File.WriteAllLines(Path.Combine(_normal, "datadir.override"), [$"  \"{_support}\"  "]);

        var location = Resolve(argument);

        (location.SupportPath, location.SimulateAll).ShouldBe((_support, false));
    }

    [Fact]
    public void The_command_line_comes_before_the_override_file()
    {
        var other = Directory.CreateDirectory(Path.Combine(_base, "other")).FullName;
        File.WriteAllLines(Path.Combine(_normal, "datadir.override"), [_support, "simulate-all"]);

        var location = Resolve("-Embedding", "/datadir", other);

        (location.SupportPath, location.SimulateAll).ShouldBe((other, true));
    }

    [Theory]
    [InlineData("", "simulate-all", false, true)]
    [InlineData("", "", true, true)]
    [InlineData("SUPPORT", "SIMULATE-ALL", false, true)]
    [InlineData("SUPPORT", "something else", false, false)]
    public void Simulating_comes_from_either_the_second_line_or_the_command_line(
        string first, string second, bool asked, bool simulated)
    {
        if (first == "SUPPORT") first = _support;
        if (first.Length > 0 || second.Length > 0)
            File.WriteAllLines(Path.Combine(_normal, "datadir.override"), [first, second]);

        var location = asked ? Resolve("/simulate-all") : Resolve();

        location.SimulateAll.ShouldBe(simulated);
        location.Error.ShouldBeNull();
        location.DataFolder.ShouldBe(first.Length > 0 ? _support : _normal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative\\folder")]
    [InlineData("C:\\no such folder 7f3a")]
    [InlineData("NORMAL")]
    [InlineData("INSIDE")]
    public void An_unusable_path_reads_nothing_and_writes_nothing(string path)
    {
        Fill(_normal, "usual");
        if (path == "NORMAL") path = _normal;
        if (path == "INSIDE") path = Directory.CreateDirectory(Path.Combine(_normal, "inside")).FullName;
        File.WriteAllText(Path.Combine(_normal, "datadir.override"), path);
        var before = Everything(_base);

        var location = Resolve("-Embedding");
        using var data = Open(location, Taking);
        using (var monitor = new MountMonitor(location.LogFolder, _h.Clock, data.Settings.Server.Logging))
        {
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 0, "something");
            data.Settings.UpdateSlot(1, s => s with { DisplayName = "changed" });
            data.Sites.Create(new SiteInput("Here", 51, 0, 10, 10));
        }

        (location.DataFolder, location.LogFolder, location.SupportPath).ShouldBe((null, null, null));
        data.Settings.Warning!.ShouldContain("nothing is read or written");
        data.Snapshots.ShouldBeNull();
        data.Settings.GetSlot(1).DisplayName.ShouldBe("changed");
        Everything(_base).ShouldBe(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_an_override_the_usual_data_is_neither_read_nor_written(bool byFile)
    {
        Fill(_normal, "usual");
        Fill(_support, "theirs");
        if (byFile) File.WriteAllText(Path.Combine(_normal, "datadir.override"), _support);
        var normal = Everything(_normal);
        var location = byFile ? Resolve("-Embedding") : Resolve("/datadir", _support);
        // Held so that any reading of the usual files would fail.
        using var held = File.Open(Path.Combine(_normal, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        using (var data = Open(location, Taking))
        {
            data.Settings.Warning.ShouldBeNull();
            data.Settings.GetSlot(1).DisplayName.ShouldBe("theirs");
            data.Snapshots.ShouldBeNull();
            using var monitor = new MountMonitor(location.LogFolder, _h.Clock, data.Settings.Server.Logging);
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Error, 0, "something");
            data.Settings.UpdateSlot(1, s => s with { DisplayName = "changed" });
            data.Sites.Create(new SiteInput("Here", 51, 0, 10, 10));
        }
        held.Dispose();

        Everything(_normal).ShouldBe(normal);
        Directory.Exists(_logs).ShouldBeFalse();
        File.ReadAllText(Path.Combine(_support, "settings.json")).ShouldContain("changed");
        File.Exists(Path.Combine(_support, "settings.json.bak")).ShouldBeTrue();
        Directory.GetFiles(Path.Combine(_support, "Logs"), "GSErrorLog*", SearchOption.AllDirectories).ShouldHaveSingleItem();
    }

    [Fact]
    public void An_older_copy_is_upgraded_inside_the_override_folder()
    {
        File.WriteAllText(Path.Combine(_support, "settings.json"), "{ \"schemaVersion\": 1, \"slots\": [] }");

        using var data = Open(Resolve("/datadir", _support), Taking);

        File.Exists(Path.Combine(_support, "settings.v1.bak")).ShouldBeTrue();
        Everything(_normal).ShouldBeEmpty();
    }

    // As left by 0.1.13, whose file says no version: this start writes it, and leaves the second entry out.
    [Fact]
    public void A_mount_entry_the_first_start_of_a_version_leaves_out_is_warned_of_with_the_file_that_has_it()
    {
        var text = $$"""
            { "schemaVersion": {{SettingsService.CurrentVersion}}, "slots": [
              { "slot": 1, "driverId": "Simulator", "displayName": "used" },
              { "slot": 1, "driverId": "Simulator", "displayName": "left out" } ] }
            """;
        File.WriteAllText(Path.Combine(_normal, "settings.json"), text);
        var environment = new SnapshotEnvironment("1.2.3", "w", "n", () => null);
        using var alerts = new AlertService(_h.Monitor);

        using var data = Open(Resolve(), folder => new SnapshotService(
            folder, _logs, environment, (_, _) => { },
            versions: new VersionFolders(
                folder, environment, SettingsService.CurrentVersion, SiteManager.CurrentVersion, (_, _) => { }),
            version: new BuildVersion(1, 2, 3)));
        data.RaiseLoadWarnings(alerts);

        data.Settings.GetSlot(1).DisplayName.ShouldBe("used");
        File.ReadAllText(Path.Combine(_normal, "settings.json")).ShouldNotContain("left out");
        var kept = Directory.GetFiles(_normal, "settings.dropped-*.json").ShouldHaveSingleItem();
        File.ReadAllText(kept).ShouldBe(text);
        var alert = alerts.All().ShouldHaveSingleItem();
        alert.Severity.ShouldBe(AlertSeverity.Warning);
        alert.Message.ShouldContain("left out");
        alert.Message.ShouldContain(Path.GetFileName(kept));
    }

    [Fact]
    public void Usual_data_is_snapshotted_before_an_upgrade_and_after_saves()
    {
        File.WriteAllText(Path.Combine(_normal, "settings.json"),
            "{ \"schemaVersion\": 1, \"slots\": [] }");

        var environment = new SnapshotEnvironment("1.2.3", "w", "n", () => null);
        List<string> said = [];
        void Log(bool failed, string message)
        {
            lock (said) said.Add(message);
        }

        using var data = Open(Resolve(), folder => new SnapshotService(
            folder, _logs, environment, Log, debounce: TimeSpan.FromMilliseconds(50),
            versions: new VersionFolders(
                folder, environment, SettingsService.CurrentVersion, SiteManager.CurrentVersion, Log),
            version: new BuildVersion(1, 2, 3)));

        var latest = Path.Combine(_logs, "LatestSettings");
        JsonNode Read(string copy, string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(copy, name)))!;
        Read(latest, "manifest.json")["trigger"]!.GetValue<string>().ShouldBe("migration");
        Read(latest, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(1);

        // The version's set is written last, so its word is that the whole copy has been made. Nothing is read
        // before then, as a file held open would keep the copy from being replaced.
        int Saves()
        {
            lock (said) return said.Count(m => m.Contains("(save) kept as set"));
        }

        data.Settings.UpdateSlot(1, s => s with { DisplayName = "saved" });
        SessionHarness.Until(() => Saves() == 1, "the slot's snapshot");
        Read(latest, "settings.json")["slots"]![0]!["displayName"]!.GetValue<string>().ShouldBe("saved");
        // What was there before the upgrade is still to be had.
        var before = Path.Combine(_normal, "BackupSettings", "GSMounts-1.2.3", "Earlier", "1");
        Read(before, "settings.json")["schemaVersion"]!.GetValue<int>().ShouldBe(1);
        data.Settings.UpdateServer(data.Settings.Server with { Language = "de-DE" });
        SessionHarness.Until(() => Saves() == 2, "the server's snapshot");
        Read(latest, "settings.json")["server"]!["language"]!.GetValue<string>().ShouldBe("de-DE");
        data.Sites.Create(new SiteInput("Here", 51, 0, 10, 10));
        SessionHarness.Until(() => Saves() == 3, "the site's snapshot");
        File.ReadAllText(Path.Combine(latest, "sites.json")).ShouldContain("Here");
    }

    // ---- Simulate all -----------------------------------------------------------------------------------

    [Fact]
    public void Simulating_all_keeps_the_slot_s_choices_and_changes_no_file()
    {
        File.WriteAllText(Path.Combine(_support, "settings.json"), """
            { "schemaVersion": 2, "slots": [ { "slot": 2, "driverId": "SkyWatcher", "displayName": "EQ6",
              "transport": { "kind": "serial", "fallbackPort": "COM7", "baud": 9600 },
              "site": { "mode": "Custom", "custom": { "latitudeDeg": -33, "longitudeDeg": 151, "elevationM": 5 } },
              "pollIntervalActiveMs": 30, "pollIntervalIdleMs": 300, "controlMode": "apiExclusive",
              "limits": { "minimumAltitudeDegrees": 10, "hourAngleLimitEastDegrees": 7, "hourAngleLimitWestDegrees": 8 },
              "guideRates": { "rightAscensionDegreesPerSecond": 0.001, "declinationDegreesPerSecond": 0.002 },
              "park": { "name": "Safe", "atPark": true, "positions": [ { "name": "Safe", "position": { "axis1Degrees": 90, "axis2Degrees": 60 } } ] },
              "driverSettings": { "mountType": "polar", "stepsPerRevolution": 9216000, "customGearing": true } } ] }
            """);
        var before = Everything(_support);

        using (var data = Open(Resolve("/datadir", _support, "/simulate-all"), Taking))
        {
            var slot = data.Settings.GetSlot(2);
            (slot.DriverId, slot.Transport, slot.DisplayName).ShouldBe(("Simulator", null, "EQ6"));
            (slot.PollIntervalActiveMs, slot.PollIntervalIdleMs, slot.ControlMode)
                .ShouldBe((30, 300, ControlMode.ApiExclusive));
            slot.Site!.Custom!.LatitudeDeg.ShouldBe(-33);
            slot.Limits.ShouldBe(new LimitSettings(10, 7, 8));
            slot.GuideRates.ShouldBe(new GuideRateSettings(0.001, 0.002));
            (slot.Park.Name, slot.Park.AtPark).ShouldBe(("Safe", true));
            var simulator = SimulatorSettings.From(slot);
            (simulator.MountType, simulator.StepsPerRevolution).ShouldBe((AlignmentMode.Polar, 9216000));
            data.Settings.GetSlot(1).IsConfigured.ShouldBeFalse();
            data.Snapshots.ShouldBeNull();

            data.Settings.UpdateSlot(2, s => s with { DisplayName = "changed in memory" });
            data.Sites.Create(new SiteInput("Here", 51, 0, 10, 10));
        }

        Everything(_support).ShouldBe(before);
    }

    [Fact]
    public void Simulating_all_without_an_override_changes_none_of_the_usual_files()
    {
        Fill(_normal, "usual", "SkyWatcher");
        var before = Everything(_normal);

        using (var data = Open(Resolve("/simulate-all"), Taking))
        {
            data.Settings.GetSlot(1).DriverId.ShouldBe("Simulator");
            data.Settings.UpdateSlot(1, s => s with { DisplayName = "changed" });
            data.Snapshots.ShouldBeNull();
        }

        Everything(_normal).ShouldBe(before);
    }

    [Fact]
    public void Without_simulating_a_slot_keeps_its_driver_for_Setup_to_change()
    {
        Fill(_support, "theirs", "SkyWatcher");

        using var data = Open(Resolve("/datadir", _support));

        data.Settings.GetSlot(1).DriverId.ShouldBe("SkyWatcher");
        data.Settings.UpdateSlot(1, s => s with { DriverId = "Simulator" });
        data.Settings.GetSlot(1).DriverId.ShouldBe("Simulator");
    }

    // ---- The pages and the tray -------------------------------------------------------------------------

    private async Task<string> Page(string path, ISupport support)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port, slots: _h.Slots), support: support);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    [InlineData("/mount/1/charts")]
    [InlineData("/settings")]
    [InlineData("/help")]
    public async Task Every_page_says_that_support_data_is_in_use(string path)
    {
        var page = await Page(path, new SupportTools(null, "", @"D:\their data", false, _ => { }, Choices));

        page.ShouldContain(@"Using support data from D:\their data");
    }

    [Fact]
    public async Task The_settings_page_offers_a_package_alone_and_says_it_holds_site_locations()
    {
        Fill(_normal, "usual");
        using var snapshots = Taking(_normal);

        var page = await Page("/settings", new SupportTools(snapshots, _logs, null, false, _ => { }, Choices));

        // Said once, in the button's own help.
        page.ShouldContain("observing site locations");
        Regex.Count(page, "site locations", RegexOptions.IgnoreCase).ShouldBe(1);
        page.ShouldContain("Create support package</button>");
        page.ShouldNotContain("Using support data");
        page.ShouldNotContain("class=\"support-package\" disabled");
    }

    [Fact]
    public async Task The_help_s_contents_begin_with_the_support_package()
    {
        Fill(_normal, "usual");
        using var snapshots = Taking(_normal);

        var page = await Page("/help", new SupportTools(snapshots, _logs, null, false, _ => { }, Choices));

        var contents = page[page.IndexOf("class=\"help-toc\"", StringComparison.Ordinal)..];
        var button = contents.IndexOf("Create support package</button>", StringComparison.Ordinal);
        button.ShouldBeGreaterThan(0);
        button.ShouldBeLessThan(contents.IndexOf("<ol", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_an_override_the_package_is_not_offered()
    {
        var page = await Page("/settings", new SupportTools(null, "", _support, false, _ => { }, Choices));

        page.ShouldContain("class=\"support-package\" disabled");
        page.ShouldContain("Not available while using support data");
    }

    [Fact]
    public void The_tray_makes_a_package_and_opens_its_folder()
    {
        Fill(_normal, "usual");
        using var snapshots = Taking(_normal);
        var opened = new List<string>();
        var support = new SupportTools(snapshots, _logs, null, false, opened.Add, Choices);
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var tray = new TrayMenu(_h.Slots, lifetime, _ => true, _ => { }, null, support: support);

        tray.CreateSupportPackage().ShouldContain("GS.Mounts-Support-");

        opened.ShouldBe([_logs]);
        var none = new TrayMenu(_h.Slots, lifetime, _ => true, _ => { }, null,
            support: new SupportTools(null, "", _support, false, opened.Add, Choices));
        (none.CanCopy, none.UsingSupportData).ShouldBe((false, true));
        none.CreateSupportPackage().ShouldContain("Not available");
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void The_support_icon_is_not_the_usual_one(int pixels)
    {
        var size = new System.Drawing.Size(pixels, pixels);
        using var usual = TrayIcon.Picture(size);
        using var support = TrayIcon.SupportPicture(size);
        using var a = usual.ToBitmap();
        using var b = support.ToBitmap();

        a.GetPixel(a.Width * 3 / 4, a.Height * 3 / 4).ShouldNotBe(b.GetPixel(b.Width * 3 / 4, b.Height * 3 / 4));
    }
}
