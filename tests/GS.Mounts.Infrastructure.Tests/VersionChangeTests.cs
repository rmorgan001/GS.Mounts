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
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json.Nodes;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using static GS.Mounts.Infrastructure.Tests.Fakes.SetFiles;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What is done at a change of version (docs/specs/settings-backups.md).</summary>
public sealed class VersionChangeTests : IDisposable
{
    private const string Model = @"PointingModels\Mount1\m.json";
    private const string CheckMounts = "Check where each mount stands before moving it.";

    private const string Mixture =
        "A change of version could not be finished because a file was in use, and the settings, curves and models in "
        + "use may be a mixture of two versions. Close anything that has the GS.Mounts data folder open and restart "
        + "GS.Mounts. " + CheckMounts;

    private readonly TempDirectory _data = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));

    public void Dispose() => _data.Dispose();

    // Made anew for each start, as the server makes it. The formats are those the running version writes.
    private VersionFolders Folders(
        int settingsSchema = 3, int sitesSchema = 1, Action? pause = null, Action<bool, string>? log = null) => new(
        _data.Path, new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), settingsSchema,
        sitesSchema, log ?? ((_, _) => { }), _time)
    {
        Pause = pause ?? (() => Thread.Sleep(100))
    };

    // A version starts. It writes settings in format 3 and sites in format 1.
    private VersionChangeResult Start(string now, Action? pause = null, VersionChangeNote? note = null) =>
        VersionChange.Apply(Folders(pause: pause), _data.Path, V(now), _time, note);

    // Read from the disk, as the next start reads it.
    private VersionChangeNote Note() => new(_data.Path);

    private static string HashOf(string folder) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "settings.json"))));

    // Where its own are once the running version's first write has set them aside; and where they still are if that
    // write fails too.
    private static string OwnNotPut(string now, string was, int number = 1) =>
        $"GS.Mounts {now} could not restore the settings it kept for itself, so the settings of {was} are in use. "
        + $@"Its own are in BackupSettings\GSMounts-{now}\Earlier\{number}, or, if that is not there, in "
        + $@"BackupSettings\GSMounts-{now} itself. That set is kept until you delete it. The log says why. "
        + CheckMounts;

    // Said when the settings of the running version's own set are those in use already.
    private static string OwnIsTheSame(string now, string was) =>
        $"GS.Mounts {now} could not restore the settings it kept for itself, so the settings of {was} are in use. "
        + "Those it kept are the same as the settings in use, the PEC curves and pointing models too, so nothing is "
        + $"missing. The log says why. {CheckMounts}";

    // The warning at a start of a set that is kept, when no lasting notice says it.
    private static string KeptApart(string why, string version = "0.1.14", int number = 1) =>
        $"{why}, so the settings GS.Mounts {version} kept for itself were not restored. They are kept in "
        + $@"BackupSettings\GSMounts-{version}\Earlier\{number}, or, if that is not there, in "
        + $@"BackupSettings\GSMounts-{version} itself, until you delete them.";

    // The same, of a set that only the first write could tell to be one that is kept.
    private static string KeptAfterAll(string why, int number = 1) =>
        $"{why}, so the settings GS.Mounts 0.1.14 kept for itself were not restored. They are kept in "
        + $@"BackupSettings\GSMounts-0.1.14\Earlier\{number}, until you delete them.";

    // What a server that has started so tells the user of sets that are kept, but for what the result has.
    private static List<string> ToldOfKept(VersionFolders folders, VersionChangeResult result)
    {
        var told = new List<string>();
        folders.TellOfKept((version, keptIn) => told.Add(VersionChange.Kept(result.WhyOwnNotPut, version, keptIn)));
        return told;
    }

    private const string NoLine = "The settings in use do not say which version of GS.Mounts wrote them";
    private const string MissingOrDamaged = "settings.json was missing or damaged at this start";
    private const string NotTold = "It could not be told which version of GS.Mounts wrote the settings in use";

    // A version saves settings, with a curve and a model of its own. The port marks them all.
    private void Save(string? version, int port, int schema = 3, int sites = 1, string server = "")
    {
        var line = version is null ? "" : $"\"appVersion\": \"{version}\", ";
        File.WriteAllText(_data.File("settings.json"), $$"""
            { {{line}}"schemaVersion": {{schema}}, "server": { "kestrelPort": {{port}}{{server}} }, "slots": [] }
            """);
        File.WriteAllText(_data.File("sites.json"),
            $$"""{ {{line}}"schemaVersion": {{sites}}, "sites": [ { "id": {{port}} } ] }""");
        Put(_data.Path, Curve, $"curve of {port}");
        Put(_data.Path, Model, $"model of {port}");
    }

    // The same, and its set is written.
    private void Ran(string version, int port, int schema = 3, int sites = 1, string server = "")
    {
        Save(version, port, schema, sites, server);
        Folders(schema, sites).Write(V(version), "save").ShouldBeTrue();
    }

    private string Set(string version) => Path.Combine(_data.Path, "BackupSettings", "GSMounts-" + version);

    private string[] SetNames() => Directory.Exists(_data.File("BackupSettings"))
        ? [.. Directory.GetDirectories(_data.File("BackupSettings")).Select(d => Path.GetFileName(d)!)
            .Order(StringComparer.Ordinal)]
        : [];

    // All four parts are of one save.
    private static void ShouldBeOf(int port, string folder)
    {
        PortOf(folder).ShouldBe(port);
        Json(folder, "sites.json")["sites"]![0]!["id"]!.GetValue<int>().ShouldBe(port);
        Text(folder, Curve).ShouldBe($"curve of {port}");
        Text(folder, Model).ShouldBe($"model of {port}");
    }

    // The live files are those of the save with that port, which no set there was to put in place has, to the letter.
    private void ShouldBeUntouched(string[] before, int port)
    {
        // What is to be said of the change is no live file.
        AllText(_data.Path).Where(l => !l.StartsWith("version-change.json", StringComparison.Ordinal))
            .ShouldBe(before);
        ShouldBeOf(port, _data.Path);
    }

    private static void ShouldWarnOnce(VersionChangeResult result, params string[] said)
    {
        var warning = result.Warnings.ShouldNotBeNull().ShouldHaveSingleItem();
        foreach (var words in said) warning.ShouldContain(words);
    }

    // Open for reading by others too, but not to be moved: the live files can be copied and not replaced.
    private FileStream HoldLiveCurve() =>
        new(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.Read);

    // --- The same version, and no version ---

    [Fact]
    public void The_same_version_does_nothing()
    {
        Ran("0.1.13", 5049);
        Ran("0.1.14", 5050);
        Save("0.1.14", 5051); // saved and not yet copied
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(VersionChangeResult.Nothing);

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5050, Set("0.1.14"));
        Directory.Exists(Path.Combine(Set("0.1.14"), "Earlier")).ShouldBeFalse();
    }

    [Fact]
    public void A_live_file_with_no_version_line_is_kept_and_not_filed()
    {
        Save(null, 5049);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive));

        ShouldBeUntouched(before, 5049);
        SetNames().ShouldBeEmpty();
    }

    [Fact]
    public void A_live_file_with_no_version_line_is_kept_even_when_this_version_has_a_folder()
    {
        Ran("0.1.13", 5048);
        Ran("0.1.14", 5050);
        Save(null, 5049);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(
            new VersionChangeResult(VersionChangeKind.KeptLive, KeptApart: KeptApart(NoLine)));

        ShouldBeUntouched(before, 5049);
        SetNames().ShouldBe(["GSMounts-0.1.13", "GSMounts-0.1.14"]);
        ShouldBeOf(5050, Set("0.1.14"));
        ShouldBeOf(5048, Set("0.1.13"));
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(3, 2)]
    public void A_newer_format_with_no_version_line_is_left_to_be_read_and_not_written(int schema, int sites)
    {
        Ran("0.1.14", 5050);
        Save(null, 5051, schema, sites);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(
            new VersionChangeResult(VersionChangeKind.ReadOnly, KeptApart: KeptApart(NoLine)));

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5050, Set("0.1.14"));
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
    }

    [Fact]
    public void Damaged_sites_do_not_hide_that_the_settings_are_in_a_newer_format_nor_count_as_newer()
    {
        Save(null, 5051, schema: 4);
        File.WriteAllText(_data.File("sites.json"), "{ torn");
        Start("0.1.14").ShouldBe(new VersionChangeResult(VersionChangeKind.ReadOnly));

        Save(null, 5051);
        File.WriteAllText(_data.File("sites.json"), "{ torn");
        Start("0.1.14").ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive));
        Text(_data.Path, "sites.json").ShouldBe("{ torn");
    }

    [Theory]
    [InlineData("\"v0.1.15\"")]
    [InlineData("\"0.1.15.0\"")]
    [InlineData("\"\"")]
    [InlineData("15")]
    [InlineData("null")]
    [InlineData("""{ "is": "0.1.15" }""")]
    public void A_version_line_that_is_not_a_version_counts_as_none(string line)
    {
        Ran("0.1.14", 5050);
        Save("LINE", 5051);
        Put(_data.Path, "settings.json", Text(_data.Path, "settings.json").Replace("\"LINE\"", line));
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(
            new VersionChangeResult(VersionChangeKind.KeptLive, KeptApart: KeptApart(NoLine)));

        ShouldBeUntouched(before, 5051);
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
        ShouldBeOf(5050, Set("0.1.14"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{ "appVersion": "0.1.15", """)]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "schemaVersion": 3, "appVersion": "0.1.15", "server": { "a": 1, "a": 2 } }""")]
    public void A_live_settings_file_that_is_missing_or_damaged_is_left_to_the_loader(string? content)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        File.Copy(_data.File("settings.json"), _data.File("settings.json.bak"));
        if (content is null) File.Delete(_data.File("settings.json"));
        else File.WriteAllText(_data.File("settings.json"), content);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(new VersionChangeResult(
            VersionChangeKind.Nothing, WhyOwnNotPut: MissingOrDamaged));

        AllText(_data.Path).ShouldBe(before);
        Text(_data.Path, Curve).ShouldBe("curve of 5051");
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
        ShouldBeOf(5050, Set("0.1.14"));
    }

    // The loader then takes the backup, which another version wrote. The settings in it are those of this version's own
    // set, so that only the curves can tell the two apart.
    [Theory]
    [InlineData(null, true)]
    [InlineData("{ torn", true)]
    [InlineData(null, false)]
    [InlineData("{ torn", false)]
    public void With_the_live_settings_missing_or_damaged_the_own_set_is_kept_if_it_differs(
        string? content, bool differs)
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        Save("0.1.15", 5050);
        if (differs) Put(_data.Path, Curve, Another);
        File.Move(_data.File("settings.json"), _data.File("settings.json.bak"));
        if (content is not null) File.WriteAllText(_data.File("settings.json"), content);
        var folders = Folders(pause: () => { });

        var result = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
        var told = ToldOfKept(folders, result);
        told.ShouldBeEmpty(); // it is not known yet
        File.Copy(_data.File("settings.json.bak"), _data.File("settings.json"), overwrite: true);
        StampedWith("0.1.14");
        for (var write = 1; write <= 2; write++) folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        result.KeptApart.ShouldBeNull();
        told.ShouldBe(differs ? [KeptAfterAll(MissingOrDamaged)] : []);
        EarlierSets("0.1.14").ShouldBe(differs ? ["1"] : []);
        if (differs) BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
    }

    [Fact]
    public void With_the_live_settings_missing_and_no_set_of_its_own_nothing_is_kept_and_nothing_said()
    {
        var folders = Folders();
        VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).ShouldBe(VersionChangeResult.Nothing);
        Save("0.1.14", 5050);

        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        EarlierSets("0.1.14").ShouldBeEmpty();
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
    }

    // --- Another version ---

    [Fact]
    public void A_version_new_to_the_computer_files_what_is_there_and_carries_on_with_it()
    {
        Ran("0.1.14", 5049);
        Save("0.1.14", 5050); // saved and not yet copied
        var before = AllText(_data.Path);

        Start("0.1.15").ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive));

        ShouldBeUntouched(before, 5050);
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
        ShouldBeOf(5050, Set("0.1.14"));
        NumberOf(Set("0.1.14")).ShouldBe(2);
        Json(Set("0.1.14"), "manifest.json")["trigger"]!.GetValue<string>().ShouldBe("version-change");
    }

    [Fact]
    public void A_version_that_has_run_before_gets_its_own_set_back_whichever_way_it_came()
    {
        Ran("0.1.14", 5050);
        _time.Advance(TimeSpan.FromDays(1));
        Save("0.1.15", 5051);

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        ShouldBeOf(5050, _data.Path);
        ShouldBeOf(5051, Set("0.1.15")); // filed first
        result.Message.ShouldBe("The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were restored "
            + "and are now in use. "
            + "The settings 0.1.15 had are in BackupSettings\\GSMounts-0.1.15. "
            + "Check where each mount stands before moving it.");
        result.NtfyServerChanged.ShouldBeFalse();
        result.Warnings.ShouldBeNull();
    }

    [Fact]
    public void The_time_a_set_was_saved_is_given_as_the_clock_s_own_zone_has_it()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", new TimeSpan(14, 0, 0), "test", "test"));
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);

        Start("0.1.14").Message.ShouldNotBeNull().ShouldContain("last saved 29 November 2026 00:00, were");
    }

    [Fact]
    public void Going_up_again_gives_the_higher_version_its_own_set()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);
        ShouldBeOf(5050, _data.Path);

        var result = Start("0.1.15");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.Message.ShouldNotBeNull().ShouldStartWith("The settings of GS.Mounts 0.1.15,");
        ShouldBeOf(5051, _data.Path);
        ShouldBeOf(5050, Set("0.1.14"));
    }

    [Fact]
    public void A_development_build_and_its_release_each_have_their_own()
    {
        Ran("0.1.14", 5050);
        Start("0.1.14-dev").Kind.ShouldBe(VersionChangeKind.KeptLive);
        Ran("0.1.14-dev", 5051);

        Start("0.1.14").Message.ShouldNotBeNull()
            .ShouldContain(@"0.1.14-dev had are in BackupSettings\GSMounts-0.1.14-dev.");
        ShouldBeOf(5050, _data.Path);

        Start("0.1.14-dev").Kind.ShouldBe(VersionChangeKind.PutBack);
        ShouldBeOf(5051, _data.Path);
    }

    [Fact]
    public void The_curves_and_models_go_and_come_with_the_settings()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        Put(_data.Path, @"Pec\Mount1Logs\new.json", "captured by 0.1.15");

        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);
        AllFiles(_data.File("Pec")).ShouldBe([@"Mount1Logs\a.json"]);
        ShouldBeOf(5050, _data.Path);

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.PutBack);
        Text(_data.Path, @"Pec\Mount1Logs\new.json").ShouldBe("captured by 0.1.15");
        ShouldBeOf(5051, _data.Path);
    }

    // 0.1.14 ran, and nobody captured a curve or built a model with it.
    private void RanWithNoCurvesOrModels(string version, int port)
    {
        Save(version, port);
        foreach (var tree in new[] { "Pec", "PointingModels" }) Directory.Delete(_data.File(tree), true);
        Folders().Write(V(version), "save").ShouldBeTrue();
    }

    private void ShouldHaveNoCurvesOrModels(string folder)
    {
        foreach (var tree in new[] { "Pec", "PointingModels" })
            Directory.Exists(Path.Combine(folder, tree)).ShouldBeFalse(tree);
    }

    [Fact]
    public void Curves_and_models_of_one_version_are_not_in_use_under_another_that_had_none_and_come_back()
    {
        RanWithNoCurvesOrModels("0.1.14", 5050);
        Save("0.1.15", 5051);

        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);

        PortOf(_data.Path).ShouldBe(5050);
        ShouldHaveNoCurvesOrModels(_data.Path);
        ShouldBeOf(5051, Set("0.1.15")); // filed first
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        ShouldHaveNoCurvesOrModels(Set("0.1.14"));

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.PutBack);
        ShouldBeOf(5051, _data.Path);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void If_what_is_there_cannot_be_filed_nothing_is_replaced(int schema)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051, schema);
        File.WriteAllText(Set("0.1.15"), "a file where the folder is to be");
        var before = AllText(_data.Path);

        var result = Start("0.1.14", pause: () => { }, note: Note());

        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
        Note().Pending.ShouldBe(result.Message);
        ShouldWarnOnce(result, "settings of 0.1.15 could not be kept", "left as they were");
        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5050, Set("0.1.14"));
    }

    // The settings are the same in both, so that nothing but the curves would tell the two sets apart.
    [Theory]
    [InlineData(5050)]
    [InlineData(5051)]
    public void An_own_set_that_was_not_put_back_is_where_the_message_says_once_the_first_copy_is_made(int port)
    {
        Ran("0.1.14", 5049);
        Ran("0.1.14", 5050);
        Save("0.1.15", port);
        // Of another length, by which with the time a copy is told from the file.
        Put(_data.Path, Curve, Another);
        var folders = Folders(pause: () => { });

        using (HoldLiveCurve())
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Message
                .ShouldBe(OwnNotPut("0.1.14", "0.1.15", number: 2));
        ShouldBeOf(5050, Set("0.1.14"));
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldBeOf(5050, Path.Combine(Set("0.1.14"), "Earlier", "2"));
        NumberOf(Set("0.1.14")).ShouldBe(3);
        Text(Set("0.1.14"), Curve).ShouldBe(Another);
        // Set aside once: the next is brought up to date as any other.
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        NumberOf(Set("0.1.14")).ShouldBe(3);
    }

    // --- This version's own set, when it was not put in place ---

    // A run stopped while it exchanged that set. Nothing looks into the folder at a start with live files of no known
    // version, so it is still so when the set is to be set apart.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // and it cannot be put right at the start either
    public void An_own_set_left_half_exchanged_is_not_written_over(bool held)
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        var leaving = Directory.CreateDirectory(Path.Combine(Set("0.1.14"), ".leaving")).FullName;
        foreach (var part in new[] { "settings.json", "sites.json", "manifest.json", "Pec", "PointingModels" })
            Directory.Move(Path.Combine(Set("0.1.14"), part), Path.Combine(leaving, part));
        Save(null, 5050);
        Put(_data.Path, Curve, Another);
        var folders = Folders(pause: () => { });

        var settings = Path.Combine(leaving, "settings.json");
        using (held ? new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.None) : null)
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
        Text(Set("0.1.14"), Curve).ShouldBe(Another);
    }

    // The settings file is read-only and never gets its line, so that every start finds files of no known version.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Live_files_that_never_get_a_version_line_have_the_own_set_kept_only_if_they_differ(bool differ)
    {
        Ran("0.1.14", 5050);
        Save(null, 5050);
        if (differ) Put(_data.Path, Curve, Another);

        for (var start = 1; start <= 3; start++)
        {
            var folders = Folders();
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);
            folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
        }

        EarlierSets("0.1.14").ShouldBe(differ ? ["1"] : []);
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
        Text(Set("0.1.14"), Curve).ShouldBe(differ ? Another : "curve of 5050");
    }

    // The settings never get a version line, and what cannot be reached never comes back: at each start it cannot be
    // told that the set is the same as the live files.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // and the settings are held all through each start
    public void A_set_that_holds_nothing_new_is_not_kept_again_at_each_start(bool held)
    {
        string Said(int number) => held ? KeptAfterAll(NotTold, number) : KeptApart(NoLine, number: number);
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        Save(null, 5050);
        Put(_data.Path, Curve, Another);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = new Junction(_data.File(@"Pec\Mount2Logs"), gone);
        Directory.Delete(gone);

        string? Started()
        {
            var folders = Folders(pause: () => { });
            VersionChangeResult result;
            using (held
                       ? new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None)
                       : null)
                result = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
            folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
            // Written before there was anyone to tell.
            return ToldOfKept(folders, result).Append(result.KeptApart).SingleOrDefault(s => s is not null);
        }

        // The other curve was in no set that is kept, at the second.
        Started().ShouldBe(Said(1));
        Started().ShouldBe(Said(2));
        for (var start = 3; start <= 5; start++) Started().ShouldBeNull();

        EarlierSets("0.1.14").ShouldBe(["1", "2"]);
        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
        Text(Path.Combine(Set("0.1.14"), "Earlier", "2"), Curve).ShouldBe(Another);
        // What is new is kept again.
        Put(Set("0.1.14"), Curve, "captured since", minute: 7);
        Started().ShouldNotBeNull();
        Text(Path.Combine(Set("0.1.14"), "Earlier", EarlierSets("0.1.14")[^1]), Curve).ShouldBe("captured since");
    }

    // Two lasting faults: the live files never get a version line, and a folder of curves is out of reach. The mount is
    // parked in one run and not in the next, and the settings go to and fro between two states.
    [Fact]
    public void A_set_that_differs_from_a_kept_one_only_in_the_server_s_notes_is_not_kept_again()
    {
        void SaveWith(int port, bool parked)
        {
            Save(null, port);
            Put(_data.Path, Curve, "the one curve");
            Put(_data.Path, Model, "the one model");
            Put(_data.Path, "settings.json", Text(_data.Path, "settings.json").Replace("\"slots\": []",
                $"\"slots\": [ {{ \"slot\": 1, \"park\": {{ \"atPark\": {(parked ? "true" : "false")} }} }} ]"));
        }
        void Run(int port, bool parked)
        {
            var folders = Folders(pause: () => { });
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
            folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
            SaveWith(port, parked);
            folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        }
        SaveWith(5050, false);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = new Junction(_data.File(@"Pec\Mount2Logs"), gone);
        Directory.Delete(gone);

        for (var run = 0; run < 8; run++) Run(run % 4 < 2 ? 5050 : 5060, run % 2 == 0);

        int[] Kept() => [.. EarlierSets("0.1.14").Select(n => Path.Combine(Set("0.1.14"), "Earlier", n))
            .Where(s => Json(s, "manifest.json")["trigger"]!.GetValue<string>() == "not-put-back").Select(PortOf)];
        Kept().ShouldBe([5050, 5060]);

        // A setting, a site, a curve or a model that is in none of them is kept.
        Put(Set("0.1.14"), Model, "another model", minute: 3);
        Run(5050, false);
        Kept().Length.ShouldBe(3);
        Put(Set("0.1.14"), Curve, "another curve", minute: 3);
        Run(5050, false);
        Kept().Length.ShouldBe(4);
        Put(Set("0.1.14"), "sites.json", Text(Set("0.1.14"), "sites.json").Replace("5050", "7"));
        Run(5050, false);
        Kept().Length.ShouldBe(5);
        PortOf(Set("0.1.14")).ShouldBe(5050);
        Put(Set("0.1.14"), "settings.json", Text(Set("0.1.14"), "settings.json").Replace("5050", "5055"));
        Run(5050, false);
        Kept().ShouldBe([5050, 5060, 5060, 5050, 5050, 5055]);
    }

    // Nothing here is changed by an ordinary write either, but it cannot be told that nothing differs.
    [Theory]
    [InlineData("gone")]
    [InlineData("out of reach")]
    [InlineData("parked")]
    public void An_own_set_that_cannot_be_told_to_be_the_same_as_the_live_files_is_kept(string how)
    {
        const string slot = "\"slots\": [ { \"park\": { \"atPark\": false } } ]";
        Ran("0.1.14", 5050);
        Save(null, 5050);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = how == "out of reach" ? new Junction(_data.File(@"Pec\Mount2Logs"), gone) : null;
        Directory.Delete(gone);
        if (how == "gone") Directory.Delete(_data.File("PointingModels"), true);
        if (how == "parked")
        {
            var set = Path.Combine(Set("0.1.14"), "settings.json");
            File.WriteAllText(set, File.ReadAllText(set).Replace("\"slots\": []", slot));
            Put(_data.Path, "settings.json", Text(_data.Path, "settings.json")
                .Replace("\"slots\": []", slot.Replace("false", "true")));
        }
        var folders = Folders(pause: () => { });

        VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        EarlierSets("0.1.14").ShouldBe(["1"]);
    }

    // The number of the set could not be read when the mark was made, and now the mark cannot be deleted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // nor written to, by which the next run would know
    public void A_mark_that_cannot_be_deleted_sets_no_other_set_aside(bool held)
    {
        Ran("0.1.14", 5050);
        AnotherRanWithTheSameSettings("0.1.14");
        Put(Set("0.1.14"), Mark, "");
        VersionFolders Refusing() => new(
            _data.Path, new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1,
            (_, _) => { }, _time)
        {
            Pause = () => { }, DeleteMark = _ => throw new IOException("it is in use")
        };
        var folders = Refusing();

        using (held
                   ? new FileStream(Path.Combine(Set("0.1.14"), Mark), FileMode.Open, FileAccess.Read, FileShare.Read)
                   : null)
            for (var write = 1; write <= 3; write++)
            {
                Put(_data.Path, Curve, $"curve of write {write}", write);
                folders.Write(V("0.1.14"), "save").ShouldBeTrue();
            }
        EarlierSets("0.1.14").ShouldBe(["1"]);
        if (held) return;

        Text(Set("0.1.14"), Mark).ShouldBe("1");
        Put(_data.Path, Curve, "curve of the next run", 9);
        Refusing().Write(V("0.1.14"), "startup").ShouldBeTrue();
        EarlierSets("0.1.14").ShouldBe(["1"]);
        Text(Set("0.1.14"), Curve).ShouldBe("curve of the next run");
    }

    // As when the folder was copied back by hand from a disc.
    [Fact]
    public void An_own_set_with_a_read_only_manifest_is_filed_all_the_same()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        var manifest = new FileInfo(Path.Combine(Set("0.1.14"), "manifest.json")) { IsReadOnly = true };
        var folders = Folders(pause: () => { });
        try
        {
            using (HoldLiveCurve()) VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);

            folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

            BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
            NumberOf(Set("0.1.14")).ShouldBe(2);
        }
        finally
        {
            // Or the folder could not be deleted at the end.
            if (manifest.Exists) manifest.IsReadOnly = false;
        }
    }

    private const string Another = "another curve, longer than the other";

    // The settings and sites are those of this version's own set, so that only the curve tells the two apart.
    private void AnotherRanWithTheSameSettings(string version = "0.1.15")
    {
        Save(version, 5050);
        Put(_data.Path, Curve, Another);
    }

    // As the server does once the settings are loaded.
    private void StampedWith(string version)
    {
        var settings = Json(_data.Path, "settings.json");
        settings["appVersion"] = version;
        File.WriteAllText(_data.File("settings.json"), settings.ToJsonString());
    }

    private string[] EarlierSets(string version) => Directory.Exists(Path.Combine(Set(version), "Earlier"))
        ? [.. Directory.GetDirectories(Path.Combine(Set(version), "Earlier")).Select(d => Path.GetFileName(d)!)
            .OrderBy(int.Parse)]
        : [];

    private static byte[][] BytesOf(string set) =>
        [.. new[] { "settings.json", "sites.json", Curve, Model }.Select(f => File.ReadAllBytes(Path.Combine(set, f)))];

    [Fact]
    public void An_own_set_that_was_not_put_back_stays_beside_five_others_until_the_user_deletes_it()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        Save("0.1.15", 5051);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = new Junction(_data.File(@"Pec\Mount2Logs"), gone);
        Directory.Delete(gone);
        var folders = Folders(pause: () => { });

        VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
        for (var port = 5061; port <= 5066; port++)
        {
            Save("0.1.14", port);
            folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        }

        EarlierSets("0.1.14").ShouldBe(["1", "3", "4", "5", "6", "7"]);
        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
        PortOf(Set("0.1.14")).ShouldBe(5066);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    [InlineData("manifest.json")]
    public void An_own_set_held_all_through_the_start_is_not_written_over(string name)
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        var folders = Folders(pause: () => { });

        using (HoldLiveCurve())
        using (new FileStream(Path.Combine(Set("0.1.14"), name), FileMode.Open, FileAccess.Read, FileShare.None))
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
        Text(Set("0.1.14"), Curve).ShouldBe(Another);
    }

    // The same start as that of another program that has a file of the set open, with nothing else in the way.
    [Fact]
    public void An_own_set_whose_settings_alone_are_held_is_not_written_over()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        var folders = Folders(pause: () => { });

        using (new FileStream(
                   Path.Combine(Set("0.1.14"), "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
    }

    // By this version at its next start, or by another that files what this one saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_own_set_not_put_back_in_a_run_that_kept_nothing_is_not_written_over_by_a_later_run(bool own)
    {
        Ran("0.1.14", 5050);
        var kept = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        using (HoldLiveCurve()) Start("0.1.14", pause: () => { }).Message.ShouldNotBeNull();
        StampedWith("0.1.14");

        if (own)
        {
            var next = Folders();
            VersionChange.Apply(next, _data.Path, V("0.1.14"), _time).ShouldBe(VersionChangeResult.Nothing);
            next.Write(V("0.1.14"), "startup").ShouldBeTrue();
        }
        else Start("0.1.15").Kind.ShouldBe(VersionChangeKind.PutBack);

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(kept);
        Text(Set("0.1.14"), Curve).ShouldBe(Another);
        // It is set aside once.
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        EarlierSets("0.1.14").ShouldBe(["1"]);
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
    }

    // The mark in the version's folder. Its name must never change: another version may find it.
    private const string Mark = ".set-apart";

    [Fact]
    public void An_own_set_put_back_at_a_later_start_is_no_longer_to_be_set_aside()
    {
        Ran("0.1.14", 5050);
        AnotherRanWithTheSameSettings();
        using (HoldLiveCurve()) Start("0.1.14", pause: () => { });
        AllFiles(Set("0.1.14")).ShouldContain(Mark);

        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);
        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        ShouldBeOf(5050, Set("0.1.14"));
        EarlierSets("0.1.14").ShouldBeEmpty();
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
    }

    [Fact]
    public void With_no_place_for_the_mark_this_run_still_sets_the_set_aside_and_says_so()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        Put(Set("0.1.14"), Path.Combine(Mark, "in the way.txt"), "a folder where the mark is to be");
        var failures = new List<string>();
        var folders = Folders(pause: () => { }, log: (failed, message) =>
        {
            if (failed) failures.Add(message);
        });

        using (HoldLiveCurve()) VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
        failures.ShouldContain(f => f.Contains("could not be marked"));
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
        // What is in the way of the mark is taken for none, and nothing is set aside again.
        folders.Write(V("0.1.14"), "save").ShouldBeTrue();
        Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        EarlierSets("0.1.14").ShouldBe(["1"]);
    }

    // Nothing is kept in the run that did not put the set back, and a later one has its settings stamped as its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // nor can it be filed at once: it is marked in another place
    public void With_no_place_for_the_mark_a_later_run_does_not_write_over_the_set(bool filingFails)
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        Put(Set("0.1.14"), Path.Combine(Mark, "in the way.txt"), "a folder where the mark is to be");
        var earlier = Path.Combine(Set("0.1.14"), "Earlier");
        if (filingFails) File.WriteAllText(earlier, "a file where the folder is to be");

        using (HoldLiveCurve())
            Start("0.1.14", pause: () => { }).Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
        if (!filingFails) BytesOf(Path.Combine(earlier, "1")).ShouldBe(own); // before anything is written
        BytesOf(Set("0.1.14")).ShouldBe(own); // and still to be put back
        StampedWith("0.1.14");
        if (filingFails)
        {
            Folders(pause: () => { }).Write(V("0.1.14"), "startup").ShouldBeFalse();
            BytesOf(Set("0.1.14")).ShouldBe(own);
            File.Delete(earlier);
        }

        for (var run = 1; run <= 2; run++) Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        EarlierSets("0.1.14").ShouldBe(["1"]);
        BytesOf(Path.Combine(earlier, "1")).ShouldBe(own);
        Json(Path.Combine(earlier, "1"), "manifest.json")["trigger"]!.GetValue<string>().ShouldBe("not-put-back");
        Text(Set("0.1.14"), Curve).ShouldBe(Another);
        NumberOf(Set("0.1.14")).ShouldBe(2); // no number is used twice
        File.Exists(_data.File(@"BackupSettings\set-apart.txt")).ShouldBeFalse();
    }

    // The mark is that of an earlier start, which could not tell the set's number, and is held now.
    [Fact]
    public void A_set_copied_at_once_is_not_filed_again_for_an_older_mark()
    {
        Ran("0.1.14", 5050);
        AnotherRanWithTheSameSettings();
        Put(Set("0.1.14"), Mark, "");
        var folders = Folders(pause: () => { });

        using (HoldLiveCurve())
        using (new FileStream(Path.Combine(Set("0.1.14"), Mark), FileMode.Open, FileAccess.Read, FileShare.Read))
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);
        EarlierSets("0.1.14").ShouldBe(["1"]);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        EarlierSets("0.1.14").ShouldBe(["1"]);
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
    }

    // Two versions whose settings, sites, curves and models are the same, and one that cannot be put back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the settings cannot be compared, and then it is kept, as the notice says
    public void An_own_set_that_is_the_same_as_the_live_files_is_not_said_to_be_kept(bool held)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5050);
        var folders = Folders(pause: () => { });

        using (HoldLiveCurve())
        using (held ? new FileStream(_data.File("sites.json"), FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            var result = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
            result.Message.ShouldBe(held ? OwnNotPut("0.1.14", "0.1.15") : OwnIsTheSame("0.1.14", "0.1.15"));
            result.KeptApart.ShouldBeNull(); // it is said once
        }
        StampedWith("0.1.14");
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        EarlierSets("0.1.14").ShouldBe(held ? ["1"] : []);
        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
    }

    // A set of another number than the mark's came after the one it was made for.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mark_with_no_set_of_its_own_left_to_set_aside_is_removed_and_nothing_else_is_done(bool another)
    {
        if (another)
        {
            Ran("0.1.14", 5049);
            Ran("0.1.14", 5050);
        }
        else Save("0.1.14", 5050);
        Put(Set("0.1.14"), Mark, "1");

        Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();

        AllFiles(Set("0.1.14")).ShouldNotContain(Mark);
        NumberOf(Set("0.1.14")).ShouldBe(another ? 2 : 1);
        EarlierSets("0.1.14").ShouldBe(another ? ["1"] : []);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("manifest.json")]
    public void A_damaged_own_set_is_set_aside_once_and_kept(string damaged)
    {
        Ran("0.1.14", 5050);
        File.WriteAllText(Path.Combine(Set("0.1.14"), damaged), "{ torn");
        AnotherRanWithTheSameSettings();
        // With a damaged manifest the set could be put back.
        using (HoldLiveCurve()) Start("0.1.14", pause: () => { });
        StampedWith("0.1.14");

        for (var start = 1; start <= 3; start++)
        {
            var folders = Folders();
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).ShouldBe(VersionChangeResult.Nothing);
            folders.Write(V("0.1.14"), "startup").ShouldBeTrue();
        }
        for (var port = 5061; port <= 5066; port++)
        {
            Save("0.1.14", port);
            Folders().Write(V("0.1.14"), "save").ShouldBeTrue();
        }

        EarlierSets("0.1.14").ShouldBe(["1", "3", "4", "5", "6", "7"]);
        Text(Path.Combine(Set("0.1.14"), "Earlier", "1"), Curve).ShouldBe("curve of 5050");
    }

    [Fact]
    public void Live_files_of_no_known_version_do_not_write_over_this_version_s_own_set()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        Save(null, 5050);
        Put(_data.Path, Curve, Another);
        var folders = Folders();

        VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time)
            .ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive, KeptApart: KeptApart(NoLine)));
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
    }

    // Whose they are was never known, and the loader may have read them a moment later.
    [Fact]
    public void Live_settings_held_all_through_the_start_do_not_write_over_this_version_s_own_set()
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        var folders = Folders(pause: () => { });

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
            result.Kind.ShouldBe(VersionChangeKind.Nothing);
            result.KeptApart.ShouldBeNull();
            result.WhyOwnNotPut.ShouldBe(NotTold);
        }
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        BytesOf(Path.Combine(Set("0.1.14"), "Earlier", "1")).ShouldBe(own);
    }

    // It could not be told whether the set is to be kept, and the run ended before anything was written.
    [Fact]
    public void A_set_that_only_a_later_run_finds_to_be_kept_is_told_of_by_that_one()
    {
        Ran("0.1.14", 5050);
        AnotherRanWithTheSameSettings();
        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Start("0.1.14", pause: () => { }).WhyOwnNotPut.ShouldBe(NotTold);
        StampedWith("0.1.14");
        var folders = Folders();

        var result = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time);
        var told = ToldOfKept(folders, result);
        folders.Write(V("0.1.14"), "startup").ShouldBeTrue();

        result.ShouldBe(VersionChangeResult.Nothing);
        told.ShouldHaveSingleItem().ShouldBe(KeptAfterAll("At an earlier start of GS.Mounts 0.1.14 it could not be told "
            + "which version wrote the settings then in use"));
    }

    [Fact]
    public void A_filing_that_fails_for_good_is_logged_once()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var failures = new List<string>();
        var pauses = 0;
        var folders = Folders(pause: () => pauses++, log: (failed, message) =>
        {
            if (failed) failures.Add(message);
        });

        using (new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.None))
            VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time).Kind.ShouldBe(VersionChangeKind.KeptLive);

        pauses.ShouldBe(9);
        failures.ShouldHaveSingleItem().ShouldStartWith("Settings of 0.1.15 (version-change) not kept: ");
    }

    // Putting a set back would take away the link, and what is behind it is in no set.
    [Theory]
    [InlineData(@"Pec\Mount2Logs")]
    [InlineData("PointingModels")]
    public void With_live_curves_or_models_out_of_reach_nothing_is_replaced(string part)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        if (part == "PointingModels") Directory.Delete(_data.File(part), true);
        Directory.CreateDirectory(_data.File("x"));
        using var link = new Junction(_data.File(part), _data.File("x"));
        Directory.Delete(_data.File("x"));

        var result = Start("0.1.14", pause: () => { });

        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
        ShouldWarnOnce(result, "settings of 0.1.15 could not be kept", "left as they were");
        PortOf(_data.Path).ShouldBe(5051);
        Junction.IsLink(_data.File(part)).ShouldBeTrue();
        ShouldBeOf(5050, Set("0.1.14"));
    }

    [Fact]
    public void Sites_held_for_a_moment_are_waited_for_and_filed()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        using var held = new FileStream(_data.File("sites.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Start("0.1.14", pause: held.Dispose);

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.Warnings.ShouldBeNull();
        ShouldBeOf(5050, _data.Path);
        ShouldBeOf(5051, Set("0.1.15"));
    }

    [Fact]
    public void Sites_held_throughout_are_given_up_after_ten_tries_and_nothing_is_replaced()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);
        var pauses = 0;

        using (new FileStream(_data.File("sites.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = Start("0.1.14", pause: () => pauses++);

            result.Kind.ShouldBe(VersionChangeKind.KeptLive);
            result.Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
            ShouldWarnOnce(result, "settings of 0.1.15 could not be kept", "left as they were");
        }

        pauses.ShouldBe(9); // one between each two tries
        ShouldBeUntouched(before, 5051);
        Directory.Exists(Set("0.1.15")).ShouldBeFalse();
    }

    [Fact]
    public void An_own_set_that_cannot_be_put_in_place_leaves_the_live_files_and_says_so()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051, server: """, "phoneAlerts": { "ntfy": { "server": "https://other.example" } }""");
        var before = AllText(_data.Path);

        using (HoldLiveCurve())
        {
            var result = Start("0.1.14", pause: () => { }, note: Note());

            result.Kind.ShouldBe(VersionChangeKind.KeptLive);
            result.Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
            Note().Pending.ShouldBe(result.Message);
            Note().RemoveNtfyToken.ShouldBeFalse();
            result.NtfyServerChanged.ShouldBeFalse();
            ShouldWarnOnce(result, "settings of 0.1.14 could not be restored", "left as they were");
        }

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5051, Set("0.1.15"));
    }

    // Opens the curve that a put has just brought in, while it waits for a file: it cannot then be undone either.
    private Action HoldCurveOnceInPlace(int port, Action<FileStream> held)
    {
        var done = false;
        return () =>
        {
            if (done || !File.Exists(_data.File(Curve)) || Text(_data.Path, Curve) != $"curve of {port}") return;
            held(HoldLiveCurve());
            done = true;
        };
    }

    [Theory]
    [InlineData("0.1.14", 3, false, VersionChangeKind.KeptLive, "settings of 0.1.14 could not be restored")]
    [InlineData("0.1.14", 4, true, VersionChangeKind.ReadOnly, "settings of 0.1.13 could not be restored")]
    [InlineData("0.1.15", 3, true, VersionChangeKind.Nothing, "settings of 0.1.13 could not be brought forward")]
    public void When_the_live_files_cannot_even_be_put_back_the_user_is_told_they_may_be_a_mixture(
        string now, int schema, bool deleted, VersionChangeKind kind, string said)
    {
        Ran("0.1.13", 5050);
        if (!deleted) Ran("0.1.14", 5050);
        Ran("0.1.15", 5051, schema);
        if (now == "0.1.15") Directory.Delete(Set("0.1.15"), true);
        var before = AllText(_data.Path);
        FileStream? curve = null;

        // The settings can be read and not replaced.
        VersionChangeResult result;
        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = Start(now, pause: HoldCurveOnceInPlace(5050, held => curve = held), note: Note());
        curve.ShouldNotBeNull().Dispose();

        result.Kind.ShouldBe(kind);
        result.Message.ShouldBe(Mixture);
        result.NtfyServerChanged.ShouldBeFalse();
        ShouldWarnOnce(result, said, "part replaced");
        result.Warnings![0].ShouldNotContain("left as they were");
        // Whether the set is in place is still open: what was intended waits on file for the next start.
        Note().Pending.ShouldBe(Mixture);
        var note = Note();
        note.Confirm();
        note.Pending.ShouldNotBeNull().ShouldStartWith("The settings of GS.Mounts");
        Folders().MendLive(out _).ShouldBeTrue();
        ShouldBeUntouched(before, 5051);
    }

    [Fact]
    public void Live_files_put_back_at_the_second_try_are_no_mixture_and_what_was_put_aside_is_said()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);
        FileStream? curve = null;

        // The first try at putting them back is over when its failure is logged: only then is the curve let go.
        void Log(bool failed, string message)
        {
            if (!message.Contains("could not be put back")) return;
            curve.ShouldNotBeNull().Dispose();
            Put(_data.Path, @"Pec\Mount1Logs\new.json", "captured meanwhile");
        }
        VersionChangeResult result;
        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = VersionChange.Apply(
                Folders(pause: HoldCurveOnceInPlace(5050, held => curve = held), log: Log), _data.Path, V("0.1.14"),
                _time);

        var kept = Path.GetFileName(Directory.GetDirectories(_data.Path, ".gsmounts-kept-*").ShouldHaveSingleItem());
        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBe($"{OwnNotPut("0.1.14", "0.1.15")} "
            + "Settings saved while a change of version was unfinished were put aside in "
            + $"{kept}. The settings from before are in use. {CheckMounts}");
        ShouldWarnOnce(result, "settings of 0.1.14 could not be restored", "left as they were");
        AllText(_data.Path).Where(l => !l.StartsWith('.')).ShouldBe(before);
    }

    [Fact]
    public void Going_down_to_a_version_with_no_folder_in_the_same_format_carries_on_with_what_is_there()
    {
        Ran("0.1.13", 5013);
        Ran("0.1.15", 5015);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive));

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5051, Set("0.1.15"));
        SetNames().ShouldBe(["GSMounts-0.1.13", "GSMounts-0.1.15"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Damaged_sites_at_a_change_of_version_stop_it_and_are_left_to_the_loader(bool own)
    {
        if (own) Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        File.WriteAllText(_data.File("sites.json"), "{ torn");
        var before = AllText(_data.Path);

        var result = Start("0.1.14", pause: () => { });

        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBe(own ? OwnNotPut("0.1.14", "0.1.15") : null);
        ShouldWarnOnce(result, "settings of 0.1.15 could not be kept", "left as they were");
        AllText(_data.Path).ShouldBe(before);
        PortOf(_data.Path).ShouldBe(5051);
        Directory.Exists(Set("0.1.15")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_no_own_set_that_can_be_used_a_filing_that_fails_is_only_logged(bool damaged)
    {
        Ran("0.1.13", 5013);
        if (damaged)
        {
            Ran("0.1.14", 5050);
            File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), "{ torn");
        }
        Save("0.1.15", 5051);
        File.WriteAllText(Set("0.1.15"), "a file where the folder is to be");

        var result = Start("0.1.14", pause: () => { }, note: Note());

        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBeNull();
        Note().Pending.ShouldBeNull();
        var warnings = result.Warnings.ShouldNotBeNull();
        warnings.Count.ShouldBe(damaged ? 2 : 1);
        warnings[0].ShouldContain("settings of 0.1.15 could not be kept");
        if (damaged) warnings[1].ShouldContain("settings.json cannot be read"); // why its own set was no use
        ShouldBeOf(5051, _data.Path);
    }

    // --- A newer format ---

    [Theory]
    [InlineData(4, 1)]
    [InlineData(3, 2)]
    public void A_newer_format_gives_way_to_this_version_s_own_set_before_any_nearer(int schema, int sites)
    {
        Ran("0.1.13", 5013);
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051, schema, sites);

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.Message.ShouldNotBeNull().ShouldStartWith("The settings of GS.Mounts 0.1.14,");
        ShouldBeOf(5050, _data.Path);
        ShouldBeOf(5051, Set("0.1.15"));
    }

    [Fact]
    public void A_newer_format_with_no_folder_of_its_own_takes_the_nearest_set_below()
    {
        Ran("0.1.12", 5012);
        Ran("0.1.13", 5013);
        Ran("0.1.16", 5016);
        Save("0.1.17", 5017, schema: 4);

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.Message.ShouldBe("The settings of GS.Mounts 0.1.13, last saved 28 November 2026 10:00, were restored "
            + "and are now in use. "
            + $@"The settings 0.1.17 had are in BackupSettings\GSMounts-0.1.17. {CheckMounts}");
        result.Warnings.ShouldBeNull();
        ShouldBeOf(5013, _data.Path);
        ShouldBeOf(5017, Set("0.1.17"));
    }

    [Fact]
    public void A_newer_format_with_none_below_takes_the_lowest_above_that_it_can_use()
    {
        Ran("0.1.15", 5015, schema: 4);
        Ran("0.1.16", 5016);
        Ran("0.1.17", 5017);
        Save("0.1.18", 5018, sites: 2); // the sites alone are newer

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.Message.ShouldNotBeNull().ShouldStartWith("The settings of GS.Mounts 0.1.16,");
        ShouldBeOf(5016, _data.Path);
        ShouldBeOf(5018, Set("0.1.18"));
    }

    [Fact]
    public void A_newer_format_with_no_set_it_can_use_is_left_to_be_read_and_not_written()
    {
        Ran("0.1.16", 5016, schema: 4);
        Save("0.1.17", 5017, schema: 4);
        var before = AllText(_data.Path);

        Start("0.1.14").ShouldBe(new VersionChangeResult(VersionChangeKind.ReadOnly));

        ShouldBeUntouched(before, 5017);
        ShouldBeOf(5017, Set("0.1.17"));
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(3, 2)]
    public void A_newer_format_is_never_carried_on_with_as_this_version_s_own(int schema, int sites)
    {
        Save("0.1.15", 5051, schema, sites);

        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.ReadOnly);

        Folders().Write(V("0.1.14"), "startup").ShouldBeFalse();
        SetNames().ShouldBe(["GSMounts-0.1.15"]);
    }

    [Fact]
    public void A_nearest_set_that_cannot_be_put_in_place_leaves_the_live_files_and_says_so()
    {
        Ran("0.1.13", 5013);
        Save("0.1.15", 5051, schema: 4);
        var before = AllText(_data.Path);

        Note().Set("earlier");

        using (HoldLiveCurve())
        {
            var result = Start("0.1.14", pause: () => { }, note: Note());

            result.Kind.ShouldBe(VersionChangeKind.ReadOnly);
            Note().Pending.ShouldBe("earlier");
            File.ReadAllText(_data.File("version-change.json")).ShouldNotContain("GS.Mounts 0.1.13");
            result.Message.ShouldBeNull();
            result.NtfyServerChanged.ShouldBeFalse();
            ShouldWarnOnce(result, "settings of 0.1.13 could not be restored", "left as they were");
        }

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5051, Set("0.1.15"));
    }

    [Theory]
    [InlineData(3, VersionChangeKind.KeptLive, 5051)]
    [InlineData(4, VersionChangeKind.PutBack, 5013)]
    public void An_own_folder_whose_set_cannot_be_used_is_said_and_treated_as_not_there(
        int schema, VersionChangeKind kind, int live)
    {
        Ran("0.1.13", 5013);
        Ran("0.1.14", 5050);
        File.WriteAllText(Path.Combine(Set("0.1.14"), "settings.json"), "{ torn");
        Save("0.1.15", 5051, schema);

        var result = Start("0.1.14");

        result.Kind.ShouldBe(kind);
        ShouldWarnOnce(result, "0.1.14", "cannot be used", "settings.json cannot be read");
        result.KeptApart.ShouldNotBeNull().ShouldSatisfyAllConditions(
            s => s.ShouldStartWith("The settings kept in "), s => s.ShouldContain("settings.json cannot be read"),
            s => s.ShouldContain(@"They are kept in BackupSettings\GSMounts-0.1.14\Earlier\1, or"),
            s => s.ShouldEndWith("until you delete them."));
        ShouldBeOf(live, _data.Path);
        Text(Set("0.1.14"), "settings.json").ShouldBe("{ torn");
    }

    // --- A folder the user deleted ---

    [Fact]
    public void A_folder_the_user_deleted_brings_the_version_below_s_set_forward()
    {
        Ran("0.1.14", 5050);
        _time.Advance(TimeSpan.FromHours(3));
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        _time.Advance(TimeSpan.FromHours(3));

        var result = Start("0.1.15");

        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        // The version and the time are those of the set it came from.
        result.Message.ShouldBe("The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were restored "
            + "and are now in use. "
            + @"The settings 0.1.15 had are in BackupSettings\GSMounts-0.1.15\Earlier\1. "
            + "Its PEC curves and pointing models are there too, and that set is kept until you delete it. "
            + CheckMounts);
        result.NtfyServerChanged.ShouldBeFalse();
        result.Warnings.ShouldBeNull();
        ShouldBeOf(5050, _data.Path);
        Json(_data.Path, "settings.json")["appVersion"]!.GetValue<string>().ShouldBe("0.1.15");
        ShouldBeOf(5051, Path.Combine(Set("0.1.15"), "Earlier", "1"));
        ShouldBeOf(5050, Set("0.1.15"));
        NumberOf(Set("0.1.15")).ShouldBe(2);

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing); // and it is done once
    }

    // The link goes when the set is put in place, and what it led to was in no reach.
    [Theory]
    [InlineData("PointingModels")]
    [InlineData(@"Pec\Mount2Logs")]
    public void What_could_not_be_reached_when_a_folder_was_begun_again_is_said_to_be_missing(string part)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        if (Directory.Exists(_data.File(part))) Directory.Delete(_data.File(part), true);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = new Junction(_data.File(part), gone);
        Directory.Delete(gone);

        var result = Start("0.1.15", pause: () => { });

        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        result.Message.ShouldBe("The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were restored "
            + "and are now in use. "
            + @"The settings 0.1.15 had are in BackupSettings\GSMounts-0.1.15\Earlier\1. "
            + $"That set lacks what was in {part}, which could not be reached, and is kept until you delete it. "
            + CheckMounts);
    }

    // Behind the link are the sets themselves, or a folder that is copied anyway: nothing is lacking.
    [Theory]
    [InlineData("BackupSettings")]
    [InlineData("Pec")]
    public void A_link_that_is_not_followed_when_a_set_is_brought_forward_is_not_said_to_be_lacking(string target)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using var link = new Junction(_data.File(@"Pec\link"), _data.File(target));
        var failures = new List<string>();
        var pauses = 0;

        // A model held for a moment has all of it gone through again, and the link is still said once.
        VersionChangeResult result;
        using (var held = new FileStream(_data.File(Model), FileMode.Open, FileAccess.Read, FileShare.None))
            result = VersionChange.Apply(Folders(pause: () =>
            {
                if (++pauses == 2) held.Dispose();
            }, log: (failed, message) =>
            {
                if (failed) failures.Add(message);
            }), _data.Path, V("0.1.15"), _time);

        pauses.ShouldBe(2);
        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        result.Message.ShouldNotBeNull().ShouldContain(
            "Its PEC curves and pointing models are there too, and that set is kept until you delete it.");
        result.Message.ShouldNotContain("lacks");
        failures.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            f => f.ShouldContain(_data.File(@"Pec\link")), f => f.ShouldContain("Remove the link"),
            f => f.ShouldNotContain("cannot be reached"));
        ShouldBeOf(5051, Path.Combine(Set("0.1.15"), "Earlier", "1"));
    }

    // The clock moves only in the pauses. The curve is let go in one of them, or never.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)] // the folder was made again by an earlier start, which failed
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public void A_curve_held_for_a_moment_is_waited_for_when_a_set_is_brought_forward(bool again, int letGoAt)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        if (again)
        {
            using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
            Put(_data.Path, Curve, "changed since", minute: 9);
        }
        var before = AllText(_data.Path);
        var pauses = 0;

        VersionChangeResult result;
        using (var held = new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.None))
            result = Start("0.1.15", pause: () =>
            {
                _time.Advance(TimeSpan.FromMilliseconds(400));
                if (++pauses == letGoAt) held.Dispose();
            });

        if (letGoAt > 0)
        {
            pauses.ShouldBe(letGoAt);
            result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
            TextsKeptOfDeleted(Curve)[^1].ShouldBe(again ? "changed since" : "curve of 5051");
            ShouldBeOf(5050, _data.Path);
            return;
        }
        pauses.ShouldBe(5); // two seconds in all
        result.Message.ShouldBe(NotForwarded);
        AllText(_data.Path).ShouldBe(before);
        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);
        TextsKeptOfDeleted(Curve)[^1].ShouldBe(again ? "changed since" : "curve of 5051");
    }

    [Fact]
    public void A_set_with_no_curves_or_models_brought_forward_takes_the_live_ones_out_of_use_and_they_are_kept()
    {
        RanWithNoCurvesOrModels("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);

        PortOf(_data.Path).ShouldBe(5050);
        ShouldHaveNoCurvesOrModels(_data.Path);
        ShouldHaveNoCurvesOrModels(Set("0.1.15"));
        ShouldBeOf(5051, Path.Combine(Set("0.1.15"), "Earlier", "1"));
    }

    [Fact]
    public void A_folder_the_user_deleted_with_no_other_version_s_keeps_the_live_files_and_begins_again()
    {
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        var before = AllText(_data.Path);
        Folders().Write(V("0.1.15"), "startup").ShouldBeFalse(); // it is known to have been deleted

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);

        ShouldBeUntouched(before, 5051);
        Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
        ShouldBeOf(5051, Set("0.1.15"));
    }

    [Fact]
    public void A_folder_that_never_could_be_written_is_not_taken_for_a_deleted_one()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);

        ShouldBeUntouched(before, 5051);
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
    }

    [Fact]
    public void With_written_txt_gone_nothing_is_taken_for_deleted()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        File.Delete(_data.File(@"BackupSettings\written.txt"));
        var before = AllText(_data.Path);

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);

        ShouldBeUntouched(before, 5051);
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
    }

    [Fact]
    public void A_deleted_folder_that_cannot_be_begun_again_leaves_the_live_files_and_says_so()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        File.WriteAllText(Set("0.1.15"), "a file where the folder is to be");
        var before = AllText(_data.Path);

        var result = Start("0.1.15");

        result.Kind.ShouldBe(VersionChangeKind.Nothing);
        result.Message.ShouldBe(NotForwarded);
        ShouldWarnOnce(result, "settings of 0.1.14 could not be brought forward to 0.1.15", "left as they were");
        ShouldBeUntouched(before, 5051);

        // And it is, at the next start.
        File.Delete(Set("0.1.15"));
        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);
        ShouldBeOf(5050, _data.Path);
    }

    private const string NotForwarded = "The settings of GS.Mounts 0.1.14 could not be brought forward to GS.Mounts "
        + "0.1.15, so the settings in use are unchanged, and it will be tried again at the next start.";

    [Fact]
    public void A_set_brought_forward_that_cannot_be_put_in_place_leaves_the_live_files_and_says_so()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051, server: """, "phoneAlerts": { "ntfy": { "server": "https://other.example" } }""");
        Directory.Delete(Set("0.1.15"), true);
        var before = AllText(_data.Path);

        using (HoldLiveCurve())
        {
            var result = Start("0.1.15", pause: () => { });

            result.Kind.ShouldBe(VersionChangeKind.Nothing);
            result.Message.ShouldBe(NotForwarded);
            result.NtfyServerChanged.ShouldBeFalse();
            ShouldWarnOnce(result, "settings of 0.1.14 could not be brought forward to 0.1.15", "left as they were");
        }

        ShouldBeUntouched(before, 5051);
        ShouldBeOf(5051, Path.Combine(Set("0.1.15"), "Earlier", "1"));
    }

    // The sets kept for good of the live files, by the port of each.
    private int[] KeptOfDeleted() =>
    [
        .. EarlierSets("0.1.15").Select(n => Path.Combine(Set("0.1.15"), "Earlier", n))
            .Where(s => Json(s, "manifest.json")["trigger"]!.GetValue<string>() == "folder-deleted").Select(PortOf)
    ];

    // The run after the failure keeps the live files as sets, with or without a change to them, more than once.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(7, true)]
    public void A_set_that_could_not_be_brought_forward_is_at_the_next_start_with_the_files_of_now_kept(
        int writes, bool changed)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        for (var failure = 1; failure <= 2; failure++)
        {
            using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
            for (var write = 1; write <= writes; write++)
            {
                if (changed) Save("0.1.15", 5051 + write);
                Folders().Write(V("0.1.15"), "save").ShouldBeTrue();
            }
        }
        var live = changed ? 5051 + writes : 5051;

        var result = Start("0.1.15");

        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        ShouldBeOf(5050, _data.Path);
        ShouldBeOf(5050, Set("0.1.15"));
        // The same files are filed once only.
        KeptOfDeleted().ShouldBe(changed ? [5051, live] : [5051]);
        var last = EarlierSets("0.1.15").Select(n => $@"BackupSettings\GSMounts-0.1.15\Earlier\{n}")
            .Last(s => PortOf(_data.File(s)) == live && Json(_data.File(s), "manifest.json")["trigger"]!
                .GetValue<string>() == "folder-deleted");
        result.Message.ShouldNotBeNull().ShouldContain($"The settings 0.1.15 had are in {last}. ");
        result.Message.ShouldStartWith("The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were");

        // Never a second time, though the settings are changed.
        Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
        Save("0.1.15", 5099);
        Folders().Write(V("0.1.15"), "save").ShouldBeTrue();
        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
        ShouldBeOf(5099, _data.Path);
    }

    // The text of a file in each of the sets kept for good of the live files.
    private string[] TextsKeptOfDeleted(string file) =>
    [
        .. EarlierSets("0.1.15").Select(n => Path.Combine(Set("0.1.15"), "Earlier", n))
            .Where(s => Json(s, "manifest.json")["trigger"]!.GetValue<string>() == "folder-deleted")
            .Select(s => Text(s, file))
    ];

    // The set is ready and only waits to be put in place. The program that held the curve saves it as it closes, and
    // nothing is written to the sets before the next start.
    [Fact]
    public void A_curve_changed_after_a_set_could_not_be_brought_forward_is_kept_before_it_is_replaced()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        Put(_data.Path, Curve, "saved by the other program", minute: 12);

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);

        ShouldBeOf(5050, _data.Path);
        TextsKeptOfDeleted(Curve).ShouldBe(["curve of 5051", "saved by the other program"]);
    }

    // The run after the failure writes its set, and is killed when the settings and a curve have changed since.
    [Fact]
    public void What_changed_after_the_last_set_of_a_run_that_was_killed_is_kept_before_a_set_is_brought_forward()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
        Save("0.1.15", 5099);
        Put(_data.Path, Curve, "captured just before the kill", minute: 15);

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);

        ShouldBeOf(5050, _data.Path);
        TextsKeptOfDeleted(Curve).ShouldBe(["curve of 5051", "captured just before the kill"]);
        KeptOfDeleted().ShouldBe([5051, 5099]);
    }

    // With the same settings and sites as the live files, only the curves show whether it was put in place. A start is
    // stopped before each step on the disk, by taking all there is then and going on from that.
    [Theory]
    [InlineData(5051, false)]
    [InlineData(5051, true)]
    [InlineData(5050, false)]
    [InlineData(5050, true)]
    public void A_stop_at_any_step_of_bringing_a_set_forward_is_made_good_at_the_next_start(int port, bool failedBefore)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", port);
        Put(_data.Path, Curve, Another);
        Directory.Delete(Set("0.1.15"), true);
        if (failedBefore)
        {
            using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
            Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
        }
        using var stops = new TempDirectory();
        var count = 0;
        var folders = new VersionFolders(_data.Path,
            new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1, (_, _) => { }, _time)
        {
            Step = () => CopyFolder(_data.Path, stops.File($"{count++}"))
        };
        var done = VersionChange.Apply(folders, _data.Path, V("0.1.15"), _time, Note());
        done.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        count.ShouldBeGreaterThan(10);

        for (var stop = 0; stop < count; stop++)
        {
            GoBackTo(stops.File($"{stop}"));

            Start("0.1.15", note: Note());

            var at = $"stopped at {stop} of {count}";
            Text(_data.Path, Curve).ShouldBe("curve of 5050", at);
            PortOf(_data.Path).ShouldBe(5050, at);
            KeptOfDeleted().ShouldBe([port], at);
            var kept = EarlierSets("0.1.15").Single(n => Json(Path.Combine(Set("0.1.15"), "Earlier", n),
                "manifest.json")["trigger"]!.GetValue<string>() == "folder-deleted");
            Text(Path.Combine(Set("0.1.15"), "Earlier", kept), Curve).ShouldBe(Another, at);
            Note().Pending.ShouldNotBeNull(at).ShouldStartWith("The settings of GS.Mounts 0.1.14, last saved",
                customMessage: at);
            Note().Pending!.ShouldContain($@"GSMounts-0.1.15\Earlier\{kept}. ", customMessage: at);
            Note().Clear().ShouldBeTrue();
            Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
            Start("0.1.15", note: Note()).ShouldBe(VersionChangeResult.Nothing, at);
            Note().Pending.ShouldBeNull(at);
        }
    }

    // Windows lets nobody read it, as with a file of another user. It is there, and can be moved.
    private Refusal RefuseLiveCurve() => new(new FileInfo(_data.File(Curve)));

    private sealed class Refusal : IDisposable
    {
        private readonly FileInfo _file;
        private readonly FileSystemAccessRule _refused = new(
            WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);

        public Refusal(FileInfo file)
        {
            _file = file;
            var access = file.GetAccessControl();
            access.AddAccessRule(_refused);
            file.SetAccessControl(access);
        }

        public void Dispose()
        {
            var access = _file.GetAccessControl();
            access.RemoveAccessRule(_refused);
            _file.SetAccessControl(access);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the folder was made again by an earlier start, which failed
    public void A_curve_that_may_not_be_read_is_not_waited_for_when_a_set_is_brought_forward(bool again)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        if (again)
        {
            using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
            Put(_data.Path, Curve, "changed since", minute: 9);
        }
        var pauses = 0;

        using (RefuseLiveCurve())
        {
            var result = Start("0.1.15", pause: () => pauses++);
            result.Message.ShouldBe(NotForwarded);
            ShouldWarnOnce(result, "settings of 0.1.14 could not be brought forward to 0.1.15", "left as they were");
        }

        pauses.ShouldBe(0);
        PortOf(_data.Path).ShouldBe(5051);
        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward); // and once it is mended
        TextsKeptOfDeleted(Curve)[^1].ShouldBe(again ? "changed since" : "curve of 5051");
    }

    // The link led nowhere at the first try too, at which the set was got ready and not put in place.
    [Theory]
    [InlineData("PointingModels", false)]
    [InlineData("PointingModels", true)]
    [InlineData(@"Pec\Mount2Logs", false)]
    [InlineData(@"Pec\Mount2Logs", true)]
    public void What_could_not_be_reached_at_the_first_try_is_said_to_be_missing_after_the_second(
        string part, bool written)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        if (Directory.Exists(_data.File(part))) Directory.Delete(_data.File(part), true);
        var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
        using var link = new Junction(_data.File(part), gone);
        Directory.Delete(gone);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        if (written) Folders(pause: () => { }).Write(V("0.1.15"), "startup").ShouldBeTrue();

        var result = Start("0.1.15", pause: () => { });

        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        result.Message.ShouldNotBeNull().ShouldContain($"That set lacks what was in {part}, which could not be reached");
    }

    // As the reviewer's probe: the set of the version before is never put in place, and what each run does with the
    // settings is all that differs.
    [Fact]
    public void A_set_that_can_never_be_brought_forward_has_only_what_a_user_changed_kept_for_good()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        void Run(int port, bool parked)
        {
            using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
            Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
            Save("0.1.15", port);
            Put(_data.Path, "settings.json", Text(_data.Path, "settings.json").Replace("\"slots\": []",
                $"\"slots\": [ {{ \"slot\": 1, \"park\": {{ \"atPark\": {(parked ? "true" : "false")} }} }} ]"));
            Folders().Write(V("0.1.15"), "save").ShouldBeTrue();
        }
        int CopiesOfTheOther() => EarlierSets("0.1.15")
            .Count(n => PortOf(Path.Combine(Set("0.1.15"), "Earlier", n)) == 5050);

        Run(6001, false); // a change
        Run(6001, true); // the server's own note alone
        Run(6001, false);
        Run(6002, false); // a change
        Run(6001, true); // back to what is kept already
        Run(6001, true); // nothing
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);

        // With no slot there is no note either.
        KeptOfDeleted().ShouldBe([5051, 6001, 6002]);
        CopiesOfTheOther().ShouldBe(0); // it is the newest set, which waits
        for (var run = 0; run < 7; run++)
        {
            Run(6001, run % 2 == 0);
            CopiesOfTheOther().ShouldBe(1); // that one, as the run wrote another
        }
        KeptOfDeleted().ShouldBe([5051, 6001, 6002]);
        var live = Text(_data.Path, "settings.json");

        var result = Start("0.1.15");

        // The files that are replaced are in a set to the letter, and what is named is one that stays.
        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        var sets = EarlierSets("0.1.15").Select(n => Path.Combine(Set("0.1.15"), "Earlier", n)).ToArray();
        sets.ShouldContain(s => JsonNode.DeepEquals(Json(s, "settings.json"), JsonNode.Parse(live)));
        var kept = sets.Single(s => PortOf(s) == 6001
                                    && Json(s, "manifest.json")["trigger"]!.GetValue<string>() == "folder-deleted");
        result.Message.ShouldNotBeNull().ShouldContain(
            $@"The settings 0.1.15 had are in BackupSettings\GSMounts-0.1.15\Earlier\{Path.GetFileName(kept)}. ");
        ShouldBeOf(5050, _data.Path);
    }

    // Its manifest is what says that it is kept.
    [Theory]
    [InlineData(true, "{ torn")]
    [InlineData(false, "{ torn")]
    [InlineData(true, "")]
    [InlineData(true, "{}")]
    [InlineData(true, null)] // there is none
    public void A_set_that_is_kept_for_good_outlasts_the_five_with_its_manifest_damaged(
        bool notPutBack, string? manifest)
    {
        var version = notPutBack ? "0.1.14" : "0.1.15";
        Ran("0.1.14", 5050);
        if (notPutBack)
        {
            AnotherRanWithTheSameSettings();
            using (HoldLiveCurve()) Start("0.1.14", pause: () => { });
            Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
        }
        else
        {
            Ran("0.1.15", 5051);
            Directory.Delete(Set("0.1.15"), true);
            Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);
        }
        var kept = Path.Combine(Set(version), "Earlier", "1");
        var own = BytesOf(kept);
        if (manifest is null) File.Delete(Path.Combine(kept, "manifest.json"));
        else File.WriteAllText(Path.Combine(kept, "manifest.json"), manifest);

        for (var port = 5061; port <= 5068; port++) Ran(version, port);

        // The newest is 10.
        EarlierSets(version).ShouldBe(["1", "5", "6", "7", "8", "9"]);
        BytesOf(kept).ShouldBe(own);
    }

    // At the start it could not be told whether the set is to be kept. The write that files it as one that is, is
    // stopped before each of its steps. Then the live files are made the same as the set, or not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stop_as_a_set_is_marked_to_be_kept_keeps_it_only_if_there_is_still_need(bool need)
    {
        Ran("0.1.14", 5050);
        var own = BytesOf(Set("0.1.14"));
        AnotherRanWithTheSameSettings();
        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Start("0.1.14", pause: () => { }).WhyOwnNotPut.ShouldBe(NotTold);
        StampedWith("0.1.14");
        using var stops = new TempDirectory();
        var count = 0;
        new VersionFolders(_data.Path,
            new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1, (_, _) => { }, _time)
        {
            Step = () => CopyFolder(_data.Path, stops.File($"{count++}"))
        }.Write(V("0.1.14"), "startup").ShouldBeTrue();
        var marked = 0;

        for (var stop = 0; stop < count; stop++)
        {
            GoBackTo(stops.File($"{stop}"));
            var at = $"stopped at {stop} of {count}";
            var filed = EarlierSets("0.1.14").Length > 0;
            if (!filed && File.Exists(Path.Combine(Set("0.1.14"), "manifest.json"))
                       && Json(Set("0.1.14"), "manifest.json")["trigger"]!.GetValue<string>() == "not-put-back")
                marked++;
            // As when the user puts the curve back.
            if (!need) Put(_data.Path, Curve, "curve of 5050");
            for (var write = 1; write <= 2; write++) Folders().Write(V("0.1.14"), "startup").ShouldBeTrue(at);
            Ran("0.1.14", 5061);

            var kept = EarlierSets("0.1.14").Select(n => Path.Combine(Set("0.1.14"), "Earlier", n))
                .Where(s => Json(s, "manifest.json")["trigger"]!.GetValue<string>() == "not-put-back").ToArray();
            kept.Length.ShouldBe(need || filed ? 1 : 0, at);
            foreach (var set in kept) BytesOf(set).ShouldBe(own, at);
        }
        marked.ShouldBeGreaterThan(0);
    }

    // As such a stop leaves it. Another version runs then, and this one's own set is put back after all.
    [Fact]
    public void A_set_marked_to_be_kept_that_is_put_back_after_all_is_not_kept_for_good_later()
    {
        Ran("0.1.14", 5050);
        var manifest = Json(Set("0.1.14"), "manifest.json");
        manifest["trigger"] = "not-put-back";
        Put(Set("0.1.14"), "manifest.json", manifest.ToJsonString());
        Put(Set("0.1.14"), Mark, "1");
        Save("0.1.15", 5051);

        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);
        for (var port = 5061; port <= 5067; port++) Ran("0.1.14", port);

        EarlierSets("0.1.14").ShouldBe(["3", "4", "5", "6", "7"]);
    }

    // The same as the live files are filed before another try to bring a set forward. Then the user deletes the other
    // version's folder, and there is nothing to bring.
    [Fact]
    public void A_stop_as_the_live_files_are_filed_keeps_them_for_good_only_if_they_were_filed()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        Ran("0.1.15", 5052);
        using var stops = new TempDirectory();
        var count = 0;
        VersionChange.Apply(new VersionFolders(_data.Path,
            new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1, (_, _) => { }, _time)
        {
            Step = () => CopyFolder(_data.Path, stops.File($"{count++}"))
        }, _data.Path, V("0.1.15"), _time).Kind.ShouldBe(VersionChangeKind.BroughtForward);
        var marked = 0;

        for (var stop = 0; stop < count; stop++)
        {
            GoBackTo(stops.File($"{stop}"));
            if (PortOf(_data.Path) != 5052) break; // the set is being put in place
            if (KeptOfDeleted().Length > 1) continue; // they were filed
            if (File.Exists(Path.Combine(Set("0.1.15"), "manifest.json"))
                && Json(Set("0.1.15"), "manifest.json")["trigger"]!.GetValue<string>() == "folder-deleted") marked++;
            Directory.Delete(Set("0.1.14"), true);

            Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
            Ran("0.1.15", 5053);
            Ran("0.1.15", 5054);

            KeptOfDeleted().ShouldBe([5051], $"stopped at {stop} of {count}");
        }
        marked.ShouldBeGreaterThan(0);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    [Fact]
    public void A_deleted_folder_is_not_forgotten_while_the_other_version_s_cannot_be_read()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);

        using (new FileStream(Path.Combine(Set("0.1.14"), "settings.json"), FileMode.Open, FileAccess.Read,
                   FileShare.None))
            Start("0.1.15", pause: () => { }).Message.ShouldBe(
                NotForwarded.Replace("of GS.Mounts 0.1.14", "of another version"));

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.BroughtForward);
        ShouldBeOf(5050, _data.Path);
    }

    // The mark cannot be deleted, and the set it is for is in place.
    [Fact]
    public void A_set_is_not_brought_forward_twice_though_its_mark_is_held()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);

        using (new FileStream(Path.Combine(Set("0.1.15"), ".bring-forward"), FileMode.Open, FileAccess.Read,
                   FileShare.Read))
            Start("0.1.15", pause: () => { }).Kind.ShouldBe(VersionChangeKind.BroughtForward);
        Save("0.1.15", 5052);
        Folders().Write(V("0.1.15"), "save").ShouldBeTrue();

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
        ShouldBeOf(5052, _data.Path);
    }

    // The user went back to the older version instead, and changed its settings.
    [Fact]
    public void Nothing_is_brought_forward_once_another_version_has_run()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();
        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack);

        Start("0.1.15").Kind.ShouldBe(VersionChangeKind.PutBack);
        ShouldBeOf(5051, _data.Path); // its own

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
    }

    // --- An unfinished change, and what goes wrong ---

    [Fact]
    public void Live_files_that_cannot_be_put_right_are_said_and_nothing_else_is_done()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);
        StopAPutPartWay(_data.Path);
        // Were it settled now, it would be confirmed.
        Note().Intend("intended", true, HashOf(_data.Path));

        using (HoldLiveCurve())
        {
            var result = Start("0.1.14", pause: () => { }, note: Note());

            result.Kind.ShouldBe(VersionChangeKind.Nothing);
            result.Message.ShouldBe(Mixture);
            ShouldWarnOnce(result, "could not be put right", "nothing was changed");
        }

        SetNames().ShouldBe(["GSMounts-0.1.14"]);
        Note().Pending.ShouldBe(Mixture);
        Note().RemoveNtfyToken.ShouldBeTrue(); // what was intended may have been done
        var note = Note();
        note.Confirm();
        note.Pending.ShouldBe("intended"); // it was still on file
        Folders().MendLive(out _).ShouldBeTrue();
        ShouldBeUntouched(before, 5051);
    }

    [Theory]
    [InlineData("0.1.15", VersionChangeKind.Nothing, "")]
    [InlineData("0.1.16", VersionChangeKind.KeptLive, "")]
    [InlineData("0.1.14", VersionChangeKind.PutBack,
        "The settings of GS.Mounts 0.1.14, last saved 28 November 2026 10:00, were restored and are now in use. "
        + "The settings 0.1.15 had are in BackupSettings\\GSMounts-0.1.15. " + CheckMounts + " ")]
    public void What_was_saved_while_a_change_was_unfinished_is_said_whatever_else_is_done(
        string now, VersionChangeKind kind, string first)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        StopAPutPartWay(_data.Path);
        Put(_data.Path, Curve, "captured meanwhile", minute: 60);

        var result = Start(now, note: Note());

        Note().Pending.ShouldBe(result.Message);
        var kept = Path.GetFileName(Directory.GetDirectories(_data.Path, ".gsmounts-kept-*").ShouldHaveSingleItem());
        result.Kind.ShouldBe(kind);
        result.Message.ShouldBe($"{first}Settings saved while a change of version was unfinished were put aside in "
            + $"{kept}. The settings from before are in use. {CheckMounts}");
        ShouldBeOf(kind == VersionChangeKind.PutBack ? 5050 : 5051, _data.Path);
    }

    // The .bak from before the put cannot be put back, and is kept with what the put left. Only a save made meanwhile is
    // news for the user.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_are_said_to_be_put_aside_only_if_some_were_saved_while_a_change_was_unfinished(bool saved)
    {
        Ran("0.1.15", 5051);
        Put(_data.Path, "settings.json.bak", "from before");
        StopAPutPartWay(_data.Path);
        foreach (var name in new[] { "settings.json", "settings.json.bak" })
            File.Copy(_data.File(name), _data.File(Path.Combine(".gsmounts-put-0123", "was", name)));
        var before = Text(_data.Path, "settings.json");
        if (saved) File.WriteAllText(_data.File("settings.json"), before.Replace("5051", "5060"));

        VersionChangeResult result;
        using (new FileStream(_data.File("settings.json.bak"), FileMode.Open, FileAccess.Read, FileShare.None))
            result = Start("0.1.15", pause: () => { }, note: Note());

        var kept = Directory.GetDirectories(_data.Path, ".gsmounts-kept-*").ShouldHaveSingleItem();
        Text(kept, @"was\settings.json.bak").ShouldBe("from before");
        var said = saved
            ? "Settings saved while a change of version was unfinished were put aside in "
              + $"{Path.GetFileName(kept)}. The settings from before are in use. {CheckMounts}"
            : null;
        result.ShouldBe(VersionChangeResult.Nothing with { Message = said });
        Note().Pending.ShouldBe(said);
        Start("0.1.15", note: Note()).Message.ShouldBeNull(); // nor later
        Text(_data.Path, "settings.json").ShouldBe(before);
    }

    [Fact]
    public void Anything_unexpected_becomes_a_warning()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = Start("0.1.14", pause: () => throw new InvalidOperationException("not foreseen"));

            result.Kind.ShouldBe(VersionChangeKind.Nothing);
            result.Message.ShouldBeNull();
            ShouldWarnOnce(result, "not foreseen");
        }

        ShouldBeUntouched(before, 5051);
        SetNames().ShouldBe(["GSMounts-0.1.14"]);
    }

    [Fact]
    public void A_live_settings_file_held_for_a_moment_is_waited_for()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var held = new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        using (held)
        {
            var goes = 0;
            ShouldWarnOnce(Start("0.1.14", pause: () => goes++), "settings.json"); // given up at last
            goes.ShouldBeGreaterThan(1);

            // Let go in the pause before another try.
            Start("0.1.14", pause: held.Dispose).Kind.ShouldBe(VersionChangeKind.PutBack);
        }
        ShouldBeOf(5050, _data.Path);
    }

    // --- What outlasts a stop ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_was_put_in_place_is_still_said_after_a_stop_before_it_could_be(bool somethingAside)
    {
        Ran("0.1.14", 5050, server: Ntfy("\"https://ntfy.sh\""));
        Ran("0.1.15", 5051, server: Ntfy("\"https://other.example\""));
        if (somethingAside)
        {
            StopAPutPartWay(_data.Path);
            Put(_data.Path, Curve, "captured meanwhile", minute: 60);
        }
        Note().Set("earlier");
        var file = _data.File("version-change.json");

        // The put waits for the settings, which can be read and not replaced. The note is then as it is just before
        // they are: that is taken, and the settings let go.
        byte[]? intended = null;
        VersionChangeResult first;
        var held = new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        using (held)
            first = Start("0.1.14", note: Note(), pause: () =>
            {
                if (intended is not null || !File.Exists(_data.File(Curve))
                    || Text(_data.Path, Curve) != "curve of 5050") return;
                intended = File.ReadAllBytes(file);
                held.Dispose();
            });
        first.Kind.ShouldBe(VersionChangeKind.PutBack);
        first.NtfyServerChanged.ShouldBeTrue();
        Note().Pending.ShouldBe(first.Message);
        Note().RemoveNtfyToken.ShouldBeTrue();

        // As a run leaves it that is stopped when the settings have just been replaced.
        File.WriteAllBytes(file, intended.ShouldNotBeNull());
        Note().Pending.ShouldNotBe(first.Message);
        Note().RemoveNtfyToken.ShouldBeTrue();
        Directory.CreateDirectory(_data.File(@".gsmounts-put-0123\new"));
        Directory.CreateDirectory(_data.File(@".gsmounts-put-0123\old"));

        Start("0.1.14", note: Note()).ShouldBe(VersionChangeResult.Nothing);

        Note().Pending.ShouldBe(first.Message);
        Note().RemoveNtfyToken.ShouldBeTrue();
        ShouldBeOf(5050, _data.Path);
        Directory.Exists(_data.File(".gsmounts-put-0123")).ShouldBeFalse();
    }

    [Fact]
    public void A_set_brought_forward_is_said_after_a_stop_too()
    {
        Ran("0.1.14", 5050, server: Ntfy("\"https://ntfy.sh\""));
        Ran("0.1.15", 5051, server: Ntfy("\"https://other.example\""));
        Directory.Delete(Set("0.1.15"), true);

        var result = Start("0.1.15", note: Note());

        result.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        Note().Pending.ShouldBe(result.Message);
        Note().RemoveNtfyToken.ShouldBeTrue();
    }

    [Fact]
    public void What_was_intended_and_never_put_in_place_is_not_said()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Note().Set("earlier");
        Note().Intend("never done", true, HashOf(Set("0.1.14")));

        Start("0.1.15", note: Note()).ShouldBe(VersionChangeResult.Nothing);

        Note().Pending.ShouldBe("earlier");
        Note().RemoveNtfyToken.ShouldBeFalse();
        File.ReadAllText(_data.File("version-change.json")).ShouldNotContain("never done");
        ShouldBeOf(5051, _data.Path);
    }

    // This version's set was put in place, and the server stopped before that was known to be so.
    private void StoppedAfterThePut()
    {
        Ran("0.1.14", 5050);
        Note().Set("earlier");
        Note().Intend("never said", true, HashOf(_data.Path));
    }

    [Fact]
    public void While_the_live_settings_cannot_be_read_what_was_intended_is_left_for_the_next_start()
    {
        StoppedAfterThePut();
        var pauses = 0;

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Start("0.1.14", pause: () => pauses++, note: Note()).Kind.ShouldBe(VersionChangeKind.Nothing);

        pauses.ShouldBe(18); // ten tries for the hash and ten for the version
        Note().Pending.ShouldBe("earlier");
        Note().RemoveNtfyToken.ShouldBeTrue(); // the set may be in place
        Start("0.1.14", note: Note());
        Note().Pending.ShouldBe("never said");
        Note().RemoveNtfyToken.ShouldBeTrue();
    }

    [Fact]
    public void Live_settings_let_go_later_in_the_same_start_settle_what_was_intended()
    {
        StoppedAfterThePut();
        var pauses = 0;

        // Let go once the tries for the hash are over, in the first pause of those for the version.
        using (var held = new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Start("0.1.14", note: Note(), pause: () =>
            {
                if (++pauses == 10) held.Dispose();
            }).ShouldBe(VersionChangeResult.Nothing);

        pauses.ShouldBe(10);
        Note().Pending.ShouldBe("never said");
        Note().RemoveNtfyToken.ShouldBeTrue();
    }

    [Fact]
    public void With_no_live_settings_what_was_intended_is_not_said()
    {
        StoppedAfterThePut();
        var hash = HashOf(_data.Path);
        File.Delete(_data.File("settings.json"));

        Start("0.1.14", note: Note()).ShouldBe(new VersionChangeResult(
            VersionChangeKind.Nothing, WhyOwnNotPut: MissingOrDamaged));

        var note = Note();
        note.Settle(hash);
        note.Pending.ShouldBe("earlier"); // nothing was left to settle
        note.RemoveNtfyToken.ShouldBeFalse();
    }

    [Fact]
    public void With_the_note_held_throughout_what_was_done_is_on_the_disk_all_the_same()
    {
        Ran("0.1.14", 5050, server: Ntfy("\"https://ntfy.sh\""));
        Save("0.1.15", 5051, server: Ntfy("\"https://other.example\""));
        Note().Set("earlier");

        using (new FileStream(_data.File("version-change.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var note = new VersionChangeNote(_data.Path, () => { });
            var result = Start("0.1.14", note: note);

            result.Kind.ShouldBe(VersionChangeKind.PutBack);
            result.NtfyServerChanged.ShouldBeTrue();
            note.RemoveNtfyToken.ShouldBeTrue();
            note.Pending.ShouldBe(result.Message.ShouldNotBeNull());
        }

        ShouldBeOf(5050, _data.Path);
        Note().Pending.ShouldStartWith("The settings of GS.Mounts 0.1.14, last saved");
        Note().RemoveNtfyToken.ShouldBeTrue();
    }

    // Held when what is to be done is written, and let go before it is done. An intention from before is older.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // and the server is stopped before it is done, or before that is known
    public void With_the_note_held_when_a_put_is_written_down_the_put_is_what_is_said(bool stopped)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Note().Intend("an older one", true, "00");
        VersionChangeNote note;
        using (new FileStream(_data.File("version-change.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            note = new VersionChangeNote(_data.Path, () => { });
            note.Intend("this one", false, HashOf(_data.Path)).ShouldBeTrue();
        }

        if (stopped) Start("0.1.15", note: Note()).ShouldBe(VersionChangeResult.Nothing);
        else note.Confirm().ShouldBeTrue();

        Note().Pending.ShouldBe("this one");
    }

    // The settings are let go when the loader wants them, and it saves them with its own line.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_put_is_known_to_be_done_though_the_live_settings_are_held_all_through_the_start(bool done)
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        // As a run leaves it that is stopped just after the put, or just before.
        byte[]? intended = null;
        var folders = new VersionFolders(_data.Path,
            new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1, (_, _) => { }, _time)
        {
            Step = () =>
            {
                if (File.Exists(_data.File("version-change.json")))
                    intended ??= File.ReadAllBytes(_data.File("version-change.json"));
            }
        };
        var said = VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time, Note()).Message.ShouldNotBeNull();
        if (!done) Save("0.1.14", 5051);
        File.WriteAllBytes(_data.File("version-change.json"), intended.ShouldNotBeNull());
        Note().Pending.ShouldBeNull();

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Start("0.1.14", pause: () => { }, note: Note());
        StampedWith("0.1.14");
        Start("0.1.14", note: Note());

        Note().Pending.ShouldBe(done ? said : null);
    }

    // The first settling cannot be made, and the second can.
    [Fact]
    public void A_note_held_at_the_first_settling_and_not_at_the_second_is_settled()
    {
        StoppedAfterThePut();
        var held = new FileStream(_data.File("version-change.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        using (held)
        {
            var note = new VersionChangeNote(_data.Path, () => { });
            var settings = new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            using (settings)
                // The settings are waited for once the note has been asked for, and has refused.
                Start("0.1.14", note: note, pause: () =>
                {
                    held.Dispose();
                    settings.Dispose();
                });
        }

        Note().Pending.ShouldBe("never said");
        Note().RemoveNtfyToken.ShouldBeTrue();
    }

    // As after a stop between the putting aside and the notice: only the folder is there.
    [Fact]
    public void Settings_put_aside_are_said_at_each_start_until_that_is_acknowledged()
    {
        Ran("0.1.14", 5050);
        Put(_data.Path, @".gsmounts-kept-0123\made\settings.json", "{}");
        Note().Set("Something else.");
        var aside = "Settings saved while a change of version was unfinished were put aside in .gsmounts-kept-0123. "
                    + $"The settings from before are in use. {CheckMounts}";

        Start("0.1.14", note: Note()).Message.ShouldBe($"Something else. {aside}"); // neither is lost
        Start("0.1.14", note: Note()).Message.ShouldBeNull(); // the note has it
        Note().Pending.ShouldBe($"Something else. {aside}");
        Save("0.1.14", 5051);
        Start("0.1.15", note: Note()).Message.ShouldBeNull();
        Save("0.1.15", 5051);
        var back = Start("0.1.14", note: Note()).Message.ShouldNotBeNull();
        back.ShouldStartWith("The settings of GS.Mounts 0.1.14, last saved");
        back.ShouldEndWith(aside);

        Note().Clear();
        Start("0.1.14", note: Note()).ShouldBe(VersionChangeResult.Nothing);
        Note().Pending.ShouldBeNull();
        File.Exists(_data.File(@".gsmounts-kept-0123\made\settings.json")).ShouldBeTrue();
    }

    // --- How long the live files are tried to be filed ---

    // Neither is mended by waiting, and each would be met again at every try.
    [Theory]
    [InlineData("a link to nowhere")]
    [InlineData("a file where the version's folder is to be")]
    [InlineData("a folder that may not be listed")]
    [InlineData("a version's folder that may not be listed")]
    [InlineData("a curve that may not be read")]
    public void What_waiting_does_not_mend_fails_the_filing_at_once(string what)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        var before = AllText(_data.Path);
        var pauses = 0;
        VersionChangeResult Started() => Start("0.1.14", pause: () => pauses++);
        VersionChangeResult result;
        switch (what)
        {
            case "a link to nowhere":
                var gone = Directory.CreateDirectory(_data.File("gone")).FullName;
                using (new Junction(_data.File(@"Pec\Mount2Logs"), gone))
                {
                    Directory.Delete(gone);
                    result = Started();
                }
                break;
            case "a file where the version's folder is to be":
                File.WriteAllText(Set("0.1.15"), "in the way");
                result = Started();
                File.Delete(Set("0.1.15"));
                break;
            case "a curve that may not be read":
                using (RefuseLiveCurve()) result = Started();
                break;
            default:
                var folder = what.Contains("version")
                    ? Directory.CreateDirectory(Set("0.1.15"))
                    : new DirectoryInfo(_data.File(@"Pec\Mount1Logs"));
                var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
                    FileSystemRights.ListDirectory, AccessControlType.Deny);
                var access = folder.GetAccessControl();
                access.AddAccessRule(refused);
                folder.SetAccessControl(access);
                try
                {
                    result = Started();
                }
                finally
                {
                    access.RemoveAccessRule(refused);
                    new DirectoryInfo(folder.FullName).SetAccessControl(access);
                }
                break;
        }

        pauses.ShouldBe(0);
        result.Kind.ShouldBe(VersionChangeKind.KeptLive);
        result.Message.ShouldBe(OwnNotPut("0.1.14", "0.1.15"));
        ShouldBeUntouched(before, 5051);
        Start("0.1.14").Kind.ShouldBe(VersionChangeKind.PutBack); // and once it is mended
    }

    // The clock moves only in the pauses.
    [Fact]
    public void A_file_that_stays_held_is_waited_for_two_seconds_in_all_and_not_that_long_at_each_step()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Save("0.1.15", 5052);
        var waited = TimeSpan.Zero;

        // The newest set of the other version cannot be moved: that is tried within each try.
        using (new FileStream(Path.Combine(Set("0.1.15"), Curve), FileMode.Open, FileAccess.Read, FileShare.Read))
            Folders(pause: () =>
            {
                waited += TimeSpan.FromMilliseconds(400);
                _time.Advance(TimeSpan.FromMilliseconds(400));
            }).FileLive(V("0.1.15")).ShouldBeFalse();

        waited.ShouldBe(TimeSpan.FromMilliseconds(2000));
        ShouldBeOf(5051, Set("0.1.15"));
        Directory.GetDirectories(Set("0.1.15"), ".*").ShouldBeEmpty();
        Folders().FileLive(V("0.1.15")).ShouldBeTrue();
        ShouldBeOf(5052, Set("0.1.15"));
    }

    // A copy made again would not be hidden: nothing but the length and the time is taken from the live file.
    [Fact]
    public void What_one_try_at_filing_has_copied_the_next_does_not_copy_again()
    {
        Save("0.1.15", 5051);
        var held = new FileStream(_data.File(Model), FileMode.Open, FileAccess.Read, FileShare.None);
        var pauses = 0;

        Folders(pause: () =>
        {
            pauses++;
            var part = Directory.GetDirectories(Set("0.1.15"), ".tmp-*").ShouldHaveSingleItem();
            File.SetAttributes(Path.Combine(part, Curve), FileAttributes.Hidden);
            // Gone before the next try, and so not to be in the set.
            File.Delete(_data.File("sites.json"));
            held.Dispose();
        }).FileLive(V("0.1.15")).ShouldBeTrue();

        pauses.ShouldBe(1);
        File.GetAttributes(Path.Combine(Set("0.1.15"), Curve)).HasFlag(FileAttributes.Hidden).ShouldBeTrue();
        Text(Set("0.1.15"), Model).ShouldBe("model of 5051");
        File.Exists(Path.Combine(Set("0.1.15"), "sites.json")).ShouldBeFalse();
        Directory.GetDirectories(Set("0.1.15"), ".*").ShouldBeEmpty();
    }

    // A start is stopped before each step on the disk, by taking all there is then and going on from that.
    [Fact]
    public void A_stop_at_any_step_of_putting_a_set_back_loses_nothing_and_it_is_said_once()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        using var stops = new TempDirectory();
        var count = 0;
        var folders = new VersionFolders(_data.Path,
            new SnapshotEnvironment("9.9.9", "Windows test", ".NET test", () => "7.1"), 3, 1, (_, _) => { }, _time)
        {
            Step = () => CopyFolder(_data.Path, stops.File($"{count++}"))
        };
        VersionChange.Apply(folders, _data.Path, V("0.1.14"), _time, Note()).Kind.ShouldBe(VersionChangeKind.PutBack);
        count.ShouldBeGreaterThan(10);

        for (var stop = 0; stop < count; stop++)
        {
            GoBackTo(stops.File($"{stop}"));
            var at = $"stopped at {stop} of {count}";

            Start("0.1.14", note: Note());

            ShouldBeOf(5050, _data.Path);
            ShouldBeOf(5051, Set("0.1.15"));
            Note().Pending.ShouldNotBeNull(at).ShouldStartWith("The settings of GS.Mounts 0.1.14, last saved",
                customMessage: at);
            Note().Clear().ShouldBeTrue();
            Folders().Write(V("0.1.14"), "startup").ShouldBeTrue();
            EarlierSets("0.1.14").ShouldBeEmpty(at);
            Start("0.1.14", note: Note()).ShouldBe(VersionChangeResult.Nothing, at);
            Note().Pending.ShouldBeNull(at);
        }
    }

    private void GoBackTo(string stop)
    {
        foreach (var folder in Directory.GetDirectories(_data.Path)) Directory.Delete(folder, true);
        foreach (var file in Directory.GetFiles(_data.Path)) File.Delete(file);
        CopyFolder(stop, _data.Path);
    }

    // The older version ran, and its settings are in use since the newer could not have its own put back.
    [Fact]
    public void Nothing_is_brought_forward_over_the_settings_another_version_left()
    {
        Ran("0.1.14", 5050);
        Ran("0.1.15", 5051);
        Directory.Delete(Set("0.1.15"), true);
        using (HoldLiveCurve()) Start("0.1.15", pause: () => { }).Message.ShouldBe(NotForwarded);
        Save("0.1.14", 5060);

        using (HoldLiveCurve())
            Start("0.1.15", pause: () => { }).Message.ShouldNotBeNull().ShouldContain("could not restore");
        StampedWith("0.1.15");
        Folders().Write(V("0.1.15"), "startup").ShouldBeTrue();

        Start("0.1.15").ShouldBe(VersionChangeResult.Nothing);
        PortOf(_data.Path).ShouldBe(5060);
    }

    [Fact]
    public void A_note_that_cannot_be_written_holds_up_nothing_and_is_a_warning()
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051);
        Directory.CreateDirectory(_data.File("version-change.json")); // a folder where the file is to be
        Directory.CreateDirectory(_data.File("version-change.later.json")); // and where the other is
        var note = new VersionChangeNote(_data.Path, () => { });

        var result = Start("0.1.14", note: note);

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        note.Pending.ShouldBe(result.Message);
        ShouldWarnOnce(result, "version-change.json could not be written");
        ShouldBeOf(5050, _data.Path);
    }

    // --- The ntfy server ---

    private static string Ntfy(string? raw) =>
        raw is null ? "" : $$$""", "phoneAlerts": { "ntfy": { "server": {{{raw}}} } }""";

    [Theory]
    [InlineData("https://ntfy.sh", "https://ntfy.sh", false)]
    [InlineData("https://ntfy.sh", "HTTPS://NTFY.SH", false)]
    [InlineData("https://ntfy.sh/", "https://ntfy.sh", false)]
    [InlineData("https://ntfy.sh", "https://other.example", true)]
    public void A_set_put_back_says_whether_the_ntfy_server_is_another(string was, string put, bool changed)
    {
        Ran("0.1.14", 5050, server: Ntfy($"\"{put}\""));
        Save("0.1.15", 5051, server: Ntfy($"\"{was}\""));

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.NtfyServerChanged.ShouldBe(changed);
    }

    [Theory]
    [InlineData("\"https://ntfy.sh\"", null)]
    [InlineData(null, "\"https://ntfy.sh\"")]
    [InlineData("null", "null")]
    [InlineData("7", "7")]
    [InlineData("\"https://ntfy.sh\"", "{}")]
    public void If_the_ntfy_server_cannot_be_told_it_counts_as_another(string? was, string? put)
    {
        Ran("0.1.14", 5050, server: Ntfy(put));
        Save("0.1.15", 5051, server: Ntfy(was));

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.NtfyServerChanged.ShouldBeTrue();
    }

    [Theory]
    [InlineData(""", "phoneAlerts": 7""", true)]
    [InlineData(""", "phoneAlerts": { "ntfy": null }""", true)]
    [InlineData(""", "phoneAlerts": { "ntfy": { "topic": "t" } }""", false)]
    [InlineData(""", "phoneAlerts": {}""", false)]
    public void An_ntfy_server_with_no_address_saved_is_the_usual_one_and_one_in_a_damaged_place_cannot_be_told(
        string was, bool changed)
    {
        Ran("0.1.14", 5050);
        Save("0.1.15", 5051, server: was);

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.NtfyServerChanged.ShouldBe(changed);
    }

    [Fact]
    public void The_names_on_the_way_to_the_ntfy_server_are_read_in_any_case_as_the_settings_are()
    {
        Ran("0.1.14", 5050, server: Ntfy("\"https://ntfy.sh\""));
        Save("0.1.15", 5051, server: """, "PhoneAlerts": { "Ntfy": { "Server": "https://ntfy.sh" } }""");

        var result = Start("0.1.14");

        result.Kind.ShouldBe(VersionChangeKind.PutBack);
        result.NtfyServerChanged.ShouldBeFalse();
    }

    [Fact]
    public void Another_ntfy_server_is_said_for_a_nearest_set_and_for_one_brought_forward_too()
    {
        Ran("0.1.13", 5013, server: Ntfy("\"https://ntfy.sh\""));
        Save("0.1.15", 5051, schema: 4, server: Ntfy("\"https://other.example\""));
        var nearest = Start("0.1.14");
        nearest.Kind.ShouldBe(VersionChangeKind.PutBack);
        nearest.NtfyServerChanged.ShouldBeTrue();

        Ran("0.1.14", 5050, server: Ntfy("\"https://other.example\""));
        Directory.Delete(Set("0.1.14"), true);
        var forward = Start("0.1.14");
        forward.Kind.ShouldBe(VersionChangeKind.BroughtForward);
        forward.NtfyServerChanged.ShouldBeTrue();
    }

    [Fact]
    public void With_no_set_put_in_place_the_ntfy_server_is_the_same()
    {
        Ran("0.1.14", 5050, server: Ntfy("7"));

        Start("0.1.15").ShouldBe(new VersionChangeResult(VersionChangeKind.KeptLive));
    }
}
