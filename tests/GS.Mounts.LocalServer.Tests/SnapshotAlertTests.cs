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
using GS.Mounts.Abstractions.Monitoring;
using System.Security.AccessControl;
using System.Security.Principal;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The alert for a copy of the settings that could not be written, with the real snapshot service.</summary>
public sealed class SnapshotAlertTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "gsm-copies-" + Guid.NewGuid().ToString("N"));
    private readonly string _data;
    private readonly string _documents;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 21, 0, 0, TimeSpan.Zero));
    private readonly RecordingMonitor _monitor = new();
    private readonly AlertService _alerts;
    private readonly SnapshotService _copies;

    public SnapshotAlertTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_base, "data")).FullName;
        _documents = Directory.CreateDirectory(Path.Combine(_base, "documents")).FullName;
        File.WriteAllText(Path.Combine(_data, "settings.json"), """{ "schemaVersion": 3, "slots": [] }""");
        _alerts = new AlertService(_monitor, _time);
        var environment = new SnapshotEnvironment("0.1.14", "w", "n", () => null);
        SnapshotAlert? alert = null;
        void Tell(bool failed, string message) => alert!.Tell(failed, message);
        _copies = new SnapshotService(_data, _documents, environment, Tell, _time,
            versions: new VersionFolders(_data, environment, SettingsService.CurrentVersion,
                SiteManager.CurrentVersion, Tell, _time),
            version: new BuildVersion(0, 1, 14));
        alert = new SnapshotAlert(_copies, _alerts, (type, message) =>
            _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, type, 0, message));
    }

    public void Dispose()
    {
        _copies.Dispose();
        _alerts.Dispose();
        FolderCleanUp.Delete(_base);
    }

    private Alert[] Raised => [.. _alerts.All().Where(a => a.Key == AlertCatalog.SupportSnapshot)];

    // In the way of the folder of the sets.
    private string InTheWay => Path.Combine(_data, "BackupSettings");

    [Fact]
    public void The_alert_stands_until_what_failed_succeeds_though_there_was_nothing_to_write_to_the_newest_copy()
    {
        File.WriteAllText(InTheWay, "");

        _copies.Take("startup").ShouldNotBeNull();
        Raised.ShouldHaveSingleItem().Resolved.ShouldBeFalse();
        _copies.Take("save").ShouldNotBeNull();
        // The same one still: it was not over in between.
        var still = Raised.ShouldHaveSingleItem();
        (still.Resolved, still.Count).ShouldBe((false, 2));

        File.Delete(InTheWay);
        _copies.Saved();
        _time.Advance(TimeSpan.FromSeconds(5));

        Raised.ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void The_alert_stands_while_curves_cannot_be_reached()
    {
        var curves = Directory.CreateDirectory(Path.Combine(_data, "Pec", "Mount1Logs"));
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var access = curves.GetAccessControl();
        access.AddAccessRule(refused);
        curves.SetAccessControl(access);
        try
        {
            _copies.Take("startup").ShouldNotBeNull();
            Raised.ShouldHaveSingleItem().Message.ShouldContain(curves.FullName);
            _copies.Take("save").ShouldNotBeNull();
            Raised.ShouldHaveSingleItem().Resolved.ShouldBeFalse();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            curves.SetAccessControl(access);
        }

        _copies.Take("save").ShouldNotBeNull();
        Raised.ShouldHaveSingleItem().Resolved.ShouldBeTrue();
    }

    [Fact]
    public void What_is_not_a_copy_that_could_not_be_written_is_logged_as_a_warning_and_raises_nothing()
    {
        var dated = Directory.CreateDirectory(
            Path.Combine(_documents, "BackupSettings", "2026-01-01_000000_save")).FullName;
        var file = Path.Combine(dated, "settings.json");
        File.WriteAllText(file, "{}");

        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            _copies.Take("startup").ShouldNotBeNull();

        Raised.ShouldBeEmpty();
        _monitor.Entries.Where(e => e.Type == MonitorType.Warning).ShouldHaveSingleItem()
            .Message.ShouldContain("2026-01-01_000000_save");
    }
}
