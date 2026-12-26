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

namespace GS.Mounts.Infrastructure.Support;

/// <summary>
/// Puts a copy of the settings, the sites, the curves and the models over the live ones in the data folder, all of it
/// or none, however it is stopped.
/// <para>
/// All the work is done in one folder in the data folder, <c>.gsmounts-put-..</c>, so that each step is one rename on
/// one drive. What is to go in is first copied to <c>new</c> there, what it replaces of the two files to <c>was</c>,
/// and a list of all that was copied is written. Then <c>old</c> is made, which says that the live files may be part
/// replaced: the live folders go out to it, those of the set go in, then the sites, and the settings last. So with no
/// <c>old</c> nothing live has been touched; with <c>old</c>, and the settings still in <c>new</c>, all is to be put
/// back; and once the settings have left <c>new</c> everything is in place, and only tidying is left.
/// </para>
/// </summary>
/// <param name="data">The data folder.</param>
/// <param name="patiently">Does something that a file held for a moment may stop, as often as that is worth.</param>
/// <param name="log">Takes what happened; true marks a failure.</param>
internal sealed class LivePlacement(string data, Action<Action> patiently, Action<bool, string> log)
{
    /// <summary>How the name of the folder of the work begins.</summary>
    public const string Working = ".gsmounts-put-";

    /// <summary>
    /// How the name begins of a folder that holds what a server wrote among files that were part replaced. It is the
    /// only copy, and is never removed.
    /// </summary>
    public const string Kept = ".gsmounts-kept-";

    private const string New = "new";
    private const string Was = "was";
    private const string Old = "old";
    private const string Between = "between-";
    private const string Copied = "copied.txt";
    private const string Part = "part";
    private const string FolderMark = "|folder";

    /// <summary>
    /// Replaces the live files and folders by those of a set. Curves or models that the set has no folder of go too:
    /// its version had none, and another's are not to be used with its settings. Sites that it does not have are left
    /// as they are. Each file replaced is kept as its <c>.bak</c>; the live folders are deleted, so the caller has a
    /// copy of them, whether the set has them or not. Never throws: a failure is logged.
    /// </summary>
    /// <param name="set">The folder of the set, which is only read.</param>
    /// <returns>False if the live files are not replaced.</returns>
    public bool Put(string set)
    {
        if (!Mend()) return false;
        var work = Path.Combine(data, Working + Guid.NewGuid().ToString("N"));
        try
        {
            CopyIn(set, work);
            Exchange(work);
        }
        catch (Exception e)
        {
            log(true, $"The set in {set} was not put in place: {e.Message}");
            Mend();
            return false;
        }
        Finish(work);
        log(false, $"The set in {set} was put in place");
        return true;
    }

    /// <summary>
    /// Puts right what a stopped <see cref="Put"/> left: the live files are as they were before it, or, if all of the
    /// set was in place, as the set. Never throws: a failure is logged, and the next call tries again.
    /// </summary>
    /// <param name="putAside">
    /// The full path of the folder that this call put aside what was written meanwhile in; null if there was nothing.
    /// </param>
    /// <returns>False if the live files may still be part replaced.</returns>
    public bool Mend(out string? putAside)
    {
        putAside = null;
        try
        {
            var whole = true;
            foreach (var work in Works())
            {
                whole &= Mend(work, out var kept);
                putAside ??= kept;
            }
            return whole;
        }
        catch (Exception e)
        {
            log(true, $"{data} cannot be looked into: {e.Message}");
            return false;
        }
    }

    /// <summary>The same, for a caller with nobody to tell of what was put aside, which is logged.</summary>
    public bool Mend() => Mend(out _);

    /// <summary>
    /// True while the live files are part replaced, as they stay if a file is held when they are to be put back. They
    /// are then no version's own.
    /// </summary>
    /// <exception cref="IOException">It cannot be told.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public bool IsPartDone() => Works().Any(w => Has(w, Old) && !IsDone(w));

    private string[] Works() => Directory.Exists(data) ? Directory.GetDirectories(data, Working + "*") : [];

    // Asked only while there is an old folder, which is made after the new one is full and goes before it does.
    private static bool IsDone(string work) => !Has(Path.Combine(work, New), VersionFolders.Settings);

    private bool Mend(string work, out string? putAside)
    {
        putAside = null;
        try
        {
            if (!Has(work, Old)) Tidy(work);
            else if (IsDone(work)) Finish(work);
            else putAside = Undo(work);
            return true;
        }
        catch (Exception e)
        {
            log(true, $"The live settings, curves and models are part replaced and could not be put back: {e.Message}");
            return false;
        }
    }

    // Nothing live is changed.
    private void CopyIn(string set, string work)
    {
        var made = Path.Combine(work, New);
        var was = Path.Combine(work, Was);
        Directory.CreateDirectory(made);
        Directory.CreateDirectory(was);
        foreach (var name in VersionFolders.Placed)
        {
            // Without settings there is no set, and the copy fails.
            if (name != VersionFolders.Settings && !Has(set, name)) continue;
            var live = Path.Combine(data, name);
            patiently(() => Copy(Path.Combine(set, name), Path.Combine(made, name)));
            if (!Has(data, name)) continue;
            patiently(() => Copy(live, Path.Combine(was, name)));
            // To be as it was if it is put back.
            if (IsReadOnly(live)) MakeReadOnly(Path.Combine(was, name));
        }
        foreach (var tree in VersionFolders.Trees.Where(t => Has(set, t)))
        {
            patiently(() => FolderMirror.Update(Path.Combine(set, tree), Path.Combine(made, tree), () => { },
                folder => throw new IOException($"{folder} cannot be reached")));
            // The mirror takes a folder that has gone, or a link to nowhere, for no difference.
            if (!Has(set, tree) || !Has(made, tree))
                throw new IOException($"{Path.Combine(set, tree)} cannot be reached");
        }
        using var list = new FileStream(Path.Combine(work, Copied), FileMode.CreateNew, FileAccess.Write);
        using (var writer = new StreamWriter(list, leaveOpen: true))
            foreach (var line in Lines(made)) writer.WriteLine(line);
        list.Flush(flushToDisk: true);
    }

    // On the disk before it is put in place, so that a power cut leaves no empty file under a good name.
    private static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var copy = new FileStream(to, FileMode.Create, FileAccess.Write);
        source.CopyTo(copy);
        copy.Flush(flushToDisk: true);
        File.SetLastWriteTimeUtc(copy.SafeFileHandle, File.GetLastWriteTimeUtc(source.SafeFileHandle));
    }

    private void Exchange(string work)
    {
        var made = Path.Combine(work, New);
        var old = Path.Combine(work, Old);
        // Every live folder goes, though the set has none to put there.
        var going = VersionFolders.Trees.Where(t => Has(data, t)).ToArray();
        var coming = VersionFolders.Trees.Where(t => Has(made, t)).ToArray();
        // One that cannot be listed was not copied to a version's folder either, and is not to be deleted.
        foreach (var tree in going) Lines(Path.Combine(data, tree));

        Directory.CreateDirectory(old);
        // All out before any goes in: a curve held open is met while what is in place is still the old.
        foreach (var tree in going) Move(tree, data, old);
        foreach (var tree in coming) Move(tree, made, data);
        // The settings last. Each is one rename, with no moment when there is no file.
        foreach (var name in VersionFolders.Placed.Where(n => Has(made, n)))
            Replace(Path.Combine(made, name), Path.Combine(data, name));
    }

    // Everything is in place. The new folder goes last, as without it the old one would say nothing.
    private void Finish(string work)
    {
        var was = Path.Combine(work, Was);
        if (Directory.Exists(was))
            foreach (var name in VersionFolders.Placed)
                Attempt($"keeping {name}.bak", () =>
                {
                    var kept = Path.Combine(data, name + ".bak");
                    if (!Has(was, name)) return;
                    Replace(Path.Combine(was, name), kept);
                    // A save could not write over it.
                    FolderMirror.MakeWritable(new FileInfo(kept));
                });
        Attempt("removing what was replaced", () =>
        {
            patiently(() => FolderMirror.Remove(was));
            patiently(() => FolderMirror.Remove(Path.Combine(work, Old)));
            patiently(() => FolderMirror.Remove(work));
        });
    }

    // The settings have not been replaced. Each step can be stopped, and the next call goes on from there.
    // Returns the folder that what was written meanwhile was put aside in, if anything was.
    private string? Undo(string work)
    {
        var made = Path.Combine(work, New);
        var old = Path.Combine(work, Old);
        var was = Path.Combine(work, Was);
        var copied = File.ReadAllLines(Path.Combine(work, Copied)).ToHashSet(StringComparer.Ordinal);
        bool InPlace(string name) =>
            copied.Any(l => l.StartsWith(name + '|', StringComparison.Ordinal)) && !Has(made, name) && Has(data, name);

        // The folders first: a live file that cannot be read for now stops what comes after it.
        foreach (var tree in VersionFolders.Trees)
        {
            if (InPlace(tree)) Move(tree, data, made);
            if (!Has(old, tree)) continue;
            if (Has(data, tree))
            {
                // Made by a server that ran before this was put right, where the folder was missing: it was out, or
                // the set has none.
                Move(tree, data, MakeBetween(work));
            }
            Move(tree, old, data);
        }
        foreach (var name in VersionFolders.Placed)
            if (Has(was, name)) PutBack(name, work);
            else if (InPlace(name)) Move(name, data, made);
        foreach (var name in VersionFolders.Placed.Where(n => Has(was, n) && Has(data, n)))
            if (IsReadOnly(Path.Combine(was, name)))
                MakeReadOnly(Path.Combine(data, name));

        // A server that ran before this was put right may have written among the new files, and that is nowhere else.
        if (Directory.GetDirectories(work, Between + "*").Prepend(made).SelectMany(Lines)
            .Any(l => !l.EndsWith(FolderMark, StringComparison.Ordinal) && !copied.Contains(l)))
        {
            var kept = Path.GetFullPath(Path.Combine(data, Kept + Guid.NewGuid().ToString("N")));
            patiently(() => Directory.Move(work, kept));
            log(true, $"The live files were part replaced and are put back. What was written meanwhile is in {kept}");
            return kept;
        }
        patiently(() => Directory.Delete(old));
        Tidy(work);
        log(false, "The live files were part replaced and are put back");
        return null;
    }

    // A live file is made again what it was before the put, if it is not. What is there instead, the set's or one that
    // a server wrote meanwhile, is copied aside first. The live file is replaced in one rename, and what it was stays
    // in the work: with no moment without a file, no version that starts then takes an old backup for it.
    private void PutBack(string name, string work)
    {
        var live = Path.Combine(data, name);
        var was = Path.Combine(work, Was, name);
        var part = Path.Combine(work, Part);
        if (Has(data, name))
        {
            var same = false;
            patiently(() => same = IsSame(live, was));
            if (same) return;
            patiently(() => Copy(live, part));
            var aside = Path.Combine(MakeBetween(work), name);
            patiently(() => File.Move(part, aside));
        }
        patiently(() => Copy(was, part));
        Replace(part, live);
    }

    // By what is in them: the set's file can have the length and the time of the live one.
    private static bool IsSame(string one, string other) =>
        File.ReadAllBytes(one).AsSpan().SequenceEqual(File.ReadAllBytes(other));

    private static string MakeBetween(string work) =>
        Directory.CreateDirectory(Path.Combine(work, Between + Guid.NewGuid().ToString("N"))).FullName;

    // What is in a folder, a line for each with what would show that it has been written to. Links are not followed.
    private static List<string> Lines(string root)
    {
        var lines = new List<string>();
        if (!FolderMirror.IsLink(new DirectoryInfo(root))) Add(new DirectoryInfo(root));
        return lines;

        void Add(DirectoryInfo folder)
        {
            foreach (var entry in folder.GetFileSystemInfos())
            {
                var name = Path.GetRelativePath(root, entry.FullName);
                if (FolderMirror.IsLink(entry)) lines.Add(name + "|link");
                else if (entry is DirectoryInfo sub)
                {
                    lines.Add(name + FolderMark);
                    Add(sub);
                }
                else
                    lines.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{name}|{((FileInfo)entry).Length}|{entry.LastWriteTimeUtc.Ticks}"));
            }
        }
    }

    // Of the entry itself, so that a link to nothing is there. A folder that cannot be listed, or is not there, throws:
    // nothing is taken for missing because it could not be seen.
    private static bool Has(string folder, string name) =>
        new DirectoryInfo(folder).GetFileSystemInfos()
            .Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // A file or a folder; a link goes itself, and not what it points at.
    private void Move(string name, string from, string to) =>
        patiently(() => Directory.Move(Path.Combine(from, name), Path.Combine(to, name)));

    private void Replace(string from, string to) => patiently(() =>
    {
        FolderMirror.MakeWritable(new FileInfo(to));
        File.Move(from, to, overwrite: true);
    });

    private static bool IsReadOnly(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

    private static void MakeReadOnly(string path) =>
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

    private void Tidy(string work) =>
        Attempt("removing copies that are not needed", () => patiently(() => FolderMirror.Remove(work)));

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            log(true, $"Error {what}: {e.Message}");
        }
    }
}
