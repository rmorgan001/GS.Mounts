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
namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>A folder and all in it as they stand, to show that nothing there was touched.</summary>
public static class FolderState
{
    private static readonly DateTime LongAgo = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    /// <summary>Writes a file as if long ago, so that any later write shows in its time.</summary>
    public static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, LongAgo);
    }

    /// <summary>Every file and folder below a folder: its name, its bytes and when it was last written.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="only">Which names to take, relative to the folder, or null for all.</param>
    public static string[] Of(string folder, Func<string, bool>? only = null) =>
    [
        .. Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Select(p => (Path: p, Name: Path.GetRelativePath(folder, p)))
            .Where(e => only is null || only(e.Name))
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .Select(e => Directory.Exists(e.Path)
                ? e.Name + " (folder)"
                : $"{e.Name} {File.GetLastWriteTimeUtc(e.Path):O} {Convert.ToHexString(File.ReadAllBytes(e.Path))}")
    ];
}
