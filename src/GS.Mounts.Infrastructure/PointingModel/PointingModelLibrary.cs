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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>What about a mount makes a model's syncs mean something (spec sections 10.2 and 10.3).</summary>
/// <param name="DriverId">The driver.</param>
/// <param name="StepsAxis1">Steps to a turn of the first axis.</param>
/// <param name="StepsAxis2">Steps to a turn of the second.</param>
/// <param name="Alignment">The alignment mode.</param>
/// <param name="Southern">The site is south of the equator.</param>
public sealed record MountFingerprint(string DriverId, long StepsAxis1, long StepsAxis2, string Alignment, bool Southern)
{
    /// <summary>The names of what is not the same: Driver, Steps, Alignment, Hemisphere.</summary>
    public IReadOnlyList<string> Differences(MountFingerprint other)
    {
        var names = new List<string>();
        if (DriverId != other.DriverId) names.Add("Driver");
        if (StepsAxis1 != other.StepsAxis1 || StepsAxis2 != other.StepsAxis2) names.Add("Steps");
        if (Alignment != other.Alignment) names.Add("Alignment");
        if (Southern != other.Southern) names.Add("Hemisphere");
        return names;
    }
}

/// <summary>A model as its file holds it (spec section 10.2): a telescope on a mount. Its measurements are in the points log beside it.</summary>
public sealed record PointingModelInfo
{
    /// <summary>The mount it was made on, or null until it has been on one.</summary>
    public MountFingerprint? Fingerprint { get; init; }

    /// <summary>The saved site it is meant for, or null. Only this computer's sites manager knows the number.</summary>
    public int? DefaultSiteId { get; init; }

    /// <summary>The schema of the file. One with no number is in format 1, so 1 stays the default.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>What links the model to the slot's settings; renaming keeps it.</summary>
    public Guid Id { get; init; }

    /// <summary>The name shown, which the file is named after.</summary>
    public string Name { get; init; } = "";

    /// <summary>The telescope.</summary>
    public string Telescope { get; init; } = "";

    /// <summary>The person's note.</summary>
    public string Note { get; init; } = "";

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedUtc { get; init; }

    /// <summary>The telescope stays on a fixed pier (spec section 11.2): the model survives a power loss, and needs two agreeing sessions.</summary>
    public bool PermanentPier { get; init; }

    /// <summary>Setups that began before this give no CH or NP to later ones: set when the telescope was changed.</summary>
    public DateTimeOffset? CarryFromUtc { get; init; }

    /// <summary>Series begun before this no longer count towards its score: set by a reset, or a change of tube assembly it was kept for.</summary>
    public DateTimeOffset? RateFromUtc { get; init; }

    /// <summary>Series begun before this were taken on another mount and cannot be copied forward.</summary>
    public DateTimeOffset? OtherMountUtc { get; init; }

    /// <summary>A series being copied forward, until new syncs agree with it.</summary>
    public Guid? CopyFrom { get; init; }

    /// <summary>The series it will be copied into.</summary>
    public Guid? CopyInto { get; init; }

    /// <summary>When its file last changed.</summary>
    public DateTimeOffset ModifiedUtc { get; init; }
}

// A model in one file, for export: the model's own fields and every measurement (spec section 10.4).
internal sealed record PointingModelFile
{
    public int SchemaVersion { get; init; }
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string Telescope { get; init; } = "";
    public string Note { get; init; } = "";
    public bool PermanentPier { get; init; }
    public DateTimeOffset? CarryFromUtc { get; init; }
    public DateTimeOffset? RateFromUtc { get; init; }
    public DateTimeOffset? OtherMountUtc { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public MountFingerprint? Fingerprint { get; init; }
    public List<MeasurementRecord?> Measurements { get; init; } = [];
}

/// <summary>A model that was deleted and can still be brought back.</summary>
/// <param name="Model">The model.</param>
/// <param name="DeletedUtc">When.</param>
/// <param name="Measurements">The syncs in its log.</param>
public sealed record DeletedPointingModel(PointingModelInfo Model, DateTimeOffset DeletedUtc, int Measurements);

/// <summary>
/// The models of one mount (spec sections 10.1, 11.2 and 11.4): {name}.json with {name}.points.jsonl beside it, and deleted\ where a
/// deleted model waits 30 days for Undo. Not thread safe: the model's worker is the one caller.
/// </summary>
public sealed class PointingModelLibrary
{
    /// <summary>The format of a model file this build writes.</summary>
    internal const int CurrentFormat = 1;

    private const string PointsSuffix = ".points.jsonl";
    private const string StampFormat = "yyyyMMddHHmmss";
    private static readonly TimeSpan KeepDeleted = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", "frame", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })],
        StringComparer.OrdinalIgnoreCase);

    // What a model file's name ends in: the file, its backup, or either as it was before it was brought up to date.
    private static readonly Regex ModelFileName =
        new(@"\.json(\.bak)?(?<kept>\.v\d+\.bak)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly string _folder;
    private readonly TimeProvider _time;

    // Files found held by another program after the whole wait. They are not waited for again until they can be read:
    // the files are looked at many times over in one action, and each look would take a second.
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The library in a mount's folder.</summary>
    public PointingModelLibrary(string folder, TimeProvider time)
    {
        _folder = folder;
        _time = time;
    }

    private string DeletedFolder => Path.Combine(_folder, PointingModelFolders.DeletedName);

    /// <summary>
    /// The service's hold on the folder, when a service is what uses the library: nothing is read or written once
    /// another service has taken the folder, and it is not taken in the middle of one of the calls below.
    /// </summary>
    internal PointingModelFolderHold? Hold { get; init; }

    /// <summary>The format of a model file written and read. Set by tests alone.</summary>
    internal int Format { get; init; } = CurrentFormat;

    /// <summary>The steps that bring an older model file up to date. There are none yet; set by tests alone.</summary>
    internal IReadOnlyList<ISettingsMigration> Steps { get; init; } = [];

    /// <summary>For a test: told each time a held file is about to be tried again, in place of the wait.</summary>
    internal Action? Wait { get; set; }

    /// <summary>A line for the log: why a file a load left as it is could not be used.</summary>
    internal event Action<string>? Report;

    /// <summary>
    /// Every model, oldest first. A file in a newer format, or one another program holds, is not listed, and is left
    /// as it is.
    /// </summary>
    /// <param name="problems">What was wrong with a file that could not be read or is left, when wanted.</param>
    /// <param name="left">Those of the problems that are of files left as they are, when wanted.</param>
    public IReadOnlyList<PointingModelInfo> List(List<string>? problems = null, List<string>? left = null)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        return [.. Entries(problems, left).Select(e => e.Info)
            .OrderBy(m => m.CreatedUtc).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The model with this id, else the oldest. A mount with none gets a first one, which takes over the points log written before
    /// there were models.
    /// </summary>
    public PointingModelInfo Active(Guid? id, List<string>? problems = null, List<string>? left = null)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var models = List(problems, left);
        if (models.Count > 0) return models.FirstOrDefault(m => m.Id == id) ?? models[0];

        var first = Create(NextName(), "");
        var legacy = Path.Combine(_folder, "points.jsonl");
        var points = Path.Combine(_folder, PointsFile(first.Id));
        if (File.Exists(legacy) && !File.Exists(points)) File.Move(legacy, points);
        return first;
    }

    /// <summary>The name of a model's points log, within the mount's folder.</summary>
    /// <exception cref="KeyNotFoundException">There is no such model.</exception>
    public string PointsFile(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        return Find(id) is { } entry
            ? entry.Stem + PointsSuffix
            : throw new KeyNotFoundException("There is no such pointing model");
    }

    /// <summary>
    /// The name for a model that is given none: Model 1a, then 1b to 1z, then Model 2a. The first one free, counting the
    /// deleted models that can still be brought back and the files left as they are. The same words in every language.
    /// </summary>
    public string NextName()
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var used = List().Select(m => m.Name).Concat(Deleted().Select(d => d.Model.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var number = 1; ; number++)
        {
            for (var letter = 'a'; letter <= 'z'; letter++)
            {
                var name = string.Create(CultureInfo.InvariantCulture, $"Model {number}{letter}");
                if (!used.Contains(name) && !IsLeft(name)) return name;
            }
        }
    }

    /// <summary>Whether a name is one of those given by default, now or before the letters: Model 1a, Model 1, Model 1 (2).</summary>
    public static bool IsDefaultName(string name) => DefaultName.IsMatch(name.Trim());

    private static readonly Regex DefaultName = new(@"^Model \d+[a-z]?( \(\d+\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Makes a model. A name that another already has gets a number.</summary>
    public PointingModelInfo Create(string name, string telescope)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var now = _time.GetUtcNow();
        var (shown, stem) = Free(name, null);
        var info = new PointingModelInfo
        {
            SchemaVersion = Format, Id = Guid.NewGuid(), Name = shown, Telescope = telescope.Trim(),
            CreatedUtc = now, ModifiedUtc = now,
        };
        Write(stem, info);
        return info;
    }

    /// <summary>Changes a model's name, telescope and note, renaming its files with it. Null when there is no such model.</summary>
    public PointingModelInfo? Change(Guid id, string name, string telescope, string note, bool? permanentPier = null)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var (shown, stem) = Free(name, entry.Stem);
        var info = entry.Info with { Name = shown, Telescope = telescope.Trim(), Note = note.Trim(), PermanentPier = permanentPier ?? entry.Info.PermanentPier, ModifiedUtc = _time.GetUtcNow() };
        if (stem != entry.Stem)
        {
            Move(_folder, entry.Stem, _folder, stem);
        }

        Write(stem, info);
        return info;
    }

    /// <summary>Sets or clears a model's default site. Null when there is no such model.</summary>
    public PointingModelInfo? AtSite(Guid id, int? siteId)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { DefaultSiteId = siteId, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>Records the mount a model is used with. Null when there is no such model.</summary>
    public PointingModelInfo? UsedWith(Guid id, MountFingerprint mount)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { Fingerprint = mount, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>Stops setups up to this time giving CH or NP to later ones. Null when there is no such model.</summary>
    public PointingModelInfo? CarryNothingBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { CarryFromUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>Stops series up to this time counting towards the score. Null when there is no such model.</summary>
    public PointingModelInfo? RateNothingBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { RateFromUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>Series begun before this time were taken on another mount.</summary>
    public PointingModelInfo? TakenElsewhereBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { OtherMountUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>Keeps the series being copied forward and the one it goes into, or neither.</summary>
    public PointingModelInfo? Copying(Guid id, Guid? from, Guid? into)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { CopyFrom = from, CopyInto = into, ModifiedUtc = _time.GetUtcNow() };
        Write(entry.Stem, info);
        return info;
    }

    /// <summary>A new model with another's details and measurements. Null when there is no such model.</summary>
    public PointingModelInfo? Copy(Guid id, string name)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var copy = Create(name, entry.Info.Telescope);
        var points = Path.Combine(_folder, entry.Stem + PointsSuffix);
        if (File.Exists(points)) File.Copy(points, Path.Combine(_folder, PointsFile(copy.Id)));
        if (entry.Info.CarryFromUtc is { } from) CarryNothingBefore(copy.Id, from);
        if (entry.Info.RateFromUtc is { } rated) RateNothingBefore(copy.Id, rated);
        if (entry.Info.OtherMountUtc is { } elsewhere) TakenElsewhereBefore(copy.Id, elsewhere);
        if (entry.Info.Fingerprint is { } mount) UsedWith(copy.Id, mount);
        if (entry.Info.DefaultSiteId is { } site) AtSite(copy.Id, site);
        return Change(copy.Id, copy.Name, copy.Telescope, entry.Info.Note, entry.Info.PermanentPier);
    }

    /// <summary>A model as one file to take away, or null when there is no such model.</summary>
    public (string Name, string Contents)? Export(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info;
        var file = new PointingModelFile
        {
            SchemaVersion = 1, Id = info.Id, Name = info.Name, Telescope = info.Telescope, Note = info.Note,
            PermanentPier = info.PermanentPier, CarryFromUtc = info.CarryFromUtc, RateFromUtc = info.RateFromUtc, OtherMountUtc = info.OtherMountUtc, CreatedUtc = info.CreatedUtc, Fingerprint = info.Fingerprint,
            Measurements = [.. new PointingModelStorage(_folder) { PointsFile = entry.Stem + PointsSuffix }.LoadPoints([])],
        };
        return (entry.Stem + ".gspm.json", JsonSerializer.Serialize(file, PointingModelStorage.Json));
    }

    /// <summary>
    /// Adds a model from an exported file, checked first. One already here is not replaced: the new one gets its own id and a numbered name.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a sound model; nothing was written.</exception>
    public PointingModelInfo Import(string contents)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        PointingModelFile? file;
        try
        {
            file = JsonSerializer.Deserialize<PointingModelFile>(contents, PointingModelStorage.Json);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The file is not a pointing model: {e.Message}");
        }

        if (file is not { SchemaVersion: 1 } || file.Id == Guid.Empty || string.IsNullOrWhiteSpace(file.Name)
            || file.Telescope is null || file.Note is null || file.Measurements is null)
            throw new InvalidDataException("The file is not a pointing model this version can read");
        var records = file.Measurements.OfType<MeasurementRecord>().ToList();
        if (records.Count != file.Measurements.Count || records.Any(r => !PointingModelStorage.Sound(r))
            || records.Select(r => r.Id).Distinct().Count() != records.Count)
            throw new InvalidDataException("The file has a measurement that is not sound");

        // A file left as it is may be the same model, and its id is not known: the import then gets one of its own.
        var left = new List<string>();
        var taken = List(null, left).Any(m => m.Id == file.Id) || left.Count > 0;
        var (shown, stem) = Free(file.Name, null);
        var info = new PointingModelInfo
        {
            SchemaVersion = Format,
            Id = taken ? Guid.NewGuid() : file.Id, Name = shown, Telescope = file.Telescope, Note = file.Note,
            PermanentPier = file.PermanentPier, CarryFromUtc = file.CarryFromUtc, RateFromUtc = file.RateFromUtc, OtherMountUtc = file.OtherMountUtc, CreatedUtc = file.CreatedUtc, Fingerprint = file.Fingerprint, ModifiedUtc = _time.GetUtcNow(),
        };
        Directory.CreateDirectory(_folder);
        File.WriteAllLines(Path.Combine(_folder, stem + PointsSuffix), records.Select(r => JsonSerializer.Serialize(r, PointingModelStorage.Json)));
        Write(stem, info);
        return info;
    }

    /// <summary>Moves a model to deleted\, where <see cref="Undo"/> finds it for 30 days.</summary>
    public bool Delete(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return false;
        var stamp = _time.GetUtcNow().UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);
        Move(_folder, entry.Stem, Path.Combine(DeletedFolder, $"{stamp}-{id:N}"), entry.Stem);
        return true;
    }

    /// <summary>The models that can still be brought back, the latest deleted first. Older ones are removed here.</summary>
    public IReadOnlyList<DeletedPointingModel> Deleted()
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        return [.. DeletedEntries().OrderByDescending(d => d.DeletedUtc).Select(d =>
        {
            var points = Path.Combine(d.Folder, d.Stem + PointsSuffix);
            var count = File.Exists(points) ? File.ReadLines(points).Count(l => l.Length > 0 && !l.Contains("\"Changes\":\"", StringComparison.Ordinal)) : 0;
            return new DeletedPointingModel(d.Info, d.DeletedUtc, count);
        })];
    }

    /// <summary>Brings a deleted model back, under a numbered name if its own has been taken since.</summary>
    public bool Undo(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var found = DeletedEntries().FirstOrDefault(d => d.Info.Id == id);
        if (found.Folder is null) return false;
        var (shown, stem) = Free(found.Info.Name, null);
        Move(found.Folder, found.Stem, _folder, stem);
        if (shown != found.Info.Name) Write(stem, found.Info with { Name = shown, ModifiedUtc = _time.GetUtcNow() });
        if (!HoldsNewer(found.Folder)) Directory.Delete(found.Folder, recursive: true);
        return true;
    }

    private List<(string Folder, string Stem, PointingModelInfo Info, DateTimeOffset DeletedUtc)> DeletedEntries()
    {
        var found = new List<(string, string, PointingModelInfo, DateTimeOffset)>();
        if (!Directory.Exists(DeletedFolder)) return found;
        foreach (var folder in Directory.GetDirectories(DeletedFolder))
        {
            var name = Path.GetFileName(folder);
            if (name.Length < StampFormat.Length || !DateTimeOffset.TryParseExact(name[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var when)) continue;
            // An earlier build could put whole mount folders under deleted\: those are not this library's to remove.
            if (name.Length == StampFormat.Length) continue;
            if (_time.GetUtcNow() - when > KeepDeleted)
            {
                // One a newer version deleted is that version's to remove.
                if (!HoldsNewer(folder)) Directory.Delete(folder, recursive: true);
                continue;
            }

            foreach (var file in Directory.GetFiles(folder, "*.json"))
                if (Open(file, out _) is { } info)
                    found.Add((folder, Path.GetFileNameWithoutExtension(file), info, when));
        }

        return found;
    }

    private (string Stem, PointingModelInfo Info)? Find(Guid id)
    {
        foreach (var entry in Entries(null, null))
            if (entry.Info.Id == id)
                return entry;
        return null;
    }

    private List<(string Stem, PointingModelInfo Info)> Entries(List<string>? problems, List<string>? left)
    {
        var entries = new List<(string, PointingModelInfo)>();
        if (!Directory.Exists(_folder)) return entries;
        var stems = Directory.GetFiles(_folder)
            .Select(Path.GetFileName)
            .Where(f => f!.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json.bak", StringComparison.OrdinalIgnoreCase))
            .Select(f => f![..f!.LastIndexOf(".json", StringComparison.OrdinalIgnoreCase)])
            .Where(s => !s.Equals("frame", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var stem in stems)
        {
            var path = Path.Combine(_folder, stem + ".json");
            var info = Open(path, out var why);
            if (info is null && why is null)
            {
                if (File.Exists(path)) Quarantine(path, problems);
                path += ".bak";
                info = Open(path, out why);
                if (info is not null) Write(stem, info);
                else if (why is null && File.Exists(path)) Quarantine(path, problems);
            }

            // Left as it is, with its backup: neither is used, moved or written.
            if (why is not null)
            {
                problems?.Add(why.Why);
                left?.Add(why.Why);
                if (problems is not null && PointingModelFormat.Line(path, why) is { } line) Report?.Invoke(line);
            }

            if (info is not null) entries.Add((stem, info));
        }

        return entries;
    }

    // A model from its file, brought up to date first if it is older. Null when it is damaged or not there, and when
    // it is to be left as it is: then with why.
    private PointingModelInfo? Open(string path, out LeftFile? left)
    {
        var info = PointingModelFormat.Open(
            path, Called(path), Format, Steps, patient: !_held.Contains(path), Wait, Read, out left);
        Remember(path, left?.Look == FileLook.Held);
        return info;
    }

    private FileLook Look(string path)
    {
        var look = PointingModelFormat.Look(path, Format, patient: !_held.Contains(path), Wait);
        Remember(path, look == FileLook.Held);
        return look;
    }

    private void Remember(string path, bool held)
    {
        if (held) _held.Add(path);
        else _held.Remove(path);
    }

    private static string Called(string path) => $"The pointing model file {Path.GetFileName(path)}";

    // Whether the model file of this name, or its backup, is one this build leaves as it is.
    private bool IsLeft(string stem) => new[] { ".json", ".json.bak" }
        .Any(s => Look(Path.Combine(_folder, stem + s)) is FileLook.Newer or FileLook.Older or FileLook.Held);

    // Whether a folder of a deleted model has a file in a newer format, or one that cannot be read and may be.
    private bool HoldsNewer(string folder) => Directory.GetFiles(folder)
        .Any(f => ModelFileName.IsMatch(f) && Look(f) is FileLook.Newer or FileLook.Held);

    private PointingModelInfo? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<PointingModelInfo>(File.ReadAllText(path), Json) is { } info
                   && info.SchemaVersion == Format
                   && info.Id != Guid.Empty && info.Name is { Length: > 0 } && info.Telescope is not null && info.Note is not null
                ? info
                : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A damaged file is kept, out of the way, and never discarded (spec 10.3).
    private void Quarantine(string path, List<string>? problems)
    {
        var corrupt = Path.Combine(_folder, "corrupt");
        Directory.CreateDirectory(corrupt);
        var stamp = _time.GetUtcNow().UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);
        File.Move(path, Path.Combine(corrupt, $"{stamp}-{Path.GetFileName(path)}"), overwrite: true);
        problems?.Add($"The pointing model file {Path.GetFileName(path)} could not be read and was moved to corrupt");
    }

    // Written whole to a temporary file, then swapped in, keeping the previous one as the backup.
    private void Write(string stem, PointingModelInfo info)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, stem + ".json");
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, info, Json);
            stream.Flush(flushToDisk: true);
        }

        PointingModelFormat.Swap(temporary, path, Format, Wait);
    }

    // A model's files, and those kept from before they were brought up to date. A backup in a newer format stays. With
    // one that cannot be read just now, and may be newer, nothing is moved: left behind, a backup that proved to be
    // this model's own would bring it back under its old name.
    private void Move(string from, string stem, string to, string toStem)
    {
        var moving = new List<string>();
        string[] suffixes = [PointsSuffix, PointsSuffix + ".bak", .. Kept(from, stem), ".json.bak", ".json"];
        foreach (var suffix in suffixes)
        {
            var source = Path.Combine(from, stem + suffix);
            if (!File.Exists(source)) continue;
            var look = ModelFileName.IsMatch(suffix) ? Look(source) : FileLook.Known;
            if (look == FileLook.Held) throw new IOException(PointingModelFormat.HeldNow(Called(source)));
            if (look != FileLook.Newer) moving.Add(suffix);
        }

        Directory.CreateDirectory(to);
        foreach (var suffix in moving)
            File.Move(Path.Combine(from, stem + suffix), Path.Combine(to, toStem + suffix));
    }

    // What follows the stem in the names of the files kept from before a model was brought up to date.
    private static IEnumerable<string> Kept(string folder, string stem) => !Directory.Exists(folder) ? [] :
        Directory.GetFiles(folder, stem + ".json.*").Select(f => Path.GetFileName(f)[stem.Length..])
            .Where(s => ModelFileName.Match(s) is { Index: 0 } match && match.Groups["kept"].Success);

    // The name to show and the file stem for it, numbered until no other model's files have it. own is the stem being renamed.
    private (string Shown, string Stem) Free(string name, string? own)
    {
        var shown = name.Trim();
        if (shown.Length == 0) shown = "Model";
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? shown : $"{shown} ({n})";
            var stem = Stem(candidate);
            var taken = !string.Equals(stem, own, StringComparison.OrdinalIgnoreCase)
                        && (new[] { ".json", ".json.bak", PointsSuffix }
                                .Any(s => File.Exists(Path.Combine(_folder, stem + s)))
                            || Kept(_folder, stem).Any());
            if (!taken) return (candidate, stem);
        }
    }

    private static string Stem(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]);
        if (safe.Length > 64) safe = safe[..64];
        safe = safe.Trim().TrimEnd('.', ' ');
        if (safe.Length == 0) safe = "Model";
        // Windows reserves the device names with any extension after them.
        return Reserved.Contains(safe.Split('.')[0].TrimEnd()) ? safe + "_" : safe;
    }
}
