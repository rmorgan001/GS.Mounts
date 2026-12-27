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
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>
/// A folder is there and cannot be listed, or a file may not be read: waiting a moment does not mend that.
/// </summary>
/// <param name="message">What cannot be reached, and why.</param>
/// <param name="cause">What was thrown.</param>
internal sealed class OutOfReachException(string message, Exception? cause = null) : IOException(message, cause);

/// <summary>
/// Makes one folder hold what another holds, copying only what differs. Files being written, whose names end
/// <c>.tmp</c> or begin <c>.write-</c>, are left out.
/// </summary>
internal static partial class FolderMirror
{
    // How often to begin again while files are being added, moved or removed.
    private const int Passes = 20;

    // How many of those before a folder that cannot be listed is taken to be out of reach and no longer waited for.
    private const int PassesToReach = 10;

    private const string Part = ".write-";

    // ERROR_SHARING_VIOLATION, as Windows says of a file that another program holds.
    internal const int InUse = unchecked((int)0x80070020);

    /// <summary>
    /// Brings the target up to date, file by file. A file whose length or time of writing differs is copied under a
    /// temporary name and then renamed, so none is ever half written, and only then is anything removed. Files that
    /// other programs are adding to are copied as they stand. What is thrown part way leaves the target usable, and
    /// the next call finishes the work. Links to other folders are followed in the source, but for one that leads back
    /// to a folder it is in, which counts as one that cannot be listed. In the target they are not: a link there is
    /// itself removed, and what it points at is left alone. A file there that is read-only is replaced or removed too.
    /// Gives how many times the source was gone through.
    /// </summary>
    /// <param name="source">
    /// The folder to copy. If it is not there, the target is left as it is: only a folder that is there can say that a
    /// file has been removed.
    /// </param>
    /// <param name="target">The folder to bring up to date, made if it is needed.</param>
    /// <param name="changing">Called once, before anything is changed; not called if nothing differs.</param>
    /// <param name="unreached">
    /// Called at the end with each folder within the source that is there and could not be listed. What the target has
    /// of it is left as it is.
    /// </param>
    /// <param name="unread">
    /// Called at the end with each file of the source that could not be read, of which the target keeps the copy it
    /// has. If the source itself is there and cannot be listed, that is then told to <paramref name="unreached"/>.
    /// Null has both thrown.
    /// </param>
    /// <param name="apart">
    /// A folder that is no part of the source, if there is one: a link to it, into it, or to a folder it is in is not
    /// followed, and counts as one that cannot be listed.
    /// </param>
    /// <param name="refused">
    /// Called in place of <paramref name="unreached"/> for a link that is not followed because of where it leads. Null
    /// has both told alike.
    /// </param>
    /// <exception cref="IOException">The source could not be listed, or a file copied or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static int Update(
        string source, string target, Action changing, Action<string> unreached, Action<string>? unread = null,
        string? apart = null, Action<string>? refused = null)
    {
        var told = false;
        var kept = apart is null ? null : RealPath(apart);
        if (kept is not null && IsLink(new DirectoryInfo(source)) && RealPath(source) is { } place
            && (IsWithin(place, kept) || IsWithin(kept, place)))
        {
            (refused ?? unreached)(source);
            return 0;
        }
        for (var pass = 1; pass <= Passes; pass++)
        {
            var missed = new List<string>();
            Tree wanted;
            try
            {
                if (List(source, live: true, kept) is not { } found) return pass;
                wanted = found;
                var still = CopyAll(wanted.Entries, target, Changing, unread is null ? null : missed.Add);
                // A file moved from a folder not yet listed to one already listed is in neither list. So nothing is
                // removed until two lists, one before the copying and one after, have the same names.
                if (!still || !Same(wanted, List(source, live: true, kept))) continue;
            }
            catch (OutOfReachException) when (unread is not null)
            {
                unreached(source);
                return pass;
            }
            // A folder that could not be listed may be on its way out, and is then not in the next list. A link that
            // is refused is there to stay.
            if (wanted.Unreached.Count > wanted.Refused.Count && pass < PassesToReach) continue;
            RemoveOthers(target, wanted, Changing);
            foreach (var name in wanted.Unreached)
                (wanted.Refused.Contains(name) ? refused ?? unreached : unreached)(Path.Combine(source, name));
            foreach (var file in missed) unread!(file);
            return pass;
        }
        throw new IOException($"The files in {source} were being moved all the time it was copied", InUse);

        void Changing()
        {
            if (told) return;
            changing();
            told = true;
        }
    }

    /// <summary>
    /// Adds to a target what it lacks of a file or a folder. What the target has stays as it is. Links are followed,
    /// but for one that leads back to a folder it is in. Does nothing if there is no source.
    /// </summary>
    /// <param name="source">The file or the folder to copy from.</param>
    /// <param name="target">Where it goes; made, with the folders it is in, if it is needed.</param>
    /// <param name="unreached">Called with each folder within the source that is there and could not be listed.</param>
    /// <exception cref="IOException">The source could not be listed, or a file not copied.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static void Fill(string source, string target, Action<string> unreached)
    {
        if (File.Exists(source))
        {
            Add(new FileInfo(source), target);
            return;
        }
        if (List(source, live: true) is not { } held) return;
        Directory.CreateDirectory(target);
        foreach (var (name, entry) in held.Entries)
        {
            var to = Path.Combine(target, name);
            if (entry is FileInfo file) Add(file, to);
            else if (!File.Exists(to)) Directory.CreateDirectory(to);
        }
        foreach (var name in held.Unreached) unreached(Path.Combine(source, name));

        void Add(FileInfo file, string to)
        {
            var folder = Path.GetDirectoryName(to)!;
            // The target has another thing of that name, there or where a folder it is in would be.
            if (Path.Exists(to) || File.Exists(folder)) return;
            Directory.CreateDirectory(folder);
            Copy(file, to, () => { }, null);
        }
    }

    /// <summary>
    /// True if a folder has every file that another has, each with the same length and time of writing. If a folder in
    /// the other cannot be listed it is false.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="other">The other. If it is not there, there is nothing to have.</param>
    /// <exception cref="IOException">The other could not be listed.</exception>
    public static bool Holds(string folder, string other) =>
        List(other, live: true) is not { } wanted
        || (wanted.Unreached.Count == 0 && wanted.Entries.All(e =>
            e.Value is not FileInfo file || IsSame(file, new FileInfo(Path.Combine(folder, e.Key)))));

    /// <summary>
    /// A line for each file and folder in a folder, in order of name, with the length and time of writing of each file.
    /// None if the folder is not there.
    /// </summary>
    /// <param name="root">The folder.</param>
    /// <param name="name">What it is called in the lines.</param>
    /// <exception cref="IOException">The folder could not be listed.</exception>
    public static IEnumerable<string> Describe(string root, string name) => List(root, live: true) is not { } tree
        ? []
        : tree.Entries.Select(e => Describe(e.Value, Path.Combine(name, e.Key)))
            .Concat(tree.Unreached.Select(u => Path.Combine(name, u) + "|?")).Order(StringComparer.OrdinalIgnoreCase)
            .Prepend(name);

    /// <summary>The line for a file, or the name alone for a folder.</summary>
    /// <param name="entry">The file or folder.</param>
    /// <param name="name">What it is called in the line.</param>
    public static string Describe(FileSystemInfo entry, string name)
    {
        // Asked of the file itself: a folder's list can be behind for a file that is held open.
        entry.Refresh();
        return entry is FileInfo { Exists: true } file
            ? string.Create(CultureInfo.InvariantCulture, $"{name}|{file.Length}|{file.LastWriteTimeUtc.Ticks}")
            : name;
    }

    // What is in a folder, by path within it, each folder before what it holds; and the folders in it that are there
    // and could not be listed, which are not among the entries. Of these, some are links that are never followed.
    private sealed record Tree(
        Dictionary<string, FileSystemInfo> Entries, HashSet<string> Unreached, HashSet<string> Refused)
    {
        // The name is of a folder that could not be listed, or of something in one.
        public bool IsUnreached(string name) => Unreached.Any(u =>
            name.StartsWith(u, StringComparison.OrdinalIgnoreCase)
            && (name.Length == u.Length || name[u.Length] == Path.DirectorySeparatorChar));
    }

    // Null if the folder is not there. One that is there and cannot be listed throws: it must never be taken for an
    // empty one. In the live folder that is so of the folder itself only, and those within it are noted. With the real
    // path of a folder that is no part of it, links that meet that folder are refused.
    private static Tree? List(string root, bool live, string? apart = null)
    {
        var tree = new Tree(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase),
            new(StringComparer.OrdinalIgnoreCase));
        FileSystemInfo[] top;
        try
        {
            top = new DirectoryInfo(root).GetFileSystemInfos();
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OutOfReachException($"{root} cannot be listed: {e.Message}", e);
        }
        Add(top);
        return tree;

        void Add(FileSystemInfo[] inside)
        {
            foreach (var entry in inside.Where(e => !live || !BeingWritten(e)))
            {
                var name = Path.GetRelativePath(root, entry.FullName);
                if (live && entry is DirectoryInfo link && IsLink(link) && MayFollow(root, name, apart) is var may
                    && may != true)
                {
                    tree.Unreached.Add(name);
                    if (may == false) tree.Refused.Add(name);
                    continue;
                }
                FileSystemInfo[] within = [];
                if (entry is DirectoryInfo sub && (live || !IsLink(sub)))
                {
                    try
                    {
                        within = sub.GetFileSystemInfos();
                    }
                    catch (Exception e) when (live && e is IOException or UnauthorizedAccessException)
                    {
                        tree.Unreached.Add(name);
                        continue;
                    }
                }
                tree.Entries[name] = entry;
                Add(within);
            }
        }
    }

    // False if a link leads to a folder that it is in, or to one above that; null if where it leads cannot be told. One
    // such link would be followed as deep as Windows allows, and two would never be done with. The folders it is in are
    // those on the way to it from the root, and other links may have been followed on that way: each is compared by
    // where it really is. False too for one that meets the folder set apart: the sets, which would be copied into
    // themselves.
    private static bool? MayFollow(string root, string link, string? apart)
    {
        if (RealPath(Path.Combine(root, link)) is not { } target) return null;
        if (apart is not null && (IsWithin(target, apart) || IsWithin(apart, target))) return false;
        for (var name = Path.GetDirectoryName(link); name is not null; name = Path.GetDirectoryName(name))
        {
            if (RealPath(Path.Combine(root, name)) is not { } place) return null;
            if (IsWithin(place, target)) return false;
        }
        return true;
    }

    // Of real paths. A folder is within itself.
    private static bool IsWithin(string path, string folder) =>
        (path + '\\').StartsWith(folder + '\\', StringComparison.OrdinalIgnoreCase);

    // Where a folder is once every link in its path has been followed, in the form Windows gives all such paths and
    // without a separator at the end. Null if it cannot be opened.
    private static string? RealPath(string folder)
    {
        const uint readAttributes = 0x80;
        const uint shareAll = 7;
        const uint openExisting = 3;
        const uint folderToo = 0x02000000; // FILE_FLAG_BACKUP_SEMANTICS, without which no folder is opened
        folder = Path.GetFullPath(folder);
        // The prefix lets the path be a long one.
        using var handle = CreateFile(folder.StartsWith(@"\\", StringComparison.Ordinal) ? folder : @"\\?\" + folder,
            readAttributes, shareAll, 0, openExisting, folderToo, 0);
        if (handle.IsInvalid) return null;
        var path = new char[short.MaxValue];
        var length = GetFinalPathNameByHandle(handle, path, (uint)path.Length, 0);
        return length == 0 || length >= path.Length ? null : new string(path, 0, (int)length).TrimEnd('\\');
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW",
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(
        SafeFileHandle handle, [Out] char[] path, uint size, uint flags);

    /// <summary>
    /// True for a file that Windows lets nobody like this program read, and not for one that another program holds.
    /// </summary>
    /// <param name="file">The full path of the file.</param>
    public static bool IsRefused(string file)
    {
        try
        {
            using var opened = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>True for a link, whether or not what it points at is there; false if there is nothing.</summary>
    /// <param name="entry">The file or folder.</param>
    public static bool IsLink(FileSystemInfo entry) =>
        (int)entry.Attributes != -1 && entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>True for a link to a folder that is not there, or that cannot be opened.</summary>
    /// <param name="path">The full path of the link.</param>
    public static bool IsLinkToNowhere(string path) =>
        IsLink(new DirectoryInfo(path)) && RealPath(path) is null;

    private static bool BeingWritten(FileSystemInfo entry) =>
        entry.Name.StartsWith(Part, StringComparison.OrdinalIgnoreCase)
        || (entry is FileInfo && entry.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

    private static bool Same(Tree one, Tree? other) =>
        other is not null && one.Unreached.SetEquals(other.Unreached)
        && one.Entries.Count == other.Entries.Count && one.Entries.Keys.All(other.Entries.ContainsKey);

    // False if a file had gone when its turn came.
    private static bool CopyAll(
        Dictionary<string, FileSystemInfo> wanted, string target, Action changing, Action<string>? unread)
    {
        var all = true;
        MakeFolder(target, changing);
        foreach (var (name, entry) in wanted)
        {
            var to = Path.Combine(target, name);
            if (entry is FileInfo file) all &= Copy(file, to, changing, unread);
            else MakeFolder(to, changing);
        }
        return all;
    }

    private static void MakeFolder(string path, Action changing)
    {
        var link = IsLink(new DirectoryInfo(path));
        if (Directory.Exists(path) && !link) return;
        changing();
        // A link, or a file where the source has a folder.
        if (link || File.Exists(path)) Remove(path);
        Directory.CreateDirectory(path);
    }

    /// <summary>
    /// Deletes a file, or a folder with all that is in it, read-only or not. A link is itself removed, there or in the
    /// folder, and what it points at is left alone. Does nothing if there is nothing.
    /// </summary>
    /// <param name="path">What to delete.</param>
    /// <exception cref="IOException">Something could not be deleted; the rest may be gone.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static void Remove(string path)
    {
        FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if ((int)entry.Attributes != -1) Remove(entry);
    }

    private static void Remove(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo folder && !IsLink(folder))
            foreach (var inside in folder.GetFileSystemInfos()) Remove(inside);
        RemoveOne(entry);
    }

    // An empty folder, a file or a link.
    private static void RemoveOne(FileSystemInfo entry)
    {
        MakeWritable(entry);
        entry.Delete();
    }

    /// <summary>Lets a read-only file or folder be replaced or deleted. Does nothing if it is not there.</summary>
    /// <param name="entry">The file or folder; of a link, the link itself.</param>
    public static void MakeWritable(FileSystemInfo entry)
    {
        if ((int)entry.Attributes != -1 && entry.Attributes.HasFlag(FileAttributes.ReadOnly))
            entry.Attributes &= ~FileAttributes.ReadOnly;
    }

    private static bool IsSame(FileInfo from, FileInfo there)
    {
        // Asked of the file itself: a folder's list can be behind for a file that is held open.
        from.Refresh();
        return from.Exists && there.Exists && !IsLink(there) && from.Length == there.Length
               && from.LastWriteTimeUtc == there.LastWriteTimeUtc;
    }

    // False if the file has gone. One that is there and cannot be read is told of, and what is at the target stays;
    // with nobody to tell, that is thrown.
    private static bool Copy(FileInfo from, string to, Action changing, Action<string>? unread)
    {
        var there = new FileInfo(to);
        if (IsSame(from, there)) return true;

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
        catch (Exception e) when (unread is not null && e is IOException or UnauthorizedAccessException)
        {
            unread(from.FullName);
            return true;
        }
        catch (UnauthorizedAccessException e)
        {
            throw new OutOfReachException(e.Message, e);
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
                    if (!CopyContent(source, copy, orFail: unread is null)) throw new UnreadException();
                    // On the disk before it has its name: an empty file with the right length and time would stay.
                    copy.Flush(flushToDisk: true);
                    File.SetLastWriteTimeUtc(copy.SafeFileHandle, written);
                }
                // A link, or a folder where the source has a file.
                if (IsLink(there) || Directory.Exists(to)) Remove(to);
                MakeWritable(new FileInfo(to));
                File.Move(part, to, overwrite: true);
            }
            catch (UnreadException)
            {
                TryDelete(part);
                unread!(from.FullName);
            }
            catch
            {
                TryDelete(part);
                throw;
            }
        }
        return true;
    }

    private sealed class UnreadException : Exception;

    // False if the source cannot be read to its end. What goes wrong with the copy is always thrown.
    private static bool CopyContent(FileStream source, FileStream copy, bool orFail)
    {
        var buffer = new byte[81920];
        while (true)
        {
            int read;
            try
            {
                read = source.Read(buffer);
            }
            catch (IOException) when (!orFail)
            {
                return false;
            }
            if (read == 0) return true;
            copy.Write(buffer, 0, read);
        }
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
    private static void RemoveOthers(string target, Tree wanted, Action changing)
    {
        if (List(target, live: false) is not { } held) return;
        foreach (var (name, entry) in held.Entries.Reverse())
        {
            if (wanted.Entries.ContainsKey(name) || wanted.IsUnreached(name)) continue;
            changing();
            RemoveOne(entry);
        }
    }
}
