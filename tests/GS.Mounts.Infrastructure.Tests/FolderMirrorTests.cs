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
    });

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
    public void A_folder_within_that_may_not_be_listed_removes_nothing()
    {
        Put(From, @"sub\a", "1");
        Update();
        var sub = new DirectoryInfo(Path.Combine(From, "sub"));
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var access = sub.GetAccessControl();
        access.AddAccessRule(refused);
        sub.SetAccessControl(access);
        try
        {
            Should.Throw<UnauthorizedAccessException>(() => Update());
        }
        finally
        {
            access.RemoveAccessRule(refused);
            sub.SetAccessControl(access);
        }

        Held().ShouldBe(["sub", @"sub\a"]);
    }
}
