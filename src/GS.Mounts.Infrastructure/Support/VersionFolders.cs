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
/// <c>Earlier</c>, the five before it by number. A set is complete, the access code's hash included, so these
/// folders are not for handing over. Safe for use by several threads.
/// <para>
/// A new set is built in a <c>.tmp-</c> folder and then takes the place of the newest in steps, each of which is one
/// rename. The newest set's files go out to <c>.leaving</c>; that folder is renamed <c>.left</c> once it has them all;
/// the new files go in; and <c>.left</c> is then filed in <c>Earlier</c> or removed. While there is a <c>.leaving</c>,
/// the files still in place are the old ones. While there is a <c>.left</c>, they are the new ones. So whatever
/// stops it part way, <see cref="PutRight"/> can tell which is which, and puts the old set back whole.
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

    // What a set is made of.
    private static readonly string[] Parts = [Settings, Sites, About];

    // As JsonStore judges a file: one that has a name twice in an object is damaged.
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    private readonly string _data;
    private readonly SnapshotEnvironment _environment;
    private readonly Action<bool, string> _log;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    /// <summary>The sets of a data folder's settings.</summary>
    /// <param name="dataFolder">The folder of settings.json and sites.json.</param>
    /// <param name="environment">For the manifest.</param>
    /// <param name="settingsSchema">The format of settings.json this build writes. Not used yet.</param>
    /// <param name="sitesSchema">The format of sites.json this build writes. Not used yet.</param>
    /// <param name="log">Takes what happened; true marks a failure.</param>
    /// <param name="time">The clock.</param>
    public VersionFolders(
        string dataFolder, SnapshotEnvironment environment, int settingsSchema, int sitesSchema,
        Action<bool, string> log, TimeProvider? time = null)
    {
        _data = dataFolder;
        _environment = SetContents.Forgiving(environment, log);
        _log = log;
        _time = time ?? TimeProvider.System;
        Root = Path.Combine(dataFolder, Name);
    }

    /// <summary>The folder that holds a folder for each version.</summary>
    public string Root { get; }

    /// <summary>A version's folder, which may not be there.</summary>
    /// <param name="version">The version.</param>
    public string FolderOf(BuildVersion version) => Path.Combine(Root, version.FolderName);

    // The names of the folders a set has been written to, one on a line.
    private string WrittenList => Path.Combine(Root, "written.txt");

    /// <summary>
    /// Writes the live settings and sites as a version's newest set. If a setting or a site differs from the newest
    /// set there, that set is kept in <c>Earlier</c> and the new one has the next number. If only the server's own
    /// notes differ, the newest set is brought up to date and keeps its number. Never throws: a failure is logged and
    /// leaves the newest set as it was.
    /// </summary>
    /// <param name="version">The version whose set it is.</param>
    /// <param name="trigger">Why it is written, for the manifest.</param>
    /// <param name="own">The version is the running one. Makes no difference yet.</param>
    /// <returns>True if the newest set is now as the live files are.</returns>
    public bool Write(BuildVersion version, string trigger, bool own = true)
    {
        lock (_gate)
        {
            var folder = FolderOf(version);
            try
            {
                // Before the first save there is nothing to keep.
                if (!File.Exists(Path.Combine(_data, Settings))) return false;
                var settings = Read(_data, Settings)!;
                var sites = Read(_data, Sites);

                Directory.CreateDirectory(folder);
                PutRight(folder);
                var newest = Newest(folder);
                var altered = newest is null
                    ? SetContents.Altered.Settings
                    : SetContents.Compare(settings, newest.Settings);
                // The server keeps no notes of its own among the sites.
                if (SetContents.Compare(sites, newest?.Sites) != SetContents.Altered.Nothing)
                    altered = SetContents.Altered.Settings;

                if (altered == SetContents.Altered.Settings)
                {
                    // Above every number in Earlier, whatever has been done to the folder by hand.
                    var highest = Numbered(folder).Select(e => e.Number).DefaultIfEmpty(0).Max();
                    int? leaving = newest is null ? null : Math.Max(newest.Number, checked(highest + 1));
                    var number = checked((leaving ?? highest) + 1);
                    Replace(folder, Build(folder, version, trigger, settings, sites, number), leaving);
                    Attempt("removing the oldest sets", () => Prune(folder));
                    _log(false, $"Settings of {version} ({trigger}) kept as set {number} in {folder}");
                }
                else if (altered == SetContents.Altered.Bookkeeping)
                    Replace(folder, Build(folder, version, trigger, settings, sites, newest!.Number), null);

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

    /// <summary>The number of a version's newest set; null if it has none or its number cannot be read.</summary>
    /// <param name="version">The version.</param>
    public int? NewestNumber(BuildVersion version)
    {
        lock (_gate)
        {
            try
            {
                var folder = FolderOf(version);
                PutRight(folder);
                return Number(Read(folder, About));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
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
                return Written().Contains(version.FolderName, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log(true, $"The list of version folders cannot be read: {e.Message}");
                return false;
            }
        }
    }

    private sealed record Set(int Number, JsonObject Settings, JsonObject? Sites);

    // The newest set, or null if no part of one is there. One that cannot be read is not to be written over.
    private static Set? Newest(string folder)
    {
        if (!Parts.Any(p => File.Exists(Path.Combine(folder, p)))) return null;
        return new Set(
            Number(Read(folder, About)) ?? throw new IOException($"The newest set in {folder} has no number"),
            Read(folder, Settings) ?? throw new IOException($"The newest set in {folder} has no {Settings}"),
            Read(folder, Sites));
    }

    private static int? Number(JsonObject? manifest) =>
        manifest?["sequence"] is JsonValue value && value.TryGetValue(out int number) && number > 0 ? number : null;

    // Null if the file is not there.
    private static JsonObject? Read(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: Strict) as JsonObject
                   ?? throw new JsonException("The file does not hold an object");
        }
        catch (JsonException e)
        {
            throw new IOException($"{path} cannot be read: {e.Message}", e);
        }
    }

    // A whole set in a folder of its own, not yet in its place. Returns the folder.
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

    // Puts a built set in the newest one's place. That one is filed under the number given, or removed for null.
    private void Replace(string folder, string made, int? number)
    {
        var leaving = Path.Combine(folder, ".leaving");
        var left = Path.Combine(folder, ".left");
        // Made for a first set too: it is what says that the files in place are new and not yet all there.
        Directory.CreateDirectory(leaving);
        MoveParts(folder, leaving);
        Directory.Move(leaving, left);
        MoveParts(made, folder);
        // Once this is done the new set is the newest.
        if (number is { } n)
        {
            var earlier = Path.Combine(folder, "Earlier");
            Directory.CreateDirectory(earlier);
            Directory.Move(left, Path.Combine(earlier, n.ToString(CultureInfo.InvariantCulture)));
        }
        else Remove(folder, left);
        Attempt("removing an empty folder", () => Directory.Delete(made));
    }

    // Undoes what a run that was stopped, or a failure, left part done, and removes sets that were never put in place.
    private void PutRight(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var leaving = Path.Combine(folder, ".leaving");
        var left = Path.Combine(folder, ".left");
        if (Directory.Exists(left))
        {
            foreach (var part in Parts) File.Delete(Path.Combine(folder, part));
            // This may be stopped too: from here the files in place are again the old ones.
            Directory.Move(left, leaving);
        }
        if (Directory.Exists(leaving))
        {
            MoveParts(leaving, folder);
            Directory.Delete(leaving, true);
        }
        foreach (var part in Directory.GetDirectories(folder, PartSet + "*"))
            Attempt("removing a part set", () => Directory.Delete(part, true));
    }

    private static void MoveParts(string from, string to)
    {
        foreach (var part in Parts)
            if (File.Exists(Path.Combine(from, part)))
                File.Move(Path.Combine(from, part), Path.Combine(to, part), overwrite: true);
    }

    // Renamed first, so that a set is never seen part removed. Throws only if it is still whole.
    private void Remove(string folder, string set)
    {
        var going = Path.Combine(folder, PartSet + Guid.NewGuid().ToString("N"));
        Directory.Move(set, going);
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
        var found = new List<(string, int)>();
        var earlier = Path.Combine(folder, "Earlier");
        if (!Directory.Exists(earlier)) return found;
        foreach (var path in Directory.GetDirectories(earlier))
        {
            var name = Path.GetFileName(path);
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
                && name[0] != '0')
                found.Add((path, number));
        }
        return found;
    }

    private string[] Written() => File.Exists(WrittenList)
        ? [.. File.ReadAllLines(WrittenList).Select(l => l.Trim()).Where(l => l.Length > 0)]
        : [];

    private void List(BuildVersion version)
    {
        var written = Written();
        if (written.Contains(version.FolderName, StringComparer.OrdinalIgnoreCase)) return;
        // Whole or not at all: part of a name could be the name of another version's folder.
        var next = WrittenList + ".tmp";
        File.WriteAllLines(next, [.. written, version.FolderName]);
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
