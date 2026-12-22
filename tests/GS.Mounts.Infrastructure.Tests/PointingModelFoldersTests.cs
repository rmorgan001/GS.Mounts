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
using GS.Mounts.Infrastructure.PointingModel;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Delete all points (spec section 11.4): every slot's model files are moved to deleted\, not destroyed.</summary>
public sealed class PointingModelFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gs-pmf-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 21, 30, 5, TimeSpan.Zero);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Make(string mount, params string[] files)
    {
        Directory.CreateDirectory(Path.Combine(_root, mount));
        foreach (var file in files) File.WriteAllText(Path.Combine(_root, mount, file), mount + file);
    }

    [Fact]
    public void Every_mounts_files_are_moved_under_a_dated_folder_in_deleted()
    {
        Make("Mount1", "frame.json", "points.jsonl");
        Make("Mount2", "frame.json");

        var moved = PointingModelFolders.DeleteAll(_root, Now);

        moved.ShouldBe(2);
        Directory.Exists(Path.Combine(_root, "Mount1")).ShouldBeFalse();
        Directory.Exists(Path.Combine(_root, "Mount2")).ShouldBeFalse();
        var stamp = Directory.GetDirectories(Path.Combine(_root, "deleted")).ShouldHaveSingleItem();
        Path.GetFileName(stamp).ShouldBe("20261222-213005");
        File.ReadAllText(Path.Combine(stamp, "Mount1", "points.jsonl")).ShouldBe("Mount1points.jsonl");
        File.Exists(Path.Combine(stamp, "Mount2", "frame.json")).ShouldBeTrue();
    }

    [Fact]
    public void Nothing_to_delete_moves_nothing_and_makes_no_folder()
    {
        PointingModelFolders.DeleteAll(Path.Combine(_root, "absent"), Now).ShouldBe(0);

        Directory.CreateDirectory(_root);
        Make("Mount1");
        PointingModelFolders.DeleteAll(_root, Now).ShouldBe(0);
        Directory.Exists(Path.Combine(_root, "deleted")).ShouldBeFalse();
    }

    [Fact]
    public void What_was_deleted_before_is_left_where_it_is_and_a_second_delete_in_the_same_second_does_not_overwrite_it()
    {
        Make("Mount1", "frame.json");
        PointingModelFolders.DeleteAll(_root, Now);
        Make("Mount1", "frame.json");
        File.WriteAllText(Path.Combine(_root, "Mount1", "frame.json"), "second");

        PointingModelFolders.DeleteAll(_root, Now).ShouldBe(1);

        var kept = Directory.GetDirectories(Path.Combine(_root, "deleted"));
        kept.Length.ShouldBe(2);
        kept.Select(k => File.ReadAllText(Path.Combine(k, "Mount1", "frame.json"))).Order().ShouldBe(["Mount1frame.json", "second"]);
    }
}
