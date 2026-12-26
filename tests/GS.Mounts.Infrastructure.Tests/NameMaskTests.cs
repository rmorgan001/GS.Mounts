// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The names of the user and the computer in what may leave the computer.</summary>
public sealed class NameMaskTests
{
    [Theory]
    [InlineData(@"ASTROEQ6\rob", @"A******6\r*b")]
    [InlineData("rob", "r*b")]
    [InlineData(@"NT AUTHORITY\SYSTEM", @"N**********Y\S****M")]
    [InlineData("", "")]
    public void An_account_is_masked_part_by_part(string name, string masked) =>
        NameMask.Account(name).ShouldBe(masked);

    [Theory]
    [InlineData(@"C:\Users\Robert\Documents", @"C:\Users\R****t\Documents")]
    [InlineData(@"written to C:\Users\rober\Documents\GS|next", @"written to C:\Users\r***r\Documents\GS|next")]
    [InlineData(@"C:\Users\rober|next", @"C:\Users\r***r|next")]
    // As a path stands in a file of JSON, and with the other stroke.
    [InlineData(@"""C:\\Users\\rober\\Documents""", @"""C:\\Users\\r***r\\Documents""")]
    [InlineData("C:/Users/rober/Documents", "C:/Users/r***r/Documents")]
    // Masked already.
    [InlineData(@"C:\Users\r***r\Documents", @"C:\Users\r***r\Documents")]
    [InlineData("All Users are welcome", "All Users are welcome")]
    public void The_user_s_name_is_masked_wherever_a_path_under_the_users_folder_stands(string text, string masked) =>
        NameMask.Path(text).ShouldBe(masked);

    // The owner's first support package, 2026-12-25: the account of the computer in it had the names masked, and
    // the server's log beside it had them in full.
    [Fact]
    public void A_support_package_masks_the_user_s_name_in_the_logs_it_holds()
    {
        using var data = new TempDirectory();
        using var root = new TempDirectory();
        using var logs = new TempDirectory();
        File.WriteAllText(data.File("settings.json"), """{ "schemaVersion": 3, "server": {}, "slots": [] }""");
        File.WriteAllLines(logs.File("GSSessionLog0-2026-12-25-17.txt"),
        [
            @"2026-12-25 17:54:33.560|00058|0|Server|Server|Information|2|Log|User: ASTROEQ6\rob",
            @"2026-12-25 17:54:33.614|00062|0|Server|Server|Information|7|Run|Snapshot (startup) written to "
            + @"C:\Users\rober\Documents\GS.Mounts\BackupSettings\2026-12-25_175433_startup",
            "2026-12-25 17:55:24.540|00072|1|Telescope|Mount|Information|1|set_Tracking|True"
        ]);
        using var service = new SnapshotService(
            data.Path, root.Path, new SnapshotEnvironment("1", "w", "n", () => null), (_, _) => { });

        using var read = System.IO.Compression.ZipFile.OpenRead(service.Package(logs.Path));
        using var reader = new StreamReader(read.GetEntry("Logs/GSSessionLog0-2026-12-25-17.txt")!.Open());
        var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();

        lines.Count.ShouldBe(3);
        lines[0].ShouldEndWith(@"|Log|User: A******6\r*b");
        lines[1].ShouldEndWith(@" to C:\Users\r***r\Documents\GS.Mounts\BackupSettings\2026-12-25_175433_startup");
        lines[2].ShouldEndWith("|set_Tracking|True");
    }
}
