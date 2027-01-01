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
/// <param name="Measurements">The syncs in its log, or null while the log cannot be read.</param>
public sealed record DeletedPointingModel(PointingModelInfo Model, DateTimeOffset DeletedUtc, int? Measurements);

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
    // Each with what refused it.
    private readonly Dictionary<string, Exception> _held = new(StringComparer.OrdinalIgnoreCase);

    // Each model as its file was last read or written, by the stem of the file. A model whose file is held later on is
    // still there, as it was.
    private readonly Dictionary<string, PointingModelInfo> _read = new(StringComparer.OrdinalIgnoreCase);

    // The models with a change that could not be saved, as they are in use.
    private readonly Dictionary<Guid, (string Stem, PointingModelInfo Info, string Why)> _unsaved = [];

    // The files saved with no new backup, each told of once, and what is still to be told.
    private readonly HashSet<string> _noBackup = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _news = [];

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

    /// <summary>
    /// For a test: called after each step of a move of a model's files, where the computer may go off.
    /// </summary>
    internal Action? Moved { get; set; }

    /// <summary>
    /// For a test: called when a model file has been looked for, before it is known that it is not there.
    /// </summary>
    internal Action? Looked { get; set; }

    /// <summary>A line for the log: why a file a load left as it is could not be used.</summary>
    internal event Action<string>? Report;

    /// <summary>
    /// The models with a change that is in use and not in the file, because the file is held or cannot be written:
    /// the model's name, its file and why, to follow a colon.
    /// </summary>
    internal IReadOnlyList<(Guid Id, string Name, string File, string Why)> Unsaved =>
        [.. _unsaved.Select(u => (u.Key, u.Value.Info.Name, u.Value.Stem + ".json", u.Value.Why))];

    /// <summary>
    /// Whether the last look at the models left out one that another program held and that had not been read before.
    /// </summary>
    internal bool SomeHeld { get; private set; }

    /// <summary>Whether a file that was held can be read now. It is tried once.</summary>
    internal bool AnyLetGo()
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        return _held.Keys.ToList().Any(path => Look(path) != FileLook.Held);
    }

    /// <summary>Whether the last <see cref="Active"/> found no model at all and made one.</summary>
    internal bool MadeFirst { get; private set; }

    /// <summary>What there is to tell of models saved with no new backup, each once.</summary>
    internal IReadOnlyList<string> TakeNews()
    {
        string[] news = [.. _news];
        _news.Clear();
        return news;
    }

    /// <summary>Tries again to save the changes that could not be saved.</summary>
    /// <param name="patient">
    /// Whether to try for about a second. Once one file has been waited for in vain the others are tried once.
    /// </param>
    internal void SaveUnsaved(bool patient)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        foreach (var (id, (stem, info, _)) in _unsaved.ToList())
        {
            var path = Path.Combine(_folder, stem + ".json");
            if (patient) _held.Remove(path);
            try
            {
                var there = Open(path, out var left, patient);
                if (left is not null) throw new PointingModelFileException(PointingModelFormat.Reason(path, left));
                if (there is not null && there.Id != id)
                    throw new PointingModelFileException($"{stem}.json is another model's file now");
                // Read and damaged: it is not to become the backup.
                if (_damaged) Quarantine(path, null);
                Save(stem, info, patient);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _unsaved[id] = (stem, info, PointingModelFormat.Reason(path, e));
            }

            if (_unsaved.ContainsKey(id)) patient = false;
        }
    }

    /// <summary>Why a model that was here cannot be found any more, to follow a colon.</summary>
    internal string WhyGone(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        foreach (var stem in _read.Where(r => r.Value.Id == id).Select(r => r.Key).ToList())
        {
            var path = Path.Combine(_folder, stem + ".json");
            Open(path, out var left);
            return left is null ? $"{stem}.json is no longer there" : PointingModelFormat.Reason(path, left);
        }

        return "it is no longer there";
    }

    /// <summary>
    /// Every model, oldest first. A file in a newer format is not listed, nor one another program holds that was not
    /// read before it was held. Each is left as it is.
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
    /// <param name="id">The model wanted.</param>
    /// <param name="problems">As for <see cref="List"/>.</param>
    /// <param name="left">As for <see cref="List"/>.</param>
    /// <param name="notIfHeld">
    /// Makes no first model when a file is held by another program: it may be the model wanted.
    /// </param>
    /// <exception cref="PointingModelFilesLeftException">No model was made, for that reason.</exception>
    public PointingModelInfo Active(
        Guid? id, List<string>? problems = null, List<string>? left = null, bool notIfHeld = false)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        left ??= [];
        MadeFirst = false;
        var models = List(problems, left);
        if (models.Count > 0) return models.FirstOrDefault(m => m.Id == id) ?? models[0];
        if (notIfHeld && SomeHeld) throw new PointingModelFilesLeftException(string.Join(". ", left));

        MadeFirst = true;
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

    /// <summary>
    /// Changes a model's name, telescope and note, renaming its files with it. Null when there is no such model. Like
    /// every change below, one that cannot be written to the model's file is kept and tried again
    /// (<see cref="Unsaved"/>).
    /// </summary>
    /// <param name="id">The model.</param>
    /// <param name="name">The name typed. One that another model has gets a number.</param>
    /// <param name="telescope">The telescope.</param>
    /// <param name="note">The note.</param>
    /// <param name="permanentPier">Whether it is on a permanent pier, or null to leave that as it is.</param>
    /// <param name="moving">
    /// Called before the files are given another name, which can be so with the model's own name kept: a rename that
    /// was stopped part way is then finished. What it throws stops the change with nothing done.
    /// </param>
    /// <exception cref="PointingModelFileException">The files could not be renamed; nothing was changed.</exception>
    public PointingModelInfo? Change(
        Guid id, string name, string telescope, string note, bool? permanentPier = null, Action? moving = null)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var (shown, stem) = To();
        if (stem != entry.Stem && moving is not null)
        {
            moving();
            // The points log may have grown, and with it what counts as a spare of it.
            (shown, stem) = To();
        }

        var info = entry.Info with { Name = shown, Telescope = telescope.Trim(), Note = note.Trim(), PermanentPier = permanentPier ?? entry.Info.PermanentPier, ModifiedUtc = _time.GetUtcNow() };
        if (stem != entry.Stem)
        {
            Move(_folder, entry.Stem, _folder, stem);
            _read.Remove(entry.Stem);
            _read[stem] = info;
        }

        Save(stem, info);
        return info;

        (string Shown, string Stem) To() => Free(name, entry.Stem, to => IsSpare(to, _folder, entry.Stem));
    }

    /// <summary>Sets or clears a model's default site. Null when there is no such model.</summary>
    public PointingModelInfo? AtSite(Guid id, int? siteId)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { DefaultSiteId = siteId, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>Records the mount a model is used with. Null when there is no such model.</summary>
    public PointingModelInfo? UsedWith(Guid id, MountFingerprint mount)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { Fingerprint = mount, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>Stops setups up to this time giving CH or NP to later ones. Null when there is no such model.</summary>
    public PointingModelInfo? CarryNothingBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { CarryFromUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>Stops series up to this time counting towards the score. Null when there is no such model.</summary>
    public PointingModelInfo? RateNothingBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { RateFromUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>Series begun before this time were taken on another mount.</summary>
    public PointingModelInfo? TakenElsewhereBefore(Guid id, DateTimeOffset time)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { OtherMountUtc = time, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>Keeps the series being copied forward and the one it goes into, or neither.</summary>
    public PointingModelInfo? Copying(Guid id, Guid? from, Guid? into)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info with { CopyFrom = from, CopyInto = into, ModifiedUtc = _time.GetUtcNow() };
        Save(entry.Stem, info);
        return info;
    }

    /// <summary>A new model with another's details and measurements. Null when there is no such model.</summary>
    /// <exception cref="PointingModelFileException">The points log could not be copied; no model was made.</exception>
    public PointingModelInfo? Copy(Guid id, string name)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var now = _time.GetUtcNow();
        var (shown, stem) = Free(name, null);
        var copy = entry.Info with
        {
            SchemaVersion = Format, Id = Guid.NewGuid(), Name = shown, CopyFrom = null, CopyInto = null,
            CreatedUtc = now, ModifiedUtc = now,
        };
        // The syncs first: a copy without them would be taken for a whole one.
        var points = Path.Combine(_folder, stem + PointsSuffix);
        CopyLog(Path.Combine(_folder, entry.Stem + PointsSuffix), points);
        try
        {
            Write(stem, copy);
        }
        catch
        {
            RemoveCopy(points);
            throw;
        }

        return copy;
    }

    /// <summary>A model as one file to take away, or null when there is no such model.</summary>
    /// <exception cref="PointingModelFileException">Its points log could not be read.</exception>
    public (string Name, string Contents)? Export(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return null;
        var info = entry.Info;
        var points = entry.Stem + PointsSuffix;
        List<MeasurementRecord> records;
        try
        {
            var storage = new PointingModelStorage(_folder) { PointsFile = points, Wait = Wait };
            records = storage.LoadPoints([], patient: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PointingModelFileException(PointingModelFormat.Reason(points, e));
        }

        var file = new PointingModelFile
        {
            SchemaVersion = 1, Id = info.Id, Name = info.Name, Telescope = info.Telescope, Note = info.Note,
            PermanentPier = info.PermanentPier, CarryFromUtc = info.CarryFromUtc, RateFromUtc = info.RateFromUtc, OtherMountUtc = info.OtherMountUtc, CreatedUtc = info.CreatedUtc, Fingerprint = info.Fingerprint,
            Measurements = [.. records],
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
        // A deleted model can come back, and would then share the id.
        var taken = List(null, left).Any(m => m.Id == file.Id) || left.Count > 0
                    || DeletedEntries().Any(d => d.Info.Id == file.Id);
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
    /// <exception cref="PointingModelFileException">The files could not be moved, and none was.</exception>
    public bool Delete(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (Find(id) is not { } entry) return false;
        // A change still to be saved goes with it, for the undo.
        if (_unsaved.ContainsKey(id)) SaveUnsaved(patient: true);
        if (_unsaved.TryGetValue(id, out var unsaved)) throw new PointingModelFileException(unsaved.Why);
        var stamp = _time.GetUtcNow().UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);
        Move(_folder, entry.Stem, Path.Combine(DeletedFolder, $"{stamp}-{id:N}"), entry.Stem);
        _read.Remove(entry.Stem);
        return true;
    }

    /// <summary>The models that can still be brought back, the latest deleted first. Older ones are removed here.</summary>
    public IReadOnlyList<DeletedPointingModel> Deleted()
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        return [.. DeletedEntries().OrderByDescending(d => d.DeletedUtc).Select(d =>
        {
            return new DeletedPointingModel(d.Info, d.DeletedUtc, Syncs(Path.Combine(d.Folder, d.Stem + PointsSuffix)));
        })];

        static int? Syncs(string log)
        {
            try
            {
                return File.Exists(log)
                    ? File.ReadLines(log).Count(
                        l => l.Length > 0 && !l.Contains("\"Changes\":\"", StringComparison.Ordinal))
                    : 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Brings a deleted model back, under a numbered name if its own has been taken since. False when it is not among
    /// the deleted ones.
    /// </summary>
    /// <exception cref="PointingModelFileException">Its files could not be read or moved; none was moved.</exception>
    public bool Undo(Guid id)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var found = DeletedEntries().FirstOrDefault(d => d.Info.Id == id);
        if (found.Folder is null)
        {
            if (!Directory.Exists(DeletedFolder)) return false;
            foreach (var file in Directory.GetDirectories(DeletedFolder, $"*-{id:N}")
                         .SelectMany(f => Directory.GetFiles(f, "*.json")))
            {
                Open(file, out var left);
                if (left is not null) throw new PointingModelFileException(PointingModelFormat.Reason(file, left));
            }

            return false;
        }

        var (shown, stem) = Free(found.Info.Name, null, to => IsSpare(to, found.Folder, found.Stem));
        Move(found.Folder, found.Stem, _folder, stem);
        _read[stem] = found.Info;
        if (shown != found.Info.Name) Save(stem, found.Info with { Name = shown, ModifiedUtc = _time.GetUtcNow() });
        if (!HoldsNewer(found.Folder)) RemoveDeleted(found.Folder);
        return true;
    }

    // What another program holds in it stays until the folder is next looked at, after 30 days.
    private static void RemoveDeleted(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private List<(string Folder, string Stem, PointingModelInfo Info, DateTimeOffset DeletedUtc)> DeletedEntries()
    {
        var found = new List<(string, string, PointingModelInfo, DateTimeOffset)>();
        if (!Directory.Exists(DeletedFolder)) return found;
        var patient = true;
        foreach (var folder in Directory.GetDirectories(DeletedFolder))
        {
            var name = Path.GetFileName(folder);
            if (name.Length < StampFormat.Length || !DateTimeOffset.TryParseExact(name[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var when)) continue;
            // An earlier build could put whole mount folders under deleted\: those are not this library's to remove.
            if (name.Length == StampFormat.Length) continue;
            if (_time.GetUtcNow() - when > KeepDeleted)
            {
                // One a newer version deleted is that version's to remove. A points log with no model beside it is that
                // of a model whose move was stopped part way.
                if (!HoldsNewer(folder) && !HasLogAlone(folder)) RemoveDeleted(folder);
                continue;
            }

            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                if (Open(file, out var left, patient) is { } info)
                    found.Add((folder, Path.GetFileNameWithoutExtension(file), info, when));
                patient &= left?.Look != FileLook.Held;
            }
        }

        return found;
    }

    private static bool HasLogAlone(string folder) => Directory.GetFiles(folder, "*" + PointsSuffix)
        .Any(log => !File.Exists(log[..^PointsSuffix.Length] + ".json"));

    private (string Stem, PointingModelInfo Info)? Find(Guid id)
    {
        foreach (var entry in Entries(null, null))
            if (entry.Info.Id == id)
                return entry;
        return null;
    }

    private List<(string Stem, PointingModelInfo Info)> Entries(List<string>? problems, List<string>? left)
    {
        var entries = new List<(string Stem, PointingModelInfo Info)>();
        SomeHeld = false;
        // Files held at once are waited for at once: once one has been waited for in vain the others have had the time.
        var patient = true;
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
            var info = Open(path, out var why, patient);
            if (info is null && why is null)
            {
                if (_damaged) Quarantine(path, problems);
                path += ".bak";
                info = Open(path, out why, patient);
                if (info is not null) Write(stem, info);
                else if (_damaged) Quarantine(path, problems);
            }

            if (why?.Look == FileLook.Held)
            {
                patient = false;
                if (_read.TryGetValue(stem, out info)) why = null;
                else SomeHeld = true;
            }
            else if (info is not null)
            {
                _read[stem] = info;
            }

            // Left as it is, with its backup: neither is used, moved or written.
            if (why is not null)
            {
                problems?.Add(why.Why);
                left?.Add(why.Why);
                if (problems is not null && PointingModelFormat.Line(path, why) is { } line) Report?.Invoke(line);
            }

            if (info is null) continue;
            var changed = _unsaved.TryGetValue(info.Id, out var unsaved) && Same(unsaved.Stem, stem);
            entries.Add((stem, changed ? unsaved.Info : info));
        }

        // A file that has gone, as when a scanner that held it took it away, is written again with the change.
        foreach (var (stem, info, _) in _unsaved.Values)
            if (!File.Exists(Path.Combine(_folder, stem + ".json"))
                && !entries.Exists(e => Same(e.Stem, stem) || e.Info.Id == info.Id))
                entries.Add((stem, info));

        return entries;

        static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
    }

    // Whether the file last opened was read and found damaged, and not merely missing.
    private bool _damaged;

    // A model from its file, brought up to date first if it is older. Null when it is damaged or not there, and when
    // it is to be left as it is: then with why.
    private PointingModelInfo? Open(string path, out LeftFile? left, bool patient = true)
    {
        while (true)
        {
            _damaged = false;
            var info = PointingModelFormat.Open(
                path, Called(path), Format, Steps, patient && !_held.ContainsKey(path), Wait, Read, out left);
            Remember(path, left?.Error);
            Looked?.Invoke();
            // Not there at the look and there now, as when a scanner puts back what it took: it is still to be read.
            if (info is not null || left is not null || _damaged || !File.Exists(path)) return info;
        }
    }

    private FileLook Look(string path)
    {
        var look = PointingModelFormat.Look(path, Format, patient: !_held.ContainsKey(path), Wait, out var refused);
        Remember(path, refused);
        return look;
    }

    private void Remember(string path, Exception? refused)
    {
        if (refused is not null) _held[path] = refused;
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
            var info = JsonSerializer.Deserialize<PointingModelInfo>(File.ReadAllText(path), Json);
            if (info is { Name.Length: > 0, Telescope: not null, Note: not null } && info.SchemaVersion == Format
                && info.Id != Guid.Empty)
                return info;
        }
        catch (JsonException)
        {
        }

        _damaged = true;
        return null;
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

    // Writes a change to a model. One that cannot be written is kept, in use, until it can.
    private void Save(string stem, PointingModelInfo info, bool patient = true)
    {
        var path = Path.Combine(_folder, stem + ".json");
        string why;
        // Found held a moment ago, and waited for then.
        if (_held.TryGetValue(path, out var refused))
        {
            why = PointingModelFormat.Reason(path, refused);
        }
        else
        {
            try
            {
                Write(stem, info, patient);
                _unsaved.Remove(info.Id);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                          or PointingModelNewerFileException)
            {
                why = PointingModelFormat.Reason(path, e);
            }
        }

        _unsaved[info.Id] = (stem, info, why);
    }

    // Written whole to a temporary file, then swapped in, keeping the previous one as the backup.
    private void Write(string stem, PointingModelInfo info, bool patient = true)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, stem + ".json");
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, info, Json);
            stream.Flush(flushToDisk: true);
        }

        var left = PointingModelFormat.Swap(temporary, path, Format, Wait, patient);
        _read[stem] = info;
        if (left is null || !_noBackup.Add(path)) return;
        _news.Add($"The pointing model {info.Name} was saved, but no new backup of it was kept: "
                  + PointingModelFormat.Reason(path + ".bak", left)
                  + (left.Look == FileLook.Held ? ", which is left as it is" : ""));
    }

    // A model's files, and those kept from before they were brought up to date. A backup in a newer format stays. With
    // one that cannot be read just now, and may be newer, nothing is moved: left behind, a backup that proved to be
    // this model's own would bring it back under its old name.
    //
    // A model is never parted from its syncs, wherever this is stopped, as by the computer going off: the points log is
    // copied first and the one there was goes last, so that whichever place has the model file has the syncs too. What
    // is left over is then a spare copy (IsSpare), and at worst the backup, under a name nothing reads: a backup with
    // its own name and no model file beside it is another copy of the model. A file that is refused has those moved
    // before it put back.
    private void Move(string from, string stem, string to, string toStem)
    {
        var moving = new List<string>();
        string[] suffixes = [PointsSuffix + ".bak", .. Kept(from, stem), ".json.bak", ".json"];
        foreach (var suffix in suffixes)
        {
            var source = Path.Combine(from, stem + suffix);
            if (!File.Exists(source)) continue;
            var look = ModelFileName.IsMatch(suffix) ? Look(source) : FileLook.Known;
            if (look == FileLook.Held)
                throw new PointingModelFileException(PointingModelFormat.Reason(source, _held[source]));
            if (look != FileLook.Newer) moving.Add(suffix);
        }

        string From(string suffix) => Path.Combine(from, stem + suffix);
        string To(string suffix) => Path.Combine(to, toStem + suffix);
        var steps = new List<(string From, string To)>();
        foreach (var suffix in moving)
            steps.Add((From(suffix), To(suffix == ".json.bak" ? ".json.bak.tmp" : suffix)));
        if (moving.Contains(".json.bak")) steps.Add((To(".json.bak.tmp"), To(".json.bak")));

        var made = !Directory.Exists(to);
        Directory.CreateDirectory(to);
        // A change of capitals alone leaves the log the same file, which goes by a move as the others do.
        var (log, newLog) = (From(PointsSuffix), To(PointsSuffix));
        var copied = false;
        if (string.Equals(log, newLog, StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(log)) steps.Add((log, newLog));
        }
        else
        {
            try
            {
                copied = CopyLog(log, newLog);
            }
            catch (PointingModelFileException)
            {
                RemoveIfEmpty();
                throw;
            }
        }

        if (copied) Moved?.Invoke();
        var done = new Stack<(string From, string To)>();
        var now = log;
        try
        {
            foreach (var step in steps)
            {
                now = step.From;
                MoveOne(step.From, step.To);
                done.Push(step);
                Moved?.Invoke();
            }

            now = log;
            if (copied)
            {
                Patiently(() => File.Delete(log));
                Moved?.Invoke();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var why = PointingModelFormat.Reason(now, e);
            var stuck = false;
            foreach (var step in done)
            {
                try
                {
                    MoveOne(step.To, step.From);
                }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException)
                {
                    stuck = true;
                    why += $". Its file {Path.GetFileName(step.From)} could not be put back and is now {step.To}";
                }
            }

            // With the model file stuck where it was moved to, its syncs stay with it, in both places.
            if (copied && !stuck) RemoveCopy(newLog);
            RemoveIfEmpty();
            throw new PointingModelFileException(why);
        }

        void RemoveIfEmpty()
        {
            if (made && !Directory.EnumerateFileSystemEntries(to).Any()) RemoveDeleted(to);
        }
    }

    // A backup on its way under another name may meet what an earlier stop left there.
    private void MoveOne(string from, string to) =>
        Patiently(() => File.Move(from, to, overwrite: to.EndsWith(".json.bak.tmp", StringComparison.Ordinal)));

    private void Patiently(Action act) => Settings.JsonStore<object>.Patiently(() =>
    {
        act();
        return true;
    }, Wait);

    // Copies a points log, whole and on the disk before it has its name. False when there is none.
    private bool CopyLog(string log, string copy)
    {
        if (!File.Exists(log)) return false;
        var temporary = copy + ".tmp";
        try
        {
            Patiently(() =>
            {
                using (var source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(target);
                    target.Flush(flushToDisk: true);
                }

                // One there already is a spare that Free allowed, with nothing in it that this one lacks.
                File.Move(temporary, copy, overwrite: File.Exists(copy) && Within(copy, log));
            });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RemoveCopy(temporary);
            throw new PointingModelFileException(PointingModelFormat.Reason(log, e));
        }
    }

    // A copy that is not wanted after all. Left where it is held, it is a spare.
    private static void RemoveCopy(string copy)
    {
        try
        {
            File.Delete(copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Whether the points log that has this name to itself in the mount's folder is a spare left by a move of this
    // model that was stopped, and what else has the name is of the same move: none of it is to be numbered away from,
    // and none is written over but the log, which the model's own has all of.
    private bool IsSpare(string stem, string from, string fromStem)
    {
        var there = Path.Combine(_folder, stem + PointsSuffix);
        var own = Path.Combine(from, fromStem + PointsSuffix);
        var log = there;
        if (!File.Exists(there)) return false;
        if (Kept(_folder, stem).Append(PointsSuffix + ".bak").Any(s =>
                File.Exists(Path.Combine(_folder, stem + s)) && File.Exists(Path.Combine(from, fromStem + s))))
            return false;
        try
        {
            if (File.Exists(own)) return Within(there, own);
            // A deleted model with no log of its own: an earlier build moved the log back first, and was stopped. But
            // not where the log is another model's, one that is there or one that is deleted.
            if (from == _folder) return false;
            foreach (var other in LogsHere().Concat(DeletedEntries().Select(d =>
                         Path.Combine(d.Folder, d.Stem + PointsSuffix)).Where(File.Exists)))
            {
                log = other;
                if (!Within(there, other)) continue;
                // Should it have been this model's own after all, its syncs are found by this line.
                Report?.Invoke($"file|left|file={Path.GetFileName(there)}|error=The model brought back has no points log "
                               + $"of its own, and this one was taken for another's: {Path.GetRelativePath(_folder, other)} "
                               + "begins with the same syncs");
                return false;
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PointingModelFileException(PointingModelFormat.Reason(log, e));
        }
    }

    // The points logs that have a model beside them in the mount's folder, whether or not that one can be read just now.
    private IEnumerable<string> LogsHere() => Directory.GetFiles(_folder, "*" + PointsSuffix)
        .Where(log => log[..^PointsSuffix.Length] is var stem
                      && (File.Exists(stem + ".json") || File.Exists(stem + ".json.bak")));

    // Whether a points log has nothing that another lacks: a log only grows, so a copy made earlier begins it.
    private bool Within(string log, string other) => Settings.JsonStore<object>.Patiently(
        () => File.ReadAllBytes(other).AsSpan().StartsWith(File.ReadAllBytes(log)), Wait);

    // What follows the stem in the names of the files kept from before a model was brought up to date.
    private static IEnumerable<string> Kept(string folder, string stem) => !Directory.Exists(folder) ? [] :
        Directory.GetFiles(folder, stem + ".json.*").Select(f => Path.GetFileName(f)[stem.Length..])
            .Where(s => ModelFileName.Match(s) is { Index: 0 } match && match.Groups["kept"].Success);

    // The name to show and the file stem for it, numbered until no other model's files have it. own is the stem being renamed.
    // spare tells of a points log that has the name to itself whether it is one that may be written over.
    private (string Shown, string Stem) Free(string name, string? own, Func<string, bool>? spare = null)
    {
        var shown = name.Trim();
        if (shown.Length == 0) shown = "Model";
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? shown : $"{shown} ({n})";
            var stem = Stem(candidate);
            bool Has(string suffix) => File.Exists(Path.Combine(_folder, stem + suffix));
            var taken = !string.Equals(stem, own, StringComparison.OrdinalIgnoreCase)
                        && (Has(".json") || Has(".json.bak")
                            || (Has(PointsSuffix) || Has(PointsSuffix + ".bak") || Kept(_folder, stem).Any())
                            && spare?.Invoke(stem) != true);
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
