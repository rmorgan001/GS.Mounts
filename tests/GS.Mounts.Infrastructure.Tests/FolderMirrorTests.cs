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

/// <summary>One folder made to hold what another holds.</summary>
public sealed class FolderMirrorTests : IDisposable
{
    private static readonly DateTime Night = new(2026, 11, 27, 22, 0, 0, DateTimeKind.Utc);

    private readonly TempDirectory _folder = new();
    private readonly List<string> _unreached = [];
    private int _changes;

    public void Dispose() => _folder.Dispose();

    private string From => _folder.File("from");
    private string To => _folder.File("to");

    private static void Put(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, Night);
    }

    private void Update(Action? changing = null) => FolderMirror.Update(From, To, () =>
    {
        _changes++;
        changing?.Invoke();
    }, _unreached.Add);

    private string[] Held() =>
        [.. Directory.GetFileSystemEntries(To, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(To, p)).Order(StringComparer.Ordinal)];

    [Fact]
    public void What_is_to_change_is_told_once_and_only_when_something_does()
    {
        Put(From, "a", "1");
        Put(From, @"sub\b", "2");

        Update();
        _changes.ShouldBe(1);
        Update();
        _changes.ShouldBe(1);

        File.Delete(Path.Combine(From, "a"));
        Update();
        _changes.ShouldBe(2);
        Held().ShouldBe(["sub", @"sub\b"]);
    }

    [Fact]
    public void A_file_gone_before_its_turn_is_skipped()
    {
        Put(From, "a", "1");
        Put(From, "b", "2");

        // The files are listed by now and none is copied.
        Update(() => File.Delete(Path.Combine(From, "b")));

        Held().ShouldBe(["a"]);
    }

    [Fact]
    public void A_file_moved_while_the_folder_is_copied_is_not_lost()
    {
        Put(From, "a", "1");
        Put(To, "m", "model");
        Put(From, "m", "model");

        Update(() => Directory.Move(Path.Combine(From, "m"), Path.Combine(
            Directory.CreateDirectory(Path.Combine(From, "deleted")).FullName, "m")));

        Held().ShouldBe(["a", "deleted", @"deleted\m"]);
        File.ReadAllText(Path.Combine(To, @"deleted\m")).ShouldBe("model");
    }

    [Fact]
    public void A_file_added_while_the_folder_is_copied_is_copied_too()
    {
        Put(From, "a", "1");

        Update(() => Put(From, "b", "2"));

        Held().ShouldBe(["a", "b"]);
    }

    [Fact]
    public void A_part_copy_left_by_a_run_that_was_killed_is_removed()
    {
        Put(From, "a", "1");
        Put(To, "a", "1");
        Put(To, ".write-0123", "par");

        Update();

        Held().ShouldBe(["a"]);
    }

    [Fact]
    public void A_file_where_there_was_a_folder_and_the_other_way_about_are_copied()
    {
        Put(From, "one", "file");
        Put(From, @"two\x", "in a folder");
        Put(To, @"one\x", "in a folder");
        Put(To, "two", "file");

        Update();

        Held().ShouldBe(["one", "two", @"two\x"]);
        File.ReadAllText(Path.Combine(To, "one")).ShouldBe("file");
    }

    [Fact]
    public void A_copy_that_cannot_be_put_in_place_leaves_the_one_there_and_nothing_beside_it()
    {
        Put(From, "a", "new text");
        Put(To, "a", "old");

        using (new FileStream(Path.Combine(To, "a"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Should.Throw<Exception>(() => Update()).ShouldBeAssignableTo<SystemException>();

        Held().ShouldBe(["a"]);
        File.ReadAllText(Path.Combine(To, "a")).ShouldBe("old");
    }

    [Fact]
    public void A_folder_that_is_not_there_changes_nothing()
    {
        Update();
        Directory.Exists(To).ShouldBeFalse();
        _changes.ShouldBe(0);

        Put(To, @"sub\a", "1");
        Update();
        Held().ShouldBe(["sub", @"sub\a"]);
        _changes.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_that_goes_while_it_is_copied_removes_nothing(bool withAFileStillToCopy)
    {
        Directory.CreateDirectory(Path.Combine(From, "new"));
        if (withAFileStillToCopy) Put(From, @"new\a", "1");
        Put(To, @"sub\old", "old");

        // Renamed away, as when a set is put back. This is before the new folder is made, when no file is open.
        Update(() => Directory.Move(From, _folder.File("away")));

        Held().ShouldContain(@"sub\old");
    }

    [Fact]
    public void A_folder_within_that_may_not_be_listed_is_left_as_it_was_and_the_rest_is_copied()
    {
        Put(From, @"sub\a", "1");
        Update();
        Put(From, @"sub\a", "changed");
        Put(From, "b", "2");
        var sub = new DirectoryInfo(Path.Combine(From, "sub"));
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var access = sub.GetAccessControl();
        access.AddAccessRule(refused);
        sub.SetAccessControl(access);
        try
        {
            Update();
        }
        finally
        {
            access.RemoveAccessRule(refused);
            sub.SetAccessControl(access);
        }

        _unreached.ShouldBe([sub.FullName]);
        Held().ShouldBe(["b", "sub", @"sub\a"]);
        File.ReadAllText(Path.Combine(To, @"sub\a")).ShouldBe("1");
    }

    [Fact]
    public void A_folder_within_whose_place_is_gone_keeps_its_copy_until_it_can_be_reached_again()
    {
        var outside = _folder.File("outside");
        Put(outside, "m.json", "model");
        using var link = new Junction(Path.Combine(From, "Mount1"), outside);
        Update();
        Held().ShouldBe(["Mount1", @"Mount1\m.json"]);
        _unreached.ShouldBeEmpty();
        _changes = 0;

        // The link is still listed in its folder, and what it points at is not there.
        Directory.Move(outside, _folder.File("away"));
        Update();

        Held().ShouldBe(["Mount1", @"Mount1\m.json"]);
        _unreached.ShouldBe([Path.Combine(From, "Mount1")]);
        _changes.ShouldBe(0);

        Directory.Move(_folder.File("away"), outside);
        File.Delete(Path.Combine(outside, "m.json"));
        Put(outside, "n.json", "another");
        Update();

        Held().ShouldBe(["Mount1", @"Mount1\n.json"]);
        _unreached.Count.ShouldBe(1);
    }

    [Fact]
    public void A_folder_within_that_cannot_be_reached_is_not_made_in_a_new_copy()
    {
        Put(From, "a", "1");
        var outside = Directory.CreateDirectory(_folder.File("outside"));
        using var link = new Junction(Path.Combine(From, "Mount1"), outside.FullName);
        outside.Delete();

        Update();

        Held().ShouldBe(["a"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_within_that_cannot_be_reached_for_a_moment_is_looked_at_again(bool comesBack)
    {
        var outside = _folder.File("outside");
        Put(outside, "m.json", "new model");
        Put(To, @"Mount1\m.json", "model");
        Put(From, "a", "1");
        using var link = new Junction(Path.Combine(From, "Mount1"), outside);
        Directory.Move(outside, _folder.File("away"));

        // At the first change the link has been found to lead nowhere. Then it does again, or is itself removed.
        Update(() =>
        {
            if (comesBack) Directory.Move(_folder.File("away"), outside);
            else Directory.Delete(Path.Combine(From, "Mount1"));
        });

        _unreached.ShouldBeEmpty();
        Held().ShouldBe(comesBack ? ["Mount1", @"Mount1\m.json", "a"] : ["a"]);
        if (comesBack) File.ReadAllText(Path.Combine(To, @"Mount1\m.json")).ShouldBe("new model");
    }

    // Mirrors a folder whose links may lead round and round. If that does not end, the links are taken away, which ends
    // it, and only then does the test fail: nothing is left running or linked behind it.
    private async Task UpdateThatMustEnd(string source, params Junction[] links)
    {
        var guard = TimeSpan.FromSeconds(60);
        var update = Task.Run(() => FolderMirror.Update(source, To, () => { }, _unreached.Add));
        try
        {
            await update.WaitAsync(guard);
        }
        catch (TimeoutException)
        {
            foreach (var link in links) link.Dispose();
            await ((Task)update.WaitAsync(guard * 5)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Assert.Fail($"The mirror had not ended after {guard.TotalSeconds} s");
        }
    }

    [Theory]
    [InlineData(@"Mount1\loop", @"Pec\Mount1", false)]
    [InlineData(@"Mount1\loop", "Pec", false)]
    [InlineData(@"Mount1\loop", "", false)]
    [InlineData("loop", "Pec", false)]
    [InlineData(@"Mount1\loop", @"Pec\Mount1", true)]
    public async Task A_link_that_leads_back_above_itself_is_not_followed(string at, string target, bool throughALink)
    {
        var live = Path.Combine(From, "Pec");
        Put(live, @"Mount1\m.json", "model");
        using var loop = new Junction(Path.Combine(live, at), Path.Combine(From, target));
        // The folder's own path need not be its real one.
        using var alias = new Junction(_folder.File("alias"), live);
        var source = throughALink ? _folder.File("alias") : live;

        await UpdateThatMustEnd(source, loop);

        Held().ShouldBe(["Mount1", @"Mount1\m.json"]);
        _unreached.ShouldBe([Path.Combine(source, at)]);
    }

    // One that leads nowhere may be on its way out, and is looked for again. Where these lead does not change.
    [Theory]
    [InlineData("from")]
    [InlineData("sets")]
    [InlineData(@"sets\GSMounts-0.1.14")]
    [InlineData("")]
    public void A_link_that_is_refused_does_not_have_the_folder_gone_through_again(string target)
    {
        Put(From, @"Mount1\m.json", "model");
        Put(_folder.File("sets"), @"GSMounts-0.1.14\Pec\a.json", "of a set");
        using var link = new Junction(Path.Combine(From, @"Mount1\link"), _folder.File(target));

        FolderMirror.Update(From, To, () => { }, _unreached.Add, apart: _folder.File("sets")).ShouldBe(1);

        Held().ShouldBe(["Mount1", @"Mount1\m.json"]);
        _unreached.ShouldBe([Path.Combine(From, @"Mount1\link")]);
        link.Dispose();
        using var nowhere = new Junction(Path.Combine(From, "nowhere"), _folder.File("x"));
        FolderMirror.Update(From, To, () => { }, _unreached.Add, apart: _folder.File("sets")).ShouldBeGreaterThan(1);
    }

    // One cannot be opened at all, and of the other a part cannot be read once it is open.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_that_cannot_be_read_keeps_the_copy_from_before_and_the_rest_is_copied(bool opens)
    {
        Put(From, "a", "one");
        Put(From, "b", "two");
        Update();
        Put(From, "a", "one changed");
        Put(From, "b", "two changed");
        var unread = new List<string>();

        using (var held = new FileStream(Path.Combine(From, "a"), FileMode.Open, FileAccess.ReadWrite,
                   opens ? FileShare.ReadWrite : FileShare.None))
        {
            if (opens) held.Lock(4, 100);
            FolderMirror.Update(From, To, () => { }, _unreached.Add, unread.Add);
            if (opens) held.Unlock(4, 100);
        }

        unread.ShouldBe([Path.Combine(From, "a")]);
        _unreached.ShouldBeEmpty();
        Held().ShouldBe(["a", "b"]);
        File.ReadAllText(Path.Combine(To, "a")).ShouldBe("one");
        File.ReadAllText(Path.Combine(To, "b")).ShouldBe("two changed");
    }

    [Fact]
    public void What_a_folder_lacks_of_another_is_added_and_what_it_has_stays()
    {
        Put(From, @"sub\a", "older");
        Put(From, @"sub\deeper\b", "b");
        Put(From, "c", "c");
        Put(To, @"sub\a", "newer, and longer");
        Put(To, @"sub\d", "d");

        FolderMirror.Fill(From, To, _unreached.Add);
        FolderMirror.Fill(Path.Combine(From, "c"), Path.Combine(To, @"new\c"), _unreached.Add);
        FolderMirror.Fill(Path.Combine(From, "not there"), Path.Combine(To, "x"), _unreached.Add);

        Held().ShouldBe(["c", "new", @"new\c", "sub", @"sub\a", @"sub\d", @"sub\deeper", @"sub\deeper\b"]);
        File.ReadAllText(Path.Combine(To, @"sub\a")).ShouldBe("newer, and longer");
        _unreached.ShouldBeEmpty();
    }

    [Fact]
    public async Task Two_links_that_lead_back_above_themselves_are_not_followed_and_the_copy_ends()
    {
        Put(From, @"Mount1\m.json", "model");
        using var one = new Junction(Path.Combine(From, @"Mount1\loop"), Path.Combine(From, "Mount1"));
        using var two = new Junction(Path.Combine(From, @"Mount1\loop2"), Path.Combine(From, "Mount1"));

        await UpdateThatMustEnd(From, one, two);

        Held().ShouldBe(["Mount1", @"Mount1\m.json"]);
        _unreached.ShouldBe([Path.Combine(From, @"Mount1\loop"), Path.Combine(From, @"Mount1\loop2")],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Two_folders_that_link_to_each_other_are_each_copied_once_through_the_other()
    {
        Put(From, @"A\a.json", "a");
        Put(From, @"B\b.json", "b");
        using var toB = new Junction(Path.Combine(From, @"A\x"), Path.Combine(From, "B"));
        using var toA = new Junction(Path.Combine(From, @"B\y"), Path.Combine(From, "A"));

        await UpdateThatMustEnd(From, toB, toA);

        Held().ShouldBe(["A", @"A\a.json", @"A\x", @"A\x\b.json", "B", @"B\b.json", @"B\y", @"B\y\a.json"],
            ignoreOrder: true);
        _unreached.ShouldBe([Path.Combine(From, @"A\x\y"), Path.Combine(From, @"B\y\x")], ignoreOrder: true);
    }

    [Fact]
    public async Task A_link_that_leads_somewhere_else_is_followed()
    {
        // One outside, and one to a folder beside it whose name begins as the link's own folder's does.
        var outside = _folder.File("outside");
        Put(outside, @"deeper\o.json", "o");
        Put(From, @"Mount10\m.json", "m");
        Put(From, @"Mount1\n.json", "n");
        using var away = new Junction(Path.Combine(From, "away"), outside);
        using var beside = new Junction(Path.Combine(From, @"Mount10\beside"), Path.Combine(From, "Mount1"));

        await UpdateThatMustEnd(From, away, beside);

        _unreached.ShouldBeEmpty();
        File.ReadAllText(Path.Combine(To, @"away\deeper\o.json")).ShouldBe("o");
        File.ReadAllText(Path.Combine(To, @"Mount10\beside\n.json")).ShouldBe("n");
        Junction.IsLink(Path.Combine(To, "away")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Mount1")]
    [InlineData("")]
    public void A_link_in_the_copy_is_replaced_by_a_folder_and_what_it_points_at_is_left_alone(string where)
    {
        var outside = _folder.File("outside");
        Put(outside, "precious.json", "precious");
        Put(outside, @"deeper\precious.json", "precious too");
        Put(outside, "a.json", "theirs");
        Put(From, Path.Combine(where, "a.json"), "a");
        using var link = new Junction(Path.TrimEndingDirectorySeparator(Path.Combine(To, where)), outside);

        Update();

        Junction.IsLink(Path.Combine(To, where)).ShouldBeFalse();
        Directory.GetFileSystemEntries(Path.Combine(To, where)).ShouldBe([Path.Combine(To, where, "a.json")]);
        File.ReadAllText(Path.Combine(To, where, "a.json")).ShouldBe("a");
        ShouldBeUntouched(outside);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_link_in_the_copy_that_is_not_wanted_or_is_in_a_file_s_place_goes_and_nothing_behind_it(bool file)
    {
        var outside = _folder.File("outside");
        Put(outside, "precious.json", "precious");
        Put(outside, @"deeper\precious.json", "precious too");
        Put(outside, "a.json", "theirs");
        Put(From, "a", "1");
        if (file) Put(From, "link", "a file");
        using var link = new Junction(Path.Combine(To, "link"), outside);

        Update();

        Held().ShouldBe(file ? ["a", "link"] : ["a"]);
        ShouldBeUntouched(outside);
    }

    private static void ShouldBeUntouched(string outside)
    {
        File.ReadAllText(Path.Combine(outside, "precious.json")).ShouldBe("precious");
        File.ReadAllText(Path.Combine(outside, @"deeper\precious.json")).ShouldBe("precious too");
        File.ReadAllText(Path.Combine(outside, "a.json")).ShouldBe("theirs");
        Directory.GetFileSystemEntries(outside).Length.ShouldBe(3);
    }
}
