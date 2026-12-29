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
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The settings a version starts with, as the server loads them (docs/specs/settings-backups.md).</summary>
public sealed class VersionChangeAtStartTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-change-" + Guid.NewGuid().ToString("N"));
    private readonly string _data;
    private readonly string _logs;
    // Stands still, so that no save is copied but by a call for it.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 21, 0, 0, TimeSpan.Zero));

    public VersionChangeAtStartTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_base, "data")).FullName;
        _logs = Path.Combine(_base, "documents");
    }

    public void Dispose() => FolderCleanUp.Delete(_base);

    private static BuildVersion Version(string text) =>
        BuildVersion.TryParse(text, out var version) ? version : throw new ArgumentException(text);

    private SnapshotService Copies(string folder, string version)
    {
        var environment = new SnapshotEnvironment("0.0.0", "w", "n", () => null);
        return new SnapshotService(folder, _logs, environment, (_, _) => { }, _time,
            versions: new VersionFolders(folder, environment, SettingsService.CurrentVersion,
                SiteManager.CurrentVersion, (_, _) => { }, _time),
            version: Version(version));
    }

    private ServerData Open(string version, params string[] arguments) => ServerData.Open(
        DataLocation.Resolve(CommandLine.Parse(arguments), _data, _logs), [new SimulatorDriverFactory()],
        folder => Copies(folder, version));

    // A whole run of a version: started, changed by the user, and closed.
    private void Ran(string version, int port, Action<ServerData>? changes = null)
    {
        using var data = Open(version);
        data.Snapshots!.Take("startup");
        data.Settings.UpdateServer(data.Settings.Server with { KestrelPort = port });
        changes?.Invoke(data);
        data.Snapshots.Take("shutdown");
    }

    private void Name(string name)
    {
        File.WriteAllText(LiveFile("settings.json"), $$"""
            { "schemaVersion": 3, "slots": [ { "slot": 1, "driverId": "Simulator", "displayName": "{{name}}" } ] }
            """);
        File.WriteAllText(LiveFile("sites.json"), """{ "schemaVersion": 1, "sites": [] }""");
    }

    private string LiveFile(string name) => Path.Combine(_data, name);

    private string NoteFile => LiveFile("version-change.json");

    private string Set(string version) => Path.Combine(_data, "BackupSettings", "GSMounts-" + version);

    private static JsonNode Json(string folder, string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;

    private static string Line(string folder, string name) => Json(folder, name)["appVersion"]!.GetValue<string>();

    private static int Port(string folder) =>
        Json(folder, "settings.json")["server"]!["kestrelPort"]!.GetValue<int>();

    private static int Number(string folder) => Json(folder, "manifest.json")["sequence"]!.GetValue<int>();

    // Every folder, and every file with what is in it.
    private static string[] Everything(string folder) =>
    [
        .. Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => $"{Path.GetRelativePath(folder, f)}:"
                         + (File.Exists(f) ? Convert.ToHexString(File.ReadAllBytes(f)) : "folder"))
    ];

    [Fact]
    public void A_start_stamps_the_files_and_writes_the_version_s_set()
    {
        Name("theirs");

        using var data = Open("0.1.14");
        data.Snapshots!.Take("startup");

        data.Change.Kind.ShouldBe(VersionChangeKind.KeptLive);
        data.Settings.GetSlot(1).DisplayName.ShouldBe("theirs");
        foreach (var folder in new[] { _data, Set("0.1.14") })
        foreach (var name in new[] { "settings.json", "sites.json" })
            Line(folder, name).ShouldBe("0.1.14");
        Number(Set("0.1.14")).ShouldBe(1);
    }

    [Fact]
    public void A_second_version_carries_the_first_one_s_settings_on()
    {
        Ran("0.1.14", 5051);

        using var data = Open("0.1.15");
        data.Snapshots!.Take("startup");

        data.Change.Kind.ShouldBe(VersionChangeKind.KeptLive);
        data.Settings.Server.KestrelPort.ShouldBe(5051);
        Line(_data, "settings.json").ShouldBe("0.1.15");
        Line(_data, "sites.json").ShouldBe("0.1.15");
        (Port(Set("0.1.14")), Line(Set("0.1.14"), "settings.json")).ShouldBe((5051, "0.1.14"));
        (Port(Set("0.1.15")), Number(Set("0.1.15"))).ShouldBe((5051, 1));
    }

    [Fact]
    public void Going_back_puts_the_first_version_s_settings_in_place_before_they_are_loaded()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        Ran("0.1.15", 5052, d => d.Settings.UpdateSlot(1, s => s with { DisplayName = "of the newer" }));

        using var data = Open("0.1.14");

        data.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
        data.Settings.Server.KestrelPort.ShouldBe(5051);
        // Loaded, and not made as at a first start.
        data.Settings.GetSlot(1).DisplayName.ShouldBe("theirs");
        data.Sites.GetAll().ShouldBeEmpty();
        Line(_data, "settings.json").ShouldBe("0.1.14");
        Port(Set("0.1.15")).ShouldBe(5052);
        // What is to be said is with the data, and on the disk for the next start.
        data.Note.Pending.ShouldBe(data.Change.Message.ShouldNotBeNull());
        new VersionChangeNote(_data).Pending.ShouldBe(data.Change.Message);
    }

    [Fact]
    public void A_mount_parked_in_the_set_put_back_is_still_taken_to_be_parked()
    {
        void Park(ServerData data, bool parked) =>
            data.Settings.UpdateSlot(1, s => s with { Park = s.Park with { AtPark = parked } });
        Ran("0.1.14", 5051, d => Park(d, true));
        Ran("0.1.15", 5052, d => Park(d, false));

        using var data = Open("0.1.14");

        data.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
        data.Settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
    }

    // The copy is as a version wrote it that let a position be called so.
    [Fact]
    public void A_position_saved_as_Default_in_the_set_put_back_is_moved_with_all_that_names_it()
    {
        Name("theirs");
        Ran("0.1.14", 5051, d => d.Settings.UpdateSlot(1, s => s with
        {
            Park = new ParkSettings
            {
                Positions = [new("Default1", new(1, 2)), new("Roof", new(10, 20))], Name = "Roof", AtPark = true
            },
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Roof" },
            Watchdog = new WatchdogSettings { ParkName = "Roof" }
        }));
        Ran("0.1.15", 5052);
        var kept = Path.Combine(Set("0.1.14"), "settings.json");
        File.WriteAllText(kept, File.ReadAllText(kept).Replace("\"Roof\"", "\"Default\""));

        using var data = Open("0.1.14");
        var read = data.Settings.GetSlot(1);

        data.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
        read.Park.Positions.ShouldBe([new("Default1", new(1, 2)), new("Default2", new(10, 20))]);
        read.Park.Name.ShouldBe("Default2");
        read.Park.AtPark.ShouldBeTrue();
        read.LimitActions.MeridianPark.ShouldBe("Default2");
        read.Watchdog.ParkName.ShouldBe("Default2");
        data.Settings.ResetSlots.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_data_folder_given_on_the_command_line_nothing_is_put_back_or_stamped(bool copyOfTheirs)
    {
        var theirs = Directory.CreateDirectory(Path.Combine(_base, "support copy")).FullName;
        ShouldLeaveAlone(theirs, copyOfTheirs, ["/datadir", theirs]);
        Directory.GetFileSystemEntries(_data).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_every_mount_simulated_nothing_is_put_back_or_written(bool versionsRan) =>
        ShouldLeaveAlone(_data, versionsRan, ["/simulate-all"]);

    // Files of 0.1.15 with 5052 for the port, alone or with the sets of two versions beside them.
    private void ShouldLeaveAlone(string folder, bool withSets, string[] arguments)
    {
        if (withSets)
        {
            var made = Directory.CreateDirectory(Path.Combine(_base, "made")).FullName;
            foreach (var (version, port) in new[] { ("0.1.14", 5051), ("0.1.15", 5052) })
            {
                using var data = ServerData.Open(new DataLocation(made, _logs, null, null),
                    [new SimulatorDriverFactory()], f => Copies(f, version));
                data.Settings.UpdateServer(data.Settings.Server with { KestrelPort = port });
                data.Snapshots!.Take("shutdown");
            }
            Directory.Delete(folder);
            Directory.Move(made, folder);
        }
        else
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"),
                """{ "schemaVersion": 3, "appVersion": "0.1.15", "server": { "kestrelPort": 5052 }, "slots": [] }""");
            File.WriteAllText(Path.Combine(folder, "sites.json"),
                """{ "schemaVersion": 1, "appVersion": "0.1.15", "sites": [] }""");
        }
        var before = Everything(folder);

        using (var data = Open("0.1.14", arguments))
        {
            data.Settings.Server.KestrelPort.ShouldBe(5052);
            data.Snapshots.ShouldBeNull();
            data.Change.ShouldBe(VersionChangeResult.Nothing);
            // A note over the folder would now be on file.
            data.Note.Set("something");
            data.Note.Pending.ShouldBeNull();
        }

        Everything(folder).ShouldBe(before);
        if (withSets) return;
        Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order()
            .ShouldBe(["settings.json", "sites.json"]);
    }

    [Fact]
    public void A_first_start_with_no_files_is_still_a_first_start()
    {
        using var data = Open("0.1.14");
        data.Snapshots!.Take("startup");

        data.Change.ShouldBe(VersionChangeResult.Nothing);
        data.Settings.GetSlot(1).DisplayName.ShouldBe("My-Sim");
        data.Sites.GetAll().ShouldHaveSingleItem();
        Number(Set("0.1.14")).ShouldBe(1);
        Line(_data, "settings.json").ShouldBe("0.1.14");
        File.Exists(NoteFile).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_with_only_kept_sets_and_a_note_is_a_first_start()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        new VersionChangeNote(_data).Set("still to be said");
        foreach (var file in Directory.GetFiles(_data).Where(f => f != NoteFile)) File.Delete(file);

        using var data = Open("0.1.14");
        data.Snapshots!.Take("startup");

        data.Settings.GetSlot(1).DisplayName.ShouldBe("My-Sim");
        data.Note.Pending.ShouldBe("still to be said");
        // The set from before is kept.
        Number(Set("0.1.14")).ShouldBe(3);
        Port(Path.Combine(Set("0.1.14"), "Earlier", "2")).ShouldBe(5051);
    }

    // Whether it is a first start is asked of the files as they are to be loaded.
    [Fact]
    public void Settings_put_right_after_a_stopped_change_are_not_taken_for_a_first_start()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        // A set was being put in place, and the settings have been lost since.
        var work = Path.Combine(_data, ".gsmounts-put-0123");
        foreach (var name in new[] { "new", "old", "was" }) Directory.CreateDirectory(Path.Combine(work, name));
        File.WriteAllText(Path.Combine(work, "new", "settings.json"), "{}");
        File.WriteAllText(Path.Combine(work, "copied.txt"),
            $"settings.json|2|{File.GetLastWriteTimeUtc(Path.Combine(work, "new", "settings.json")).Ticks}");
        File.Move(LiveFile("settings.json"), Path.Combine(work, "was", "settings.json"));
        foreach (var file in Directory.GetFiles(_data, "s*")) File.Delete(file);

        using var data = Open("0.1.14");

        data.Settings.GetSlot(1).DisplayName.ShouldBe("theirs");
        data.Settings.Server.KestrelPort.ShouldBe(5051);
        data.Sites.GetAll().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://other.example", true)]
    [InlineData("https://ntfy.sh", false)]
    public void Going_back_to_another_ntfy_server_says_that_the_token_is_to_be_removed(string server, bool removed)
    {
        void Ntfy(ServerData data, string address) => data.Settings.UpdateServer(data.Settings.Server with
        {
            PhoneAlerts = data.Settings.Server.PhoneAlerts with
            {
                Ntfy = data.Settings.Server.PhoneAlerts.Ntfy with { Server = address }
            }
        });
        Ran("0.1.14", 5051, d => Ntfy(d, "https://ntfy.sh"));
        Ran("0.1.15", 5052, d => Ntfy(d, server));

        using var data = Open("0.1.14");

        data.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
        data.Settings.Server.PhoneAlerts.Ntfy.Server.ShouldBe("https://ntfy.sh");
        data.Change.NtfyServerChanged.ShouldBe(removed);
        data.Note.RemoveNtfyToken.ShouldBe(removed);
    }

    // The settings are damaged, and the loader takes the backup, which the newer version wrote.
    [Fact]
    public void A_set_kept_apart_at_a_start_is_told_with_the_other_warnings_of_the_start()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        Ran("0.1.15", 5052);
        File.Copy(LiveFile("settings.json"), LiveFile("settings.json.bak"), overwrite: true);
        File.WriteAllText(LiveFile("settings.json"), "{ torn");
        using var alerts = new AlertService(new RecordingMonitor(), _time);

        using var data = Open("0.1.14");
        data.RaiseLoadWarnings(alerts);
        alerts.All().ShouldBeEmpty(); // it is not known yet
        data.Snapshots!.Take("startup");

        var alert = alerts.All().ShouldHaveSingleItem();
        (alert.Key, alert.Severity, alert.Lasting).ShouldBe(
            (AlertCatalog.Load("settings", 1), AlertSeverity.Warning, false));
        var kept = Path.Combine("BackupSettings", "GSMounts-0.1.14", "Earlier", "2");
        alert.Message.ShouldBe("settings.json was missing or damaged at this start, so the settings GS.Mounts 0.1.14 "
                               + $"kept for itself were not restored. They are kept in {kept}, until you delete them.");
        Port(LiveFile(kept)).ShouldBe(5051);
    }

    // The settings are damaged, and the loader takes the backup, which is as this version's own set.
    [Fact]
    public void With_no_set_kept_apart_after_all_a_start_warns_of_none()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        File.Copy(LiveFile("settings.json"), LiveFile("settings.json.bak"), overwrite: true);
        File.WriteAllText(LiveFile("settings.json"), "{ torn");
        using var alerts = new AlertService(new RecordingMonitor(), _time);

        using var data = Open("0.1.14");
        data.RaiseLoadWarnings(alerts);
        data.Snapshots!.Take("startup");

        alerts.All().ShouldBeEmpty();
        Port(Set("0.1.14")).ShouldBe(5051);
        Directory.GetDirectories(Path.Combine(Set("0.1.14"), "Earlier"))
            .ShouldAllBe(s => Json(s, "manifest.json")["trigger"]!.GetValue<string>() != "not-put-back");
    }

    [Fact]
    public void A_development_build_and_its_release_keep_separate_folders()
    {
        Ran("0.1.14", 5051);
        Ran("0.1.14-dev", 5052);

        (Port(Set("0.1.14")), Port(Set("0.1.14-dev"))).ShouldBe((5051, 5052));
        using (var release = Open("0.1.14"))
        {
            release.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
            release.Settings.Server.KestrelPort.ShouldBe(5051);
        }
        using var development = Open("0.1.14-dev");
        development.Change.Kind.ShouldBe(VersionChangeKind.PutBack);
        development.Settings.Server.KestrelPort.ShouldBe(5052);
    }

    [Fact]
    public void A_second_start_of_the_same_version_changes_nothing()
    {
        Name("theirs");
        Ran("0.1.14", 5051);
        var number = Number(Set("0.1.14"));
        var before = Everything(_data);

        using (var data = Open("0.1.14"))
        {
            data.Change.ShouldBe(VersionChangeResult.Nothing);
            data.Snapshots!.Take("startup");
        }

        Number(Set("0.1.14")).ShouldBe(number);
        Everything(_data).ShouldBe(before);
    }

    [Fact]
    public void The_server_keeps_a_set_for_the_version_it_is()
    {
        using var copies = Server.Copies(_data, _logs, (_, _) => { });

        var parts = typeof(Server).Assembly.GetName().Version!.ToString(3);
#if DEBUG
        copies.Version.ShouldBe(Version(parts + "-dev"));
#else
        copies.Version.ShouldBe(Version(parts));
#endif
        copies.Versions!.Root.ShouldBe(Path.Combine(_data, "BackupSettings"));
    }
}
