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
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>A version's newest set, found to be one that can be used.</summary>
/// <param name="Version">The version it is of.</param>
/// <param name="Folder">The full path of the version's folder, which holds the set.</param>
/// <param name="Number">Its number; 0 if its manifest does not say.</param>
/// <param name="SavedUtc">When it was last written.</param>
public sealed record KeptSet(BuildVersion Version, string Folder, int Number, DateTimeOffset SavedUtc);

/// <summary>Where the bringing forward of another version's set to a version whose folder was deleted stands.</summary>
public enum ForwardState
{
    /// <summary>There is no other version's set.</summary>
    None,

    /// <summary>It is in place.</summary>
    Done,

    /// <summary>It is this version's newest set, and the live files are filed: it is to be put in place.</summary>
    Ready,

    /// <summary>It could not be got ready, and is to be tried again at the next start.</summary>
    Failed
}

/// <summary>Another version's set that is being brought forward.</summary>
/// <param name="State">Where that stands.</param>
/// <param name="From">The set it comes from; null if there is none, or it cannot be told.</param>
/// <param name="KeptIn">When it is ready, the full path of the folder that the live files are kept in.</param>
public sealed record Forward(ForwardState State, KeptSet? From = null, string? KeptIn = null);

/// <summary>What becomes of a version's own set that was not put in place.</summary>
public enum OwnSet
{
    /// <summary>The version has none.</summary>
    None,

    /// <summary>It is the same as the live files, curves and models too: it is not kept apart.</summary>
    Same,

    /// <summary>It is kept until the user deletes it.</summary>
    Kept,

    /// <summary>All that is in it is in a set that was kept so before: it is not kept again.</summary>
    KeptBefore,

    /// <summary>
    /// It could not be compared with the live files. The first write does that, and keeps it unless it is the same;
    /// <see cref="VersionFolders.TellOfKept"/> tells of it then.
    /// </summary>
    Unsure
}

/// <summary>
/// The copies of the settings kept for each version of this program (docs/specs/settings-backups.md): one folder for
/// each version in <c>BackupSettings</c> in the data folder, holding that version's newest set and, in
/// <c>Earlier</c>, the five before it by number. Two kinds are kept there beside the five until the user deletes them:
/// the files that were live when a folder was begun again after the user deleted it, and a version's own set that was
/// not put in place when that version ran after another (<see cref="SetApart"/>). A set is the settings, the sites, a
/// manifest and the PEC curves and pointing models. It is complete, the access code's hash included, so these folders
/// are not for handing over. Safe for use by several threads.
/// <para>
/// A new set is built in a <c>.tmp-</c> folder and then takes the place of the newest in steps, each of which is one
/// rename. The newest set's parts go out to <c>.leaving</c>; that folder is renamed <c>.left</c> once it has them all;
/// the new parts go in; and <c>.left</c> is then filed in <c>Earlier</c> or removed. While there is a <c>.leaving</c>,
/// the parts still in place are the old ones. While there is a <c>.left</c>, they are the new ones. So whatever
/// stops it part way, <see cref="PutRight"/> can tell which is which, and puts the old set back whole.
/// </para>
/// <para>
/// A newest set that keeps its number has its curves and models brought up to date where they are, file by file, and
/// then its three files replaced in the same steps through folders of other names, <c>.leaving-files</c> and
/// <c>.left-files</c>, which say that the curves and models in place are not part of the exchange.
/// </para>
/// <para>
/// A set is put back over the live files by <see cref="LivePlacement"/>.
/// </para>
/// </summary>
public sealed class VersionFolders
{
    /// <summary>The folder's name in the data folder.</summary>
    public const string Name = "BackupSettings";

    /// <summary>
    /// The sets kept for a version besides its newest, not counting one that <see cref="BeginAgain"/> made of the live
    /// files or that was <see cref="SetApart"/>.
    /// </summary>
    public const int KeptEarlier = 5;

    // The trigger in the manifest of the set of the files that were live when their version's folder was found deleted.
    // It is the only copy of their curves and models, so no later set takes its place. It is read from sets written by
    // earlier versions, and must never change.
    private const string FolderDeleted = "folder-deleted";

    // The trigger given to a version's own set that was not put in place, when it is filed. It too may be the only copy
    // of its curves and models, is read from sets written by earlier versions, and must never change.
    private const string NotPutBack = "not-put-back";

    internal const string Settings = "settings.json";
    internal const string Sites = "sites.json";
    private const string About = "manifest.json";
    private const string PartSet = ".tmp-";

    // There from the first change to a set's curves or models until its manifest has the time of it.
    private const string Behind = ".updating";

    // There while the newest set is still to be set apart, in this run or a later one. It holds the number of that set,
    // 0 if it has none that can be read, and nothing if a file was held and it could not be told: it is then for
    // whatever set is there. A set with another number than the mark's came after the one it was for. So the number the
    // set was filed under is written in a mark that cannot be removed. After the number is a word if it is decided that
    // the set is kept, which the user has been told; without it, a set that proves to be the same as the live files is
    // not. The name must never change.
    private const string Apart = ".set-apart";
    private const string Decided = "kept";

    // There while the newest set is another version's, brought forward after the user deleted the folder, and is still
    // to be put in place. It holds the number the set has here, the name of the folder it came from and when it was
    // last saved there. If the newest set has another number the live files have been kept since, and it is to be
    // brought forward again. The other file says that this one, though still there, is done with. Neither name must
    // ever change.
    private const string ToForward = ".bring-forward";
    private const string Forwarded = ".brought-forward";

    // Beside the versions' folders, for a mark that could not be written in one: on each line the name of the folder, a
    // bar and what the mark would hold.
    private const string ApartList = "set-apart.txt";

    // The highest number believed: one above it was not given by this program, and could leave no next number.
    private const int HighestNumber = 1_000_000_000;

    // An antivirus or a backup holds a file for a moment, and a folder cannot be renamed while a file in it is held:
    // how often to try again, and how long to wait between.
    private const int Tries = 10;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    // For how long the live files are tried to be filed at a change of version, from the first failure.
    private static readonly TimeSpan FilingTime = TimeSpan.FromSeconds(2);

    // What a set is made of. The folders have the names they have in the data folder.
    internal static readonly string[] Trees = ["Pec", "PointingModels"];
    private static readonly string[] Files = [Settings, Sites, About];
    private static readonly string[] Parts = [.. Files, .. Trees];

    // The files of a set that are put back over the live ones, in that order.
    internal static readonly string[] Placed = [Sites, Settings];

    // The two exchanges a set can be part way through: the whole of it, or its files alone.
    private sealed record Exchange(string Leaving, string Left, string[] Parts);

    private static readonly Exchange Whole = new(".leaving", ".left", Parts);
    private static readonly Exchange FilesOnly = new(".leaving-files", ".left-files", Files);

    // As JsonStore judges a file: one that has a name twice in an object is damaged.
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    private readonly string _data;
    private readonly SnapshotEnvironment _environment;
    private readonly Action<bool, string> _log;
    private readonly TimeProvider _time;
    private readonly int _settingsSchema;
    private readonly int _sitesSchema;
    private readonly LivePlacement _live;
    private readonly Lock _gate = new();
    // The folders written to by this object, for when the list of them has been deleted too.
    private readonly HashSet<string> _written = new(StringComparer.OrdinalIgnoreCase);
    // The live files and folders said to be out of reach, while they are.
    private readonly HashSet<string> _saidUnreached = new(StringComparer.OrdinalIgnoreCase);
    // The folders whose newest set the next write is to set apart, for when that could not be marked on the disk; true
    // if it is decided that the set is kept.
    private readonly Dictionary<string, bool> _apart = new(StringComparer.OrdinalIgnoreCase);
    // The folders whose mark on the disk has been seen to, though it may still be there.
    private readonly HashSet<string> _seenTo = new(StringComparer.OrdinalIgnoreCase);
    // The sets found by a write to be ones that are kept, each with its version and its path in the data folder, while
    // there is nobody to tell.
    private readonly List<(BuildVersion Version, string Path)> _untold = [];
    private Action<BuildVersion, string>? _tellOfKept;
    private bool _saidNewer;
    private bool _saidDeleted;
    // There while live files are filed at a change of version.
    private Filing? _filing;

    // The new set is built in the one folder at each try, so that what has been copied is not copied again.
    private sealed class Filing(string part)
    {
        public string Part => part;
        public Exception? Failure { get; set; }
        public long? FailedAt { get; set; }
    }

    /// <summary>The sets of a data folder's settings.</summary>
    /// <param name="dataFolder">The folder of settings.json, sites.json, Pec and PointingModels.</param>
    /// <param name="environment">For the manifest.</param>
    /// <param name="settingsSchema">The format of settings.json this build writes.</param>
    /// <param name="sitesSchema">The format of sites.json this build writes.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    /// <param name="time">The clock.</param>
    public VersionFolders(
        string dataFolder, SnapshotEnvironment environment, int settingsSchema, int sitesSchema,
        Action<bool, string> log, TimeProvider? time = null)
    {
        _data = dataFolder;
        _environment = SetContents.Forgiving(environment, log);
        _settingsSchema = settingsSchema;
        _sitesSchema = sitesSchema;
        _log = log;
        _time = time ?? TimeProvider.System;
        Root = Path.Combine(dataFolder, Name);
        _live = new LivePlacement(dataFolder, Patiently, log);
    }

    /// <summary>The folder that holds a folder for each version.</summary>
    public string Root { get; }

    // Waits before a rename is tried again. A test can let go of a held file here instead.
    internal Action Pause { get; init; } = () => Thread.Sleep(Between);

    // Called before each thing on the disk that a held file may stop. A test can take there what a stop would leave.
    internal Action Step { get; init; } = () => { };

    // Deletes the mark of a set to be set apart. A test can refuse it.
    internal Action<string> DeleteMark { get; init; } = File.Delete;

    /// <summary>A version's folder, which may not be there.</summary>
    /// <param name="version">The version.</param>
    public string FolderOf(BuildVersion version) => Path.Combine(Root, version.FolderName);

    // The names of the folders a set has been written to, one on a line.
    private string WrittenList => Path.Combine(Root, "written.txt");

    /// <summary>
    /// Writes the live settings, sites, curves and models as a version's newest set. If a setting or a site differs
    /// from the newest set there, that set is kept in <c>Earlier</c> and the new one has the next number. If only the
    /// server's own notes, curves or models differ, the newest set is brought up to date and keeps its number. A newest
    /// set that is damaged is kept in <c>Earlier</c> too, and a new one follows it. Never throws: a failure is logged
    /// and leaves the newest set usable, with the number it had.
    /// </summary>
    /// <param name="version">The version whose set it is.</param>
    /// <param name="trigger">Why it is written, for the manifest.</param>
    /// <param name="own">
    /// The version is the running one. Then nothing is written while the live files are in a format this build cannot
    /// save, nor to a folder that has been deleted since it was written, and a newest set with another version's line
    /// counts as damaged. False files the live files to the version that wrote them, whose set is not judged so.
    /// </param>
    /// <returns>True if the newest set is now as the live files are.</returns>
    public bool Write(BuildVersion version, string trigger, bool own = true) => Write(version, trigger, own, out _);

    /// <summary>The same, telling a set that could not be written from one that there is no call to write.</summary>
    /// <param name="version">The version whose set it is.</param>
    /// <param name="trigger">Why it is written, for the manifest.</param>
    /// <param name="own">The version is the running one.</param>
    /// <param name="failed">
    /// It should have been written and could not be, or it was and some of the curves or models cannot be read: of
    /// those it has what the set before had. Each is logged as a failure.
    /// </param>
    /// <returns>True if the newest set is now as the live files are, but for what cannot be reached.</returns>
    public bool Write(BuildVersion version, string trigger, bool own, out bool failed)
    {
        lock (_gate)
        {
            var written = TryWrite(version, trigger, own, out var failures);
            foreach (var failure in failures) _log(true, failure);
            failed = failures.Length > 0 || (written && own && _saidUnreached.Count > 0);
            return written;
        }
    }

    /// <summary>
    /// Files the live files to the version that wrote them, for a change of version: <see cref="Write"/> for a version
    /// that is not the running one. A file held is waited for, for about two seconds in all; what waiting does not
    /// mend, as a folder that cannot be listed, fails it at once. Never throws: a failure is logged, once.
    /// </summary>
    /// <param name="was">The version that wrote the live files.</param>
    /// <returns>True if the newest set of that version is now as the live files are, with nothing left out.</returns>
    public bool FileLive(BuildVersion was) => FileLive(was, null);

    private bool FileLive(BuildVersion was, Missed? missed)
    {
        lock (_gate)
        {
            var filing = new Filing(Path.Combine(FolderOf(was), PartSet + Guid.NewGuid().ToString("N")));
            _filing = filing;
            try
            {
                for (var attempt = 1;; attempt++)
                {
                    missed?.Clear();
                    if (TryWrite(was, "version-change", own: false, out var failures, missed)) return true;
                    if (attempt == Tries || !IsWorthWaiting(filing.Failure))
                    {
                        foreach (var failure in failures) _log(true, failure);
                        return false;
                    }
                    Pause();
                }
            }
            finally
            {
                _filing = null;
                if (Directory.Exists(filing.Part))
                    Attempt("removing a part set", () => FolderMirror.Remove(filing.Part));
            }
        }
    }

    // Only a file, or a file in a folder, that is held for a moment; and only so long.
    private bool IsWorthWaiting(Exception? failure)
    {
        // Access denied, a sharing violation or a lock.
        var held = failure is UnauthorizedAccessException
                   || (failure is IOException and not OutOfReachException
                       && (failure.HResult & 0xFFFF) is 5 or 32 or 33);
        if (!held) return false;
        _filing!.FailedAt ??= _time.GetTimestamp();
        return _time.GetElapsedTime(_filing.FailedAt.Value) < FilingTime;
    }

    /// <summary>
    /// Has the next <see cref="Write"/> to the running version's folder, in this run or a later one, file its newest
    /// set in <c>Earlier</c> and not bring it up to date: that set was not put in place, so the live files are
    /// another's, though the settings may be the same. Filed so, it is never removed by this program. That is not done
    /// with a set that is the same as the live files, curves and models too, nor with one of which all is in a set that
    /// was filed so before, but for the server's own notes: there is nothing to lose. If this cannot be marked on the disk, the set is copied to
    /// <c>Earlier</c> at once. Never throws: a failure is logged.
    /// </summary>
    /// <param name="version">The running version.</param>
    /// <param name="decide">
    /// A set that cannot be compared with the live files now is kept in any case, for a caller that tells the user so.
    /// </param>
    /// <param name="number">
    /// The number that it will have in <c>Earlier</c>, or that the one that has all of it has there; null if the
    /// version has no set or the number cannot be told.
    /// </param>
    public OwnSet SetApart(BuildVersion version, bool decide, out int? number)
    {
        lock (_gate)
        {
            var folder = FolderOf(version);
            number = null;
            var found = OwnSet.Unsure;
            var mark = "";
            try
            {
                // A run that was stopped may have left its parts elsewhere in the folder.
                PutRight(folder);
                if (PartsIn(folder).Count == 0) return OwnSet.None;
                // The rest of the set may be held or damaged: only its number is wanted.
                var has = NumberIn(folder);
                number = NumberInEarlier(folder, has);
                mark = (has ?? 0).ToString(CultureInfo.InvariantCulture);
                found = Compared(folder, version, ref number);
            }
            catch (Exception e)
            {
                _log(true, $"The number of the newest set of {version} cannot be read: {e.Message}");
            }
            if (found is OwnSet.Same or OwnSet.KeptBefore) return found;
            if (decide) found = OwnSet.Kept;
            var kept = found == OwnSet.Kept;
            _apart[version.FolderName] = kept;
            _seenTo.Remove(version.FolderName);
            if (kept) mark += " " + Decided;
            try
            {
                WriteOver(folder, Apart, stream => stream.Write(Encoding.ASCII.GetBytes(mark)));
                _log(false, $"The set in {folder} was not put in place. It is to be kept in Earlier until you delete "
                            + "it");
            }
            catch (Exception e)
            {
                _log(true, $"The set in {folder}, which was not put in place, could not be marked as one to be kept: "
                           + e.Message);
                if (FileNow(version, folder, number, mark)) return OwnSet.Kept;
                MarkElsewhere(version, folder, mark);
            }
            return found;
        }
    }

    /// <summary>
    /// Has it told when a <see cref="Write"/> keeps a set of which <see cref="SetApart"/> could not tell whether it is
    /// to be kept: at once of those kept already, and then of each as it is filed, while the write goes on.
    /// </summary>
    /// <param name="tell">Is given the version whose set it is, and where it is within the data folder.</param>
    public void TellOfKept(Action<BuildVersion, string> tell)
    {
        lock (_gate)
        {
            _tellOfKept = tell;
            foreach (var (version, path) in _untold) tell(version, path);
            _untold.Clear();
        }
    }

    // What an own set is beside the live files as they are now.
    private OwnSet Compared(string folder, BuildVersion version, ref int? number)
    {
        var found = OwnSet.Unsure;
        try
        {
            var newest = Newest(folder, version)!;
            if (KeptBefore(folder, newest) is { } before)
            {
                number = before;
                found = OwnSet.KeptBefore;
            }
            if (_live.IsPartDone() || LiveOnce(Settings) is not { } settings) return found;
            if (IsAsLive(folder, settings, LiveOnce(Sites), newest)) found = OwnSet.Same;
            else if (found == OwnSet.Unsure) found = OwnSet.Kept;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Not to be told now.
        }
        return found;
    }

    // Copies the newest set to Earlier, to be kept, when it cannot be marked for the next write. It stays the newest
    // too: it may still be put in place. The next write finds that all of it is kept.
    private bool FileNow(BuildVersion version, string folder, int? number, string mark)
    {
        // The set may be part exchanged, and what is in its place not all of it.
        if (number is null || mark.Length == 0) return false;
        try
        {
            var made = MakeFolder(Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N")));
            foreach (var part in PartsIn(folder))
                FolderMirror.Fill(Path.Combine(folder, part), Path.Combine(made, part),
                    held => throw new OutOfReachException($"{held} cannot be reached"));
            MarkFor(made, NotPutBack);
            var to = Path.Combine(MakeFolder(Path.Combine(folder, "Earlier")),
                number.Value.ToString(CultureInfo.InvariantCulture));
            MoveFolder(made, to);
            _apart.Remove(version.FolderName);
            _log(false, $"The set in {folder} was copied to {to}, and is kept there until you delete it");
            return true;
        }
        catch (Exception e)
        {
            _log(true, $"The set in {folder} could not be copied to Earlier either: {e.Message}");
            return false;
        }
    }

    // In a list outside the version's folder.
    private void MarkElsewhere(BuildVersion version, string folder, string mark)
    {
        try
        {
            SaveList(ApartListed, [.. OthersApart(version), $"{version.FolderName}|{mark}"]);
        }
        catch (Exception e)
        {
            _log(true, $"{ApartListed} could not be written. If nothing is kept in this run, a later one may write "
                       + $"over the set in {folder}: {e.Message}");
        }
    }

    private string ApartListed => Path.Combine(Root, ApartList);

    // The lines of that list that are for other versions.
    private IEnumerable<string> OthersApart(BuildVersion version) =>
        ReadList(ApartListed).Where(l => !IsFor(l, version));

    private static bool IsFor(string line, BuildVersion version) =>
        line.StartsWith(version.FolderName + '|', StringComparison.OrdinalIgnoreCase);

    // The number in Earlier of a set that is kept for good and has all that the newest set has, but for what the server
    // notes for itself: that changes from run to run, and is nothing to go back to. Null if there is none, or if that
    // cannot be told.
    private static int? KeptBefore(string folder, Set newest) => KeptBefore(folder, folder, newest);

    // The same of a set in another folder.
    private static int? KeptBefore(string folder, string of, Set set)
    {
        try
        {
            foreach (var (path, number) in Numbered(folder).OrderByDescending(e => e.Number))
                if (Holds(path, SetContents.Altered.Bookkeeping, of, set, onlyKept: true)) return number;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // As in the comparison.
        }
        return null;
    }

    // Whether a set in Earlier has all that the newest set has, and is one kept for good if only those are asked for.
    // The settings may differ in what is named.
    private static bool Holds(
        string path, SetContents.Altered settingsMayDiffer, string folder, Set newest, bool onlyKept)
    {
        if (newest.Damage is not null) return false;
        try
        {
            return (!onlyKept || TriggerOf(path) is FolderDeleted or NotPutBack)
                   && Newest(path, null) is { Damage: null } kept
                   && SetContents.Compare(newest.Settings, kept.Settings) <= settingsMayDiffer
                   && (newest.Sites is null
                       || SetContents.Compare(newest.Sites, kept.Sites) == SetContents.Altered.Nothing)
                   && Trees.All(t => FolderMirror.Holds(Path.Combine(path, t), Path.Combine(folder, t)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Kept once too often, then, and not once too few.
            return false;
        }
    }

    // Where the live files are among the sets kept for good, or all of them but what the server notes for itself. Null
    // unless they are in a set in Earlier to the letter.
    private string? KeptAsLive(string folder, JsonObject settings, JsonObject? sites)
    {
        foreach (var (path, _) in Numbered(folder).OrderByDescending(e => e.Number))
            try
            {
                if (Newest(path, null) is not { } filed || !IsAsLive(path, settings, sites, filed)) continue;
                if (filed.Trigger is FolderDeleted or NotPutBack) return path;
                if (KeptBefore(folder, path, filed) is { } number)
                    return Path.Combine(folder, "Earlier", number.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Not one that can be counted on, then.
            }
        return null;
    }

    // Removes the sets that turn over and are the same as the newest: a set that waits to be put in place is filed by
    // each run that writes one, and then copied again.
    private void RemoveCopies(string folder)
    {
        if (Newest(folder, null) is not { Damage: null } newest) return;
        foreach (var (path, _) in Numbered(folder))
            Attempt("removing a copy of the newest set", () =>
            {
                if (IsForTheUserToDelete(path) || Newest(path, null) is not { Damage: null } copy
                    || !Holds(path, SetContents.Altered.Nothing, folder, newest, onlyKept: false)
                    || (newest.Sites is null && copy.Sites is not null)
                    || !Trees.All(t => FolderMirror.Holds(Path.Combine(folder, t), Path.Combine(path, t)))) return;
                Remove(folder, path);
            });
    }

    /// <summary>
    /// The running version's newest set has been put in place after all, and is not to be <see cref="SetApart"/>.
    /// </summary>
    /// <param name="version">The running version.</param>
    public void IsInPlace(BuildVersion version)
    {
        lock (_gate)
        {
            Unmark(version);
            EndForward(version);
            // As at a write: there is no more need to keep it.
            var folder = FolderOf(version);
            Attempt("taking back that a set is to be kept", () => Patiently(() =>
            {
                if (TriggerOf(folder) is NotPutBack or FolderDeleted) MarkFor(folder, "version-change");
            }));
        }
    }

    // Whether the newest set is one still to be set apart, and if so whether that is decided or a comparison with the
    // live files is to tell. A mark that is held throws: it cannot be told.
    private bool IsApart(BuildVersion version, string folder, Set newest, out bool decided)
    {
        if (_apart.TryGetValue(version.FolderName, out decided)) return true;
        if (_seenTo.Contains(version.FolderName)) return false;
        var marks = new List<string>();
        var path = Path.Combine(folder, Apart);
        if (File.Exists(path)) Patiently(() => marks.Add(File.ReadAllText(path)));
        Patiently(() => marks.AddRange(ReadList(ApartListed).Where(l => IsFor(l, version))
            .Select(l => l[(version.FolderName.Length + 1)..])));
        var apart = false;
        foreach (var words in marks.Select(m => m.Split(' ')))
        {
            // What is no number was not written whole by this program: the set is kept rather than written over.
            if (int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number != (newest.Number ?? 0)) continue;
            apart = true;
            decided |= words.Length > 1 && words[1] == Decided;
        }
        return apart;
    }

    // With the number of a set just filed, for a mark that cannot be deleted.
    private void Unmark(BuildVersion version, int? filed = null)
    {
        _apart.Remove(version.FolderName);
        _seenTo.Add(version.FolderName);
        if (File.Exists(ApartListed))
            Attempt("removing a mark", () => Patiently(() =>
            {
                var others = OthersApart(version).ToArray();
                if (others.Length == 0) File.Delete(ApartListed);
                else SaveList(ApartListed, others);
            }));
        var path = Path.Combine(FolderOf(version), Apart);
        if (!File.Exists(path)) return;
        Attempt("removing a mark", () =>
        {
            FolderMirror.MakeWritable(new FileInfo(path));
            try
            {
                Patiently(() => DeleteMark(path));
            }
            catch (Exception e) when (filed is not null && e is IOException or UnauthorizedAccessException)
            {
                // Where it is: one that cannot be deleted cannot be replaced either.
                File.WriteAllText(path, filed.Value.ToString(CultureInfo.InvariantCulture));
            }
        });
    }

    // Whether bringing a set up to date with the live files would change nothing in it, by the comparison that does
    // that. What cannot be compared counts as differing. Nothing is changed.
    private bool IsAsLive(string folder, JsonObject settings, JsonObject? sites, Set set)
    {
        if (set.Damage is not null
            || SetContents.Compare(settings, set.Settings) != SetContents.Altered.Nothing
            || SetContents.Compare(sites, set.Sites) != SetContents.Altered.Nothing) return false;
        try
        {
            foreach (var tree in Trees)
            {
                // The comparison takes a live folder that is not there for no difference.
                if (Directory.Exists(Path.Combine(folder, tree)) && !Directory.Exists(Path.Combine(_data, tree)))
                    return false;
                CopyLive(tree, folder, () => throw new IOException("a file differs"), missed: null);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Says in the set's own manifest why it is there. For one to be kept that is before it is filed: once filed it is
    // safe from the next pruning.
    private void MarkFor(string folder, string trigger)
    {
        JsonObject manifest;
        try
        {
            manifest = Read(folder, About) ?? [];
        }
        catch (InvalidDataException)
        {
            // A damaged one has nothing to tell, and could not say this.
            manifest = [];
        }
        manifest["trigger"] = trigger;
        WriteOver(folder, About, stream => WriteTo(stream, manifest));
    }

    // Whole or not at all, and on the disk before it has its name.
    private void WriteOver(string folder, string name, Action<Stream> write)
    {
        var made = Directory.CreateDirectory(Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            using (var stream = new FileStream(Path.Combine(made, name), FileMode.CreateNew, FileAccess.Write))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            var there = Path.Combine(folder, name);
            Patiently(() =>
            {
                FolderMirror.MakeWritable(new FileInfo(there));
                File.Move(Path.Combine(made, name), there, overwrite: true);
            });
        }
        finally
        {
            Attempt("removing a part folder", () => FolderMirror.Remove(made));
        }
    }

    // One try. What went wrong is given and not logged, as the caller may try again.
    // What cannot be read of the curves and models fails it, unless there is somewhere to note it.
    private bool TryWrite(
        BuildVersion version, string trigger, bool own, out string[] failures, Missed? missed = null)
    {
        failures = [];
        var folder = FolderOf(version);
        try
        {
            // Before the first save there is nothing to keep.
            if (Live(Settings, patient: own) is not { } settings) return false;
            // One version's settings with another's curves: no version's set.
            if (_live.IsPartDone()) throw new IOException("the live files are part replaced");
            var sites = Live(Sites, patient: own);
            if (own && !MayWrite(version, settings, sites)) return false;

            MakeFolder(folder);
            PutRight(folder);
            var newest = Newest(folder, own ? version : null);
            // The settings are kept without what cannot be read. But what is filed at a change of version may be
            // deleted next, and must be all there.
            if (own) missed = new Missed([], []);
            var decided = false;
            var marked = newest is not null && IsApart(version, folder, newest, out decided);
            var apart = marked
                        && (decided || !IsAsLive(folder, settings, sites, newest!))
                        && KeptBefore(folder, newest!) is null;
            // A run that was stopped as it was about to file the set for good, for which there is no need any more.
            if (!apart && (newest?.Trigger == FolderDeleted || (marked && newest?.Trigger == NotPutBack)))
                Attempt("taking back that a set is to be kept", () => MarkFor(folder, trigger));
            int? filed = apart ? NumberInEarlier(folder, newest!.Number) : null;
            if (apart) MarkFor(folder, NotPutBack);
            // One still to be put in place would seem to be, once it is as the live files are.
            var waiting = newest is not null && IsWaiting(folder, newest)
                                             && !IsAsLive(folder, settings, sites, newest);
            if (newest is { Damage: null } && !apart && !waiting && !Differs(settings, sites, newest))
                Update(folder, version, trigger, settings, sites, newest, missed);
            else Add(folder, version, trigger, settings, sites, newest, missed);

            // Set apart by now, or there was nothing to set apart.
            Unmark(version, filed);
            // Of one that was decided at the start the user has been told.
            if (apart && !decided)
            {
                var kept = Path.Combine(Name, version.FolderName, "Earlier",
                    filed!.Value.ToString(CultureInfo.InvariantCulture));
                if (_tellOfKept is null) _untold.Add((version, kept));
                else Attempt("telling of a set that is kept", () => _tellOfKept(version, kept));
            }
            _written.Add(version.FolderName);
            // Looked at each time, for a run that ended between the first set and this.
            Attempt("listing the folder as written", () => List(version));
            if (own) SayMissed(version, trigger, missed!);
            return true;
        }
        catch (Exception e)
        {
            _filing?.Failure = e;
            failures = [$"Settings of {version} ({trigger}) not kept: {e.Message}"];
            try
            {
                PutRight(folder);
            }
            catch (Exception again)
            {
                failures = [.. failures, $"Error putting the newest set back: {again.Message}"];
            }
            return false;
        }
    }

    // Whether the running version has anything of its own to keep, and a folder to keep it in.
    private bool MayWrite(BuildVersion version, JsonObject settings, JsonObject? sites)
    {
        if (Newer(settings, _settingsSchema) || Newer(sites, _sitesSchema))
        {
            if (!_saidNewer)
                _log(false, $"Settings of {version} not kept: the live files are in a newer format than it can save");
            _saidNewer = true;
            return false;
        }
        if (Directory.Exists(FolderOf(version))
            || !(_written.Contains(version.FolderName) || IsListed(version))) return true;
        if (!_saidDeleted) _log(false, $"Settings of {version} not kept: {FolderOf(version)} has been deleted");
        _saidDeleted = true;
        return false;
    }

    private static bool Newer(JsonObject? file, int schema) =>
        file?["schemaVersion"] is JsonValue value && value.TryGetValue(out double format) && format > schema;

    /// <summary>
    /// True if the live settings or sites are in a format newer than this build writes. A file that is not there or
    /// cannot be read counts as not newer; that it cannot be read is logged. Never throws.
    /// </summary>
    public bool LiveIsNewer()
    {
        lock (_gate) return IsNewer(Settings, _settingsSchema) || IsNewer(Sites, _sitesSchema);

        bool IsNewer(string name, int schema)
        {
            var newer = false;
            Attempt($"reading the format of {name}", () => Patiently(() => newer = Newer(Read(_data, name), schema)));
            return newer;
        }
    }

    // The server keeps no notes of its own among the sites, so any difference there is one of settings.
    private static bool Differs(JsonObject settings, JsonObject? sites, Set newest) =>
        SetContents.Compare(settings, newest.Settings) == SetContents.Altered.Settings
        || SetContents.Compare(sites, newest.Sites) != SetContents.Altered.Nothing;

    // A new set takes the newest one's place, and that one is filed. What is missed of the live files the new one has
    // from the one before: that will be removed in its turn, and must not take the only copy with it.
    private void Add(
        string folder, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, Set? newest,
        Missed? missed)
    {
        int? leaving = newest is null ? null : NumberInEarlier(folder, newest.Number);
        var number = (leaving ?? Highest(folder)) + 1;
        var made = Build(folder, version, trigger, settings, sites, number);
        foreach (var tree in Trees)
        {
            // The mirror leaves what an earlier try copied of a live folder that has gone since.
            if (_filing is not null && !Directory.Exists(Path.Combine(_data, tree)))
                FolderMirror.Remove(Path.Combine(made, tree));
            CopyLive(tree, made, () => { }, missed);
        }
        foreach (var live in missed?.All().ToArray() ?? [])
        {
            // A set has the layout of the data folder.
            var name = Path.GetRelativePath(_data, live);
            FolderMirror.Fill(Path.Combine(folder, name), Path.Combine(made, name), held => missed!.Folders.Add(held));
        }
        Replace(folder, Whole, made, leaving);
        if (newest?.Damage is { } damage)
            _log(true, $"The newest set of {version} was damaged and is now set {leaving} in Earlier: {damage}");
        Attempt("removing a mark", () => File.Delete(Path.Combine(folder, Behind)));
        Attempt("removing the oldest sets", () => Prune(folder));
        _log(false, $"Settings of {version} ({trigger}) kept as set {number} in {folder}");
    }

    // The number the newest set is filed under: above every number in Earlier, whatever has been done to the folder by
    // hand.
    private static int NumberInEarlier(string folder, int? newest) => Math.Max(newest ?? 0, Highest(folder) + 1);

    // The number in the newest set's manifest; null if it is missing or damaged. One that is held is waited for.
    private int? NumberIn(string folder)
    {
        int? number = null;
        try
        {
            Patiently(() => number = Number(Read(folder, About)));
        }
        catch (InvalidDataException)
        {
            // It has none that can be read, as the first write will find too.
        }
        return number;
    }

    private static int Highest(string folder) => Taken(folder).DefaultIfEmpty(0).Max();

    // The newest set is made as the live files are and keeps its number. The files come last: the manifest's time is
    // that of the last change, and a failure among the curves and models leaves all three as they were.
    private void Update(
        string folder, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, Set newest,
        Missed? missed)
    {
        var behind = Path.Combine(folder, Behind);
        foreach (var tree in Trees) CopyLive(tree, folder, () => File.WriteAllBytes(behind, []), missed);
        // No number is used twice, and a copy of this set may have been filed under the one it has.
        var number = Math.Max(newest.Number!.Value, Highest(folder) + 1);
        // The mark may also be from a run that ended before the manifest was written.
        if (!File.Exists(behind) && HasLine(newest.Settings) && HasLine(newest.Sites) && number == newest.Number
            && SetContents.Compare(settings, newest.Settings) == SetContents.Altered.Nothing) return;
        Replace(folder, FilesOnly, Build(folder, version, trigger, settings, sites, number), null);
        Attempt("removing a mark", () => File.Delete(behind));
    }

    // The live folders among the curves and models that could not be listed, and the files that could not be read, each
    // by its full path.
    private sealed record Missed(HashSet<string> Folders, HashSet<string> Files)
    {
        // Those of the folders that are links not followed because of where they lead.
        public HashSet<string> Refused { get; } = [];

        // A file that cannot be read is not noted but thrown, for a caller that waits for it.
        public bool FoldersOnly { get; init; }

        public IEnumerable<string> All() => Folders.Concat(Files);

        public void Clear()
        {
            Refused.Clear();
            Folders.Clear();
            Files.Clear();
        }
    }

    // Brings a set's copy of the live curves or models up to date. With nowhere to note what is missed, that is thrown.
    private void CopyLive(string tree, string set, Action changing, Missed? missed)
    {
        var live = Path.Combine(_data, tree);
        FolderMirror.Update(live, Path.Combine(set, tree), changing, Unreached, missed is null ? null : Unread,
            apart: Root, refused: Refused);
        // The mirror takes a link to nowhere for a folder that is not there.
        if (FolderMirror.IsLinkToNowhere(live)) Unreached(live);

        void Unreached(string folder)
        {
            if (missed is null) throw new OutOfReachException($"{folder} cannot be reached");
            missed.Folders.Add(folder);
        }

        void Refused(string link)
        {
            if (missed is null) throw new OutOfReachException($"{link}: {NotFollowed}");
            missed.Folders.Add(link);
            missed.Refused.Add(link);
        }

        void Unread(string file)
        {
            if (missed!.FoldersOnly)
                throw FolderMirror.IsRefused(file)
                    ? new OutOfReachException($"{file} may not be read")
                    : new IOException($"{file} cannot be read", FolderMirror.InUse);
            missed.Files.Add(file);
        }
    }

    // What is said of a link among the live curves and models that leads to where the sets are, to a folder those are
    // in, or back to a folder it is in itself.
    private const string NotFollowed = "it is a link that leads to where the kept settings are, or back to a folder "
        + "it is in, so it is not followed. Remove the link";

    // Each is said once until it is reached again, as the settings may be saved many times before that. The message
    // begins as that of a set that could not be written, by which SnapshotService knows a failed copy.
    private void SayMissed(BuildVersion version, string trigger, Missed missed)
    {
        foreach (var live in missed.All().Where(u => !_saidUnreached.Contains(u)))
            _log(true, $"Settings of {version} ({trigger}) kept without "
                       + (missed.Files.Contains(live) ? $"{live} as it is now, as it cannot be read. "
                           : missed.Refused.Contains(live) ? $"{live}: {NotFollowed}. "
                           : $"what is in {live}, which cannot be reached. ")
                       + "What the copy before had of it is kept");
        _saidUnreached.Clear();
        _saidUnreached.UnionWith(missed.All());
    }

    // A set put together by hand may have no version line, and could then never be put back: it is given one.
    private static bool HasLine(JsonObject? file) => file is null || file["appVersion"] is not null;

    /// <summary>
    /// The number of a version's newest set; null if it has none, or if its number cannot be read, which is logged.
    /// </summary>
    /// <param name="version">The version.</param>
    public int? NewestNumber(BuildVersion version)
    {
        lock (_gate)
        {
            try
            {
                var folder = FolderOf(version);
                PutRight(folder);
                if (PartsIn(folder).Count == 0) return null;
                return Number(Read(folder, About)) ?? throw new InvalidDataException($"{folder} has no number");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _log(true, $"The number of the newest set of {version} cannot be read: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>True if a set has ever been written to a version's folder, though it may be gone since.</summary>
    /// <param name="version">The version.</param>
    public bool WasWritten(BuildVersion version)
    {
        lock (_gate)
        {
            try
            {
                return IsListed(version);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log(true, $"The list of version folders cannot be read: {e.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// A version's newest set, if it can be put in place: its settings.json, and its sites.json if it has one, can be
    /// read, have that version's line, and are in no newer format than this build writes. Its manifest is not needed.
    /// What a stopped run left in the folder is put right first.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="why">
    /// When there is a set that cannot be used, or it cannot be told whether there is, a sentence that says why, for a
    /// user to read. Null when there is no folder or no set in it.
    /// </param>
    /// <returns>The set, or null.</returns>
    public KeptSet? Usable(BuildVersion version, out string? why) => Usable(version, out why, out _);

    private KeptSet? Usable(BuildVersion version, out string? why, out bool forNow)
    {
        lock (_gate)
        {
            why = null;
            forNow = false;
            var folder = Path.GetFullPath(FolderOf(version));
            try
            {
                PutRight(folder);
                if (PartsIn(folder).Count == 0) return null;
                KeptSet? set = null;
                Patiently(() => set = Judge(folder, version));
                return set;
            }
            catch (Exception e)
            {
                why = $"The settings kept in {folder} cannot be used: {e.Message}";
                forNow = e is not InvalidDataException;
                return null;
            }
        }
    }

    // Throws InvalidDataException, with the reason, for a set that cannot be used.
    private KeptSet Judge(string folder, BuildVersion version)
    {
        var settings = Read(folder, Settings) ?? throw new InvalidDataException($"there is no {Settings}");
        MustBeUsable(settings, Settings, version, _settingsSchema);
        if (Read(folder, Sites) is { } sites) MustBeUsable(sites, Sites, version, _sitesSchema);
        JsonObject? manifest = null;
        try
        {
            Patiently(() => manifest = Read(folder, About));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Only the number and the time are wanted of it.
        }
        var saved = manifest?["createdUtc"] is JsonValue value && value.TryGetValue(out string? text)
                    && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? time
            : new DateTimeOffset(File.GetLastWriteTimeUtc(Path.Combine(folder, Settings)));
        return new KeptSet(version, folder, Number(manifest) ?? 0, saved);
    }

    private static void MustBeUsable(JsonObject file, string name, BuildVersion version, int schema)
    {
        var line = file["appVersion"];
        if (line is null) throw new InvalidDataException($"{name} does not say which version it is of");
        if (OfAnother(file, version))
            throw new InvalidDataException($"{name} is of version {line.ToJsonString()} and not {version}");
        // The loader takes a file with no such number for a damaged one.
        if (file["schemaVersion"] is not JsonValue value || !value.TryGetValue(out int format) || format < 1)
            throw new InvalidDataException($"{name} does not say which format it is in");
        if (format > schema)
            throw new InvalidDataException(
                $"{name} is in format {format}, and this version can use none above {schema}");
    }

    /// <summary>
    /// The usable set of another version nearest to a version: of the highest below it that has one, or, with none
    /// below, of the lowest above it. A set passed over because it cannot be used is logged.
    /// </summary>
    /// <param name="now">The version, whose own folder is not looked at.</param>
    /// <returns>The set; null if no other version has one.</returns>
    public KeptSet? Nearest(BuildVersion now) => Nearest(now, out _);

    // With none found, whether that may be only because something could not be read for now.
    private KeptSet? Nearest(BuildVersion now, out bool cannotTell)
    {
        cannotTell = false;
        lock (_gate)
        {
            var others = new List<BuildVersion>();
            try
            {
                foreach (var folder in Directory.GetDirectories(Root))
                    if (BuildVersion.TryFromFolderName(Path.GetFileName(folder), out var version))
                        others.Add(version);
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception e)
            {
                _log(true, $"The settings kept for other versions cannot be looked for: {e.Message}");
                cannotTell = true;
                return null;
            }
            // Each is looked into only if those before it cannot be used.
            foreach (var version in others.Where(v => v < now).OrderDescending()
                         .Concat(others.Where(v => v > now).Order()))
            {
                if (Usable(version, out var why, out var forNow) is { } set) return set;
                if (why is not null) _log(true, why);
                cannotTell |= forNow;
            }
            return null;
        }
    }

    /// <summary>
    /// Replaces the live settings, sites, curves and models by those of a set, which stays as it is. Sites that the set
    /// does not have are left. The live curves and models are deleted, even if the set has none, so they must have been
    /// kept by <see cref="Write"/> or <see cref="BeginAgain"/> first. Never throws: a failure is logged.
    /// </summary>
    /// <param name="set">
    /// The set, as <see cref="Usable"/> or <see cref="Nearest"/> found it. It is judged again, and must still be
    /// usable.
    /// </param>
    /// <returns>
    /// True if all of it is in place. False if the live files are as they were; should a file held open have stopped
    /// even that, they are part replaced until a <see cref="MendLive"/> can put them back, and are not kept meanwhile.
    /// </returns>
    public bool PutInPlace(KeptSet set)
    {
        lock (_gate)
        {
            try
            {
                if (!_live.Mend()) return false;
                PutRight(set.Folder);
                // It may have been changed since it was found.
                Patiently(() => Judge(set.Folder, set.Version));
            }
            catch (Exception e)
            {
                _log(true, $"The set in {set.Folder} was not put in place: {e.Message}");
                return false;
            }
            return _live.Put(set.Folder);
        }
    }

    /// <summary>
    /// Puts right what a <see cref="PutInPlace"/> that was stopped left in the data folder: the live files are again as
    /// they were before it, or as the set if all of it was in place. For each start, before anything there is read.
    /// Never throws: a failure is logged.
    /// </summary>
    /// <param name="putAside">
    /// The full path of a folder that now holds what a server wrote among files that were part replaced: settings,
    /// sites, a curve or a frame. The live files are again those from before it ran, so whether a mount is parked may
    /// be out of date, and the user is to be told. Null if this call put nothing aside.
    /// </param>
    /// <returns>
    /// True if the live files are whole: nothing was left, or it has been put right. False if it could not be put right
    /// this time, as when another program holds a file: the live files may then be part one version's and part
    /// another's. The caller is to change nothing and tell the user; the next call tries again, and until one succeeds
    /// <see cref="Write"/>, <see cref="PutInPlace"/> and <see cref="BeginAgain"/> refuse.
    /// </returns>
    public bool MendLive(out string? putAside)
    {
        lock (_gate) return _live.Mend(out putAside);
    }

    /// <summary>
    /// Makes the folder of a version again after the user has deleted it, with the live files as set 1 in
    /// <c>Earlier</c> and another version's set, brought forward to this one, as the newest and number 2. Set 1 is then
    /// in no other place, and is never removed by this program. The live files are not changed. Never throws: a failure
    /// is logged and leaves no folder.
    /// </summary>
    /// <param name="version">The version, which must have no folder.</param>
    /// <param name="from">The set to bring forward, which stays as it is.</param>
    /// <param name="lacking">
    /// Is given the full path of each live link among the curves and models that leads nowhere: what was in it is not
    /// kept. One that is not followed because it leads to where the sets are, or back to a folder it is in, is only
    /// logged: what is behind it stays where it is.
    /// </param>
    /// <returns>The full path of the folder the live files are kept in; null if it failed.</returns>
    public string? BeginAgain(BuildVersion version, KeptSet from, ICollection<string>? lacking = null)
    {
        lock (_gate)
        {
            var folder = Path.GetFullPath(FolderOf(version));
            // Made under another name, so that a run that is stopped leaves no part of a version's folder.
            var made = Path.Combine(Root, PartSet + Guid.NewGuid().ToString("N"));
            try
            {
                if (!_live.Mend()) throw new IOException("the live files are part replaced");
                if (Path.Exists(folder)) throw new IOException($"{folder} is there");
                Directory.CreateDirectory(Root);
                foreach (var left in Directory.GetDirectories(Root, PartSet + "*"))
                    Attempt("removing a part folder", () => FolderMirror.Remove(left));
                PutRight(from.Folder);

                const string trigger = "version-change";
                var settings = Live(Settings) ?? throw new IOException($"there is no {Settings}");
                var earlier = Path.Combine(made, "Earlier", "1");
                Fill(earlier, version, FolderDeleted, settings, Live(Sites), 1);
                CopyTreesPatiently(_data, earlier, lacking);
                Fill(made, version, trigger,
                    Read(from.Folder, Settings) ?? throw new IOException($"{from.Folder} has no {Settings}"),
                    Read(from.Folder, Sites), 2);
                CopyTreesPatiently(from.Folder, made);
                WriteOver(made, ToForward, stream => stream.Write(Encoding.ASCII.GetBytes(Waiting(2, from))));
                MoveFolder(made, folder);
            }
            catch (Exception e)
            {
                _log(true, $"The folder of {version} was not begun again: {e.Message}");
                Attempt("removing a part folder", () => FolderMirror.Remove(made));
                return null;
            }
            _written.Add(version.FolderName);
            Attempt("listing the folder as written", () => List(version));
            _log(false, $"{folder} begun again with the set in {from.Folder}");
            return Path.Combine(folder, "Earlier", "1");
        }
    }

    /// <summary>
    /// True if the user deleted a version's folder and the settings of the version before are still to be brought
    /// forward to it: the folder is gone, or a start since then got no further than making it again. Never throws.
    /// </summary>
    /// <param name="version">The running version, which wrote the live files.</param>
    public bool IsToBeForwarded(BuildVersion version)
    {
        lock (_gate)
        {
            var folder = FolderOf(version);
            // A folder that was never written has not been deleted.
            return Directory.Exists(folder) ? HasForwardMark(folder) : WasWritten(version);
        }
    }

    /// <summary>
    /// Gets the nearest other version's set ready to be put in place for a version whose folder the user deleted, with
    /// the live files filed first and kept until the user deletes them. Goes on from where an earlier start was
    /// stopped or failed. The live files are not changed. Never throws: a failure is logged.
    /// </summary>
    /// <param name="version">The running version, for which <see cref="IsToBeForwarded"/> is true.</param>
    /// <param name="lacking">As for <see cref="BeginAgain"/>.</param>
    public Forward GetForwardReady(BuildVersion version, ICollection<string> lacking)
    {
        lock (_gate)
        {
            KeptSet? from = null;
            var folder = Path.GetFullPath(FolderOf(version));
            try
            {
                var there = Directory.Exists(folder);
                if (there)
                {
                    if (!_live.Mend()) throw new IOException("the live files are part replaced");
                    PutRight(folder);
                    var newest = Newest(folder, version);
                    if (newest is { Damage: null } && ReadForwardMark(folder) is { } mark
                                                   && mark.Number == newest.Number)
                    {
                        var settings = Live(Settings) ?? throw new IOException($"there is no {Settings}");
                        var sites = Live(Sites);
                        if (IsAsLive(folder, settings, sites, newest))
                        {
                            EndForward(version);
                            return new(ForwardState.Done, mark);
                        }
                        // The live files may have been changed since they were filed.
                        if (KeptAsLive(folder, settings, sites) is { } kept)
                            return new(ForwardState.Ready, mark, kept);
                    }
                }
                from = Nearest(version, out var cannotTell);
                if (from is null)
                {
                    if (cannotTell) return new(ForwardState.Failed);
                    // The next write then begins the folder again, from the live files.
                    if (there) EndForward(version);
                    else Forget(version);
                    return new(ForwardState.None);
                }
                var path = there ? ForwardAgain(version, folder, from, lacking) : BeginAgain(version, from, lacking);
                return path is null ? new(ForwardState.Failed, from) : new(ForwardState.Ready, from, path);
            }
            catch (Exception e)
            {
                _log(true, $"The kept settings of another version were not got ready for {version}: {e.Message}");
                Attempt("putting the newest set back", () => PutRight(folder));
                return new(ForwardState.Failed, from);
            }
        }
    }

    // The folder has been made again and written to since. The live files become its newest set, which is then filed,
    // and the other version's takes its place. They are kept for good if they have anything that no set kept so has,
    // but for what the server notes for itself: with that alone they are one of the sets that turn over. Gives where
    // they are among those kept for good.
    private string ForwardAgain(BuildVersion version, string folder, KeptSet from, ICollection<string> lacking)
    {
        var missed = new Missed([], []) { FoldersOnly = true };
        if (!FileLive(version, missed)) throw new IOException("the live files could not be kept");
        // As when the folder is made again: only a link may lead nowhere.
        foreach (var live in missed.Folders)
        {
            if (missed.Refused.Contains(live))
            {
                _log(true, $"{live}: {NotFollowed}");
                continue;
            }
            if (!FolderMirror.IsLink(new DirectoryInfo(live)))
                throw new OutOfReachException($"{live} cannot be reached");
            _log(true, $"{live} cannot be reached, so what is in it is not kept");
            if (!lacking.Contains(live)) lacking.Add(live);
        }
        var newest = Newest(folder, null)!;
        var before = KeptBefore(folder, newest);
        // An earlier start that got no further may have filed the same.
        int? leaving = before is not null && Numbered(folder).Any(e =>
            Holds(e.Path, SetContents.Altered.Nothing, folder, newest, onlyKept: false))
            ? null
            : NumberInEarlier(folder, newest.Number);
        if (before is null) MarkFor(folder, FolderDeleted);
        var number = Math.Max(leaving ?? newest.Number ?? 0, Highest(folder)) + 1;
        var made = Build(folder, version, "version-change",
            Read(from.Folder, Settings) ?? throw new IOException($"{from.Folder} has no {Settings}"),
            Read(from.Folder, Sites), number);
        CopyTreesPatiently(from.Folder, made);
        // Before the set is there: until then it has the number of none.
        WriteOver(folder, ToForward, stream => stream.Write(Encoding.ASCII.GetBytes(Waiting(number, from))));
        Replace(folder, Whole, made, leaving);
        Attempt("removing a mark", () => File.Delete(Path.Combine(folder, Behind)));
        Attempt("removing copies of the newest set", () => RemoveCopies(folder));
        Attempt("removing the oldest sets", () => Prune(folder));
        _log(false, $"The set in {from.Folder} is set {number} in {folder}, to be put in place");
        return Path.Combine(folder, "Earlier", (before ?? leaving!.Value).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Another version has run since, or the set is in place: nothing is brought forward any more. Never throws.
    /// </summary>
    /// <param name="version">The running version.</param>
    public void EndForward(BuildVersion version)
    {
        lock (_gate)
        {
            var folder = FolderOf(version);
            var path = Path.Combine(folder, ToForward);
            if (!File.Exists(path)) return;
            Attempt("removing a mark", () =>
            {
                var done = Path.Combine(folder, Forwarded);
                try
                {
                    Patiently(() => File.Delete(path));
                    File.Delete(done);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    File.WriteAllBytes(done, []);
                }
            });
        }
    }

    private static bool HasForwardMark(string folder) =>
        File.Exists(Path.Combine(folder, ToForward)) && !File.Exists(Path.Combine(folder, Forwarded));

    private static string Waiting(int number, KeptSet from) => string.Create(CultureInfo.InvariantCulture,
        $"{number} {from.Version.FolderName} {from.SavedUtc.UtcDateTime:O}");

    // The set that waits, with the number it has here and the version and the time it came with. Null if the mark was
    // not written by this program. One that is held throws.
    private KeptSet? ReadForwardMark(string folder)
    {
        var text = "";
        Patiently(() => text = File.ReadAllText(Path.Combine(folder, ToForward)));
        return text.Split(' ') is [var number, var name, var time]
               && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
               && BuildVersion.TryFromFolderName(name, out var version)
               && DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                   out var saved)
            ? new KeptSet(version, folder, n, saved)
            : null;
    }

    // Whether the newest set is one brought forward and still to be put in place. If it cannot be told, it may be.
    private bool IsWaiting(string folder, Set newest)
    {
        if (!HasForwardMark(folder)) return false;
        try
        {
            return ReadForwardMark(folder)?.Number == newest.Number;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // A file held for a moment is waited for, as when live files are filed. What has been copied is not copied again.
    private void CopyTreesPatiently(string from, string to, ICollection<string>? lacking = null)
    {
        // Each link is said once, however often this is tried.
        var said = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _filing = new Filing(to);
        try
        {
            Patiently(() => CopyTrees(from, to, lacking, said));
        }
        finally
        {
            _filing = null;
        }
    }

    // A folder that cannot be listed fails it: the copy would lack what is in it. But a live link that leads nowhere
    // has nothing here to be lost, and would otherwise fail it at every start.
    private void CopyTrees(string from, string to, ICollection<string>? lacking, HashSet<string> said)
    {
        var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tree in PartsIn(from).Where(p => Trees.Contains(p, StringComparer.OrdinalIgnoreCase)))
        {
            FolderMirror.Update(Path.Combine(from, tree), Path.Combine(to, tree), () => { }, Unreached,
                apart: from == _data ? Root : null, refused: Refused);
            if (refused.Contains(Path.Combine(from, tree))) continue;
            // The mirror takes a folder that has gone, or a link to nowhere, for no difference.
            if (!PartsIn(from).Contains(tree) || !PartsIn(to).Contains(tree)) Unreached(Path.Combine(from, tree));
        }

        void Unreached(string folder)
        {
            if (from != _data || !FolderMirror.IsLink(new DirectoryInfo(folder)))
                throw new IOException($"{folder} cannot be reached");
            if (said.Add(folder)) _log(true, $"{folder} cannot be reached, so what is in it is not kept");
            if (lacking?.Contains(folder) == false) lacking.Add(folder);
        }

        void Refused(string link)
        {
            if (from != _data) throw new IOException($"{link}: {NotFollowed}");
            refused.Add(link);
            if (said.Add(link)) _log(true, $"{link}: {NotFollowed}");
        }
    }

    /// <summary>
    /// Counts a version's folder as one that was never written, so that the next <see cref="Write"/> begins it again
    /// though it has been deleted.
    /// </summary>
    /// <param name="version">The version.</param>
    public void Forget(BuildVersion version)
    {
        lock (_gate)
        {
            _written.Remove(version.FolderName);
            Attempt("taking a folder from the list of those written", () =>
            {
                if (IsListed(version))
                    SaveList(WrittenList, Written()
                        .Where(n => !n.Equals(version.FolderName, StringComparison.OrdinalIgnoreCase)));
            });
        }
    }

    // A set as it was found. One that is damaged says in what way, and may have no number or settings.
    private sealed record Set(int? Number, JsonObject? Settings, JsonObject? Sites, string? Damage, string? Trigger);

    // The newest set, or null if no part of one is there. A file that another program holds is no damage: that throws.
    // With an owner, a file with another version's line is damage too.
    private static Set? Newest(string folder, BuildVersion? owner)
    {
        if (PartsIn(folder).Count == 0) return null;
        int? number = null;
        string? trigger = null;
        JsonObject? settings = null;
        JsonObject? sites = null;
        try
        {
            var manifest = Read(folder, About);
            (number, trigger) = (Number(manifest), Trigger(manifest));
            settings = Read(folder, Settings) ?? throw new InvalidDataException($"it has no {Settings}");
            sites = Read(folder, Sites);
            if (owner is { } version && (OfAnother(settings, version) || OfAnother(sites, version)))
                throw new InvalidDataException("it has another version's line");
            if (number is null) throw new InvalidDataException("it has no number");
            return new Set(number, settings, sites, null, trigger);
        }
        catch (InvalidDataException e)
        {
            return new Set(number, settings, sites, e.Message, trigger);
        }
    }

    private static bool OfAnother(JsonObject? file, BuildVersion version) =>
        file?["appVersion"] is { } line
        && !(line is JsonValue value && value.TryGetValue(out string? text) && text == version.ToString());

    private static int? Number(JsonObject? manifest) =>
        manifest?["sequence"] is JsonValue value && value.TryGetValue(out int number)
        && number is > 0 and <= HighestNumber ? number : null;

    // A live file; null if there is none. A save holds it for a moment, and leaves an instant with only the backup in
    // place, and that is no reason to think that the user has no sites: with patience, both are waited for.
    private JsonObject? Live(string name, bool patient = true)
    {
        JsonObject? file = null;
        if (patient) Patiently(() => file = LiveOnce(name));
        else file = LiveOnce(name);
        return file;
    }

    private JsonObject? LiveOnce(string name)
    {
        var file = Read(_data, name);
        if (file is null && File.Exists(Path.Combine(_data, name + ".bak")))
            throw new IOException($"{name} is not there for now, though its backup is", FolderMirror.InUse);
        return file;
    }

    // Null if the file is not there. One that does not hold an object throws InvalidDataException.
    private static JsonObject? Read(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: Strict) as JsonObject
                   ?? throw new JsonException("The file does not hold an object");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{path} cannot be read: {e.Message}", e);
        }
    }

    // A set's three files in a folder of their own, not yet in their place. Returns the folder.
    private string Build(
        string folder, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, int number)
    {
        var made = _filing?.Part ?? Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"));
        Fill(made, version, trigger, settings, sites, number);
        return made;
    }

    private void Fill(
        string made, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, int number)
    {
        MakeFolder(made);
        settings["appVersion"] = version.ToString();
        Save(Path.Combine(made, Settings), settings);
        // From an earlier try, before the live ones went.
        if (sites is null) File.Delete(Path.Combine(made, Sites));
        else
        {
            sites["appVersion"] = version.ToString();
            Save(Path.Combine(made, Sites), sites);
        }
        Save(Path.Combine(made, About),
            SetContents.Manifest(_environment, _time, trigger, settings, sites, version.ToString(), number));
    }

    // On the disk before it is put in place, so that a power cut leaves no empty file under a good name.
    private static void Save(string path, JsonObject content)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        WriteTo(stream, content);
        stream.Flush(flushToDisk: true);
    }

    private static void WriteTo(Stream stream, JsonObject content)
    {
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        content.WriteTo(writer);
    }

    // Puts what was built in the newest set's place. What was there is filed under the number given, or removed for
    // null.
    private void Replace(string folder, Exchange exchange, string made, int? number)
    {
        var leaving = Path.Combine(folder, exchange.Leaving);
        var left = Path.Combine(folder, exchange.Left);
        // Made for a first set too: it is what says that the parts in place are new and not yet all there.
        Directory.CreateDirectory(leaving);
        MoveParts(folder, leaving, exchange.Parts);
        MoveFolder(leaving, left);
        MoveParts(made, folder, exchange.Parts);
        // Once this is done the new set is the newest.
        if (number is { } n)
        {
            var earlier = Path.Combine(folder, "Earlier");
            Directory.CreateDirectory(earlier);
            MoveFolder(left, Path.Combine(earlier, n.ToString(CultureInfo.InvariantCulture)));
        }
        else Remove(folder, left);
        Attempt("removing an empty folder", () => Directory.Delete(made));
    }

    // Undoes what a run that was stopped, or a failure, left part done, and removes sets that were never put in place.
    private void PutRight(string folder)
    {
        if (!Directory.Exists(folder)) return;
        // Throws for one that cannot be listed.
        PartsIn(folder);
        foreach (var exchange in new[] { Whole, FilesOnly })
        {
            var leaving = Path.Combine(folder, exchange.Leaving);
            var left = Path.Combine(folder, exchange.Left);
            if (Directory.Exists(left))
            {
                // Renamed out of the way, as a folder cannot be deleted in one step.
                var going = Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(going);
                MoveParts(folder, going, exchange.Parts);
                // This may be stopped too: from here the parts in place are again the old ones.
                MoveFolder(left, leaving);
            }
            if (Directory.Exists(leaving))
            {
                MoveParts(leaving, folder, exchange.Parts);
                Directory.Delete(leaving, true);
            }
        }
        foreach (var part in Directory.GetDirectories(folder, PartSet + "*").Where(p => p != _filing?.Part))
            Attempt("removing a part set", () => FolderMirror.Remove(part));
    }

    // The names of the parts of a set that a folder has. A folder that is there and cannot be listed throws, so that
    // no part is ever taken for missing and removed with the folder it is in.
    private static HashSet<string> PartsIn(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetFileSystemInfos().Select(e => e.Name)
                .Where(n => Parts.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OutOfReachException($"{folder} cannot be listed: {e.Message}", e);
        }
    }

    private void MoveParts(string from, string to, string[] parts)
    {
        var there = PartsIn(from);
        foreach (var part in parts.Where(there.Contains))
            if (Trees.Contains(part)) MoveFolder(Path.Combine(from, part), Path.Combine(to, part));
            else Patiently(() => File.Move(Path.Combine(from, part), Path.Combine(to, part), overwrite: true));
    }

    private void MoveFolder(string from, string to) => Patiently(() => Directory.Move(from, to));

    private void Patiently(Action action)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                Step();
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Tries
                                      && (_filing is null || IsWorthWaiting(e)))
            {
                Pause();
            }
        }
    }

    // Renamed first, so that a set is never seen part removed. Throws only if it is still whole.
    private void Remove(string folder, string set)
    {
        var going = Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"));
        MoveFolder(set, going);
        Attempt("removing a set", () => FolderMirror.Remove(going));
    }

    private void Prune(string folder)
    {
        foreach (var (path, _) in Numbered(folder).Where(e => !IsForTheUserToDelete(e.Path))
                     .OrderByDescending(e => e.Number).Skip(KeptEarlier))
            Remove(folder, path);
    }

    // Throws if the manifest is held: it cannot be told, and nothing is removed this time. One that is damaged or gone
    // may have said that the set is kept, and nothing else says so.
    private static bool IsForTheUserToDelete(string set) => TriggerOf(set) is null or FolderDeleted or NotPutBack;

    // Why a set was written, or why it is kept; null if its manifest does not say. Throws if that is held.
    private static string? TriggerOf(string set)
    {
        try
        {
            return Trigger(Read(set, About));
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static string? Trigger(JsonObject? manifest) =>
        manifest?["trigger"] is JsonValue value && value.TryGetValue(out string? trigger) ? trigger : null;

    // The sets in Earlier. A folder not named as this program names one is not a set.
    private static List<(string Path, int Number)> Numbered(string folder)
    {
        var earlier = Path.Combine(folder, "Earlier");
        return Directory.Exists(earlier)
            ? [.. Directory.GetDirectories(earlier).Select(p => (p, NumberOf(p))).Where(e => e.Item2 > 0)]
            : [];
    }

    // The numbers no set can be filed under. A file with a number for its name is in the way as much as a set is.
    private static IEnumerable<int> Taken(string folder)
    {
        var earlier = Path.Combine(folder, "Earlier");
        return Directory.Exists(earlier)
            ? Directory.GetFileSystemEntries(earlier).Select(NumberOf).Where(n => n > 0)
            : [];
    }

    // The number a path in Earlier is named by; 0 if it is not named as this program names a set.
    private static int NumberOf(string path)
    {
        var name = Path.GetFileName(path);
        return int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
               && number <= HighestNumber && name[0] != '0' ? number : 0;
    }

    private string[] Written() => ReadList(WrittenList);

    private static string[] ReadList(string path) => File.Exists(path)
        ? [.. File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0)]
        : [];

    private bool IsListed(BuildVersion version) =>
        Written().Contains(version.FolderName, StringComparer.OrdinalIgnoreCase);

    private void List(BuildVersion version)
    {
        if (!IsListed(version)) SaveList(WrittenList, [.. Written(), version.FolderName]);
    }

    private static void SaveList(string path, IEnumerable<string> names)
    {
        // Whole or not at all: part of a name could be the name of another version's folder.
        var next = path + ".tmp";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write))
        {
            using (var writer = new StreamWriter(stream, leaveOpen: true))
                foreach (var name in names) writer.WriteLine(name);
            stream.Flush(flushToDisk: true);
        }
        File.Move(next, path, overwrite: true);
    }

    // As Directory.CreateDirectory, but that waiting does not mend what stops it. Gives the path.
    private static string MakeFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OutOfReachException(e.Message, e);
        }
    }

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _log(true, $"Error {what}: {e.Message}");
        }
    }
}
