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
namespace GS.Mounts.Infrastructure.Support;

/// <summary>
/// Makes one folder hold what another holds, copying only what differs. Files being written, whose names end
/// <c>.tmp</c> or begin <c>.write-</c>, are left out.
/// </summary>
internal static class FolderMirror
{
    // How often to begin again while files are being added, moved or removed.
    private const int Passes = 10;

    private const string Part = ".write-";

    /// <summary>
    /// Brings the target up to date, file by file. A file whose length or time of writing differs is copied under a
    /// temporary name and then renamed, so none is ever half written, and only then is anything removed. Files that
    /// other programs are adding to are copied as they stand. What is thrown part way leaves the target usable, and
    /// the next call finishes the work.
    /// </summary>
    /// <param name="source">The folder to copy. If it is not there, the target is removed.</param>
    /// <param name="target">The folder to bring up to date, made if it is needed.</param>
    /// <param name="changing">Called once, before anything is changed; not called if nothing differs.</param>
    /// <exception cref="IOException">A folder could not be listed or a file copied or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static void Update(string source, string target, Action changing)
    {
        var told = false;
        for (var pass = 1; pass <= Passes; pass++)
        {
            var wanted = List(source, all: false);
            var still = wanted is null || CopyAll(wanted, target, Changing);
            // A file moved from a folder not yet listed to one already listed is in neither list. So nothing is
            // removed until two lists, one before the copying and one after, have the same names.
            if (!still || !SameNames(wanted, List(source, all: false))) continue;
            RemoveOthers(target, wanted, Changing);
            return;
        }
        throw new IOException($"The files in {source} were being moved all the time it was copied");

        void Changing()
        {
            if (told) return;
            changing();
            told = true;
        }
    }

    // What is in a folder, by path within it, each folder before what it holds. Null if the folder is not there. One
    // that is there and cannot be listed throws: it must never be taken for an empty one.
    private static Dictionary<string, FileSystemInfo>? List(string root, bool all)
    {
        var found = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase);
        return Add(new DirectoryInfo(root)) ? found : null;

        bool Add(DirectoryInfo folder)
        {
            FileSystemInfo[] inside;
            try
            {
                inside = folder.GetFileSystemInfos();
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
            foreach (var entry in inside.Where(e => all || !BeingWritten(e)))
            {
                found[Path.GetRelativePath(root, entry.FullName)] = entry;
                if (entry is DirectoryInfo sub) Add(sub);
            }
            return true;
        }
    }

    private static bool BeingWritten(FileSystemInfo entry) =>
        entry.Name.StartsWith(Part, StringComparison.OrdinalIgnoreCase)
        || (entry is FileInfo && entry.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

    private static bool SameNames(
        Dictionary<string, FileSystemInfo>? one, Dictionary<string, FileSystemInfo>? other) =>
        one is null || other is null
            ? one is null && other is null
            : one.Count == other.Count && one.Keys.All(other.ContainsKey);

    // False if a file had gone when its turn came.
    private static bool CopyAll(Dictionary<string, FileSystemInfo> wanted, string target, Action changing)
    {
        var all = true;
        MakeFolder(target, changing);
        foreach (var (name, entry) in wanted)
        {
            var to = Path.Combine(target, name);
            if (entry is FileInfo file) all &= Copy(file, to, changing);
            else MakeFolder(to, changing);
        }
        return all;
    }

    private static void MakeFolder(string path, Action changing)
    {
        if (Directory.Exists(path)) return;
        changing();
        // A file where the source has a folder.
        if (File.Exists(path)) File.Delete(path);
        Directory.CreateDirectory(path);
    }

    private static bool Copy(FileInfo from, string to, Action changing)
    {
        // Asked of the file itself: a folder's list can be behind for a file that is held open.
        from.Refresh();
        var there = new FileInfo(to);
        if (from.Exists && there.Exists && from.Length == there.Length
            && from.LastWriteTimeUtc == there.LastWriteTimeUtc) return true;

        FileStream source;
        try
        {
            source = new FileStream(from.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        using (source)
        {
            changing();
            var part = Path.Combine(Path.GetDirectoryName(to)!, Part + Guid.NewGuid().ToString("N"));
            try
            {
                using (var copy = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
                {
                    // Read before the content, so that what is added meanwhile shows as a difference next time.
                    var written = File.GetLastWriteTimeUtc(source.SafeFileHandle);
                    source.CopyTo(copy);
                    // On the disk before it has its name: an empty file with the right length and time would stay.
                    copy.Flush(flushToDisk: true);
                    File.SetLastWriteTimeUtc(copy.SafeFileHandle, written);
                }
                // A folder where the source has a file.
                if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
                File.Move(part, to, overwrite: true);
            }
            catch
            {
                TryDelete(part);
                throw;
            }
        }
        return true;
    }

    // What is left is removed by the next update.
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Removes what the source does not have, each folder after what it held.
    private static void RemoveOthers(string target, Dictionary<string, FileSystemInfo>? wanted, Action changing)
    {
        if (List(target, all: true) is not { } held) return;
        foreach (var (name, entry) in held.Reverse())
        {
            if (wanted?.ContainsKey(name) == true) continue;
            changing();
            entry.Delete();
        }
        if (wanted is not null) return;
        changing();
        Directory.Delete(target);
    }
}
