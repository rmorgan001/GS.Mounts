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
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>
/// The copies of the settings kept for each version of this program (docs/specs/settings-backups.md): one folder for
/// each version in <c>BackupSettings</c> in the data folder, holding that version's newest set and, in
/// <c>Earlier</c>, the five before it by number. A set is the settings, the sites, a manifest and the PEC curves and
/// pointing models. It is complete, the access code's hash included, so these folders are not for handing over. Safe
/// for use by several threads.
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
/// </summary>
public sealed class VersionFolders
{
    /// <summary>The folder's name in the data folder.</summary>
    public const string Name = "BackupSettings";

    /// <summary>The sets kept for a version besides its newest.</summary>
    public const int KeptEarlier = 5;

    private const string Settings = "settings.json";
    private const string Sites = "sites.json";
    private const string About = "manifest.json";
    private const string PartSet = ".tmp-";

    // There from the first change to a set's curves or models until its manifest has the time of it.
    private const string Behind = ".updating";

    // The highest number believed: one above it was not given by this program, and could leave no next number.
    private const int HighestNumber = 1_000_000_000;

    // An antivirus or a backup holds a file for a moment, and a folder cannot be renamed while a file in it is held:
    // how often to try again, and how long to wait between.
    private const int Tries = 10;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    // What a set is made of. The folders have the names they have in the data folder.
    private static readonly string[] Trees = ["Pec", "PointingModels"];
    private static readonly string[] Files = [Settings, Sites, About];
    private static readonly string[] Parts = [.. Files, .. Trees];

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
    private readonly Lock _gate = new();
    // The folders written to by this object, for when the list of them has been deleted too.
    private readonly HashSet<string> _written = new(StringComparer.OrdinalIgnoreCase);
    // The live folders said to be out of reach.
    private readonly HashSet<string> _saidUnreached = new(StringComparer.OrdinalIgnoreCase);
    private bool _saidNewer;
    private bool _saidDeleted;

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
    }

    /// <summary>The folder that holds a folder for each version.</summary>
    public string Root { get; }

    // Waits before a rename is tried again. A test can let go of a held file here instead.
    internal Action Pause { get; init; } = () => Thread.Sleep(Between);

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
    public bool Write(BuildVersion version, string trigger, bool own = true)
    {
        lock (_gate)
        {
            var folder = FolderOf(version);
            try
            {
                // Before the first save there is nothing to keep.
                if (Live(Settings) is not { } settings) return false;
                var sites = Live(Sites);
                if (own && !MayWrite(version, settings, sites)) return false;

                Directory.CreateDirectory(folder);
                PutRight(folder);
                var newest = Newest(folder, own ? version : null);
                if (newest is { Damage: null } && !Differs(settings, sites, newest))
                    Update(folder, version, trigger, settings, sites, newest);
                else Add(folder, version, trigger, settings, sites, newest);

                _written.Add(version.FolderName);
                // Looked at each time, for a run that ended between the first set and this.
                Attempt("listing the folder as written", () => List(version));
                return true;
            }
            catch (Exception e)
            {
                _log(true, $"Settings of {version} ({trigger}) not kept: {e.Message}");
                Attempt("putting the newest set back", () => PutRight(folder));
                return false;
            }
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

    // The server keeps no notes of its own among the sites, so any difference there is one of settings.
    private static bool Differs(JsonObject settings, JsonObject? sites, Set newest) =>
        SetContents.Compare(settings, newest.Settings) == SetContents.Altered.Settings
        || SetContents.Compare(sites, newest.Sites) != SetContents.Altered.Nothing;

    // A new set takes the newest one's place, and that one is filed.
    private void Add(
        string folder, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, Set? newest)
    {
        // Above every number in Earlier, whatever has been done to the folder by hand.
        var highest = Taken(folder).DefaultIfEmpty(0).Max();
        int? leaving = newest is null ? null : Math.Max(newest.Number ?? 0, highest + 1);
        var number = (leaving ?? highest) + 1;
        var made = Build(folder, version, trigger, settings, sites, number);
        foreach (var tree in Trees)
            FolderMirror.Update(Path.Combine(_data, tree), Path.Combine(made, tree), () => { }, SayUnreached);
        Replace(folder, Whole, made, leaving);
        if (newest?.Damage is { } damage)
            _log(true, $"The newest set of {version} was damaged and is now set {leaving} in Earlier: {damage}");
        Attempt("removing a mark", () => File.Delete(Path.Combine(folder, Behind)));
        Attempt("removing the oldest sets", () => Prune(folder));
        _log(false, $"Settings of {version} ({trigger}) kept as set {number} in {folder}");
    }

    // The newest set is made as the live files are and keeps its number. The files come last: the manifest's time is
    // that of the last change, and a failure among the curves and models leaves all three as they were.
    private void Update(
        string folder, BuildVersion version, string trigger, JsonObject settings, JsonObject? sites, Set newest)
    {
        var behind = Path.Combine(folder, Behind);
        foreach (var tree in Trees)
            FolderMirror.Update(Path.Combine(_data, tree), Path.Combine(folder, tree),
                () => File.WriteAllBytes(behind, []), SayUnreached);
        // The mark may also be from a run that ended before the manifest was written.
        if (!File.Exists(behind) && HasLine(newest.Settings) && HasLine(newest.Sites)
            && SetContents.Compare(settings, newest.Settings) == SetContents.Altered.Nothing) return;
        Replace(folder, FilesOnly, Build(folder, version, trigger, settings, sites, newest.Number!.Value), null);
        Attempt("removing a mark", () => File.Delete(behind));
    }

    // Said once, as the settings may be saved many times before it is put right.
    private void SayUnreached(string live)
    {
        if (_saidUnreached.Add(live))
            _log(true, $"{live} cannot be reached, so what is in it is not being copied. Earlier copies are kept");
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

    // A set as it was found. One that is damaged says in what way, and may have no number or settings.
    private sealed record Set(int? Number, JsonObject? Settings, JsonObject? Sites, string? Damage);

    // The newest set, or null if no part of one is there. A file that another program holds is no damage: that throws.
    // With an owner, a file with another version's line is damage too.
    private static Set? Newest(string folder, BuildVersion? owner)
    {
        if (PartsIn(folder).Count == 0) return null;
        int? number = null;
        JsonObject? settings = null;
        JsonObject? sites = null;
        try
        {
            number = Number(Read(folder, About));
            settings = Read(folder, Settings) ?? throw new InvalidDataException($"it has no {Settings}");
            sites = Read(folder, Sites);
            if (owner is { } version && (OfAnother(settings, version) || OfAnother(sites, version)))
                throw new InvalidDataException("it has another version's line");
            if (number is null) throw new InvalidDataException("it has no number");
            return new Set(number, settings, sites, null);
        }
        catch (InvalidDataException e)
        {
            return new Set(number, settings, sites, e.Message);
        }
    }

    private static bool OfAnother(JsonObject? file, BuildVersion version) =>
        file?["appVersion"] is { } line
        && !(line is JsonValue value && value.TryGetValue(out string? text) && text == version.ToString());

    private static int? Number(JsonObject? manifest) =>
        manifest?["sequence"] is JsonValue value && value.TryGetValue(out int number)
        && number is > 0 and <= HighestNumber ? number : null;

    // A live file; null if there is none. A save leaves an instant with only the backup in place, and that is no
    // reason to think that the user has no sites.
    private JsonObject? Live(string name)
    {
        var file = Read(_data, name);
        if (file is null && File.Exists(Path.Combine(_data, name + ".bak")))
            throw new IOException($"{name} is not there for now, though its backup is");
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
        var made = Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(made);
        settings["appVersion"] = version.ToString();
        Save(Path.Combine(made, Settings), settings);
        if (sites is not null)
        {
            sites["appVersion"] = version.ToString();
            Save(Path.Combine(made, Sites), sites);
        }
        Save(Path.Combine(made, About),
            SetContents.Manifest(_environment, _time, trigger, settings, sites, version.ToString(), number));
        return made;
    }

    // On the disk before it is put in place, so that a power cut leaves no empty file under a good name.
    private static void Save(string path, JsonObject content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            content.WriteTo(writer);
        stream.Flush(flushToDisk: true);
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
        foreach (var part in Directory.GetDirectories(folder, PartSet + "*"))
            Attempt("removing a part set", () => Directory.Delete(part, true));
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
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Tries)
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
        Attempt("removing a set", () => Directory.Delete(going, true));
    }

    private void Prune(string folder)
    {
        foreach (var (path, _) in Numbered(folder).OrderByDescending(e => e.Number).Skip(KeptEarlier))
            Remove(folder, path);
    }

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

    private string[] Written() => File.Exists(WrittenList)
        ? [.. File.ReadAllLines(WrittenList).Select(l => l.Trim()).Where(l => l.Length > 0)]
        : [];

    private bool IsListed(BuildVersion version) =>
        Written().Contains(version.FolderName, StringComparer.OrdinalIgnoreCase);

    private void List(BuildVersion version)
    {
        if (IsListed(version)) return;
        // Whole or not at all: part of a name could be the name of another version's folder.
        var next = WrittenList + ".tmp";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write))
        {
            using (var writer = new StreamWriter(stream, leaveOpen: true))
                foreach (var name in (string[])[.. Written(), version.FolderName]) writer.WriteLine(name);
            stream.Flush(flushToDisk: true);
        }
        File.Move(next, WrittenList, overwrite: true);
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
