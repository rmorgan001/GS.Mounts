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
using System.Text.Json;
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// The files of one mount's pointing model (spec section 10): frame.json, rewritten atomically, and an append-only points log of
/// one JSON line per measurement. A failed write keeps its content for the next try and never touches what is on disk.
/// </summary>
public sealed class PointingModelStorage
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        IncludeFields = false,
        NumberHandling = JsonNumberHandling.Strict,
    };

    /// <summary>The format of frame.json this build writes.</summary>
    internal const int CurrentFormat = 1;

    private readonly string _folder;

    // The lines not yet written, by the model they are of and not by its file, which a rename changes. Used with no
    // model named, the storage has the one log and one entry here, of no model.
    private readonly Dictionary<Guid, Waiting> _pending = [];
    private Guid _model;

    private sealed class Waiting(string file)
    {
        public string File { get; set; } = file;
        public List<(string Line, bool Sync)> Lines { get; } = [];
        public string Why { get; set; } = "";
    }

    /// <summary>Opens the folder for a mount, creating it when a write needs it.</summary>
    /// <param name="folder">The mount's folder, normally PointingModels\Mount{N}.</param>
    public PointingModelStorage(string folder) => _folder = folder;

    /// <summary>Consecutive writes that failed; 0 after one succeeds.</summary>
    public int Failures { get; private set; }

    /// <summary>The last write's error, or null.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// A log line: the first failed write of a run of them, the write that ends the run, and why a frame was left.
    /// </summary>
    public event Action<string>? Report;

    private const string FrameName = "The pointing frame";

    private string FramePath => Path.Combine(_folder, "frame.json");

    /// <summary>The name of the active model's points log.</summary>
    public string PointsFile { get => _pointsFile; init => _pointsFile = value; }

    private string _pointsFile = "points.jsonl";

    private string PointsPath => Path.Combine(_folder, PointsFile);

    /// <summary>
    /// Has what is appended from now on go to this model's log. Lines still waiting for another model stay that one's.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="file">The name of its points log, which may have changed with its own.</param>
    internal void Use(Guid model, string file)
    {
        _model = model;
        _pointsFile = file;
        Renamed(model, file);
    }

    /// <summary>
    /// The points log of a model, in use or not, has another name now: what waits for it goes there.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="file">The name its log has now.</param>
    internal void Renamed(Guid model, string file)
    {
        if (_pending.TryGetValue(model, out var waiting)) waiting.File = file;
    }

    /// <summary>
    /// The syncs, and the changes to which are used, that are not written yet: of which model, how many of each, and
    /// why, to follow a colon.
    /// </summary>
    internal IReadOnlyList<(Guid Model, int Syncs, int Changes, string Why)> Unwritten =>
        [.. _pending.Select(p => (p.Key, p.Value.Lines.Count(l => l.Sync), p.Value.Lines.Count(l => !l.Sync),
            p.Value.Why))];

    /// <summary>
    /// The service's hold on the folder, when a service is what uses these files: nothing is read or written once
    /// another service has taken the folder, and it is not taken in the middle of a read or a write.
    /// </summary>
    internal PointingModelFolderHold? Hold { get; init; }

    /// <summary>The format of frame.json written and read. Set by tests alone.</summary>
    internal int Format { get; init; } = CurrentFormat;

    /// <summary>The steps that bring an older frame.json up to date. There are none yet; set by tests alone.</summary>
    internal IReadOnlyList<ISettingsMigration> Steps { get; init; } = [];

    /// <summary>For a test: told each time a held file is about to be tried again, in place of the wait.</summary>
    internal Action? Wait { get; set; }

    /// <summary>
    /// The saved frame is in a format newer than this build knows. It is left as it is, and no frame is saved, until a
    /// load finds one that can be read or none.
    /// </summary>
    public bool FrameIsNewer { get; private set; }

    /// <summary>
    /// Why the saved frame is left as it is, or null when it is not: it is newer, or older with no step that works, or
    /// could not be read just now.
    /// While there is a reason no frame is saved.
    /// </summary>
    internal string? FrameLeft { get; private set; }

    /// <summary>The saved frame is left because another program holds it, and not for what is in it.</summary>
    internal bool FrameIsHeld { get; private set; }

    /// <summary>Why the last write failed, to follow a colon, or null.</summary>
    internal string? LastReason { get; private set; }

    /// <summary>
    /// Loads the saved frame state, from the backup if the file is damaged, or null when there is none or both are
    /// unusable. A file in a newer format, or one another program holds, is left as it is, and its backup is not used
    /// in its place.
    /// </summary>
    /// <param name="problem">What was wrong with a file that could not be read or is left, or null.</param>
    public FrameState? LoadFrame(out string? problem)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        problem = null;
        FrameLeft = null;
        FrameIsNewer = FrameIsHeld = false;
        foreach (var path in new[] { FramePath, FramePath + ".bak" })
        {
            string? fault = null;
            var state = PointingModelFormat.Open(
                path, FrameName, Format, Steps, patient: true, Wait, p => ReadFrame(p, out fault), out var left);
            if (state is not null) return state;
            if (left is not null)
            {
                problem = FrameLeft = left.Why;
                FrameIsNewer = left.Look == FileLook.Newer;
                FrameIsHeld = left.Look == FileLook.Held;
                if (PointingModelFormat.Line(path, left) is { } line) Report?.Invoke(line);
                return null;
            }

            // Not there, or read and damaged.
            if (fault is null) continue;
            problem = fault;
            Quarantine(path);
        }

        return null;
    }

    private FrameState? ReadFrame(string path, out string? fault)
    {
        try
        {
            var state = JsonSerializer.Deserialize<FrameState>(File.ReadAllText(path), Json);
            fault = Valid(state) ? null : $"{Path.GetFileName(path)} is not a valid frame";
            return fault is null ? state : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            fault = $"{Path.GetFileName(path)} could not be read: {e.Message}";
            return null;
        }
    }

    // A damaged file is kept, out of the way, and never discarded (spec 10.3).
    private void Quarantine(string path)
    {
        try
        {
            var corrupt = Path.Combine(_folder, "corrupt");
            Directory.CreateDirectory(corrupt);
            File.Move(path, Path.Combine(corrupt, $"{DateTime.UtcNow:yyyyMMddHHmmss}-{Path.GetFileName(path)}"), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left where it is: the next write replaces it, keeping the backup.
        }
    }

    private bool Valid(FrameState? s) =>
        s is not null && s.SchemaVersion == Format && s.FrameId != Guid.Empty
        && new[] { s.Raw, s.Offset, s.LastCount, s.Reference, s.StepsPerRevolution, s.Modulus }.All(a => a is { Length: 2 })
        && s.StepsPerRevolution.All(x => x > 0) && s.Modulus.All(x => x > 0);

    /// <summary>Writes the frame state atomically: a temporary file, then a replace that keeps the previous file as a backup.</summary>
    /// <returns>Whether it was written. Never while the saved frame is left as it is.</returns>
    public bool SaveFrame(FrameState state)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (FrameLeft is not null) return false;
        try
        {
            return Attempt(FramePath, () =>
            {
                Directory.CreateDirectory(_folder);
                var temporary = FramePath + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, state with { SchemaVersion = Format }, Json);
                    stream.Flush(flushToDisk: true);
                }

                // It looks at the frame there before it replaces it. One held is waited for, and if that is not
                // enough the save is made again later.
                PointingModelFormat.Swap(temporary, FramePath, Format, Wait);
            });
        }
        catch (PointingModelNewerFileException)
        {
            FrameIsNewer = true;
            FrameLeft = PointingModelFormat.Newer(FrameName);
            return false;
        }
    }

    /// <summary>
    /// For a test: called when lines have been written to a log, and before they are known to be there.
    /// </summary>
    internal Action? Written { get; set; }

    /// <summary>
    /// Appends a record to the points log, flushed. If it fails the line is kept, and goes out with the next append or
    /// <see cref="Flush"/>.
    /// </summary>
    /// <returns>Whether everything pending was written.</returns>
    public bool Append(MeasurementRecord record)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        if (!Finite(record))
        {
            // Never written: a number that is not finite could not be read back.
            LastError = "The measurement has a number that is not finite";
            return false;
        }

        if (!_pending.TryGetValue(_model, out var waiting)) _pending[_model] = waiting = new Waiting(PointsFile);
        waiting.Lines.Add((JsonSerializer.Serialize(record, Json), record.Changes is null));
        return Flush(patient: false);
    }

    /// <summary>Writes the lines that could not be written before.</summary>
    /// <param name="patient">
    /// Whether to try for about a second while another program holds a log. Once one log has been waited for in vain
    /// the others are tried once.
    /// </param>
    /// <param name="model">The model whose lines are wanted, or null for every model's.</param>
    /// <returns>Whether nothing that was asked for still waits.</returns>
    internal bool Flush(bool patient, Guid? model = null)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var all = true;
        foreach (var (id, waiting) in _pending.Where(p => model is null || p.Key == model).ToList())
        {
            var path = Path.Combine(_folder, waiting.File);
            var wait = patient;
            if (Attempt(path, () => _ = wait
                    ? Settings.JsonStore<object>.Patiently(() => Write(path, waiting), Wait)
                    : Write(path, waiting)))
            {
                _pending.Remove(id);
                continue;
            }

            waiting.Why = LastReason!;
            all = patient = false;
        }

        return all;
    }

    // Writes a model's lines at the end of its log, all of them or none: some left there by a write that failed part
    // way, as when the disk is full, would be there twice after the next try.
    private bool Write(string path, Waiting waiting)
    {
        Directory.CreateDirectory(_folder);
        // A crash can leave the last line cut short: what follows starts on a line of its own, so it is not lost with
        // it.
        var torn = CutShort(path);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        var before = stream.Position;
        try
        {
            var text = (torn ? Environment.NewLine : "")
                       + string.Concat(waiting.Lines.Select(l => l.Line + Environment.NewLine));
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
            Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            stream.SetLength(before);
            throw;
        }

        return true;
    }

    // The file ends part way through a line.
    private static bool CutShort(string path)
    {
        if (!File.Exists(path)) return false;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length == 0) return false;
        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() != '\n';
    }

    /// <summary>
    /// Rewrites the points log without one frame's lines, keeping the log as it was beside it as .bak. A line that cannot
    /// be read is kept: whose it was is not known.
    /// </summary>
    /// <returns>Whether it was written; when not, the log is as before.</returns>
    public bool Remove(Guid frame)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var path = PointsPath;
        bool Wanted(string line)
        {
            try
            {
                return JsonSerializer.Deserialize<MeasurementRecord>(line, Json) is not { } record || record.FrameId != frame;
            }
            catch (JsonException)
            {
                return true;
            }
        }

        return Attempt(path, () =>
        {
            var waiting = _pending.TryGetValue(_model, out var there) ? there.Lines.Select(l => l.Line) : [];
            var all = (File.Exists(path) ? File.ReadAllLines(path) : []).Concat(waiting).Where(l => !string.IsNullOrWhiteSpace(l));
            var temporary = path + ".tmp";
            Directory.CreateDirectory(_folder);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using var writer = new StreamWriter(stream);
                foreach (var line in all.Where(Wanted)) writer.WriteLine(line);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
            _pending.Remove(_model);
        });
    }

    /// <summary>Reads the points log. A last line cut short by a crash is dropped, with a note; any other bad line is skipped with one.</summary>
    /// <param name="notes">What was dropped.</param>
    /// <param name="patient">Whether to try again for about a second while another program holds the log.</param>
    public List<MeasurementRecord> LoadPoints(List<string> notes, bool patient = false) =>
        LoadPoints(_model, PointsFile, notes, patient);

    /// <summary>As <see cref="LoadPoints(List{string}, bool)"/>, of any model, with its lines that still wait.</summary>
    internal List<MeasurementRecord> LoadPoints(Guid model, string file, List<string> notes, bool patient)
    {
        using var held = PointingModelFolderHold.Enter(Hold);
        var records = new List<MeasurementRecord>();
        var path = Path.Combine(_folder, file);
        string[] lines = [];
        if (File.Exists(path))
            lines = patient
                ? Settings.JsonStore<object>.Patiently(() => File.ReadAllLines(path), Wait)
                : File.ReadAllLines(path);
        if (_pending.TryGetValue(model, out var waiting)) lines = [.. lines, .. waiting.Lines.Select(l => l.Line)];
        for (var i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            try
            {
                var record = JsonSerializer.Deserialize<MeasurementRecord>(lines[i], Json);
                if (record is not null && Finite(record)) records.Add(record);
                else notes.Add($"Line {i + 1} of the points log is not a valid measurement and was dropped");
            }
            catch (JsonException)
            {
                notes.Add(i == lines.Length - 1
                    ? "The last line of the points log was cut short and was dropped"
                    : $"Line {i + 1} of the points log could not be read and was dropped");
            }
        }

        return Fold(records);
    }

    // A line that changes an earlier one (spec 10.1) is not a measurement: the later inclusion replaces the earlier.
    // One that is there twice, whatever put it there, is one sync. Lines with no id cannot be told to be the same.
    private static List<MeasurementRecord> Fold(List<MeasurementRecord> lines)
    {
        var measurements = new List<MeasurementRecord>();
        var at = new Dictionary<Guid, int>();
        foreach (var line in lines)
        {
            if (line.Changes is not { } id)
            {
                if (at.TryAdd(line.Id, measurements.Count) || line.Id == Guid.Empty) measurements.Add(line);
            }
            else if (at.TryGetValue(id, out var i))
            {
                measurements[i] = measurements[i] with { Inclusion = line.Inclusion, Pinned = line.Pinned };
            }
        }

        return measurements;
    }

    // Whether a measurement from outside can be taken in: the numbers finite, a frame and an id, and its arrays there.
    internal static bool Sound(MeasurementRecord r) =>
        // An uncertainty of nothing would be divided by in the fit.
        Finite(r) && r.UncertaintyArcsec > 0
        && r.Id != Guid.Empty && r.RawCounts is { Length: 2 } && r.RawDegrees is { Length: 2 }
        && r.RawDegrees.All(double.IsFinite) && r.PredictionArcsec is null or { Length: 2 } && r.Changes is null
        && (r.Refraction is not { } f || double.IsFinite(f.HourAngle) && double.IsFinite(f.Declination));

    private static bool Finite(MeasurementRecord r) =>
        double.IsFinite(r.HourAngle) && double.IsFinite(r.Declination) && double.IsFinite(r.DeltaHourAngle)
        && double.IsFinite(r.DeltaDeclination) && double.IsFinite(r.UncertaintyArcsec) && r.FrameId != Guid.Empty;

    private bool Attempt(string path, Action write)
    {
        try
        {
            write();
            if (Failures > 0) Report?.Invoke($"file|write|recovered|after={Failures}");
            Failures = 0;
            LastError = LastReason = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failures++;
            LastError = e.Message;
            LastReason = PointingModelFormat.Reason(path, e);
            if (Failures == 1) Report?.Invoke($"file|write|failed|error={e.Message}");
            return false;
        }
    }
}
