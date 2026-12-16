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
using System.IO.Compression;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The account of the computer written at each start.</summary>
public sealed class EnvironmentFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-env-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void It_holds_GSServer_s_sections_with_names_masked()
    {
        var path = EnvironmentFile.Write(_folder, [$@"/datadir", $@"C:\Users\{Environment.UserName}\copy"]);

        Path.GetFileName(path).ShouldMatch(@"^GSSEnvironment\d{4}-\d{2}-\d{2}_\d{6}\.log$");
        // In the server's folder of the logs.
        Path.GetDirectoryName(path).ShouldBe(Path.Combine(_folder, "ServerLogs"));
        var text = File.ReadAllText(path);
        foreach (var section in new[]
                 {
                     "Application", "Operating System", "Runtime", "Process", "Culture & Locale", "WPF Environment", "Extended Information (WMI)", "Paths", "Drives"
                 })
            text.ShouldContain($"--- {section} ---");
        text.ShouldStartWith("=== GS MOUNTS ENVIRONMENT LOG ===");
        text.ShouldContain("=== END LOG ===");
        text.ShouldContain($"User Name: {EnvironmentFile.Mask(Environment.UserName)}");
        text.ShouldContain($"Machine Name: {EnvironmentFile.Mask(Environment.MachineName)}");
        if (Environment.UserName.Length >= 3)
            text.ShouldNotContain($@"\Users\{Environment.UserName}\", Case.Insensitive);
        text.ShouldContain("CPU:");
    }

    [Theory]
    [InlineData("Robert", "R****t")]
    [InlineData("Al", "Al")]
    [InlineData("", "")]
    public void A_name_keeps_its_first_and_last_letters(string name, string masked) =>
        EnvironmentFile.Mask(name).ShouldBe(masked);

    [Theory]
    [InlineData(@"C:\Users\Robert\Documents", @"C:\Users\R****t\Documents")]
    [InlineData(@"C:\users\Robert", @"C:\users\R****t")]
    [InlineData(@"C:\Users\Robert\a;D:\Users\Another\b", @"C:\Users\R****t\a;D:\Users\A*****r\b")]
    [InlineData(@"C:\Program Files", @"C:\Program Files")]
    public void Every_user_s_name_in_a_path_is_masked(string path, string masked) =>
        EnvironmentFile.MaskPath(path).ShouldBe(masked);

    [Fact]
    public void The_last_three_are_kept_and_logs_are_left()
    {
        var server = Directory.CreateDirectory(Path.Combine(_folder, "ServerLogs")).FullName;
        var earlier = Directory.CreateDirectory(Path.Combine(_folder, "Server")).FullName;
        // Earlier versions wrote them in the log folder itself; those count too, and go first.
        foreach (var day in new[] { "01", "02" })
            File.WriteAllText(Path.Combine(_folder, $"GSSEnvironment2026-01-{day}_000000.log"), day);
        // So do those in the server's folder under its earlier name.
        File.WriteAllText(Path.Combine(earlier, "GSSEnvironment2026-01-03_000000.log"), "03");
        File.WriteAllText(Path.Combine(server, "GSSEnvironment2026-01-04_000000.log"), "04");
        File.WriteAllText(Path.Combine(_folder, "GSSessionLog2026-01-01-00.txt"), "log");

        var path = EnvironmentFile.Write(_folder, []);

        Directory.GetFiles(_folder, "GSSEnvironment*").ShouldBeEmpty();
        Directory.GetFiles(server, "GSSEnvironment*").Select(Path.GetFileName).Order().ShouldBe(
        [
            "GSSEnvironment2026-01-04_000000.log", Path.GetFileName(path)
        ]);
        Directory.GetFiles(earlier).ShouldHaveSingleItem().ShouldEndWith("2026-01-03_000000.log");
        File.Exists(Path.Combine(_folder, "GSSessionLog2026-01-01-00.txt")).ShouldBeTrue();
    }

    [Fact]
    public void A_support_package_holds_the_newest()
    {
        var data = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), "{ \"schemaVersion\": 2 }");
        var logs = Path.Combine(_folder, "logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "GSSEnvironment2020-01-01_000000.log"), "old");
        var newest = Path.GetFileName(EnvironmentFile.Write(logs, []));
        using var snapshots = new SnapshotService(
            data, Path.Combine(_folder, "root"), new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

        using var zip = ZipFile.OpenRead(snapshots.Package(logs));

        zip.Entries.Where(e => e.FullName.StartsWith("Environment/")).Select(e => e.FullName)
            .ShouldBe([$"Environment/{newest}"]);
    }
}
