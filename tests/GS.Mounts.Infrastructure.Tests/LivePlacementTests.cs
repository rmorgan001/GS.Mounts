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
using System.Security.Principal;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A set put over the live files, all of it or none.</summary>
public sealed class LivePlacementTests : IDisposable
{
    private const string Curve = @"Pec\Mount1Logs\old.json";
    private const string Model = @"PointingModels\Mount1\old.json";

    private static readonly DateTime Night = new(2026, 11, 27, 22, 0, 0, DateTimeKind.Utc);

    private readonly TempDirectory _data = new();
    private readonly TempDirectory _set = new();
    private readonly List<(bool Failed, string Message)> _log = [];

    public LivePlacementTests()
    {
        Fill(_data.Path, "old");
        Fill(_set.Path, "new");
        Put(_data.Path, "settings.json.bak", "older");
        Put(_data.Path, "sites.json.bak", "older");
        // What the data folder also holds, and a set does not.
        Put(_data.Path, "secrets.json", "secret");
        Put(_data.Path, @"BackupSettings\GSMounts-0.1.14\settings.json", "kept");
        Put(_set.Path, "manifest.json", "about");
        Put(_set.Path, @"Earlier\1\settings.json", "earlier");
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _data, _set })
        {
            foreach (var entry in new DirectoryInfo(folder.Path).GetFileSystemInfos("*", SearchOption.AllDirectories))
                entry.Attributes &= ~FileAttributes.ReadOnly;
            folder.Dispose();
        }
    }

    // As VersionFolders tries again, with a pause that a test can use to let go of a file.
    private LivePlacement Placement(Action? pause = null, string? data = null) => new(data ?? _data.Path, action =>
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 10)
            {
                pause?.Invoke();
            }
        }
    }, (failed, message) => _log.Add((failed, message)));

    private static void Put(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, Night);
    }

    // The four things that are put in place. One file has the same name in both, length and time too.
    private static void Fill(string folder, string word)
    {
        Put(folder, "settings.json", $"settings {word}");
        Put(folder, "sites.json", $"sites {word}");
        string[] folders = [@"Pec\Mount1Logs\", @"PointingModels\Mount1\", @"PointingModels\Mount1\deleted\x\"];
        foreach (var name in folders)
        {
            Put(folder, $"{name}{word}.json", word);
            Put(folder, $"{name}same.json", word);
        }
        Directory.CreateDirectory(Path.Combine(folder, @"Pec\Empty" + word));
    }

    // All that a folder holds, with the text of each file.
    private static string[] Held(string folder) =>
        [.. new DirectoryInfo(folder).GetFileSystemInfos("*", SearchOption.AllDirectories)
            .Select(e => Path.GetRelativePath(folder, e.FullName)
                         + (e is FileInfo file ? $" = {File.ReadAllText(file.FullName)}" : ""))
            .Order(StringComparer.Ordinal)];

    // What the data folder is to hold once the set is in place: its curves and models and no others, and of each file
    // the set's if it has it.
    private string[] Expected()
    {
        using var folder = new TempDirectory();
        CopyAll(_data.Path, folder.Path);
        foreach (var tree in new[] { "Pec", "PointingModels" })
        {
            if (Directory.Exists(folder.File(tree))) Directory.Delete(folder.File(tree), true);
            if (Directory.Exists(_set.File(tree))) CopyAll(_set.File(tree), folder.File(tree));
        }
        foreach (var name in new[] { "settings.json", "sites.json" }.Where(n => File.Exists(_set.File(n))))
        {
            if (File.Exists(folder.File(name))) File.Copy(folder.File(name), folder.File(name + ".bak"), true);
            File.Copy(_set.File(name), folder.File(name), true);
        }
        return Held(folder.Path);
    }

    private static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    [Fact]
    public void All_four_parts_are_replaced_and_nothing_else_is_touched()
    {
        var expected = Expected();
        var set = Held(_set.Path);

        Placement().Put(_set.Path).ShouldBeTrue();

        Held(_data.Path).ShouldBe(expected);
        Held(_set.Path).ShouldBe(set);
        File.ReadAllText(_data.File("settings.json.bak")).ShouldBe("settings old");
        File.ReadAllText(_data.File("sites.json.bak")).ShouldBe("sites old");
        File.ReadAllText(_data.File(@"Pec\Mount1Logs\same.json")).ShouldBe("new");
        File.Exists(_data.File(Curve)).ShouldBeFalse();
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void Sites_the_set_does_not_have_are_left_as_they_are()
    {
        File.Delete(_set.File("sites.json"));
        var expected = Expected();

        Placement().Put(_set.Path).ShouldBeTrue();

        Held(_data.Path).ShouldBe(expected);
        File.ReadAllText(_data.File("sites.json")).ShouldBe("sites old");
    }

    [Theory]
    [InlineData("Pec")]
    [InlineData("PointingModels")]
    public void A_folder_the_set_does_not_have_goes_as_the_set_s_version_had_none(string tree)
    {
        FolderMirror.Remove(_set.File(tree));
        var expected = Expected();

        Placement().Put(_set.Path).ShouldBeTrue();

        Directory.Exists(_data.File(tree)).ShouldBeFalse();
        Held(_data.Path).ShouldBe(expected);
        _log.ShouldNotContain(e => e.Failed);
    }

    [Theory]
    [InlineData(Curve)]
    [InlineData(Model)]
    public void With_a_file_held_in_a_folder_the_set_does_not_have_everything_is_left_as_it_was(string name)
    {
        foreach (var tree in new[] { "Pec", "PointingModels" }) FolderMirror.Remove(_set.File(tree));
        var before = Held(_data.Path);

        using (new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.Read))
            Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed);
    }

    [Fact]
    public void A_part_that_was_not_live_is_put_there()
    {
        foreach (var part in new[] { "sites.json", "Pec", "PointingModels" }) FolderMirror.Remove(_data.File(part));
        var expected = Expected();

        Placement().Put(_set.Path).ShouldBeTrue();

        Held(_data.Path).ShouldBe(expected);
        File.ReadAllText(_data.File("sites.json.bak")).ShouldBe("older"); // there was nothing to keep
    }

    [Theory]
    [InlineData("settings.json", FileShare.None)]
    [InlineData("settings.json", FileShare.Read)]
    [InlineData("sites.json", FileShare.Read)]
    [InlineData(Curve, FileShare.ReadWrite | FileShare.Delete)]
    [InlineData(Model, FileShare.ReadWrite | FileShare.Delete)]
    public void A_live_file_held_open_leaves_everything_as_it_was(string name, FileShare share)
    {
        var before = Held(_data.Path);

        using (new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, share))
            Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed);
        Placement().Put(_set.Path).ShouldBeTrue();
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    [InlineData(@"Pec\Mount1Logs\new.json")]
    public void A_file_of_the_set_held_open_leaves_everything_as_it_was(string name)
    {
        var before = Held(_data.Path);

        using (new FileStream(_set.File(name), FileMode.Open, FileAccess.Read, FileShare.None))
            Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed);
    }

    [Fact]
    public void A_set_with_no_settings_is_not_put_in_place()
    {
        File.Delete(_set.File("settings.json"));
        var before = Held(_data.Path);

        Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
    }

    [Fact]
    public void A_set_with_a_folder_that_cannot_be_reached_is_not_put_in_place()
    {
        Directory.CreateDirectory(_set.File("away"));
        using var link = new Junction(_set.File(@"Pec\Mount2Logs"), _set.File("away"));
        Directory.Delete(_set.File("away"));
        var before = Held(_data.Path);

        Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed && e.Message.Contains("Mount2Logs"));
    }

    // --- Stopped part way ---

    // The put waits for the file held, at that point in its work. The data folder as it is on the disk then is what is
    // left by a run killed there.
    [Theory]
    [InlineData(Curve, false)]
    [InlineData(Model, false)]
    [InlineData("sites.json", false)]
    [InlineData("settings.json", false)]
    [InlineData("sites.json.bak", true)]
    [InlineData("settings.json.bak", true)]
    public void A_run_killed_while_it_waits_for_a_file_leaves_what_can_be_put_right(string name, bool done)
    {
        var expected = Expected();
        var before = Held(_data.Path);
        using var killed = new TempDirectory();
        using var held = new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.Read);

        Placement(() =>
        {
            if (Directory.GetFileSystemEntries(killed.Path).Length == 0) CopyAll(_data.Path, killed.Path);
            held.Dispose();
        }).Put(_set.Path).ShouldBeTrue(); // a file held for a moment is waited for

        Held(_data.Path).ShouldBe(expected);
        Directory.GetDirectories(killed.Path, LivePlacement.Working + "*").ShouldHaveSingleItem();
        Placement(data: killed.Path).IsPartDone().ShouldBe(!done);
        Placement(data: killed.Path).Mend().ShouldBeTrue();
        Held(killed.Path).ShouldBe(done ? expected : before);
    }

    public enum Lacking
    {
        Nothing,
        Live,
        Set,
        BothFoldersOfTheSet
    }

    private string Work => _data.File(LivePlacement.Working + "0123");

    // The work of a put by hand, stopped after a number of steps. Returns true if the settings are in place.
    private bool PutSteps(int steps)
    {
        foreach (var folder in new[] { "new", "was" }) Directory.CreateDirectory(Path.Combine(Work, folder));
        File.Copy(_set.File("settings.json"), Path.Combine(Work, "new", "settings.json"));
        if (steps == 0) return false;
        var trees = new[] { "Pec", "PointingModels" }.Where(t => Directory.Exists(_set.File(t))).ToArray();
        foreach (var tree in trees) CopyAll(_set.File(tree), Path.Combine(Work, "new", tree));
        if (File.Exists(_set.File("sites.json")))
        {
            File.Copy(_set.File("sites.json"), Path.Combine(Work, "new", "sites.json"));
            if (File.Exists(_data.File("sites.json")))
                File.Copy(_data.File("sites.json"), Path.Combine(Work, "was", "sites.json"));
        }
        File.Copy(_data.File("settings.json"), Path.Combine(Work, "was", "settings.json"));
        var made = Path.Combine(Work, "new");
        var backups = new[] { "settings.json", "sites.json" }.Where(n => File.Exists(_set.File(n)))
            .Select(n => n + ".bak").ToLookup(n => File.Exists(_data.File(n)));
        foreach (var name in backups[true]) File.Copy(_data.File(name), Path.Combine(Work, "was", name));
        File.WriteAllLines(Path.Combine(Work, "copied.txt"),
            new DirectoryInfo(made).GetFileSystemInfos("*", SearchOption.AllDirectories).Select(e =>
                Path.GetRelativePath(made, e.FullName)
                + (e is FileInfo file ? $"|{file.Length:D}|{file.LastWriteTimeUtc.Ticks:D}" : "|folder"))
                .Concat(backups[false].Select(n => n + "|none")));

        void Swap(string name)
        {
            if (File.Exists(Path.Combine(Work, "new", name)))
                File.Move(Path.Combine(Work, "new", name), _data.File(name), true);
        }

        void Keep(string name)
        {
            if (File.Exists(Path.Combine(Work, "was", name)))
                File.Move(Path.Combine(Work, "was", name), _data.File(name + ".bak"), true);
        }

        void Go(string tree, string from, string to)
        {
            if (Directory.Exists(Path.Combine(from, tree)))
                Directory.Move(Path.Combine(from, tree), Path.Combine(to, tree));
        }

        var old = Path.Combine(Work, "old");
        Action[] all =
        [
            () => Directory.CreateDirectory(old),
            () => Go("Pec", _data.Path, old),
            () => Go("PointingModels", _data.Path, old),
            () => Go("Pec", made, _data.Path),
            () => Go("PointingModels", made, _data.Path),
            () => Swap("sites.json"),
            () => Swap("settings.json"),
            () => Keep("sites.json"),
            () => Keep("settings.json"),
            () => Directory.Delete(Path.Combine(Work, "was"), true),
            () => FolderMirror.Remove(Path.Combine(old, "Pec")),
            () => Directory.Delete(old, true),
            () => Directory.Delete(made, true)
        ];
        foreach (var step in all.Take(steps - 1)) step();
        return steps > 7;
    }

    // Takes away the sites and a folder: they are not live, or not in the set. Or both folders of the set.
    private void Lack(Lacking lacking)
    {
        if (lacking == Lacking.Nothing) return;
        if (lacking == Lacking.BothFoldersOfTheSet)
        {
            foreach (var tree in new[] { "Pec", "PointingModels" }) FolderMirror.Remove(_set.File(tree));
            return;
        }
        var from = lacking == Lacking.Live ? _data : _set;
        FolderMirror.Remove(from.File("sites.json"));
        FolderMirror.Remove(from.File("Pec"));
    }

    public static TheoryData<int, Lacking> Stops(int first, int last)
    {
        var stops = new TheoryData<int, Lacking>();
        for (var steps = first; steps <= last; steps++)
            foreach (var lacking in Enum.GetValues<Lacking>()) stops.Add(steps, lacking);
        return stops;
    }

    [Theory]
    [MemberData(nameof(Stops), 0, 14)]
    public void A_put_stopped_after_any_step_is_put_right_whole(int steps, Lacking lacking)
    {
        Lack(lacking);
        var expected = Expected();
        var before = Held(_data.Path);
        var done = PutSteps(steps);

        Placement().Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(done ? expected : before);
        _log.ShouldNotContain(e => e.Failed);
        Placement().Put(_set.Path).ShouldBeTrue();
    }

    // The putting back of a put stopped before its last step, by hand, stopped after a number of steps itself.
    private void UndoSteps(int steps)
    {
        var (made, old) = (Path.Combine(Work, "new"), Path.Combine(Work, "old"));
        var (was, part) = (Path.Combine(Work, "was", "sites.json"), Path.Combine(Work, "part"));
        var aside = Path.Combine(Work, "between-9");
        // The set's sites are in the live ones' place; or there were none, or the set has none.
        var (over, only) = (File.Exists(was), !File.Exists(was) && File.Exists(_set.File("sites.json")));

        void Go(string tree, string from, string to)
        {
            if (Directory.Exists(Path.Combine(from, tree)) && !Directory.Exists(Path.Combine(to, tree)))
                Directory.Move(Path.Combine(from, tree), Path.Combine(to, tree));
        }

        Action[] all =
        [
            () => Go("Pec", _data.Path, made),
            () => Go("Pec", old, _data.Path),
            () => Go("PointingModels", _data.Path, made),
            () => Go("PointingModels", old, _data.Path),
            () =>
            {
                if (over) File.Copy(_data.File("sites.json"), part);
                if (only) File.Move(_data.File("sites.json"), Path.Combine(made, "sites.json"));
            },
            () =>
            {
                Directory.CreateDirectory(aside);
                if (over) File.Move(part, Path.Combine(aside, "sites.json"));
            },
            () =>
            {
                if (over) File.Copy(was, part);
            },
            () =>
            {
                if (over) File.Move(part, _data.File("sites.json"), true);
            },
            () => Directory.Delete(old)
        ];
        foreach (var step in all.Take(steps)) step();
    }

    [Theory]
    [MemberData(nameof(Stops), 0, 9)]
    public void Putting_back_that_is_itself_stopped_is_finished_by_the_next_call(int undone, Lacking lacking)
    {
        Lack(lacking);
        var before = Held(_data.Path);
        PutSteps(7); // all but the settings
        UndoSteps(undone);

        Placement().Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldNotContain(e => e.Failed);
    }

    private string[] LiveLines() =>
        [.. Held(_data.Path).Where(l => !l.StartsWith(LivePlacement.Kept, StringComparison.Ordinal))];

    public static TheoryData<int, int, string> StopsAndWrites()
    {
        var stops = new TheoryData<int, int, string>();
        string[] names =
            ["sites.json", "settings.json", @"Pec\Mount1Logs\night.json", @"PointingModels\Mount1\frame.json"];
        foreach (var name in names)
        {
            for (var steps = 2; steps <= 7; steps++) stops.Add(steps, 0, name);
            for (var undone = 1; undone <= 8; undone++) stops.Add(7, undone, name);
        }
        return stops;
    }

    // A server, or an older version that knows nothing of this, ran while the live files were part replaced.
    [Theory]
    [MemberData(nameof(StopsAndWrites))]
    public void Whatever_was_written_at_any_stop_the_user_s_own_files_come_back_and_it_is_kept(
        int steps, int undone, string name)
    {
        var before = Held(_data.Path);
        PutSteps(steps);
        UndoSteps(undone);
        Put(_data.Path, name, "written meanwhile");
        File.SetLastWriteTimeUtc(_data.File(name), Night.AddHours(1));

        Placement().Mend().ShouldBeTrue();

        var live = LiveLines();
        before.Except(live).ShouldBeEmpty();
        // In the user's own folder, which it was then written to, or aside; and nowhere is it lost.
        live.Except(before).ShouldBeSubsetOf([$"{name} = written meanwhile"]);
        var aside = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*");
        if (live.Length > before.Length) aside.ShouldBeEmpty();
        else
        {
            Held(aside.ShouldHaveSingleItem()).ShouldContain(l => l.EndsWith(name + " = written meanwhile"));
            _log.ShouldContain(e => e.Failed && e.Message.Contains(aside[0]));
        }
        Placement().IsPartDone().ShouldBeFalse();
    }

    // --- The .bak files ---

    // As the settings store saves: what the live file was is its .bak.
    private void Save(string name, string text)
    {
        Put(_data.Path, name + ".tmp", text);
        File.SetLastWriteTimeUtc(_data.File(name + ".tmp"), Night.AddHours(1));
        if (File.Exists(_data.File(name)))
            File.Replace(_data.File(name + ".tmp"), _data.File(name), _data.File(name + ".bak"));
        else File.Move(_data.File(name + ".tmp"), _data.File(name));
    }

    // A folder's lines after so many saves, had nothing but the saves been done to it.
    private static string[] Saved(IEnumerable<string> held, string name, int saves)
    {
        var files = held.ToList();
        for (var save = 1; save <= saves; save++)
        {
            var live = files.Find(l => l.StartsWith(name + " = ", StringComparison.Ordinal));
            if (live is not null)
            {
                files.RemoveAll(l => l.StartsWith(name + ".bak = ", StringComparison.Ordinal) || l == live);
                files.Add(live.Replace(name + " = ", name + ".bak = "));
            }
            files.Add($"{name} = save {save}");
        }
        return [.. files.Order(StringComparer.Ordinal)];
    }

    public static TheoryData<int, int, string, Lacking, bool> StopsAndSaves()
    {
        var stops = new TheoryData<int, int, string, Lacking, bool>();
        foreach (var name in new[] { "sites.json", "settings.json" })
        foreach (var lacking in new[] { Lacking.Nothing, Lacking.Live, Lacking.Set })
        foreach (var backups in new[] { true, false })
        {
            for (var steps = 1; steps <= 14; steps++) stops.Add(steps, 0, name, lacking, backups);
            for (var undone = 1; undone <= 8; undone++) stops.Add(7, undone, name, lacking, backups);
        }
        return stops;
    }

    // Each .bak is as if the put had been made whole, or never begun, and then the saves; or, where the saves
    // themselves are put aside with what they wrote, as if neither had been.
    [Theory]
    [MemberData(nameof(StopsAndSaves))]
    public void Whatever_was_saved_at_any_stop_each_backup_is_the_one_that_belongs_to_the_live_file(
        int steps, int undone, string name, Lacking lacking, bool backups)
    {
        Lack(lacking);
        if (!backups)
            foreach (var file in new[] { "sites.json.bak", "settings.json.bak" }) File.Delete(_data.File(file));
        var (before, expected) = (Held(_data.Path), Expected());
        var stopped = _data.File("stopped");
        Directory.CreateDirectory(stopped);
        for (var saves = 0; saves <= 2; saves++)
        {
            // Each number of saves from the same stop.
            foreach (var entry in new DirectoryInfo(_data.Path).GetFileSystemInfos().Where(e => e.Name != "stopped"))
                if (saves == 0) MoveTo(entry, stopped);
                else FolderMirror.Remove(entry.FullName);
            CopyWithTimes(stopped, _data.Path);
            var done = PutSteps(steps);
            UndoSteps(undone);
            var live = File.Exists(_data.File(name)) ? File.ReadAllText(_data.File(name)) : null;
            for (var save = 1; save <= saves; save++) Save(name, $"save {save}");

            Placement().Mend().ShouldBeTrue();

            // The put never came to a file that the set does not have, or that was not live and is not yet in place:
            // what was saved there is the user's.
            var untouched = steps == 1 || !File.Exists(_set.File(name))
                            || lacking == Lacking.Live && name == "sites.json" && live is null;
            string[] wanted = done ? Saved(expected, name, saves) : untouched ? Saved(before, name, saves) : before;
            LiveLines().Where(l => !l.StartsWith("stopped", StringComparison.Ordinal))
                .ShouldBe(wanted, $"{saves} saves");
            _log.ShouldNotContain(e => e.Failed && !e.Message.Contains("written meanwhile"));
        }

        static void MoveTo(FileSystemInfo entry, string folder)
        {
            if (entry is DirectoryInfo sub) sub.MoveTo(Path.Combine(folder, entry.Name));
            else ((FileInfo)entry).MoveTo(Path.Combine(folder, entry.Name));
        }
    }

    private static void CopyWithTimes(string from, string to)
    {
        CopyAll(from, to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(
                Path.Combine(to, Path.GetRelativePath(from, file)), File.GetLastWriteTimeUtc(file));
    }

    // As when a version's own set comes back that was live before the other's, and is still that one's .bak.
    [Fact]
    public void A_newer_backup_that_is_the_same_as_the_one_from_before_the_put_is_known_for_a_newer_one()
    {
        Put(_data.Path, "settings.json.bak", "settings new");
        PutSteps(8).ShouldBeTrue();
        Save("settings.json", "saved since");

        Placement().Mend().ShouldBeTrue();

        File.ReadAllText(_data.File("settings.json.bak")).ShouldBe("settings new");
        File.ReadAllText(_data.File("settings.json")).ShouldBe("saved since");
    }

    // That leaves no .bak, so the file that was replaced is still the one before it.
    [Fact]
    public void Settings_edited_by_hand_before_the_tidying_still_get_the_replaced_ones_as_their_backup()
    {
        PutSteps(8).ShouldBeTrue();
        File.WriteAllText(_data.File("settings.json"), "edited by hand");

        Placement().Mend().ShouldBeTrue();

        File.ReadAllText(_data.File("settings.json.bak")).ShouldBe("settings old");
        File.ReadAllText(_data.File("settings.json")).ShouldBe("edited by hand");
    }

    [Theory]
    [InlineData("settings.json", FileShare.Read)]
    [InlineData("settings.json", FileShare.None)]
    [InlineData("sites.json", FileShare.Read)]
    [InlineData("sites.json", FileShare.None)]
    public void A_backup_held_all_through_a_put_does_not_stop_it_and_is_brought_up_to_date_by_a_later_call(
        string name, FileShare share)
    {
        var expected = Expected();
        using (new FileStream(_data.File(name + ".bak"), FileMode.Open, FileAccess.Read, share))
        {
            Placement().Put(_set.Path).ShouldBeTrue();
            Placement().IsPartDone().ShouldBeFalse();
        }
        File.ReadAllText(_data.File(name + ".bak")).ShouldBe("older");
        _log.ShouldContain(e => e.Failed && e.Message.Contains(name + ".bak"));

        Placement().Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void A_backup_held_through_two_puts_is_the_file_the_second_replaced(string name)
    {
        using var second = new TempDirectory();
        Fill(second.Path, "newest");
        using (new FileStream(_data.File(name + ".bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Placement().Put(_set.Path).ShouldBeTrue();
            Placement().Put(second.Path).ShouldBeTrue();
        }

        Placement().Mend().ShouldBeTrue();

        foreach (var file in new[] { "settings", "sites" })
        {
            File.ReadAllText(_data.File(file + ".json")).ShouldBe(file + " newest");
            File.ReadAllText(_data.File(file + ".json.bak")).ShouldBe(file + " new");
        }
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
    }

    // The putting back waits for the backup, and the data folder as it is then is what a run killed there leaves.
    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void Putting_back_that_is_killed_at_a_backup_is_finished_by_the_next_call(string name)
    {
        var before = Held(_data.Path);
        PutSteps(7);
        Save(name, "written meanwhile");
        using var killed = new TempDirectory();
        using var held = new FileStream(_data.File(name + ".bak"), FileMode.Open, FileAccess.Read, FileShare.Read);

        Placement(() =>
        {
            if (Directory.GetFileSystemEntries(killed.Path).Length == 0) CopyWithTimes(_data.Path, killed.Path);
            held.Dispose();
        }).Mend().ShouldBeTrue();

        LiveLines().ShouldBe(before);
        Directory.GetDirectories(killed.Path, LivePlacement.Working + "*").ShouldHaveSingleItem();
        Placement(data: killed.Path).Mend().ShouldBeTrue();
        Held(killed.Path).Where(l => !l.StartsWith(LivePlacement.Kept)).ShouldBe(before);
        var kept = Directory.GetDirectories(killed.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).ShouldContain(l => l.EndsWith(name + " = written meanwhile"));
    }

    [Theory]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.None)] // nor can it be told whether it is another
    public void A_backup_that_cannot_be_put_back_holds_nothing_else_up_and_is_kept(FileShare share)
    {
        PutSteps(7);
        Put(_data.Path, "settings.json.bak", "another");
        using (new FileStream(_data.File("settings.json.bak"), FileMode.Open, FileAccess.Read, share))
            Placement().Mend().ShouldBeTrue();

        File.ReadAllText(_data.File("settings.json")).ShouldBe("settings old");
        Placement().IsPartDone().ShouldBeFalse();
        var kept = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).ShouldContain(@"was\settings.json.bak = older");
    }

    // Held so that it cannot even be told whether it is another.
    [Theory]
    [InlineData("settings.json", false)]
    [InlineData("settings.json", true)]
    [InlineData("sites.json", false)]
    [InlineData("sites.json", true)]
    public void With_a_backup_held_only_what_was_in_fact_written_meanwhile_is_reported_as_put_aside(
        string name, bool saved)
    {
        PutSteps(7);
        if (saved) Save(name, "written meanwhile");
        string? aside;
        using (new FileStream(_data.File(name + ".bak"), FileMode.Open, FileAccess.Read, FileShare.None))
            Placement().Mend(out aside).ShouldBeTrue();

        // The .bak from before is kept either way.
        var kept = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).ShouldContain($@"was\{name}.bak = older");
        _log.ShouldContain(e => e.Failed && e.Message.Contains(kept));
        aside.ShouldBe(saved ? kept : null);
        _log.Any(e => e.Message.Contains("written meanwhile")).ShouldBe(saved);
        File.ReadAllText(_data.File(name)).ShouldBe(name.Replace(".json", " old"));
    }

    // A put with each set in turn while the .bak files are held, so that each leaves its work. The works are then given
    // the names, whose order is that of the folder's list.
    private void PutWithBackupsHeld(string[] names, params string[] sets)
    {
        using var settings = Hold("settings.json.bak");
        using var sites = Hold("sites.json.bak");
        for (var i = 0; i < sets.Length; i++)
        {
            var before = Directory.GetDirectories(_data.Path, LivePlacement.Working + "*");
            Placement().Put(sets[i]).ShouldBeTrue();
            var work = Directory.GetDirectories(_data.Path, LivePlacement.Working + "*").Except(before)
                .ShouldHaveSingleItem();
            Directory.Move(work, _data.File(LivePlacement.Working + names[i]));
        }

        FileStream Hold(string name) => new(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private void ShouldHaveBackupsOf(string word)
    {
        foreach (var file in new[] { "settings", "sites" })
            File.ReadAllText(_data.File(file + ".json.bak")).ShouldBe($"{file} {word}");
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
    }

    // To another version, back, and to the other again, whose set has not changed: it is the live file's in the first
    // work as well as in the last.
    [Theory]
    [InlineData("1", "2", "3")]
    [InlineData("1", "3", "2")]
    [InlineData("2", "1", "3")]
    [InlineData("2", "3", "1")]
    [InlineData("3", "1", "2")]
    [InlineData("3", "2", "1")]
    public void A_backup_held_through_three_puts_is_the_file_the_last_replaced_whatever_the_works_are_called(
        string first, string second, string third)
    {
        using var back = new TempDirectory();
        Fill(back.Path, "back");
        PutWithBackupsHeld([first, second, third], _set.Path, back.Path, _set.Path);
        File.ReadAllText(_data.File("settings.json.bak")).ShouldBe("older");

        Placement().Mend().ShouldBeTrue();

        ShouldHaveBackupsOf("back");
        File.ReadAllText(_data.File("settings.json")).ShouldBe("settings new");
    }

    // One set twice, edited by hand in between: the live file is again that of the first work's set, which would take
    // it that its own .bak is still to be made if it were not tidied with the second.
    [Fact]
    public void A_put_that_can_replace_the_backup_leaves_no_older_one_to_do_it_later()
    {
        PutWithBackupsHeld(["1"], _set.Path);
        foreach (var file in new[] { "settings", "sites" })
            File.WriteAllText(_data.File(file + ".json"), file + " back");
        // Held until the second put has replaced the settings, which is after it has looked at the first.
        using var settings = new FileStream(_data.File("settings.json.bak"), FileMode.Open, FileAccess.Read,
            FileShare.Read);
        using var sites = new FileStream(_data.File("sites.json.bak"), FileMode.Open, FileAccess.Read,
            FileShare.Read);

        Placement(() =>
        {
            if (File.ReadAllText(_data.File("settings.json")) != "settings new") return;
            settings.Dispose();
            sites.Dispose();
        }).Put(_set.Path).ShouldBeTrue();
        Placement().Mend().ShouldBeTrue();

        ShouldHaveBackupsOf("back");
    }

    [Fact]
    public void The_list_of_an_earlier_put_held_by_another_program_does_not_stop_the_next_put()
    {
        using var newest = new TempDirectory();
        Fill(newest.Path, "newest");
        PutWithBackupsHeld(["1"], _set.Path);
        var list = _data.File(Path.Combine(LivePlacement.Working + "1", "copied.txt"));

        using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
            Placement().Put(newest.Path).ShouldBeTrue();

        File.ReadAllText(_data.File("settings.json")).ShouldBe("settings newest");
        _log.ShouldContain(e => e.Failed && e.Message.Contains(list));
        Placement().Mend().ShouldBeTrue();
        ShouldHaveBackupsOf("new");
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    public void Edited_by_hand_after_two_puts_the_settings_still_have_the_file_the_last_replaced_as_their_backup(
        string first, string second)
    {
        using var newest = new TempDirectory();
        Fill(newest.Path, "newest");
        PutWithBackupsHeld([first, second], _set.Path, newest.Path);
        foreach (var name in new[] { "settings.json", "sites.json" })
            File.WriteAllText(_data.File(name), "edited by hand");

        Placement().Mend().ShouldBeTrue();

        ShouldHaveBackupsOf("new");
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    public void Saved_after_two_puts_the_settings_keep_the_backup_the_save_made(string first, string second)
    {
        using var newest = new TempDirectory();
        Fill(newest.Path, "newest");
        PutWithBackupsHeld([first, second], _set.Path, newest.Path);
        foreach (var name in new[] { "settings.json", "sites.json" }) Save(name, "saved since");

        Placement().Mend().ShouldBeTrue();

        ShouldHaveBackupsOf("newest");
    }

    // The second put is killed before its last step, with the first one's work still there: the undo gives back the
    // .bak from before the second, and only then is the first one's put in.
    [Theory]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    public void A_put_killed_part_way_is_undone_before_an_earlier_one_is_tidied(string first, string second)
    {
        using var newest = new TempDirectory();
        Fill(newest.Path, "newest");
        PutWithBackupsHeld([first], _set.Path);
        using var killed = new TempDirectory();
        using (new FileStream(_data.File("settings.json.bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(_data.File("sites.json.bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Placement(() =>
            {
                if (Directory.GetFileSystemEntries(killed.Path).Length == 0 && Placement().IsPartDone())
                    CopyWithTimes(_data.Path, killed.Path);
            }).Put(newest.Path).ShouldBeFalse();
        var work = Directory.GetDirectories(killed.Path, LivePlacement.Working + "*")
            .Where(w => Path.GetFileName(w) != LivePlacement.Working + first).ShouldHaveSingleItem();
        Directory.Move(work, killed.File(LivePlacement.Working + second));

        Placement(data: killed.Path).Mend(out var aside).ShouldBeTrue();

        aside.ShouldBeNull();
        foreach (var file in new[] { "settings", "sites" })
        {
            File.ReadAllText(killed.File(file + ".json")).ShouldBe(file + " new");
            File.ReadAllText(killed.File(file + ".json.bak")).ShouldBe(file + " old");
        }
        Directory.GetDirectories(killed.Path, ".*").ShouldBeEmpty();
    }

    // As the set's sites were once taken out before the user's were put back.
    [Fact]
    public void Sites_written_while_there_were_none_do_not_take_the_place_of_the_user_s_own()
    {
        var before = Held(_data.Path);
        PutSteps(7);
        File.Move(_data.File("sites.json"), Path.Combine(Work, "new", "sites.json"));
        Put(_data.Path, "sites.json", "recovered from a backup");

        Placement().Mend().ShouldBeTrue();

        LiveLines().ShouldBe(before);
        var kept = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).ShouldContain(l => l.EndsWith("sites.json = recovered from a backup"));
    }

    [Fact]
    public void Sites_that_cannot_be_put_back_for_now_never_leave_the_folder_without_any()
    {
        var before = Held(_data.Path);
        PutSteps(7);

        using (new FileStream(Path.Combine(Work, "was", "sites.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Placement().Mend().ShouldBeFalse();

        File.Exists(_data.File("sites.json")).ShouldBeTrue();
        Placement().Mend().ShouldBeTrue();
        Held(_data.Path).ShouldBe(before);
    }

    // Held from the moment the live files begin to be replaced, so that it can be neither replaced nor compared.
    [Theory]
    [InlineData("settings.json")]
    [InlineData("sites.json")]
    public void With_a_live_file_that_cannot_even_be_read_the_folders_are_still_put_back(string name)
    {
        var before = Held(_data.Path);
        var folders = before.Where(l => l.StartsWith('P')).ToArray();
        // The put waits for this once its work has begun, and is let go on once the other is held.
        using var curve = new FileStream(_data.File(Curve), FileMode.Open, FileAccess.Read, FileShare.Read);
        FileStream? held = null;
        try
        {
            Placement(() =>
            {
                held ??= new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.None);
                curve.Dispose();
            }).Put(_set.Path).ShouldBeFalse();

            held.ShouldNotBeNull();
            Placement().IsPartDone().ShouldBeTrue(); // it did begin
            LiveFoldersOnly().ShouldBe(folders);
        }
        finally
        {
            held?.Dispose();
        }

        Placement().Mend().ShouldBeTrue();
        Held(_data.Path).ShouldBe(before);

        // The rest cannot be read for now.
        string[] LiveFoldersOnly() =>
            [.. new[] { "Pec", "PointingModels" }
                .SelectMany(t => Held(_data.File(t)).Select(l => Path.Combine(t, l)).Prepend(t))];
    }

    // The same with the put killed, and the file held when it is put right.
    [Theory]
    [InlineData(6, "settings.json")]
    [InlineData(6, "sites.json")]
    [InlineData(7, "settings.json")]
    [InlineData(7, "sites.json")]
    public void Mending_with_a_live_file_that_cannot_be_read_puts_the_folders_back(int steps, string name)
    {
        var before = Held(_data.Path);
        PutSteps(steps);

        using (new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Placement().Mend().ShouldBeFalse();
            foreach (var file in new[] { Curve, Model }) File.ReadAllText(_data.File(file)).ShouldBe("old");
            foreach (var file in new[] { Curve, Model })
                File.Exists(_data.File(file.Replace("old", "new"))).ShouldBeFalse();
        }

        Placement().Mend().ShouldBeTrue();
        Held(_data.Path).ShouldBe(before);
    }

    [Fact]
    public void What_is_written_once_all_is_put_back_stays_where_it_is()
    {
        PutSteps(7);
        UndoSteps(9);
        Put(_data.Path, "sites.json", "a new site");

        Placement().Mend().ShouldBeTrue();

        File.ReadAllText(_data.File("sites.json")).ShouldBe("a new site");
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Pec")]
    [InlineData("PointingModels")]
    public void A_set_whose_folder_is_a_link_to_nowhere_is_not_put_in_place(string tree)
    {
        FolderMirror.Remove(_set.File(tree));
        Directory.CreateDirectory(_set.File("x"));
        using var link = new Junction(_set.File(tree), _set.File("x"));
        Directory.Delete(_set.File("x"));
        var before = Held(_data.Path);

        Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed && e.Message.Contains(_set.File(tree)));
    }

    [Fact]
    public void With_nothing_left_part_done_nothing_is_changed_or_said()
    {
        var before = Held(_data.Path);

        Placement().Mend().ShouldBeTrue();
        Placement(data: _data.File("none")).Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(before);
        _log.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(@"Pec\Mount1Logs\new.json")] // the set's, in place
    [InlineData(LivePlacement.Working + @"0123\old\" + Model)] // the live one, out, and nothing in its place
    public void While_live_files_cannot_be_put_back_no_set_is_put_in_place_and_the_next_call_puts_them_back(string name)
    {
        var before = Held(_data.Path);
        PutSteps(5); // the set's curves are in place, and no models

        using (new FileStream(_data.File(name), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Placement().Mend().ShouldBeFalse();
            Placement().Put(_set.Path).ShouldBeFalse();
            Placement().IsPartDone().ShouldBeTrue();
        }

        _log.ShouldContain(e => e.Failed);
        Directory.GetDirectories(_data.Path, LivePlacement.Working + "*").ShouldBe([Work]);
        Placement().Mend().ShouldBeTrue();
        Held(_data.Path).ShouldBe(before);
        Placement().IsPartDone().ShouldBeFalse();
    }

    [Theory]
    [InlineData(5, @"Pec\Mount1Logs\night.json")] // among the set's curves
    [InlineData(5, @"PointingModels\Mount1\night.json")] // in a folder made anew, the live one being out
    [InlineData(7, "sites.json")] // over the set's sites
    public void What_was_written_before_the_live_files_were_put_back_is_kept(int steps, string name)
    {
        var before = Held(_data.Path);
        PutSteps(steps);
        Put(_data.Path, name, "a night's work");

        Placement().Mend().ShouldBeTrue();

        var kept = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).ShouldContain(l => l.EndsWith(Path.GetFileName(name) + " = a night's work"));
        _log.ShouldContain(e => e.Failed && e.Message.Contains(kept));
        Held(_data.Path).Where(l => !l.StartsWith(LivePlacement.Kept)).ShouldBe(before);

        // It is no part of a later one.
        Placement().Put(_set.Path).ShouldBeTrue();
        Held(kept).ShouldContain(l => l.EndsWith("a night's work"));
    }

    // With no models in the set, one saved there meanwhile is among no files of the set.
    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    public void What_was_written_where_the_set_has_no_folder_is_kept_and_the_live_folder_comes_back(int steps)
    {
        Lack(Lacking.BothFoldersOfTheSet);
        var before = Held(_data.Path);
        PutSteps(steps);
        foreach (var name in new[] { @"Pec\Mount1Logs\night.json", @"PointingModels\Mount1\night.json" })
            Put(_data.Path, name, "a night's work");

        Placement().Mend().ShouldBeTrue();

        LiveLines().ShouldBe(before);
        var kept = Directory.GetDirectories(_data.Path, LivePlacement.Kept + "*").ShouldHaveSingleItem();
        Held(kept).Count(l => l.EndsWith(@"\night.json = a night's work")).ShouldBe(2);
    }

    // The set was in place, and only the tidying was left.
    [Fact]
    public void A_folder_made_after_a_set_without_one_was_in_place_stays()
    {
        Lack(Lacking.BothFoldersOfTheSet);
        PutSteps(8).ShouldBeTrue();
        Put(_data.Path, @"Pec\Mount1Logs\night.json", "a night's work");

        Placement().Mend().ShouldBeTrue();

        File.ReadAllText(_data.File(@"Pec\Mount1Logs\night.json")).ShouldBe("a night's work");
        File.Exists(_data.File(Curve)).ShouldBeFalse();
        Directory.GetDirectories(_data.Path, ".*").ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_folder_made_where_the_live_one_was_out_is_in_nobody_s_way()
    {
        var before = Held(_data.Path);
        PutSteps(4); // both are out
        Directory.CreateDirectory(_data.File(@"PointingModels\Mount3"));

        Placement().Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(before);
    }

    // --- Read-only files and links ---

    [Fact]
    public void Read_only_live_files_and_folders_are_replaced_all_the_same()
    {
        var expected = Expected();
        string[] files = ["settings.json", "sites.json", "settings.json.bak", "sites.json.bak"];
        foreach (var name in files.Concat([Curve, Model]))
            File.SetAttributes(_data.File(name), FileAttributes.ReadOnly);
        new DirectoryInfo(_data.File(@"Pec\Mount1Logs")).Attributes |= FileAttributes.ReadOnly;
        new DirectoryInfo(_data.File("Pec")).Attributes |= FileAttributes.ReadOnly;
        File.SetAttributes(_set.File("settings.json"), FileAttributes.ReadOnly);

        Placement().Put(_set.Path).ShouldBeTrue();

        Held(_data.Path).ShouldBe(expected);
        // A save can replace each.
        foreach (var name in files)
            File.GetAttributes(_data.File(name)).HasFlag(FileAttributes.ReadOnly).ShouldBeFalse(name);
        _log.ShouldNotContain(e => e.Failed);
    }

    [Fact]
    public void Read_only_live_files_are_read_only_again_when_the_set_is_not_put_in_place()
    {
        var before = Held(_data.Path);
        foreach (var name in new[] { "settings.json", "sites.json" })
            File.SetAttributes(_data.File(name), FileAttributes.ReadOnly);

        using (new FileStream(_data.File("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Placement().Put(_set.Path).ShouldBeFalse();

        Held(_data.Path).ShouldBe(before);
        foreach (var name in new[] { "settings.json", "sites.json" })
            File.GetAttributes(_data.File(name)).HasFlag(FileAttributes.ReadOnly).ShouldBeTrue(name);
    }

    [Fact]
    public void Read_only_live_files_are_read_only_again_after_a_run_killed_as_it_was_to_replace_them()
    {
        string[] names = ["settings.json", "sites.json"];
        foreach (var name in names) File.SetAttributes(_data.File(name), FileAttributes.ReadOnly);
        var before = Held(_data.Path);
        PutSteps(6); // the folders are in place, and neither file
        foreach (var name in names) File.SetAttributes(_data.File(name), FileAttributes.Normal);

        Placement().Mend().ShouldBeTrue();

        Held(_data.Path).ShouldBe(before);
        foreach (var name in names)
            File.GetAttributes(_data.File(name)).HasFlag(FileAttributes.ReadOnly).ShouldBeTrue(name);
    }

    [Theory]
    [InlineData("Pec", true)]
    [InlineData("Pec", false)]
    [InlineData(@"Pec\Mount2Logs", true)]
    [InlineData(@"Pec\Mount2Logs", false)]
    public void A_live_link_is_itself_replaced_and_what_it_points_at_is_left_alone(string at, bool targetThere)
    {
        using var outside = new TempDirectory();
        Put(outside.Path, @"target\precious.json", "precious");
        var expected = Expected();
        if (at == "Pec") Directory.Delete(_data.File("Pec"), true);
        using var link = new Junction(_data.File(at), outside.File("target"));
        if (!targetThere) Directory.Move(outside.File("target"), outside.File("away"));

        Placement().Put(_set.Path).ShouldBeTrue();

        Junction.IsLink(_data.File(at)).ShouldBeFalse();
        Held(_data.Path).ShouldBe(expected);
        File.ReadAllText(outside.File(targetThere ? @"target\precious.json" : @"away\precious.json"))
            .ShouldBe("precious");
    }

    [Fact]
    public void A_live_link_is_put_back_as_the_link_it_was()
    {
        using var outside = new TempDirectory();
        Put(outside.Path, "precious.json", "precious");
        Directory.Delete(_data.File("Pec"), true);
        using var link = new Junction(_data.File("Pec"), outside.Path);
        PutSteps(7);
        Junction.IsLink(_data.File("Pec")).ShouldBeFalse();

        Placement().Mend().ShouldBeTrue();

        Junction.IsLink(_data.File("Pec")).ShouldBeTrue();
        File.ReadAllText(_data.File(@"Pec\precious.json")).ShouldBe("precious");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_live_folder_that_may_not_be_listed_stays_as_no_version_has_a_copy_of_it(bool inTheSet)
    {
        if (!inTheSet) FolderMirror.Remove(_set.File("Pec"));
        var folder = new DirectoryInfo(_data.File(@"Pec\Mount1Logs"));
        var before = Held(_data.Path);
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(refused);
        folder.SetAccessControl(access);
        try
        {
            Placement().Put(_set.Path).ShouldBeFalse();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            new DirectoryInfo(folder.FullName).SetAccessControl(access);
        }

        Held(_data.Path).ShouldBe(before);
        _log.ShouldContain(e => e.Failed);
    }
}
