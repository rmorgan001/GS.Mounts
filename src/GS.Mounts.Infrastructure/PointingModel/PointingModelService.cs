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
using System.Collections.Concurrent;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Pointing;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// The pointing model of one mount (spec sections 3, 4, 9 and 10): hears of every counter write and sync from the pointing layer,
/// keeps the raw frame, records each sync's measurement, and fits on a worker thread. The events only copy values and queue them;
/// the frame, the files and the fit are touched by the worker alone, so a sync is not slowed. Not yet attached to a mount: the
/// server switch (spec 12.4) is the step that creates one per slot.
/// </summary>
public sealed class PointingModelService : IDisposable
{
    private const double ArcsecPerRadian = 206264.806247;

    private PointingModelOptions _options;
    private readonly TimeProvider _time;
    private readonly PointingModelStorage _storage;
    // The mount's folder is this service's from its connect until the mount's next connection takes it. A worker that
    // outlasts its dispose would otherwise go on saving beside the service of that connection, each over the other.
    private readonly PointingModelFolderHold _hold;
    private readonly BlockingCollection<Queued> _queue = [];
    private readonly Thread _worker;
    private readonly List<TaskCompletionSource> _waiters = [];

    // What an event does, as far as it decides whether a sync behind it is recorded.
    private enum Does { Nothing, Write, WriteFailed, Sync, StartFrame, UseMount, ChangeModel, Configure }

    // An event for the worker; with the axis of a write, or with how the options are changed.
    private sealed record Queued(
        Action Work, Does Does = Does.Nothing, int Axis = 0,
        Func<PointingModelOptions, PointingModelOptions>? Change = null);

    private PointingLayer? _layer;
    private readonly PointingModelLibrary _library;

    // Worker only, below.
    private PointingModelInfo? _model;
    private IReadOnlyList<PointingModelInfo> _models = [];
    private IReadOnlyList<DeletedPointingModel> _deleted = [];
    private CarriedChNp? _carried;
    private IReadOnlyDictionary<Guid, ModelSummary> _summaries = new Dictionary<Guid, ModelSummary>();
    private bool _carryStale = true;
    private bool _sessionsAgree;
    private RawFrame? _frame;
    private readonly List<MeasurementRecord> _records = [];
    private PointingFitResult? _fit;
    private bool _otherCoordinates;
    // Each sync's target read the other way, so that the conversion is made once.
    private readonly Dictionary<Guid, EquatorialCoordinates> _otherTargets = [];
    private SuspectMonitor _suspect;
    private double? _preFitRms;
    private IReadOnlyList<FrameSummary> _frames = [];
    private IReadOnlyList<TermStep> _steps = [];
    private (Guid Id, bool Missed, double[] Error, double Declination)? _lastPrediction;
    private bool _movePrompt;
    private int _moveDisagreeing;
    private bool? _moveDetectionOn;
    private bool _suspectNoticed;
    private (Guid Model, int Score, ModelScoreReason Reason) _scored;
    private bool _patternOn;
    private Dictionary<string, DriftReference> _drift = [];
    private bool _frameDirty;
    private DateTimeOffset _observeSavedAt = DateTimeOffset.MinValue;
    private static readonly TimeSpan ObserveSaveEvery = TimeSpan.FromSeconds(30);
    private bool _fitDirty;
    private volatile PointingModelResult? _result;
    private int _disposed;

    /// <summary>How long <see cref="Dispose"/> waits for the worker to finish what is queued. A worker that needs longer goes on by itself.</summary>
    internal TimeSpan StopWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a connect waits for the service of the connection before, if its worker is still at work, to finish the
    /// write it is in the middle of. Then the folder is this service's and that worker writes nothing more.
    /// </summary>
    internal TimeSpan FolderWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// For a test: told each time a held file is about to be tried again, in place of the wait. Set before a connect.
    /// </summary>
    internal Action? HeldWait
    {
        set => _storage.Wait = _library.Wait = value;
    }

    /// <summary>Whether a service is waiting to take the folder from the one that has it. For tests.</summary>
    internal bool FolderAwaited => _hold.Awaited;

    /// <summary>Whether the worker has ended, waited for up to a limit. For tests of a worker after a dispose.</summary>
    internal bool WorkerEnded(TimeSpan limit) => _worker.Join(limit);

    /// <summary>Creates the service and starts its worker.</summary>
    /// <param name="options">The mount.</param>
    /// <param name="time">Clock.</param>
    public PointingModelService(PointingModelOptions options, TimeProvider time)
    {
        _options = options;
        _time = time;
        _suspect = new SuspectMonitor(options.Suspect);
        _hold = new PointingModelFolderHold(options.Folder);
        _storage = new PointingModelStorage(options.Folder) { Hold = _hold };
        _storage.Report += line => Detail?.Invoke(this, line);
        _library = new PointingModelLibrary(options.Folder, time) { Hold = _hold };
        _library.Report += line => Detail?.Invoke(this, line);
        _worker = new Thread(Run) { IsBackground = true, Name = $"PointingModel-{options.Slot}", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>The latest result, or null before the first connect. Read without any lock.</summary>
    public PointingModelResult? Result => _result;

    /// <summary>
    /// Changes the thresholds and switches the service uses, taking effect at once and refitting (spec 12.3). What the mount is made of
    /// (slot, folder, geometry, steps per revolution) is not for this to change.
    /// </summary>
    /// <param name="change">Makes the new options from the current ones.</param>
    public void Configure(Func<PointingModelOptions, PointingModelOptions> change) => Post(() =>
    {
        _options = change(_options);
        if (_frame is not null) LogSettings();
        _fitDirty = true;
        _carryStale = true;
        if (_frame is not null) Publish();
    }, Does.Configure, change: change);

    /// <summary>The result changed. Raised on the worker thread.</summary>
    public event EventHandler<PointingModelResult>? ResultChanged;

    /// <summary>Something worth a line in the log: a frame started or given up, a file that could not be read. Raised on the worker thread.</summary>
    public event EventHandler<string>? Notice;

    /// <summary>A line for the log, for working out afterwards what the model did and why (spec section 12.5). Raised on the worker thread.</summary>
    public event EventHandler<string>? Detail;

    /// <summary>
    /// Something about the files that the user is to know (spec 10.3): they could not be written; a model file or a
    /// frame is left as it is, since a newer version wrote it or another program holds it; a sync or a change to a
    /// model is not saved yet; a model was saved with no new backup. The text is all that is still so on this
    /// connection. Raised once for each thing, on the worker thread, or on the connecting one when a connect takes
    /// too long.
    /// </summary>
    public event EventHandler<string>? StorageWarning;

    /// <summary>
    /// Something <see cref="StorageWarning"/> told of has been put right, or its reason is another now. With what is
    /// still so, or null when nothing is. Raised on the worker thread.
    /// </summary>
    public event EventHandler<string?>? StorageMended;

    /// <summary>
    /// Something is lost for good: syncs or a change to a model that could not be saved before the end, or something
    /// asked for that was not done. Nothing later puts it right, so it is to be shown until it is read. Raised on the
    /// worker thread.
    /// </summary>
    public event EventHandler<string>? StorageLost;

    /// <summary>
    /// This service's worker outlasted its dispose and has stopped with work unsaved, the mount's folder being the
    /// next connection's (spec 10.3). A warning for the log. Raised on the worker thread, after the dispose.
    /// </summary>
    public event EventHandler<string>? WorkGivenUp;

    /// <summary>Another model became the active one; the id is for the mount's settings. Raised on the worker thread.</summary>
    public event EventHandler<Guid>? ModelChanged;

    /// <summary>
    /// Makes another model the active one (spec section 11.2). Nothing moves: new measurements go to it and its fit is shown. With the
    /// reference unconfirmed a new frame starts, as the new model's syncs could confirm it for measurements they know nothing of.
    /// </summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task SelectModel(Guid id) => Asked(() =>
    {
        if (_model is null || _model.Id == id) return null;
        var refused = $"The pointing model {Shown(id)} was not chosen, and {_model.Name} is still in use";
        var chosen = Allowed(refused, id, () =>
        {
            if (_library.List().All(m => m.Id != id)) return null;
            try
            {
                return Read(id);
            }
            catch (IOException e)
            {
                Say(Choice, $"{refused}: {e.Message}. Choose it again once no other program holds the file");
                throw;
            }
        });
        return () =>
        {
            Action("select", id);
            Use(chosen);
        };
    }, Does.ChangeModel);

    // The new syncs a series being copied forward waits for.
    private const int CopyNeeds = 3;

    private string _copyLine = "";

    /// <summary>
    /// Starts a new series that an earlier one's syncs will join once new ones agree with them (spec section 11.5). The earlier
    /// series is kept as it is.
    /// </summary>
    public void CopyForward(Guid series) => Post(() =>
    {
        if (_model is null || _frame is null) return;
        if (_fitDirty) Refit();
        if (_frames.FirstOrDefault(f => f.FrameId == series) is not { CanCopy: true }) return;
        var model = _model.Id;
        StartFrame("copyForward");
        if (_library.Copying(model, series, _frame.FrameId) is not { } marked) return;
        _model = marked;
        _carryStale = true;
        _copyLine = "";
        Line($"action|copyForward|model={Named(model)}|from={Short(series)}|into={Short(_frame.FrameId)}|syncs={_records.Count(r => r.FrameId == series && r.Inclusion == Inclusion.Included)}");
        Publish();
    });

    /// <summary>Gives up bringing the earlier series forward; the new series stays.</summary>
    public void CancelCopyForward() => Post(() =>
    {
        if (_model?.CopyFrom is null) return;
        DropCopy("cancelled");
        Publish();
    });

    private void DropCopy(string reason)
    {
        if (_model?.CopyFrom is not { } from || _library.Copying(_model.Id, null, null) is not { } cleared) return;
        _model = cleared;
        _carryStale = true;
        Line($"copy|dropped|from={Short(from)}|reason={reason}");
    }

    private sealed record CopyCheck(CopyState State, List<MeasurementRecord> Old, bool Ready, double HourAngle, double Declination);

    // The copy waiting on this series: how far it has got, and what the old syncs' errors need added to sit with the new ones.
    private CopyCheck? CopyWaiting()
    {
        if (_model?.CopyFrom is not { } from || _model.CopyInto != _frame!.FrameId) return null;
        var old = _records.Where(r => r.FrameId == from && r.Inclusion == Inclusion.Included).OrderBy(r => r.Utc).ToList();
        if (old.Count == 0) return null;
        var own = InFrame(Inclusion.Included).OrderBy(r => r.Utc).ToList();
        var apart = Apart(own);
        var state = new CopyState(from, PointingHistory.Began(old), old.Count, apart, CopyNeeds, false);
        if (apart < CopyNeeds || _frame.Integrity != FrameIntegrity.Valid) return new(state, old, false, 0, 0);
        var fit = PointingFitter.Fit([.. old.Select(ToMeasurement)], _options.Fit);
        if (fit.Status != FitStatus.Fitted) return new(state, old, false, 0, 0);
        var misses = own.Select(r => (Record: r, Miss: Predict(fit, r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination)!.Value)).ToList();
        // Only where the axes read zero should differ: one offset in hour angle and one in declination, on sky arcseconds.
        var hourAngle = misses.Sum(m => m.Miss.Error[0] * Math.Cos(m.Record.Declination)) / misses.Sum(m => Math.Pow(Math.Cos(m.Record.Declination), 2));
        var declination = misses.Average(m => m.Miss.Error[1]);
        var agrees = misses.All(m => Within(
            ([m.Miss.Error[0] - hourAngle * Math.Cos(m.Record.Declination), m.Miss.Error[1] - declination], m.Miss.Variance), m.Record.UncertaintyArcsec))
            && !PoleMoved([.. misses.Select(m => (m.Record, m.Miss.Error))]);
        return new(state with { Disagrees = !agrees }, old, agrees, hourAngle / ArcsecPerRadian, declination / ArcsecPerRadian);
    }

    // Syncs for a copy closer together than this say too little of what may have moved.
    private const double CopyApartRadians = 15 * Math.PI / 180;

    // How far the polar axis may seem to have moved and the old syncs still be taken, or twice what the new ones can tell it to,
    // where that is more.
    private const double CopyPoleArcsec = 180;

    // How many of these syncs are each well away from the others counted.
    private static int Apart(IReadOnlyList<MeasurementRecord> records)
    {
        var counted = new List<(double HourAngle, double Declination)>();
        foreach (var (hourAngle, declination) in records.Select(SkyPosition))
            if (counted.All(c => Math.Acos(Math.Clamp(
                    Math.Sin(c.Declination) * Math.Sin(declination)
                    + Math.Cos(c.Declination) * Math.Cos(declination) * Math.Cos(c.HourAngle - hourAngle), -1, 1)) >= CopyApartRadians))
                counted.Add((hourAngle, declination));
        return counted.Count;
    }

    // A pole moved a few minutes of arc can leave each new sync within the move limit: so the change of MA and ME is solved for too,
    // beside the two zeros, from what the old model missed the new syncs by. Too large a change and the old syncs are of another alignment.
    private static bool PoleMoved(IReadOnlyList<(MeasurementRecord Record, double[] Miss)> misses)
    {
        int[] free = [0, 1, 4, 5];   // IH, ID, MA, ME
        // The normal equations, their right hand side, and the identity beside them to come out as the inverse.
        var normal = new double[4, 9];
        for (var i = 0; i < 4; i++) normal[i, 5 + i] = 1;
        foreach (var (record, miss) in misses)
        {
            var (rx, ry) = PointingModelEquations.Rows(record.HourAngle, record.Declination);
            foreach (var (row, value) in new[] { (rx, miss[0]), (ry, miss[1]) })
                for (var i = 0; i < 4; i++)
                {
                    for (var j = 0; j < 4; j++) normal[i, j] += row[free[i]] * row[free[j]];
                    normal[i, 4] += row[free[i]] * value;
                }
        }

        // Gauss-Jordan with the largest pivot. Where the four cannot be told apart there is nothing to judge by.
        for (var column = 0; column < 4; column++)
        {
            var pivot = Enumerable.Range(column, 4 - column).MaxBy(r => Math.Abs(normal[r, column]));
            if (Math.Abs(normal[pivot, column]) < 1e-9) return false;
            for (var j = 0; j < 9; j++) (normal[column, j], normal[pivot, j]) = (normal[pivot, j], normal[column, j]);
            for (var r = 0; r < 4; r++)
            {
                if (r == column) continue;
                var factor = normal[r, column] / normal[column, column];
                for (var j = 0; j < 9; j++) normal[r, j] -= factor * normal[column, j];
            }
        }

        var sigma = misses.Average(m => m.Record.UncertaintyArcsec);
        bool Moved(int i) => Math.Abs(normal[i, 4] / normal[i, i])
            > Math.Max(CopyPoleArcsec, 2 * sigma * Math.Sqrt(Math.Max(0, normal[i, 5 + i] / normal[i, i])));
        return Moved(2) || Moved(3);
    }

    // Puts copies of the old syncs into the series once its own agree with them. True when it did.
    private bool BringForward()
    {
        if (CopyWaiting() is not { } check) return false;
        var state = check.State;
        if (!check.Ready)
        {
            var line = $"copy|{(state.Disagrees ? "disagrees" : "waiting")}|from={Short(state.Source)}|have={state.Have}|needs={state.Needed}";
            if (line != _copyLine)
            {
                _copyLine = line;
                Detail?.Invoke(this, line);
            }

            return false;
        }

        long[] shift = [CountsFor(check.Old[0], 0, check.HourAngle), CountsFor(check.Old[0], 1, check.Declination)];
        // The copies and the end of the waiting for them go to the files together or not at all: copies left without
        // it would be made a second time.
        using var whole = _hold.Enter();
        foreach (var record in check.Old)
        {
            // What was predicted of it when it was taken still stands, and is what the series is rated by until it has its own.
            var copy = Restate(record, _frame!.FrameId, shift) with { CopiedFrom = record.FrameId, PredictionArcsec = record.PredictionArcsec };
            _records.Add(copy);
            Append(copy);
        }

        Line($"copy|done|from={Short(state.Source)}|into={Short(_frame!.FrameId)}|syncs={check.Old.Count}|zeroHourAngle={check.HourAngle * ArcsecPerRadian:F0}|zeroDeclination={check.Declination * ArcsecPerRadian:F0}");
        // With the earlier tube back, nothing taken before this series is of it, save what is now copied into it.
        if (CopiesAnEarlierTube()) StartOverOnThisTube();
        if (_library.Copying(_model!.Id, null, null) is { } cleared) _model = cleared;
        _carryStale = true;
        return true;
    }

    // The counts on an axis that move a sync's error by this much, found by moving one a degree.
    private long CountsFor(MeasurementRecord record, int axis, double radians)
    {
        var degree = (long)Math.Round(_options.StepsPerRevolution[axis] / 360.0);
        var still = Restate(record, record.FrameId, [0, 0]);
        var moved = Restate(record, record.FrameId, axis == 0 ? [degree, 0] : [0, degree]);
        var change = axis == 0 ? moved.DeltaHourAngle - still.DeltaHourAngle : moved.DeltaDeclination - still.DeltaDeclination;
        return (long)Math.Round(radians / Math.IEEERemainder(change, 2 * Math.PI) * degree);
    }

    /// <summary>Makes a model and uses it.</summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task CreateModel(string name, string telescope) => Asked(() =>
    {
        if (_model is null) return null;
        var made = Allowed("No new pointing model was made", _model.Id, () =>
        {
            // The name box holds the name of the model in use until something else is typed: that is no name for a
            // new one.
            var typed = name.Trim();
            if (typed.Length == 0 || string.Equals(typed, _model.Name, StringComparison.OrdinalIgnoreCase))
                typed = _library.NextName();
            return Read(_library.Create(typed, telescope).Id);
        });
        return () =>
        {
            Action("new", made.Model.Id);
            Use(made);
        };
    }, Does.ChangeModel);

    /// <summary>Copies a model, measurements and all, without changing which is active.</summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task CopyModel(Guid id, string name) => Asked(() =>
    {
        if (_model is null) return null;
        var source = Shown(id);
        var copy = Allowed($"The pointing model {source} was not copied", id, () =>
        {
            // A copy of a model still under its default name, with no other typed, takes the next letter. A name of the
            // person's own is kept, numbered.
            var typed = name.Trim();
            if (typed.Length == 0 || (string.Equals(typed, source, StringComparison.OrdinalIgnoreCase)
                                      && PointingModelLibrary.IsDefaultName(source)))
                typed = _library.NextName();
            WriteWaiting(id);
            return _library.Copy(id, typed);
        });
        return () =>
        {
            Line($"action|copy|model={Named(id)}|to={Plain(copy.Name)}");
            RefreshModels();
            Publish();
        };
    });

    /// <summary>Changes a model's name, telescope, note and, when given, whether it is on a permanent pier.</summary>
    /// <returns>Ends when it is done; fails, with a sentence for the user, when it is refused.</returns>
    public Task ChangeModel(
        Guid id, string name, string telescope, string note, bool? permanentPier = null) => Asked(() =>
    {
        if (_model is null) return null;
        var was = Shown(id);
        var renamed = name.Trim() != was;
        var refused = !renamed
            ? $"The pointing model {was} was not changed"
            : $"The pointing model {was} was not renamed, and nothing else typed was saved";
        // While no file is moved, a sync that waits stands in the way of nothing.
        var changed = Allowed(refused, id, () =>
            _library.Change(id, name, telescope, note, permanentPier, moving: () => WriteWaiting(id)));
        return () =>
        {
            var (called, tube) = (Plain(changed.Name), Plain(changed.Telescope));
            Line($"action|save|model={called}|telescope={tube}|permanentPier={changed.PermanentPier}");
            _storage.Renamed(changed.Id, _library.PointsFile(changed.Id));
            if (changed.Id == _model.Id)
            {
                _model = changed;
                _storage.Use(changed.Id, _library.PointsFile(changed.Id));
                _fitDirty = true;
            }

            RefreshModels();
            Publish();
        };
    });

    // The name of a model as the page has it, which asks nothing of its file.
    private string Shown(Guid id) => _models.FirstOrDefault(m => m.Id == id)?.Name
        ?? _deleted.FirstOrDefault(d => d.Model.Id == id)?.Model.Name ?? Short(id);

    // Does what was asked of a model's files, or fails with why it was refused. Nothing done is null.
    private T Allowed<T>(string refused, Guid id, Func<T?> act) where T : class
    {
        string why;
        try
        {
            if (act() is { } done) return done;
            why = _library.WhyGone(id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            why = e.Message;
        }

        Line($"action|refused|{Plain(refused)}: {Plain(why)}");
        throw new InvalidOperationException($"{refused}: {why}");
    }

    // A model's syncs that wait for its points log go to it before the log is moved, copied or left for another
    // model's: until they are there it is not whole.
    private void WriteWaiting(Guid id)
    {
        if (_storage.Flush(patient: true, id)) TellOfSyncs(tried: false);
        else throw new PointingModelFileException(_storage.Unwritten.First(u => u.Model == id).Why);
    }

    // What has been asked for and not done yet. Each says to the one who asked that it will not be, or gives false when
    // that one has stopped waiting.
    private readonly ConcurrentDictionary<object, Func<bool>> _requests = [];

    private const string NotDone =
        "The mount has connected again, and what was asked was not done. Ask for it again";

    /// <summary>How long one who asked for something waits for the worker, which may be at a long fit.</summary>
    internal TimeSpan AnswerWait { get; set; } = TimeSpan.FromSeconds(10);

    // Has the worker do what a person asked, and tells them if it was refused. The work gives what follows once it is
    // done, which is no longer a refusal if it fails. A refusal after the wait has run out is told by an alert.
    private async Task Asked(Func<Action?> work, Does does = Does.Nothing)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settled = 0;
        _requests[done] = () =>
        {
            if (Interlocked.Exchange(ref settled, 1) != 0) return false;
            done.SetException(new InvalidOperationException(NotDone));
            return true;
        };
        var taken = Post(() =>
        {
            Action? then;
            try
            {
                then = work();
            }
            catch (Exception e) when (e is not PointingModelFolderTakenException)
            {
                _requests.TryRemove(done, out _);
                if (Interlocked.Exchange(ref settled, 1) == 0) done.SetException(e);
                else StorageWarning?.Invoke(this, e.Message);
                return;
            }

            _requests.TryRemove(done, out _);

            try
            {
                then?.Invoke();
                TellOfFiles();
            }
            finally
            {
                Interlocked.Exchange(ref settled, 1);
                done.SetResult();
            }
        }, does);
        if (!taken)
        {
            _requests.TryRemove(done, out _);
            throw new InvalidOperationException("The mount has disconnected, and nothing was changed");
        }

        try
        {
            await done.Task.WaitAsync(AnswerWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (Interlocked.Exchange(ref settled, 1) == 0)
                throw new TimeoutException("The pointing model is busy with a fit: what was asked is done after it");
            await done.Task.ConfigureAwait(false);
        }
    }

    /// <summary>Sets or clears the saved site a model is meant for. Nothing about the mount's own site changes.</summary>
    public void SetModelSite(Guid id, int? siteId) => Post(() =>
    {
        if (_model is null || _library.AtSite(id, siteId) is not { } changed) return;
        Line($"action|site|model={Plain(changed.Name)}|site={siteId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
        if (changed.Id == _model.Id) _model = changed;
        RefreshModels();
        Publish();
    });

    /// <summary>Deletes a model; <see cref="UndoDelete"/> brings it back for 30 days. Deleting the active one moves to another.</summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task DeleteModel(Guid id) => Asked(() =>
    {
        if (_model is null) return null;
        var deleted = Shown(id);
        Loaded? next = null;
        Allowed($"The pointing model {deleted} was not deleted", id, () =>
        {
            WriteWaiting(id);
            // The model to use in its place is read first: with none, the syncs that follow would be of a model that
            // is gone.
            if (id == _model.Id) next = Another();
            if (!_library.Delete(id)) return null;
            if (id != _model.Id || next is not null) return deleted;
            try
            {
                next = Read(null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _library.Undo(id);
                throw;
            }

            return deleted;
        });
        return () =>
        {
            Line($"action|delete|model={Plain(deleted)}");
            if (next is not null)
            {
                Use(next);
                return;
            }

            RefreshModels();
            Publish();
        };
    }, Does.ChangeModel);

    // The oldest model that can be read, other than the one in use, or null when there is no other.
    private Loaded? Another()
    {
        IOException? refused = null;
        foreach (var other in _library.List().Where(m => m.Id != _model!.Id))
        {
            try
            {
                return Read(other.Id);
            }
            catch (IOException e)
            {
                refused ??= e;
            }
        }

        return refused is null ? null : throw refused;
    }

    /// <summary>
    /// The person says the active model is to be used with this mount though it was made on another: a new setup starts, and nothing
    /// from before is fitted with what follows.
    /// </summary>
    public void UseWithThisMount() => Post(() =>
    {
        if (_model is null || _frame is null || Differences().Count == 0 || Mount() is not { } mount) return;
        Action("useWithThisMount", _model.Id);
        // The mount and what is no longer carried or copied from before it are written together or not at all.
        using (_hold.Enter())
        {
            if (_library.UsedWith(_model.Id, mount) is { } used) _model = used;
            if (_records.Count > 0 && _library.CarryNothingBefore(_model.Id, _records.Max(r => r.Utc)) is { } marked) _model = marked;
            if (_records.Count > 0 && _library.TakenElsewhereBefore(_model.Id, _records.Max(r => r.Utc)) is { } elsewhere) _model = elsewhere;
        }

        RefreshModels();
        StartFrame("hardwareChanged");
    }, Does.UseMount);

    private MountFingerprint? Mount() => _options.DriverId is not { } driver
        ? null
        : new(driver, _options.StepsPerRevolution[0], _options.StepsPerRevolution[1], _options.Geometry.Options.Mode.ToString(),
            _options.Geometry.Options.LatitudeDegrees < 0);

    private IReadOnlyList<string> Differences() =>
        Mount() is { } mount && _model?.Fingerprint is { } made ? made.Differences(mount) : [];

    // A model not yet on any mount takes this one.
    private void TakeMount()
    {
        if (_model is { Fingerprint: null } && Mount() is { } mount && _library.UsedWith(_model.Id, mount) is { } used) _model = used;
    }

    // The setup an automatic one replaced, kept while the automatic one can still be undone.
    private RawFrame? _beforeAutomatic;

    /// <summary>
    /// The person undoes the series begun by hand: it goes, the one before takes syncs again, and those taken since move into it.
    /// </summary>
    public void UndoSeries() => Post(() =>
    {
        if (_frame is not { Previous: { } before } current || _frames.FirstOrDefault(f => f.Current)?.UndoTo is null) return;
        Action("undoSeries", _model!.Id);
        // A doubt that arose since stays. Else, after an answered move, taking it back says that the mount did not move, and a
        // doubt in the series before it was that very question.
        Resume(RawFrame.From(before), current.Integrity != FrameIntegrity.Valid ? current.Integrity
            : current.StartReason is "moved" or "moveUnanswered" ? FrameIntegrity.Valid : before.Integrity);
    });

    /// <summary>
    /// The person says the mount did not move after all: the setup that was started automatically is merged back into the one
    /// before, its syncs restated from that setup's raw zero (spec 11.3).
    /// </summary>
    public void UndoSetup() => Post(() =>
    {
        if (_beforeAutomatic is { } old && _frame is not null) Resume(old, FrameIntegrity.Valid);
    });

    // Takes the present frame back into an earlier one that has seen the same counts and writes since: its syncs are
    // restated from that frame's raw zero and it takes syncs again.
    private void Resume(RawFrame old, FrameIntegrity integrity)
    {
        var current = _frame!;
        DropCopy("undone");
        // Both have seen the same counts and writes since the break, so their raw coordinates differ by a constant.
        long[] shift = [old.RawCount(0) - old.LastCount(0), old.RawCount(1) - old.LastCount(1)];
        var now = current.Snapshot();
        _frame = RawFrame.From(now with
        {
            FrameId = old.FrameId, StartReason = old.StartReason, StartedUtc = old.StartedUtc, Integrity = integrity, Previous = null,
            Raw = [now.Raw[0] + shift[0], now.Raw[1] + shift[1]],
            Offset = [now.Offset[0] + old.Offset(0), now.Offset[1] + old.Offset(1)],
        });
        _beforeAutomatic = null;
        Line($"frame|undo|frame={Short(current.FrameId)}|into={Short(old.FrameId)}");

        // The syncs are moved into the earlier series together or not at all.
        using (_hold.Enter())
        {
            for (int i = 0, count = _records.Count; i < count; i++)
            {
                var record = _records[i];
                if (record.FrameId == old.FrameId && record.Inclusion == Inclusion.Provisional)
                    SetInclusion(i, Inclusion.Included, record.Pinned);
                if (record.FrameId != current.FrameId || record.Inclusion == Inclusion.Superseded) continue;
                // A sync copied into the series is still in the one it came from. Where that has since been deleted, the copy is the
                // only one there is: it stays, as a series of its own.
                if (record.CopiedFrom is { } source)
                {
                    if (_records.Any(r => r.FrameId == source)) SetInclusion(i, Inclusion.Superseded, record.Pinned);
                    continue;
                }

                SetInclusion(i, Inclusion.Superseded, record.Pinned);
                var moved = Restate(record, old.FrameId, shift);
                _records.Add(moved);
                Append(moved);
            }
        }

        ResetDerived();
        _frameDirty = true;
        RefreshHistory();
        Refit();
        Publish();
    }

    // A measurement as it would have been taken in a setup whose raw counts are this much further on.
    private MeasurementRecord Restate(MeasurementRecord record, Guid frame, long[] shift)
    {
        long[] raw = [record.RawCounts[0] + shift[0], record.RawCounts[1] + shift[1]];
        var mount = RawMount(raw);
        var error = MechanicalError.Measure(_options.Geometry, mount, record.Topocentric, record.SiderealRad * 12 / Math.PI);
        return record with
        {
            Id = Guid.NewGuid(), FrameId = frame, RawCounts = raw, RawDegrees = [mount.Axis1Degrees, mount.Axis2Degrees],
            HourAngle = error.TargetHourAngle, Declination = error.TargetDeclination,
            DeltaHourAngle = error.DeltaHourAngle, DeltaDeclination = error.DeltaDeclination,
            Flipped = error.Flipped, PierSide = (int)error.PierSide, PredictionArcsec = null,
            Inclusion = record.Inclusion == Inclusion.Provisional ? Inclusion.Included : record.Inclusion,
        };
    }

    private AxisPosition RawMount(long[] raw) => new(
        Normalise(raw[0] * 360.0 / _options.StepsPerRevolution[0]),
        Normalise(raw[1] * 360.0 / _options.StepsPerRevolution[1]));

    /// <summary>A model as one file to take away, or null when there is no such model or the mount has not connected.</summary>
    public Task<(string Name, string Contents)?> Export(Guid id) => Ask(() =>
    {
        if (_model is null) return null;
        try
        {
            WriteWaiting(id);
            return _library.Export(id);
        }
        catch (PointingModelFileException e)
        {
            throw new InvalidOperationException($"The pointing model {Shown(id)} was not exported: {e.Message}");
        }
    });

    /// <summary>Adds a model from an exported file; which model is active does not change.</summary>
    /// <exception cref="InvalidDataException">The file is not a sound model.</exception>
    public Task Import(string contents) => Ask(() =>
    {
        if (_model is null) return false;
        Line($"action|import|model={Plain(_library.Import(contents).Name)}");
        RefreshModels();
        Publish();
        return true;
    });

    // Run on the worker, with the answer or the failure handed back.
    private async Task<T> Ask<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = true;
        _requests[done] = () =>
            done.TrySetException(new InvalidOperationException(NotDone)) && Volatile.Read(ref waits);
        try
        {
            PostOrGone(() =>
            {
                try
                {
                    done.TrySetResult(work());
                }
                catch (Exception e) when (e is not PointingModelFolderTakenException)
                {
                    done.TrySetException(e);
                }

                _requests.TryRemove(done, out _);
            });
        }
        catch (ObjectDisposedException)
        {
            _requests.TryRemove(done, out _);
            throw;
        }

        try
        {
            return await done.Task.WaitAsync(AnswerWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Volatile.Write(ref waits, false);
            throw;
        }
    }

    /// <summary>Brings a deleted model back. The active model stays as it is.</summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task UndoDelete(Guid id) => Asked(() =>
    {
        if (_model is null) return null;
        var deleted = Shown(id);
        Allowed($"The pointing model {deleted} was not brought back", id, () => _library.Undo(id) ? deleted : null);
        return () =>
        {
            Action("undoDelete", id);
            RefreshModels();
            Publish();
        };
    });

    /// <summary>
    /// Resets the active model (spec section 11.4): a new frame starts, and no setup before now gives it CH or NP. The model's name,
    /// settings and earlier setups stay, the setups for reference.
    /// </summary>
    /// <returns>As for <see cref="ChangeModel"/>.</returns>
    public Task ResetModel() => Asked(() =>
    {
        if (_model is null || _frame is null) return null;
        Action("reset", _model.Id);
        if (_records.Count > 0)
        {
            var latest = _records.Max(r => r.Utc);
            using (_hold.Enter())
            {
                if (_library.CarryNothingBefore(_model.Id, latest) is { } marked) _model = marked;
                if (_library.RateNothingBefore(_model.Id, latest) is { } rated) _model = rated;
            }
        }

        return () =>
        {
            RefreshModels();
            StartFrame("reset");
        };
    });

    /// <summary>
    /// Deletes one earlier series of the active model: its syncs leave the log and the history, and nothing is carried from
    /// it any more. The current series cannot be deleted.
    /// </summary>
    public void DeleteSeries(Guid series) => Post(() =>
    {
        if (_model is null || _frame is null) return;
        // The present series is only emptied, and only while it has no score and there is nothing to undo it into.
        var present = series == _frame.FrameId;
        if (present && _frames.FirstOrDefault(f => f.Current) is not { UndoTo: null, Score: null or { Score: < 1 } }) return;
        var syncs = _records.Count(r => r.FrameId == series && r.Inclusion != Inclusion.Superseded);
        if (!_records.Any(r => r.FrameId == series)) return;
        if (!_storage.Remove(series))
        {
            _said.RemoveAll(s => s.Kind == Writes);
            Say(Writes, $"The series was not deleted from the pointing model {_model.Name}: {_storage.LastReason}");
            return;
        }

        TellOfSyncs(tried: false);
        _records.RemoveAll(r => r.FrameId == series);
        if (_model.CopyFrom == series) DropCopy("sourceDeleted");
        // A series started automatically can no longer be merged back into one that is gone.
        if (_beforeAutomatic?.FrameId == series) _beforeAutomatic = null;
        _carryStale = true;
        Line($"action|deleteSeries|model={Named(_model.Id)}|series={Short(series)}|syncs={syncs}");
        if (present) ResetDerived();
        RefreshHistory();
        Refit();
        RefreshModels();
        Publish();
    });

    // Reads the model's log in place of the one before, and starts again everything that was worked out from that one.
    private void Use(Loaded next)
    {
        var id = next.Model.Id;
        // Those of the model being left go to its log now if they can, and wait for it if not.
        if (_model is not null && _storage.Unwritten.Any(u => u.Model == _model.Id))
        {
            _storage.Flush(patient: true, _model.Id);
            TellOfSyncs(tried: false);
        }

        if (_model is not null && _frame is not null) _suspects[(_model.Id, _frame.FrameId)] = (_suspect, _suspectNoticed);
        if (_frame is { Integrity: not FrameIntegrity.Valid }) StartFrame("modelChanged");
        Take(next, id);
        _offerSwitch = false;
        _beforeAutomatic = null;
        ResetDerived();
        if (_frame is not null && _suspects.TryGetValue((id, _frame.FrameId), out var kept)) (_suspect, _suspectNoticed) = kept;
        Refit();
        ModelChanged?.Invoke(this, _model!.Id);
    }

    // A model as it was read, before anything in use is changed for it.
    private sealed record Loaded(
        PointingModelInfo Model, List<MeasurementRecord> Records, List<string> Problems, List<string> Left, bool Made,
        bool SomeHeld);

    // Reads a model, or the oldest when it is not there, and its log. As the mount connects, a held file stops the
    // model rather than have a new, empty one made in its place.
    private Loaded Read(Guid? id, bool connecting = false)
    {
        var problems = new List<string>();
        var left = new List<string>();
        PointingModelInfo model;
        try
        {
            model = _library.Active(id, problems, left, notIfHeld: connecting);
        }
        catch (PointingModelFilesLeftException)
        {
            foreach (var problem in problems) Raise(problem);
            throw;
        }

        var (made, someHeld) = (_library.MadeFirst, _library.SomeHeld);
        var file = _library.PointsFile(model.Id);
        try
        {
            var records = _storage.LoadPoints(model.Id, file, problems, patient: true);
            return new Loaded(model, records, problems, left, made, someHeld);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var problem in problems) Raise(problem);
            var why = PointingModelFormat.Reason(file, e);
            throw new PointingModelFilesLeftException(
                $"The syncs of the pointing model {model.Name} could not be read: {why}");
        }
    }

    private void Load(Guid? id)
    {
        try
        {
            Take(Read(id, connecting: true), id);
        }
        catch (PointingModelFilesLeftException e)
        {
            Say(Models, e.Message + ". No pointing model is in use: the mount is connected without one. "
                        + "Connect it again once no other program holds the file");
            throw;
        }
    }

    // Puts what was read in use, and says what of the files was left, or that nothing is any more.
    private void Take(Loaded next, Guid? wanted)
    {
        _model = next.Model;
        _storage.Use(_model.Id, _library.PointsFile(_model.Id));
        _records.Clear();
        _records.AddRange(next.Records);
        foreach (var problem in next.Problems) Raise(problem);
        var said = next.Left;
        // Whether one of those left is the model wanted is not known, unless that one was found.
        if (said.Count > 0 && _model.Id != wanted)
        {
            said.Add("The pointing model in use is " + (next.Made ? "a new, empty one, " : "") + _model.Name);
            if (next.SomeHeld) said.Add("Choose the other one again once no other program holds the file");
        }

        var text = said.Count > 0 ? string.Join(". ", said) : null;
        var ended = _said.RemoveAll(s => s.Kind == Choice || (s.Kind == Models && s.Text != text));
        if (text is not null && _said.TrueForAll(s => s.Kind != Models)) Say(Models, text);
        else if (ended > 0) TellMended();
        _carryStale = true;
        RefreshModels();
        Line($"model|use|name={Plain(_model.Name)}|id={Short(_model.Id)}|telescope={Plain(_model.Telescope)}|syncs={_records.Count}");
    }

    private void RefreshModels()
    {
        _edited = true;
        _models = _library.List();
        _deleted = _library.Deleted();
        var summaries = new Dictionary<Guid, ModelSummary>();
        foreach (var model in _models)
            if ((model.Id == _model?.Id ? _records : RecordsOf(model.Id)) is { } records)
                summaries[model.Id] = Summarise(records, model.RateFromUtc);
        _summaries = summaries;
    }

    // The points logs of other models found held, which are tried once from then on until one can be read.
    private readonly HashSet<string> _logsHeld = new(StringComparer.OrdinalIgnoreCase);

    // The syncs of a model that is not the one in use, or null while they cannot be read. They are wanted only to
    // compare it with others, so nothing is stopped for them.
    private List<MeasurementRecord>? RecordsOf(Guid model)
    {
        var file = _library.PointsFile(model);
        try
        {
            // Logs held at once are waited for at once.
            var records = _storage.LoadPoints(model, file, [], patient: _logsHeld.Count == 0);
            _logsHeld.Remove(file);
            return records;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_logsHeld.Add(file)) Line($"file|left|file={Plain(file)}|error={Plain(e.Message)}");
            return null;
        }
    }

    // Whether a model or a points log left out for being held can be read now.
    private bool AnyLetGo()
    {
        if (_library.SomeHeld && _library.AnyLetGo()) return true;
        foreach (var file in _logsHeld.ToList())
        {
            try
            {
                using var open = new FileStream(
                    Path.Combine(_options.Folder, file), FileMode.Open, FileAccess.Read, FileShare.Read);
                return true;
            }
            catch (FileNotFoundException)
            {
                // Renamed or deleted since.
                _logsHeld.Remove(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        return false;
    }

    // A series rated on its own, by the same rule as a model (spec section 12.6).
    private ModelScore? Rate(Guid series)
    {
        var records = _records.Where(r => r.FrameId == series).ToList();
        return records.Any(r => r.Inclusion == Inclusion.Included) ? Judge(records) : null;
    }

    // Every record of one series, judged on its own.
    private ModelScore Judge(IReadOnlyList<MeasurementRecord> series)
    {
        var used = series.Where(r => r.Inclusion == Inclusion.Included).OrderBy(r => r.Utc).ToList();
        var fit = PointingFitter.Fit([.. used.Select(ToMeasurement)], _options.Fit with { LeaveOneOut = false });
        return ModelScoring.Evaluate(fit, Coverage(used), PredictionErrors(used), _options.MeasurementTrust,
            WrongCoordinates(series) ? SuspectReason.Coordinates : SuspectReason.None, evidence: Evidence(fit, used, series));
    }

    private ModelEvidence Evidence(PointingFitResult? fit, IEnumerable<MeasurementRecord> used, IEnumerable<MeasurementRecord> series)
    {
        var left = new List<FitLeftover>();
        foreach (var r in used)
        {
            if (Predict(fit, r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination) is not { } p) continue;
            var (hourAngle, declination) = SkyPosition(r);
            left.Add(new(hourAngle, declination, p.Error[0], p.Error[1]));
        }

        return new(left, series.Count(r => r.Inclusion is Inclusion.Gross or Inclusion.Outlier));
    }

    // A newer series takes a model's score over from an older one once it can be judged fairly: a handful of syncs on one
    // patch of sky would say more of how few they are than of the model.
    private const int FairPlaces = 6;
    private const double FairCoverage = 0.5;

    // A model as it is compared with another (spec section 11.4): its latest setup that has syncs in use, fitted with the default
    // priors so that no model is helped by what it carries.
    private ModelSummary Summarise(IReadOnlyList<MeasurementRecord> records, DateTimeOffset? rateFrom)
    {
        var series = records.Where(r => r.Inclusion != Inclusion.Superseded).GroupBy(r => r.FrameId)
            .Where(g => g.Any(r => r.Inclusion == Inclusion.Included))
            .Select(g => (Began: PointingHistory.Began(g), All: g.ToList(), Used: g.Where(r => r.Inclusion == Inclusion.Included).OrderBy(r => r.Utc).ToList()))
            .OrderBy(s => s.Began).ToList();
        if (series.Count == 0) return new ModelSummary(records.Count, 0, null, null, 0);
        var used = series[^1].Used;
        var declinations = used.Select(r => SkyPosition(r).Declination * 180 / Math.PI).ToList();
        var fit = PointingFitter.Fit([.. used.Select(ToMeasurement)], _options.Fit with { LeaveOneOut = false });
        var summary = new ModelSummary(records.Count, used.Count, fit, used[0].Utc, declinations.Max() - declinations.Min());

        var rated = series.Where(s => rateFrom is not { } from || s.Began > from).Select(s => (s.Used[0].FrameId, Score: Judge(s.All))).ToList();
        if (rated.Count == 0) return summary;
        var judged = rated.LastOrDefault(r => r.Score.Checked >= ModelScoring.MinChecks && r.Score.Places >= FairPlaces && r.Score.Coverage >= FairCoverage);
        if (judged.Score is null) judged = rated.LastOrDefault(r => r.Score.Checked >= ModelScoring.MinChecks);
        if (judged.Score is null) judged = rated[^1];
        return summary with { Score = judged.Score!, ScoredSeries = judged.FrameId };
    }

    // The suspicion of each model that has been in use, kept for as long as its series runs: choosing another is not an answer to it.
    private readonly Dictionary<(Guid Model, Guid Frame), (SuspectMonitor Monitor, bool Noticed)> _suspects = [];

    // The model in use is scored like any other, but is not to be used while something is wrong with it.
    private Dictionary<Guid, ModelSummary> WithScoreInUse(SuspectReason suspect, bool valid)
    {
        var summaries = new Dictionary<Guid, ModelSummary>(_summaries);
        foreach (var ((model, frame), (monitor, _)) in _suspects)
            if (frame == _frame!.FrameId && model != _model!.Id && monitor.IsSuspect && summaries.GetValueOrDefault(model) is { } set)
                summaries[model] = set with { Score = set.Score with { Score = 0, Reason = ModelScoreReason.Suspect } };

        var summary = summaries.GetValueOrDefault(_model!.Id) ?? Summarise(_records, _model.RateFromUtc);
        var score = summary.Score;
        // A position that is only waiting to be confirmed, as after every connect, says nothing against the model.
        var unconfirmed = suspect == SuspectReason.Integrity || (suspect == SuspectReason.None && !valid);
        if (suspect != SuspectReason.None && !unconfirmed)
            score = ModelScoring.Evaluate(_fit, Coverage(), PredictionErrors(), _options.MeasurementTrust, suspect, valid);
        var earlier = score.Score > 0 && summary.ScoredSeries != _frame!.FrameId;
        if ((_model.Id, score.Score, score.Reason) != _scored)
        {
            _scored = (_model.Id, score.Score, score.Reason);
            Line($"score|model={Plain(_model.Name)}|score={score.Score}|reason={score.Reason}|rms={(score.RmsArcsec is { } rms ? FormattableString.Invariant($"{rms:F1}") : "-")}|checks={score.Checked}|coverage={score.Coverage:F2}|places={score.Places}|setAside={score.SetAside}|series={(earlier ? "earlier" : "current")}");
        }

        summaries[_model.Id] = summary with { Score = score, FromEarlierSeries = earlier, Unconfirmed = unconfirmed };
        return summaries;
    }

    // CH and NP from the earlier setups of this model (spec section 11.2), worked out again only when the frame, the model or the
    // settings change: no earlier setup's measurements change otherwise.
    private CarriedChNp? Carried
    {
        get
        {
            if (!_carryStale) return _carried;
            _carryStale = false;
            if (CopiesAnEarlierTube()) return _carried = null;
            var copied = _records.Where(r => r.CopiedFrom is not null && r.Inclusion != Inclusion.Superseded).Select(r => r.CopiedFrom!.Value).ToHashSet();
            var setups = _records.Where(r => r.FrameId != _frame!.FrameId && !copied.Contains(r.FrameId) && r.Inclusion == Inclusion.Included)
                .GroupBy(r => r.FrameId)
                .Select(g => g.OrderBy(r => r.Utc).ToList())
                .Where(g => _model?.CarryFromUtc is not { } from || PointingHistory.Began(g) > from)
                // Syncs sent in the other coordinates say nothing sound of the tube assembly either.
                .Where(g => !WrongCoordinates(g))
                .OrderBy(g => g[0].Utc)
                .Select(g => PointingFitter.Fit([.. g.Select(ToMeasurement)], _options.Fit).DataChNp)
                .ToList();
            return _carried = CarryForward.Combine(setups);
        }
    }

    // The series the present one copies, or waits to.
    private Guid? CopySource() =>
        _model?.CopyInto == _frame!.FrameId && _model.CopyFrom is { } waiting ? waiting
        : _records.FirstOrDefault(r => r.FrameId == _frame!.FrameId && r.CopiedFrom is not null)?.CopiedFrom;

    // Copying a series from before the last change of tube assembly says that one is back: what the series since have found
    // is of another tube.
    private bool CopiesAnEarlierTube()
    {
        if (_model?.CarryFromUtc is not { } change || CopySource() is not { } source) return false;
        var records = _records.Where(r => r.FrameId == source).ToList();
        return records.Count > 0 && PointingHistory.Began(records) <= change;
    }

    // How the live frame is fitted: the settings, with what is carried forward as the priors.
    private PointingFitSettings FitSettings => Carried is not { } carried
        ? _options.Fit
        : _options.Fit with
        {
            PriorCh = carried.Ch ?? _options.Fit.PriorCh,
            PriorNp = carried.Np ?? _options.Fit.PriorNp,
            PriorChNpCorrelation = carried.Correlation,
        };

    private bool PermanentPier => _options.PermanentPier || _model is { PermanentPier: true };

    // A permanent pier's included syncs of this frame, split where more than the gap passed, each fitted on its own data.
    private bool SessionsAgree()
    {
        if (!PermanentPier) return false;
        var sessions = new List<List<MeasurementRecord>>();
        foreach (var record in InFrame(Inclusion.Included).OrderBy(r => r.Utc))
        {
            if (sessions.Count == 0 || record.Utc - sessions[^1][^1].Utc > _options.MeasurementTrust.SessionGap) sessions.Add([]);
            sessions[^1].Add(record);
        }

        return sessions.Count > 1
               && SessionAgreement.Agree([.. sessions.Select(s => PointingFitter.Fit([.. s.Select(ToMeasurement)], _options.Fit).Data)]);
    }

    // What was worked out from the measurements, to be worked out again.
    private void ResetDerived()
    {
        _fit = null;
        _preFitRms = null;
        _sessionsAgree = false;
        _carryStale = true;
        _suspect = new SuspectMonitor(_options.Suspect);
        _suspectNoticed = false;
        _patternOn = false;
        _lastPrediction = null;
        _movePrompt = false;
        _moveDisagreeing = 0;
        _fitDirty = false;
    }

    /// <summary>Every measurement taken, in order, of every frame. Only for tests and the history view: a copy made on the worker.</summary>
    public async Task<IReadOnlyList<MeasurementRecord>> Measurements()
    {
        var done = new TaskCompletionSource<IReadOnlyList<MeasurementRecord>>();
        PostOrGone(() => done.SetResult([.. _records]));
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>Listens to a pointing layer. Connect first, then <see cref="PointingLayer.Start"/>: the layer's own writes at connect are hooked ones.</summary>
    public void Attach(PointingLayer layer)
    {
        Detach();
        _layer = layer;
        layer.CounterWritten += OnCounterWritten;
        layer.CounterWriteFailed += OnCounterWriteFailed;
        layer.SyncCaptured += OnSyncCaptured;
    }

    /// <summary>Stops listening.</summary>
    public void Detach()
    {
        if (_layer is not { } layer) return;
        layer.CounterWritten -= OnCounterWritten;
        layer.CounterWriteFailed -= OnCounterWriteFailed;
        layer.SyncCaptured -= OnSyncCaptured;
        _layer = null;
    }

    // Raised on the thread doing the write, which may hold the layer's lock: copy and queue, nothing more.
    internal void OnCounterWritten(object? sender, CounterWrite write) =>
        Post(() => OnWrite(write), Does.Write, (int)write.Axis);

    internal void OnCounterWriteFailed(object? sender, Axis axis) => Post(OnWriteFailed, Does.WriteFailed);

    internal void OnSyncCaptured(object? sender, SyncCapture capture) =>
        Post(() => OnCapture(capture), Does.Sync);

    // Whether the work was taken. Once disposed nothing more is: an event that comes late is dropped, as its sender
    // cannot know.
    private bool Post(
        Action work, Does does = Does.Nothing, int axis = 0,
        Func<PointingModelOptions, PointingModelOptions>? change = null)
    {
        if (Volatile.Read(ref _disposed) != 0) return false;
        try
        {
            _queue.Add(new Queued(work, does, axis, change));
            return true;
        }
        catch (InvalidOperationException)
        {
            // Closed between the look above and the add.
            return false;
        }
    }

    // For the calls that wait for an answer: with the service gone there will be none.
    private void PostOrGone(Action work)
    {
        if (!Post(work)) throw new ObjectDisposedException(nameof(PointingModelService));
    }

    /// <summary>
    /// Evaluates the connect rules (spec 3.3) before the layer writes anything, and clears the clean-exit flag on disk before it returns.
    /// </summary>
    /// <param name="mount">The mount angles as read at connect.</param>
    /// <param name="controllerLostPower">True when the controller reports it was un-initialised, false when it reports it was not, null when the driver does not say.</param>
    public void Connect(AxisPosition mount, bool? controllerLostPower)
    {
        var done = new TaskCompletionSource();
        var telling = new Lock();
        var late = false;
        PostOrGone(() =>
        {
            Exception? failed = null;
            try
            {
                DoConnect(mount, controllerLostPower);
                TellOfFiles();
            }
            catch (Exception e)
            {
                failed = e;
                _startStopped = e is PointingModelFolderTakenException;
            }

            lock (telling)
            {
                if (!late)
                {
                    if (failed is null) done.SetResult();
                    else done.SetException(failed);
                    return;
                }

                if (failed is null) TellMended();
                // With files left why has been said already, but not that the syncs promised a place have none.
                else if (failed is PointingModelFilesLeftException) Say(Missed, NotRecorded);
                // Once the folder is another connection's it is no longer so.
                else if (failed is not PointingModelFolderTakenException)
                    Say(Missed, $"The pointing model could not start: {failed.Message}. The mount is connected without "
                                + $"it. Connect it again. {NotRecorded}");
            }
        });
        if (done.Task.Wait(ConnectWait)) return;
        lock (telling)
        {
            if (!done.Task.IsCompleted)
            {
                late = true;
                StorageWarning?.Invoke(this, "The pointing model is not ready yet: its files take longer than usual to "
                                             + "read. It starts by itself when they are read, and has the syncs taken "
                                             + "until then");
                return;
            }
        }

        done.Task.Wait();
    }

    // A sync is measured from the frame that the start makes, so without one there is nothing to record it against.
    private const string NotRecorded =
        "Syncs taken since the mount connected were not recorded, and none is until the model has started";

    /// <summary>
    /// How long a connect holds the mount's connection up. After that the model goes on starting by itself, with what
    /// happens meanwhile queued behind, and the user is told that it is not ready and then how it ended.
    /// </summary>
    internal TimeSpan ConnectWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Takes a read of the mount's position, as the state poll makes it, so that a long run of tracking is unwrapped in steps small enough to be sure of.</summary>
    public void Observe(AxisPosition mount) => Post(() =>
    {
        if (_frame is null) return;
        var counts = Counts(mount);
        _frame.Observe(0, counts[0]);
        _frame.Observe(1, counts[1]);
        // Tracking moves the counts all the time: saving them at every read would write a file at the poll rate.
        var now = _time.GetUtcNow();
        if (now - _observeSavedAt < ObserveSaveEvery) return;
        _observeSavedAt = now;
        _frameDirty = true;
    });

    /// <summary>
    /// The rate test (spec section 3.1): the mount's position jumped further than its rate could have taken it, and stayed there,
    /// with no counter write that came through the pointing layer to explain it. Something wrote the controller's counters on its
    /// own, or the mount was turned by hand, so nothing says the frame's reference holds. The jump is taken as motion, so that the
    /// reads after it do not jump again, and the frame is Uncertain until resolved.
    /// </summary>
    /// <param name="mount">Where the mount is after the jump.</param>
    public void PositionJumped(AxisPosition mount) => Post(() =>
    {
        if (_frame is null) return;
        var counts = Counts(mount);
        _frame.Observe(0, counts[0]);
        _frame.Observe(1, counts[1]);
        _frameDirty = true;
        if (_frame.Integrity != FrameIntegrity.Valid) return;
        Doubt("positionJumped");
        Raise("RateTest|The mount's position jumped with no counter write seen; the frame is uncertain");
        Publish();
    });

    /// <summary>The mount has gone: remembers whether it was left in an orderly way (parked, or disconnected in order) for the next connect.</summary>
    public void Disconnect(bool orderly) => Post(() =>
    {
        if (_frame is null) return;
        SaveFrame(_frame.Snapshot(orderly), last: true);
        _frameDirty = false;
    });

    /// <summary>
    /// The drift runs taken after the last pole adjustment, for Polar Trusted to compare MA and ME with (spec section 6.5); empty to take
    /// them away. They belong to the live frame, are not saved with it, and go when it ends.
    /// </summary>
    public void SetDriftReference(IReadOnlyList<DriftReference> stars) => Post(() =>
    {
        _drift = stars.Select((star, i) => (Key: i.ToString(System.Globalization.CultureInfo.InvariantCulture), Star: star)).ToDictionary(s => s.Key, s => s.Star);
        Publish();
    });

    /// <summary>One star's drift run, taken after the last pole adjustment: it replaces the one before under the same key (the stage).</summary>
    public void SetDriftReference(string key, DriftReference star) => Post(() =>
    {
        _drift[key] = star;
        Publish();
    });

    /// <summary>
    /// The pole was adjusted, by the drift helper's knob or by hand: MA and ME have changed, so a new frame starts and the old
    /// syncs and drift runs are no use for them (spec section 6.5).
    /// </summary>
    public void PoleAdjusted() => NewFrame("poleAdjusted");

    /// <summary>The user starts a new setup: the old frame is kept and never fitted with the new.</summary>
    public void NewSetup() => NewFrame("newSetup");

    /// <summary>The mount type, steps per revolution, geometry or hemisphere changed: the reference is lost.</summary>
    public void ConfigurationChanged() => NewFrame("geometry");

    /// <summary>The reference is lost for a reason of the caller's: a new frame starts at once from the counts last seen.</summary>
    public void NewFrame(string reason) => Post(() => StartFrame(reason), Does.StartFrame);

    /// <summary>
    /// The pointing model is being switched off, so counter writes will go unseen: the saved frame is marked Invalid, and the next
    /// connect starts a new one. Files stay.
    /// </summary>
    public void Retire() => Post(() =>
    {
        if (_frame is null) return;
        _why = "retired";
        _frame.MarkInvalid();
        SaveFrame(_frame.Snapshot(), last: true);
        _frameDirty = false;
    });

    /// <summary>Completes once everything queued so far has been processed, fitted and saved.</summary>
    public Task Drain()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PostOrGone(() => _waiters.Add(done));
        return done.Task;
    }

    private long[] Counts(AxisPosition p) =>
    [
        (long)Math.Round(p.Axis1Degrees / 360 * _options.StepsPerRevolution[0]),
        (long)Math.Round(p.Axis2Degrees / 360 * _options.StepsPerRevolution[1]),
    ];

    private long[] Modulus => _options.Modulus ?? _options.StepsPerRevolution;

    // ---- Worker ------------------------------------------------------------------------------------------

    // The queue is closed and never disposed. It holds nothing that has to be let go of, and at no moment is it known
    // to be done with: when the worker ends an event may still be inside its add, and Dispose inside closing it.
    private void Run()
    {
        try
        {
            foreach (var next in _queue.GetConsumingEnumerable())
            {
                (_inHand, _syncTaken) = (next, false);
                // Looked at before each event, and again at every read and write of the folder within one.
                if (_hold.Lost) throw new PointingModelFolderTakenException();
                try
                {
                    next.Work();
                }
                catch (Exception e) when (e is not PointingModelFolderTakenException)
                {
                    Raise($"The pointing model failed on one event and went on: {e.Message}");
                }

                _inHand = null;
                if (_queue.Count == 0) Idle();
            }

            Idle();
            SaveLast();
        }
        catch (PointingModelFolderTakenException)
        {
            GiveUp();
        }
        finally
        {
            _hold.Release();
        }
    }

    // The mount has connected again and its new service has the folder, with this worker still at what it was doing
    // when its own service was disposed. It ends here: what it had not yet saved, and what was queued behind, is given
    // up, as the files are no longer its to write.
    private void GiveUp()
    {
        Volatile.Write(ref _disposed, 1);
        _queue.CompleteAdding();
        var unrecorded = Unrecorded();
        var gone = new ObjectDisposedException(nameof(PointingModelService));
        foreach (var waiter in _waiters) waiter.TrySetException(gone);
        _waiters.Clear();
        var untold = false;
        foreach (var tell in _requests.Values) untold |= !tell();
        _requests.Clear();
        SayLost(
        [
            .. unrecorded is null ? Array.Empty<string>() : [unrecorded],
            .. untold
                ? ["What was last asked of the pointing model was not done: the mount had connected again. Ask for it again"]
                : Array.Empty<string>(),
        ]);
        WorkGivenUp?.Invoke(this, "The pointing model of the connection before stopped with work unsaved: "
                                  + "the mount has connected again and the files are the new connection's");
    }

    // The event the worker is at, until it is done with, or is a sync that is in the storage's hands. Worker only.
    private Queued? _inHand;

    // That event is a sync, and the frame has given what it was taken at.
    private bool _syncTaken;

    // The mount connected again while this service was still starting.
    private bool _startStopped;

    // What to say of the syncs given up before they were recorded, or null when none would have been. Those that were
    // recorded and not written are the storage's to tell of.
    private string? Unrecorded()
    {
        // A start that failed for another reason has said that no sync is recorded.
        if (_frame is null && !_startStopped) return null;
        var (count, sameModel) = CountUnrecorded();
        if (count == 0) return null;
        var model = _frame is not null && _model is not null && sameModel ? Shown(_model.Id) : null;
        Line($"measurement|lost|reason=connectedAgain|model={Plain(model ?? "")}|syncs={count}");
        return $"{(count == 1 ? "1 sync" : $"{count} syncs")} taken while the pointing model"
               + $"{(model is null ? "" : $" {model}")} was still {(_frame is null ? "starting" : "busy")} "
               + $"{(count == 1 ? "was not recorded and is" : "were not recorded and are")} lost: the mount had connected again";
    }

    // How many syncs would have been recorded had the worker gone on, by the same tests as OnCapture, and whether that
    // would have been in the model in use. Nothing is done: the events are only gone through.
    private (int Syncs, bool SameModel) CountUnrecorded()
    {
        bool[] written = [_frame?.IsWritten(0) ?? false, _frame?.IsWritten(1) ?? false];
        bool[] declare = [.. _declare];
        var (options, otherMount) = (_options, Differences().Count > 0);
        var changes = new List<Func<PointingModelOptions, PointingModelOptions>>();
        var (count, changed, sameModel) = (0, false, true);
        foreach (var next in _inHand is null ? _queue : _queue.Prepend(_inHand))
            switch (next.Does)
            {
                case Does.Write when declare[next.Axis]:
                    declare[next.Axis] = false;
                    break;
                case Does.Write:
                    written[next.Axis] = true;
                    break;
                case Does.WriteFailed or Does.StartFrame:
                    written = [false, false];
                    break;
                case Does.UseMount:
                    written = [false, false];
                    otherMount = false;
                    break;
                case Does.ChangeModel:
                    // Which mount that one was made on is not known: its file is the next connection's.
                    changed = true;
                    otherMount = false;
                    break;
                case Does.Configure:
                    changes.Add(next.Change!);
                    break;
                case Does.Sync:
                    var taken = (ReferenceEquals(next, _inHand) && _syncTaken) || (written[0] && written[1]);
                    if (!taken) break;
                    written = [false, false];
                    foreach (var change in changes) options = Changed(options, change);
                    changes.Clear();
                    if (!options.RecordMeasurements || otherMount) break;
                    count++;
                    sameModel &= !changed;
                    break;
            }

        return (count, sameModel);

        // One that fails changes nothing, as when the worker comes to it.
        static PointingModelOptions Changed(
            PointingModelOptions options, Func<PointingModelOptions, PointingModelOptions> change)
        {
            try
            {
                return change(options);
            }
            catch (Exception)
            {
                return options;
            }
        }
    }

    // Nothing more waits: fit what has arrived, save, publish, and let anything waiting go.
    private void Idle()
    {
        try
        {
            if (_fitDirty) Refit();
            if (_frame is not null && _frameDirty)
            {
                _frameDirty = false;
                _edited = true;
                SaveFrame(_frame.Snapshot());
            }

            // Tried once and not waited for: this comes round with every change, and as the mount tracks. Syncs that
            // were tried a moment ago are left for the next time.
            if (_edited && !_syncsTried && _storage.Unwritten.Count > 0)
            {
                _storage.Flush(patient: false);
                TellOfSyncs(tried: true);
            }

            _syncsTried = false;
            if (_edited && _library.Unsaved.Count > 0) _library.SaveUnsaved(patient: false);
            if (_edited && _frame is not null && AnyLetGo())
            {
                RefreshModels();
                Publish();
            }

            _edited = false;
            TellOfFiles();
        }
        catch (Exception e) when (e is not PointingModelFolderTakenException)
        {
            Raise($"The pointing model failed to fit: {e.Message}");
        }

        foreach (var waiter in _waiters) waiter.TrySetResult();
        _waiters.Clear();
    }

    private void Raise(string message) => Notice?.Invoke(this, message);

    // What the mount and its site were at this connect, for reading the lines that follow.
    private void LogConditions()
    {
        var site = _options.Site?.Invoke();
        Line($"connect|steps={_options.StepsPerRevolution[0]},{_options.StepsPerRevolution[1]}|alignment={_options.Geometry.Options.Mode}|latitude={site?.LatitudeDegrees ?? _options.Geometry.Options.LatitudeDegrees:F3}|longitude={site?.LongitudeDegrees:F3}|elevation={site?.ElevationMetres:F0}|temperature={site?.TemperatureC:F1}|driver={_options.DriverId}");
        _settingsLine = "";
        LogSettings();
    }

    private string _settingsLine = "";

    // Only when something in it differs from the last one written.
    private void LogSettings()
    {
        var o = _options;
        var line = FormattableString.Invariant(
            $"settings|sigma={o.DefaultSigmaArcsec}|hand={o.HandSigmaArcsec}|floor={o.Fit.SystematicFloorArcsec}|prior={o.Fit.PriorCh.SigmaArcsec:F0}|robust={o.Fit.Robust}|refraction={o.AddRefraction}|lowestAltitude={o.Selection.LowestAltitudeDegrees}|fittedLimit={o.Selection.PointLimit}|grossArcsec={o.Outliers.GrossArcsec:F0}|outlierScales={o.Outliers.OutlierScales}|record={o.RecordMeasurements}|permanentPier={PermanentPier}");
        if (line == _settingsLine) return;
        _settingsLine = line;
        Detail?.Invoke(this, line);
    }

    // What StorageWarning has told of on this connection and is still so. One alert carries it all, and a later thing
    // takes the place of an earlier one there.
    private readonly List<(string Kind, string Text)> _said = [];
    private const string Models = "models", Choice = "choice", Frame = "frame", Writes = "writes", Changes = "changes",
        Syncs = "syncs", Missed = "missed";

    // The models told of as having a change that is not saved, each with why.
    private Dictionary<Guid, string> _unsavedSaid = [];

    // Something changed since the changes not yet saved were last tried.
    private bool _edited;

    // The tries in a row, as syncs came and since, that left some of a model's unwritten; those models told of, each
    // with why; and that the last try was made just now.
    private readonly Dictionary<Guid, int> _syncTries = [];
    private Dictionary<Guid, string> _syncsSaid = [];
    private bool _syncsTried;

    private void Say(string kind, string text)
    {
        var at = _said.FindIndex(s => s.Kind == kind);
        if (at >= 0 && _said[at].Text == text) return;
        if (at >= 0) _said.RemoveAt(at);
        _said.Add((kind, text));
        StorageWarning?.Invoke(this, string.Join(". ", _said.Select(s => s.Text)));
    }

    private void Mended(string kind)
    {
        if (_said.RemoveAll(s => s.Kind == kind) > 0) TellMended();
    }

    private void TellMended() =>
        StorageMended?.Invoke(this, _said.Count == 0 ? null : string.Join(". ", _said.Select(s => s.Text)));

    // The saves of the frame in a row that failed.
    private int _framesFailed;

    // Told at the second save in a row that fails: each has been tried for about a second, and the next, which may be
    // half a minute later, makes good one that failed. After the last there is no next.
    private void SaveFrame(FrameState state, bool last = false)
    {
        if (_storage.SaveFrame(state))
        {
            _framesFailed = 0;
            Mended(Frame);
        }
        else if (_storage.FrameLeft is { } left)
        {
            Say(Frame, left + ". The mount's pointing frame is not saved until it connects again");
        }
        else if ((++_framesFailed > 1 || last) && _said.TrueForAll(s => s.Kind != Frame))
        {
            Say(Frame, $"The pointing frame could not be saved just now: {_storage.LastReason}");
        }
    }

    private void Append(MeasurementRecord record)
    {
        _storage.Append(record);
        _inHand = null;
        _syncsTried = true;
        TellOfSyncs(tried: true);
    }

    // Each model is told of at its own third try in a row that fails: a log held for a moment is no news. Counted here,
    // as a frame saved in between says nothing of the points log. Once told of, it is named until it is written.
    private void TellOfSyncs(bool tried)
    {
        var unwritten = _storage.Unwritten;
        foreach (var written in _syncTries.Keys.Except(unwritten.Select(u => u.Model)).ToList())
            _syncTries.Remove(written);
        if (tried)
            foreach (var u in unwritten)
                _syncTries[u.Model] = _syncTries.GetValueOrDefault(u.Model) + 1;
        var told = unwritten.Where(u => _syncTries.GetValueOrDefault(u.Model) >= 3).ToList();
        var said = string.Join(". ", told.Select(u =>
            $"The last syncs of the pointing model {Shown(u.Model)} are in use but could not be saved yet: "
            + $"{u.Why}. They are tried again as the mount tracks and when it disconnects"));
        _syncsSaid = Tell(Syncs, said, told.ToDictionary(u => u.Model, u => u.Why), _syncsSaid);
        if (unwritten.Count == 0) Mended(Writes);
    }

    // Tells of the models something is still so of, each with why. A model more is news; one fewer, or another reason,
    // only brings what is listed up to date. Gives what has been told now.
    private Dictionary<Guid, string> Tell(
        string kind, string said, Dictionary<Guid, string> now, Dictionary<Guid, string> before)
    {
        if (now.Count == before.Count && !now.Except(before).Any()) return before;
        if (now.Keys.Except(before.Keys).Any())
        {
            Say(kind, said);
            return now;
        }

        _said.RemoveAll(s => s.Kind == kind);
        if (now.Count > 0) _said.Add((kind, said));
        TellMended();
        return now;
    }

    // What the library has to say of the models' files since this was last called.
    private void TellOfFiles()
    {
        // That no backup was kept is over once it is said: nothing later mends it, and it is not to come back with the
        // next alert.
        foreach (var text in _library.TakeNews())
            StorageWarning?.Invoke(this, string.Join(". ", _said.Select(s => s.Text).Append(text)));
        var unsaved = _library.Unsaved;
        var now = unsaved.ToDictionary(u => u.Id, u => u.Why);
        var said = string.Join(". ", unsaved.Select(u =>
            $"The change to the pointing model {u.Name} is in use but could not be saved yet: {u.Why}. "
            + "It is tried again at the next change and when the mount disconnects"));
        var told = Tell(Changes, said, now, _unsavedSaid);
        if (ReferenceEquals(told, _unsavedSaid)) return;
        _unsavedSaid = told;
        Publish();
    }

    // There is no later change: what still cannot be saved is lost, and that is said.
    private void SaveLast()
    {
        if (_library.Unsaved.Count == 0 && _storage.Unwritten.Count == 0) return;
        try
        {
            // The syncs first: they are the night's work.
            _storage.Flush(patient: true);
            TellOfSyncs(tried: false);
            if (_library.Unsaved.Count > 0) _library.SaveUnsaved(patient: true);
            TellOfFiles();
        }
        catch (Exception e) when (e is not PointingModelFolderTakenException)
        {
            Raise($"The pointing model's changes could not be saved: {e.Message}");
        }

        SayLost();
        // Nothing of it is to be tried again any more. Said only while the folder is this service's: later it would end
        // what the next connection has told of the same files.
        using var whole = _hold.Enter();
        if (_said.RemoveAll(s => s.Kind is Changes or Syncs) > 0) TellMended();
    }

    // All of it as one text, which one alert carries.
    private void SayLost(IReadOnlyList<string>? andAlso = null)
    {
        var syncs = _storage.Unwritten;
        foreach (var (model, count, changes, why) in syncs)
            Line($"file|unsaved|model={Plain(Shown(model))}|syncs={count}|choices={changes}|error={Plain(why)}");
        var lost = _library.Unsaved;
        foreach (var (_, _, file, why) in lost) Line($"file|unsaved|file={Plain(file)}|error={Plain(why)}");
        string[] said =
        [
            .. syncs.Select(s => $"{What(s.Syncs, Shown(s.Model))} lost: {s.Why}"),
            .. lost.Select(u =>
                $"The last change to the pointing model {u.Name} could not be saved and is lost: {u.Why}"),
            .. andAlso ?? [],
        ];
        if (said.Length > 0) StorageLost?.Invoke(this, string.Join(". ", said));

        static string What(int syncs, string model) => syncs switch
        {
            0 => $"The last choice of which syncs of the pointing model {model} are used could not be saved and is",
            1 => $"The last sync of the pointing model {model} could not be saved and is",
            _ => $"The last {syncs} syncs of the pointing model {model} could not be saved and are",
        };
    }

    private void DoConnect(AxisPosition mount, bool? lostPower)
    {
        // From here the folder is this service's alone. The worker of the connection before, if a long fit has kept it
        // going past its dispose, finishes the write it is in and makes no other.
        if (!_hold.Take(FolderWait))
            throw new IOException("The pointing model's files are still being written for the connection before");
        var counts = Counts(mount);
        // Both counters at zero are those of a mount just switched on, whatever it was or was not reported to be.
        var switchedOn = _options.Geometry.Options.Mode != AlignmentMode.AltAz
            && Enumerable.Range(0, 2).All(a => Math.Abs(RawFrame.Wrap(counts[a], Modulus[a])) * 360.0 / _options.StepsPerRevolution[a] <= 0.1);
        if (switchedOn) lostPower = true;
        _declare[0] = _declare[1] = false;
        var saved = _storage.LoadFrame(out var problem);
        // As when the folder is still another's: the mount connects without the model, and nothing is written.
        if (_storage.FrameLeft is { } left)
        {
            Say(Frame, left + ". The mount is connected without its pointing model"
                       + (_storage.FrameIsHeld ? ". Connect it again once no other program holds the file" : ""));
            throw new PointingModelFilesLeftException(left);
        }

        if (problem is not null) Raise($"The saved pointing frame was not usable: {problem}");
        Load(_model?.Id ?? _options.ActiveModel);
        LogConditions();

        if (saved is null || saved.Integrity == FrameIntegrity.Invalid
            || !saved.StepsPerRevolution.SequenceEqual(_options.StepsPerRevolution))
        {
            // An Invalid frame was saved when the model was switched off: writes made since went unseen.
            StartFrame(saved is null ? "first" : saved.Integrity == FrameIntegrity.Invalid ? "switchOn" : "geometry", counts);
            _declare[0] = _declare[1] = switchedOn;
            RefreshHistory();
            Publish();
            SaveFrameNow();
            return;
        }

        _frame = RawFrame.From(saved);
        var moved = Enumerable.Range(0, 2).Any(a =>
            Math.Abs(RawFrame.Wrap(counts[a] - _frame.LastCount(a), Modulus[a])) * 360.0 / _options.StepsPerRevolution[a] > 0.05);
        if (lostPower == true)
        {
            if (!PermanentPier)
            {
                StartFrame("powerLoss", counts);
                _declare[0] = _declare[1] = switchedOn;
                SaveFrameNow();
                return;
            }

            // The counters were reset: they carry no motion, so the reference stays and the frame is Uncertain.
            _frame.Rebase(0, counts[0]);
            _frame.Rebase(1, counts[1]);
            Doubt("countersRebased");
        }
        else
        {
            _frame.Observe(0, counts[0]);
            _frame.Observe(1, counts[1]);
            if (!(saved.CleanExit && lostPower == false && !moved)) Doubt(moved ? "movedWhileClosed" : lostPower != false ? "powerNotKnown" : "notClosedCleanly");
        }

        Refit(); // so that a sync straight after connect is predicted by the model the frame had
        SaveFrameNow();
    }

    // The flag on disk is cleared before connect returns (spec 10.3).
    private void SaveFrameNow()
    {
        SaveFrame(_frame!.Snapshot());
        _frameDirty = false;
        Publish();
    }

    // The series a person starts, by a button or an answer. The others begin because the reference is lost, or with a
    // change to the model that going back would not undo.
    private static bool ByHand(string reason) => reason is "newSetup" or "poleAdjusted" or "copyForward" or "moved" or "moveUnanswered";

    // What a series begun now can be undone into: the present one, or when that holds nothing, whatever it could itself
    // have been undone into, so that a button pressed twice by mistake is still one step back.
    private FrameState? ToGoBackTo()
    {
        if (_frame is not { Integrity: not FrameIntegrity.Invalid } current) return null;
        // The mount has one series at a time, whichever model took the syncs in it: none with syncs is passed over.
        if (AnySync(current.FrameId)) return current.Snapshot() with { Previous = null };
        if (current.Previous is not { } before) return null;
        return before with
        {
            Raw = [before.Raw[0] + current.RawCount(0) - current.LastCount(0), before.Raw[1] + current.RawCount(1) - current.LastCount(1)],
            Offset = [before.Offset[0] + current.Offset(0), before.Offset[1] + current.Offset(1)],
        };
    }

    // Whether any model of the mount has a sync in this series, or may have: its log cannot be read just now.
    private bool AnySync(Guid frame)
    {
        static bool In(IEnumerable<MeasurementRecord> records, Guid frame) =>
            records.Any(r => r.FrameId == frame && r.Inclusion != Inclusion.Superseded);
        return In(_records, frame) || _models.Any(
            m => m.Id != _model?.Id && (RecordsOf(m.Id) is not { } records || In(records, frame)));
    }

    private void StartFrame(string reason, long[]? counts = null)
    {
        counts ??= [_frame?.LastCount(0) ?? 0, _frame?.LastCount(1) ?? 0];
        var previous = ByHand(reason) ? ToGoBackTo() : null;
        _frame = RawFrame.Start(counts, _options.StepsPerRevolution, Modulus, reason, _time.GetUtcNow());
        _frame.Previous = previous;
        _beforeAutomatic = null;
        Line($"frame|start|reason={reason}|frame={Short(_frame.FrameId)}");
        // Switching models starts a series for the model being left, whose waiting copy stands.
        if (reason != "modelChanged") DropCopy(reason);
        ResetDerived();
        RefreshHistory();
        _drift = [];
        _frameDirty = true;
        if (reason is not "first") Raise($"A new pointing frame was started ({reason})");
        Publish();
    }

    private string _trustLine = "";

    // Why the integrity last changed, and what it was when last published.
    private string _why = "";
    private (Guid Frame, FrameIntegrity Integrity)? _seen;

    private void Doubt(string why)
    {
        _why = why;
        _frame!.MarkUncertain();
    }

    private void Line(FormattableString line) => Detail?.Invoke(this, FormattableString.Invariant(line));

    private static string Short(Guid id) => id.ToString("N")[..8];

    // What a person typed, kept from breaking the line's fields.
    private static string Plain(string text) => text.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');

    private string Named(Guid id) => Plain(_library.List().FirstOrDefault(m => m.Id == id)?.Name ?? Short(id));

    private void Action(string what, Guid model) => Line($"action|{what}|model={Named(model)}");

    // The axes whose next write is the one that tells a mount just switched on where it is.
    private readonly bool[] _declare = [false, false];

    private void OnWrite(CounterWrite write)
    {
        if (_frame is null) return;
        var axis = (int)write.Axis;
        if (_declare[axis]) _frame.Declare(write);
        else _frame.Write(write);
        _declare[axis] = false;
        _frameDirty = true;
    }

    private void OnWriteFailed()
    {
        // The controller may have been written: nothing says where it points now.
        if (_frame is null) return;
        _frame.ClearWrites();
        Doubt("counterWriteFailed");
        _frameDirty = true;
        Publish();
    }

    private void OnCapture(SyncCapture capture)
    {
        if (_frame is null) return;
        // Syncs in a burst arrive before the idle refit: predict each with a model that has all the ones before it.
        if (_fitDirty) Refit();
        var frame = _frame;
        if (!frame.TryRawAtSync(Counts(capture.Mount), out var raw))
        {
            Doubt("unseenCounterWrite");
            Raise("A sync was not recorded: its counter writes were not seen");
            Publish();
            return;
        }

        _syncTaken = true;
        TakeMount();
        if (Differences() is { Count: > 0 } differences)
        {
            Line($"measurement|skipped|reason=otherMount|differs={string.Join(",", differences)}");
            Publish();
            return;
        }

        // Switched off for this mount: the frame was tracked above, so that turning it back on never meets an untracked write.
        if (!_options.RecordMeasurements)
        {
            Line($"measurement|skipped|reason=recordingOff");
            Publish();
            return;
        }

        var rawMount = RawMount(raw);
        var error = MechanicalError.Measure(_options.Geometry, rawMount, capture.Topocentric, capture.SiderealHours);
        var provisional = frame.Integrity != FrameIntegrity.Valid;
        var sigma = capture.ByHand ? _options.HandSigmaArcsec : _options.DefaultSigmaArcsec;
        var refraction = RefractionAt(capture, rawMount, error);
        var (deltaHourAngle, deltaDeclination) = Delta(error.DeltaHourAngle, error.DeltaDeclination, refraction);
        var prediction = Predict(error.TargetHourAngle, error.TargetDeclination, deltaHourAngle, deltaDeclination);
        var record = new MeasurementRecord
        {
            Id = Guid.NewGuid(),
            Utc = capture.Utc,
            FrameId = frame.FrameId,
            SiderealRad = capture.SiderealHours * 15 * Math.PI / 180,
            Client = capture.Client,
            Topocentric = capture.Topocentric,
            RawCounts = raw,
            RawDegrees = [rawMount.Axis1Degrees, rawMount.Axis2Degrees],
            HourAngle = error.TargetHourAngle,
            Declination = error.TargetDeclination,
            DeltaHourAngle = error.DeltaHourAngle,
            DeltaDeclination = error.DeltaDeclination,
            Flipped = error.Flipped,
            PierSide = (int)error.PierSide,
            UncertaintyArcsec = sigma,
            Inclusion = provisional ? Inclusion.Provisional : Inclusion.Included,
            PredictionArcsec = prediction?.Error,
            Refraction = refraction,
        };
        // Syncing on into the same model, unanswered, keeps it for the new tube assembly just as well.
        if (_offerSwitch && _records.All(r => r.FrameId != frame.FrameId)) StartOverOnThisTube();
        _records.Add(record);
        const double degrees = 180 / Math.PI;
        Line($"measurement|id={Short(record.Id)}|ha={record.HourAngle * degrees:F3}|dec={record.Declination * degrees:F3}|dh={deltaHourAngle * ArcsecPerRadian:F1}|dd={deltaDeclination * ArcsecPerRadian:F1}|flipped={record.Flipped}|coast={capture.CoastArcsec:F1}|sigma={sigma:F0}|alt={Altitude(record):F1}|refraction={refraction?.AppliedArcsec ?? 0:F1}|miss={(prediction is { } p ? Math.Sqrt(p.Error[0] * p.Error[0] + p.Error[1] * p.Error[1]) : double.NaN):F1}|inclusion={record.Inclusion}");
        Append(record);
        if (prediction is { } made)
        {
            var missed = !Within(made, sigma);
            if (!provisional) _suspect.Prediction(missed);
            TrackMove(record, made.Error, missed, provisional);
        }
        else
        {
            _lastPrediction = null;
        }

        _frameDirty = true;
        if (provisional)
        {
            ResolveProvisional();
            RefreshHistory();   // a waiting sync is in the series' count too
        }
        else _fitDirty = true;
        Publish();
    }

    // The refraction of a sync's target, as the move it makes in mechanical coordinates: the same measurement made against the
    // refracted target, so that the pier side and the hemisphere are dealt with as everywhere else.
    private RefractionRecord? RefractionAt(SyncCapture capture, AxisPosition rawMount, MechanicalError error)
    {
        if (_options.Celestial is not { } celestial || _options.Site?.Invoke() is not { } site) return null;
        const string routine = "ASCOM Transform";
        var pressure = 1013.25 * Math.Pow(1 - 2.25577e-5 * site.ElevationMetres, 5.25588);
        if (capture.TargetRefracted) return new(true, 0, 0, 0, site.TemperatureC, pressure, routine);
        try
        {
            var utc = capture.Utc.UtcDateTime;
            var lifted = celestial.J2000ToTopocentric(
                celestial.TopocentricToJ2000(capture.Topocentric, site, utc), site, utc, refraction: true);
            var refracted = MechanicalError.Measure(_options.Geometry, rawMount, lifted, capture.SiderealHours);
            var hourAngle = Math.IEEERemainder(error.DeltaHourAngle - refracted.DeltaHourAngle, 2 * Math.PI);
            var declination = error.DeltaDeclination - refracted.DeltaDeclination;
            var across = hourAngle * Math.Cos(error.TargetDeclination);
            return new(false, hourAngle, declination, Math.Sqrt(across * across + declination * declination) * ArcsecPerRadian,
                site.TemperatureC, pressure, routine);
        }
        catch (Exception e)
        {
            Raise($"Refraction could not be worked out for a sync: {e.Message}");
            return null;
        }
    }

    // What the model is fitted to: the reading against the target as the sky showed it.
    private (double HourAngle, double Declination) Delta(double hourAngle, double declination, RefractionRecord? refraction) =>
        _options.AddRefraction && refraction is { } r ? (hourAngle - r.HourAngle, declination - r.Declination) : (hourAngle, declination);

    private static double Normalise(double degrees)
    {
        var r = degrees % 360;
        return r > 180 ? r - 360 : r <= -180 ? r + 360 : r;
    }

    private IEnumerable<MeasurementRecord> InFrame(params Inclusion[] inclusions) =>
        _records.Where(r => r.FrameId == _frame!.FrameId && inclusions.Contains(r.Inclusion));

    // Changes whether a measurement is used, and writes the change to the points log as a line that refers to it (spec 10.1).
    private void SetInclusion(int index, Inclusion inclusion, bool pinned)
    {
        var record = _records[index];
        if (record.Inclusion == inclusion && record.Pinned == pinned) return;
        _records[index] = record with { Inclusion = inclusion, Pinned = pinned };
        Line($"exclusion|id={Short(record.Id)}|{record.Inclusion}->{inclusion}|pinned={pinned}");
        var change = new MeasurementRecord
        {
            Id = Guid.NewGuid(), Utc = _time.GetUtcNow(), FrameId = record.FrameId, Changes = record.Id, Inclusion = inclusion, Pinned = pinned,
        };
        Append(change);
    }

    /// <summary>
    /// The person includes a measurement the model had set aside (it is then kept against every later check), or sets one aside.
    /// </summary>
    /// <param name="id">The measurement.</param>
    /// <param name="include">True to use it, false to set it aside.</param>
    public void SetIncluded(Guid id, bool include) => Post(() =>
    {
        var index = _records.FindIndex(r => r.Id == id && r.FrameId == _frame?.FrameId);
        // Those left out by where or when they were taken come back by changing the setting, if at all.
        if (index < 0 || _records[index].Inclusion is Inclusion.Provisional or Inclusion.Superseded
                or Inclusion.BelowAltitude or Inclusion.NearPole or Inclusion.AgedOut)
            return;
        SetInclusion(index, include ? Inclusion.Included : Inclusion.User, pinned: include);
        _fitDirty = true;
    });

    // While the reference is valid and the model is fitted, two syncs in a row that miss their predictions in one mechanical direction
    // are a move (spec 7.4): the reference becomes uncertain, the two wait with the next ones, and the person is asked.
    private void TrackMove(MeasurementRecord record, double[] error, bool missed, bool provisional)
    {
        var previous = _lastPrediction;
        _lastPrediction = (record.Id, missed, error, record.Declination);
        if (provisional || !missed || previous is not { Missed: true } before || _fit is not { Status: FitStatus.Fitted }) return;
        if (!MoveDetector.SameDirection(before.Error, before.Declination, error, record.Declination, _options.Move.MaxAngleDegrees)) return;
        foreach (var id in new[] { before.Id, record.Id })
        {
            var index = _records.FindIndex(r => r.Id == id);
            if (index >= 0 && _records[index].Inclusion is Inclusion.Included or Inclusion.Gross or Inclusion.Outlier)
                SetInclusion(index, Inclusion.Provisional, pinned: false);
        }

        Doubt("moveDetected");
        _fitDirty = true;
        AskAboutMove();
    }

    private void AskAboutMove()
    {
        _movePrompt = true;
        _moveDisagreeing = 0;
        Raise("Move detected: two syncs missed in the same direction. Mount moved or re-aligned, or telescope changed or re-seated?");
    }

    /// <summary>The person answers the move prompt: the mount moved or was re-aligned, or the telescope changed. Either starts a new frame.</summary>
    /// <param name="telescopeChanged">True when the telescope was changed or re-seated.</param>
    public void AnswerMove(bool telescopeChanged) => Post(() =>
    {
        if (!_movePrompt || _frame is null) return;
        Line($"action|moveAnswer|answer={(telescopeChanged ? "telescopeChanged" : "moved")}");
        // What was learnt of the old telescope's cone is no use for the new one.
        if (telescopeChanged && _records.Count > 0 && _library.CarryNothingBefore(_model!.Id, _records.Max(r => r.Utc)) is { } marked)
            _model = marked;
        _offerSwitch = telescopeChanged;
        StartFrame(telescopeChanged ? "telescopeChanged" : "moved");
    });

    // The person said the telescope changed and has not yet said which model goes with it.
    private bool _offerSwitch;

    /// <summary>The person keeps the active model after saying the telescope changed.</summary>
    public void KeepModel() => Post(() =>
    {
        if (_offerSwitch) StartOverOnThisTube();
        _offerSwitch = false;
        if (_model is not null) Action("keepModel", _model.Id);
        if (_frame is not null) Publish();
    });

    // The model stays with a changed tube assembly: what was taken before the present series no longer rates it or is carried.
    private void StartOverOnThisTube()
    {
        if (_model is null || _frame is null) return;
        var earlier = _records.Where(r => r.FrameId != _frame.FrameId).ToList();
        if (earlier.Count == 0) return;
        var latest = earlier.Max(r => r.Utc);
        using (_hold.Enter())
        {
            if (_library.CarryNothingBefore(_model.Id, latest) is { } marked) _model = marked;
            if (_library.RateNothingBefore(_model.Id, latest) is { } rated) _model = rated;
        }

        _carryStale = true;
        RefreshModels();
    }

    // The first two syncs after the reference became uncertain are predicted with the last good fit (spec 3.3): if the model
    // got both right the reference held and they join the fit. If it got both wrong in one direction, the person is asked whether
    // the mount moved; unanswered, two more disagreeing syncs start a new frame.
    private void ResolveProvisional()
    {
        var waiting = InFrame(Inclusion.Provisional).ToList();
        if (_fit is not { Status: FitStatus.Fitted })
        {
            // Nothing to predict with: the frame is judged by whether its syncs hold together (spec 7.4).
            if (waiting.Count < 2) return;
            if (MoveDetector.Consistent([.. InFrame(Inclusion.Included, Inclusion.Provisional).Select(ToMeasurement)], _options.Move))
            {
                Promote(waiting);
            }
            else
            {
                StartFrame("uncertain");
                Raise("The syncs after the break did not agree with those before it, so a new frame was started");
            }

            return;
        }

        if (waiting.Count >= 2 && waiting[^2..].All(Agrees))
        {
            Promote(waiting);
            return;
        }

        if (!_movePrompt)
        {
            if (waiting.Count >= 2 && waiting[^2].PredictionArcsec is { } a && waiting[^1].PredictionArcsec is { } b && !Agrees(waiting[^2]) && !Agrees(waiting[^1])
                && MoveDetector.SameDirection(a, waiting[^2].Declination, b, waiting[^1].Declination, _options.Move.MaxAngleDegrees))
                AskAboutMove();
        }
        else if (!Agrees(waiting[^1]) && ++_moveDisagreeing >= _options.Move.DisagreeingBeforeNewFrame)
        {
            var before = _frame!;
            StartFrame("moveUnanswered");
            _beforeAutomatic = before;
            Publish();
            Raise("The move prompt was not answered and the syncs kept disagreeing, so a new one was started automatically");
            return;
        }

        if (waiting.Count >= _options.MaxProvisional)
        {
            StartFrame("uncertain");
            Raise("The pointing frame could not be confirmed after several syncs, so a new one was started");
        }
    }

    private void Promote(List<MeasurementRecord> waiting)
    {
        for (var i = 0; i < _records.Count; i++)
            if (waiting.Contains(_records[i]))
                SetInclusion(i, Inclusion.Included, _records[i].Pinned);
        _why = "confirmed";
        _frame!.MarkValid();
        _movePrompt = false;
        _moveDisagreeing = 0;
        _suspect.Resolved();
        _fitDirty = true;
    }

    // The prediction error is under the miss limit on both axes (spec 13): the larger of three predicted standard deviations and 120".
    private bool Agrees(MeasurementRecord r) =>
        Predict(r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination) is { } p && Within(p, r.UncertaintyArcsec);

    private static bool Within((double[] Error, double[] Variance) p, double sigma) =>
        Math.Abs(p.Error[0]) <= Limit(p.Variance[0], sigma) && Math.Abs(p.Error[1]) <= Limit(p.Variance[1], sigma);

    private static double Limit(double predictedVariance, double sigma) =>
        Math.Max(3 * Math.Sqrt(predictedVariance + sigma * sigma), 120);

    // The model's on-sky error at a target, the measured one, and the model's variance of its prediction, all in arcseconds.
    private (double[] Error, double[] Variance)? Predict(double hourAngle, double declination, double dh, double dd) =>
        Predict(_fit, hourAngle, declination, dh, dd);

    private static (double[] Error, double[] Variance)? Predict(PointingFitResult? from, double hourAngle, double declination, double dh, double dd)
    {
        if (from is not { Status: FitStatus.Fitted } fit) return null;
        var (rx, ry) = PointingModelEquations.Rows(hourAngle, declination);
        double Dot(double[] row) => Enumerable.Range(0, 6).Sum(i => row[i] * fit.Terms[i]);
        double Var(double[] row)
        {
            if (fit.Covariance is not { } c) return 0;
            double v = 0;
            for (var i = 0; i < 6; i++)
                for (var j = 0; j < 6; j++)
                    v += row[i] * c[i, j] * row[j];
            return v;
        }

        var measured = new[] { dh * Math.Cos(declination) * ArcsecPerRadian, dd * ArcsecPerRadian };
        return ([measured[0] - Dot(rx), measured[1] - Dot(ry)], [Var(rx), Var(ry)]);
    }

    // The frames of the model and the terms of this one as its measurements came in, for the history and compare views.
    private void RefreshHistory()
    {
        // A series with a fit of its own can be copied forward; one from before a reset or a change of tube assembly says so.
        _frames = [.. PointingHistory.Frames(_records, _frame!.FrameId, _frame.StartedUtc, _options.Fit, ToMeasurement, FitSettings)
            .Select(f =>
            {
                var score = Rate(f.FrameId);
                return f with
                {
                    Score = score,
                    CanCopy = !f.Current && f.Fit is { Status: FitStatus.Fitted } && score?.Reason != ModelScoreReason.Coordinates
                        && (_model?.OtherMountUtc is not { } other || f.First > other),
                    BeforeReset = _model?.CarryFromUtc is { } from && f.First <= from,
                };
            })];
        // The series before has no number in a model that took no syncs in it: 0 says so.
        if (_frame!.Previous is { } before
            && (_frames.FirstOrDefault(f => f.FrameId == before.FrameId)?.Number ?? (AnySync(before.FrameId) ? 0 : (int?)null)) is { } back)
        {
            var syncs = _records.Count(r => r.FrameId == _frame.FrameId && r.Inclusion != Inclusion.Superseded && r.CopiedFrom is null);
            _frames = [.. _frames.Select(f => f.Current && (f.Score?.Score ?? 0) < 1 ? f with { UndoTo = back, UndoSyncs = syncs } : f)];
        }
        _steps = PointingHistory.Steps([.. InFrame(Inclusion.Included).OrderBy(r => r.Utc).Select(ToMeasurement)], FitSettings);
    }

    private void Refit()
    {
        _fitDirty = false;
        SortOutSuspects();
        if (BringForward()) SortOutSuspects();
        var data = InFrame(Inclusion.Included).Select(ToMeasurement).ToList();
        _fit = data.Count == 0 ? null : PointingFitter.Fit(data, FitSettings);
        _otherCoordinates = WrongCoordinates(InFrame(Inclusion.Included, Inclusion.Outlier), FitSettings);
        if (_fit is { RobustUnsettled: true }) Raise("Fit|The robust weights had not settled at the iteration limit");
        _preFitRms = PreFit.Rms(data, _fit?.RobustWeights);
        _sessionsAgree = SessionsAgree();
        _summaries = new Dictionary<Guid, ModelSummary>(_summaries) { [_model!.Id] = Summarise(_records, _model.RateFromUtc) };
        RefreshHistory();
        if (_fit is { Status: FitStatus.Fitted } fitted) _suspect.Fit(fitted.RmsArcsec, fitted.DegreesOfFreedom);
        Publish();
    }

    private bool WrongCoordinates(IReadOnlyList<MeasurementRecord> series) => WrongCoordinates(series, _options.Fit);

    // Precession can pass for a polar error of some 9′ when a program sends J2000 to a mount set to today's coordinates, or the
    // reverse. The syncs set aside as outliers are asked too: a wrong reading is what may have set them aside.
    private bool WrongCoordinates(IEnumerable<MeasurementRecord> series, PointingFitSettings settings)
    {
        var records = series.Where(r => r.Inclusion is Inclusion.Included or Inclusion.Outlier).ToList();
        var other = records.Select(AsOtherCoordinates).ToList();
        return records.Count > 0 && other.All(m => m is not null)
               && CoordinateCheck.OtherReadingFits([.. records.Select(ToMeasurement)], [.. other.Select(m => m!)], settings);
    }

    // The sync as it would read had the mount been set to the other kind of coordinates, or null when that cannot be worked out.
    private PointingMeasurement? AsOtherCoordinates(MeasurementRecord r)
    {
        if (!_otherTargets.TryGetValue(r.Id, out var target))
        {
            if (_options.Celestial is not { } celestial || _options.Site?.Invoke() is not { } site) return null;
            var utc = r.Utc.UtcDateTime;
            try
            {
                // A target the sync used as sent came from a mount set to today's coordinates.
                if (r.Client == r.Topocentric) target = celestial.J2000ToTopocentric(r.Client, site, utc);
                else if (r.Refraction is { TargetRefracted: true })
                    target = celestial.J2000ToTopocentric(celestial.TopocentricToJ2000(r.Client, site, utc), site, utc, refraction: true);
                else target = r.Client;
            }
            catch (Exception e)
            {
                Line($"coordinates|unchecked|reason={e.Message}");
                return null;
            }

            _otherTargets[r.Id] = target;
        }

        var error = MechanicalError.Measure(
            _options.Geometry, new AxisPosition(r.RawDegrees[0], r.RawDegrees[1]), target, r.SiderealRad * 12 / Math.PI);
        var (hourAngle, declination) = Delta(error.DeltaHourAngle, error.DeltaDeclination, r.Refraction);
        return new(error.TargetHourAngle, error.TargetDeclination, hourAngle, declination, ToMeasurement(r).SigmaArcsec);
    }

    private (double HourAngle, double Declination) Delta(MeasurementRecord r) => Delta(r.DeltaHourAngle, r.DeltaDeclination, r.Refraction);

    private PointingMeasurement ToMeasurement(MeasurementRecord r) =>
        new(r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination, r.UncertaintyArcsec * MeasurementSelection.SigmaFactor(Altitude(r)));

    // Judges every measurement in use or set aside by the rules of spec 7.3 and sets aside or lets back in as the verdicts say.
    // A measurement the person decided about is left as they decided.
    private void SortOutSuspects()
    {
        var indices = Enumerable.Range(0, _records.Count)
            .Where(i => _records[i].FrameId == _frame!.FrameId && _records[i].Inclusion
                is Inclusion.Included or Inclusion.Gross or Inclusion.Outlier
                or Inclusion.BelowAltitude or Inclusion.NearPole or Inclusion.Duplicate or Inclusion.AgedOut)
            .ToList();
        var candidates = indices.Select(i => ToCandidate(_records[i])).ToList();
        var maySupersede = indices.Select(i => _records[i].Inclusion is not (Inclusion.Gross or Inclusion.Outlier)).ToArray();
        var verdicts = new Inclusion[indices.Count];
        // A second pass when the outlier check changes its mind about a sync that stands in for an older one.
        for (var pass = 0; pass < 2; pass++)
        {
            var kinds = MeasurementSelection.Judge(candidates, maySupersede, _options.Selection);
            var usable = Enumerable.Range(0, indices.Count).Where(k => kinds[k] == SelectionKind.Use).ToList();
            var aged = MeasurementSelection.OverLimit(candidates, [.. usable.Where(k => maySupersede[k])], _options.Selection);
            var judged = usable.Where(k => !aged.Contains(k)).ToList();
            var findings = OutlierDetector.Find(
                [.. judged.Select(k => ToMeasurement(_records[indices[k]]))], [.. judged.Select(k => _records[indices[k]].Pinned)],
                FitSettings, _options.Outliers);

            for (var k = 0; k < indices.Count; k++)
                verdicts[k] = kinds[k] switch
                {
                    SelectionKind.NearPole => Inclusion.NearPole,
                    SelectionKind.BelowAltitude => Inclusion.BelowAltitude,
                    SelectionKind.Duplicate => Inclusion.Duplicate,
                    _ => Inclusion.AgedOut,
                };
            var changed = false;
            for (var j = 0; j < judged.Count; j++)
            {
                var k = judged[j];
                verdicts[k] = findings[j].Kind switch { OutlierKind.Gross => Inclusion.Gross, OutlierKind.Outlier => Inclusion.Outlier, _ => Inclusion.Included };
                changed |= maySupersede[k] != (findings[j].Kind == OutlierKind.None);
                maySupersede[k] = findings[j].Kind == OutlierKind.None;
            }

            if (!changed) break;
        }

        for (var k = 0; k < indices.Count; k++)
            SetInclusion(indices[k], verdicts[k], _records[indices[k]].Pinned);
    }

    private SelectionCandidate ToCandidate(MeasurementRecord r) =>
        new(r.HourAngle, r.Declination, r.Flipped, r.Utc, Altitude(r), r.Pinned);

    private double Altitude(MeasurementRecord r) => CoordinateTransforms.ToHorizontal(
        r.SiderealRad * 12 / Math.PI - r.Topocentric.RightAscensionHours, r.Topocentric.DeclinationDegrees,
        _options.Geometry.Options.LatitudeDegrees).AltitudeDegrees;

    // The measurements set aside or kept against a flag, with what the fit says of each.
    private List<SuspectedOutlier> Suspects() =>
        [.. InFrame(Inclusion.Gross, Inclusion.Outlier, Inclusion.User, Inclusion.Duplicate)
            .Concat(InFrame(Inclusion.Included).Where(r => r.Pinned))
            .OrderBy(r => r.Utc)
            .Select(r =>
            {
                var error = Predict(r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination)?.Error;
                var (hourAngle, declination) = SkyPosition(r);
                return new SuspectedOutlier(r.Id, r.Inclusion, r.Pinned, hourAngle, declination, error is null ? null : Math.Sqrt(error[0] * error[0] + error[1] * error[1]));
            })];

    // The mechanical position of a flipped telescope is the sky's turned half way round.
    private static (double HourAngle, double Declination) SkyPosition(MeasurementRecord r) =>
        (r.Flipped ? Normalise((r.HourAngle + Math.PI) * 180 / Math.PI) * Math.PI / 180 : r.HourAngle, r.Flipped ? Math.PI - r.Declination : r.Declination);

    // Every measurement of the frame, with what the current fit leaves over at it: for those in the fit, its residual; for the others,
    // how far they fall from a model made without them.
    private List<SkyMeasurement> SkyPoints() =>
        [.. _records.Where(r => r.FrameId == _frame!.FrameId && r.Inclusion != Inclusion.Superseded)
            .OrderBy(r => r.Utc)
            .Select(r =>
            {
                var (hourAngle, declination) = SkyPosition(r);
                // The model's eₓ and eᵧ of a flipped telescope are the sky's turned half way round (the mechanical position is), so
                // they are turned back: a leftover towards the west is then towards the west whichever pier side the sync was taken on.
                var error = Predict(r.HourAngle, r.Declination, Delta(r).HourAngle, Delta(r).Declination)?.Error;
                return new SkyMeasurement(r.Id, r.Inclusion, r.Pinned, hourAngle, declination, error is null || !r.Flipped ? error : [-error[0], -error[1]]);
            })];

    // Where the included measurements lie: pier sides, and declinations on the sky (the mechanical declination is π less when flipped).
    private MeasurementCoverage Coverage() => Coverage([.. InFrame(Inclusion.Included)]);

    private static MeasurementCoverage Coverage(IReadOnlyList<MeasurementRecord> included)
    {
        if (included.Count == 0) return MeasurementCoverage.Empty;
        var dec = included.Select(r => (r.Flipped ? Math.PI - r.Declination : r.Declination) * 180 / Math.PI).ToList();
        return new MeasurementCoverage(
            included.Count(r => r.PierSide == (int)PierSide.East), included.Count(r => r.PierSide == (int)PierSide.West),
            dec.Min(), dec.Max(), dec.Min(Math.Abs));
    }

    // The prediction errors of the included measurements in the order taken, for Polar Trusted.
    private List<double[]> PredictionErrors() => PredictionErrors(InFrame(Inclusion.Included));

    private static List<double[]> PredictionErrors(IEnumerable<MeasurementRecord> included) =>
        [.. included.Where(r => r.PredictionArcsec is { Length: 2 }).OrderBy(r => r.Utc).Select(r => r.PredictionArcsec!)];

    // What the fit before each sync predicted, from the miss it stored: predicted = measured − miss.
    private List<PredictionCheck> PredictionChecks() =>
        [.. _records.Where(r => r.FrameId == _frame!.FrameId && r.Inclusion != Inclusion.Superseded && r.PredictionArcsec is { Length: 2 })
            .OrderBy(r => r.Utc)
            .Select(r =>
            {
                var miss = r.PredictionArcsec!;
                var (dh, dd) = Delta(r);
                var measured = new[] { dh * Math.Cos(r.Declination) * ArcsecPerRadian, dd * ArcsecPerRadian };
                return new PredictionCheck(r.Id, r.Inclusion, Math.Sqrt(Math.Pow(measured[0] - miss[0], 2) + Math.Pow(measured[1] - miss[1], 2)),
                    Math.Sqrt(measured[0] * measured[0] + measured[1] * measured[1]), Math.Sqrt(miss[0] * miss[0] + miss[1] * miss[1]));
            })];

    // Where one more sync would do the most for what Measurement Trusted asks of the coverage.
    private NextSync? NextSyncPlace() => NextMeasurement.Suggest(
        [.. InFrame(Inclusion.Included).Select(r =>
        {
            var (hourAngle, declination) = SkyPosition(r);
            return new SyncPlace(hourAngle * 12 / Math.PI, declination * 180 / Math.PI);
        })], _options.MeasurementTrust);

    private void Publish()
    {
        if (_frame is null) return;
        var valid = _frame.Integrity == FrameIntegrity.Valid;
        var errors = PredictionErrors();
        _suspect.Integrity(valid);
        // The wrong coordinates outrank whatever else they have set off.
        var suspect = _fit is not { Status: FitStatus.Fitted } ? SuspectReason.None
            : _otherCoordinates ? SuspectReason.Coordinates : _suspect.Reason;
        if (suspect != SuspectReason.None && !_suspectNoticed)
        {
            _suspectNoticed = true;
            Raise($"The pointing model is suspect ({suspect})");
        }

        var moveOn = _fit is { Status: FitStatus.Fitted } && valid;
        if (_moveDetectionOn != moveOn)
        {
            _moveDetectionOn = moveOn;
            Raise(moveOn ? "MoveDetection|On" : $"MoveDetection|Off ({(_fit is { Status: FitStatus.Fitted } ? "reference not confirmed" : "model not yet fitted")})");
        }

        var sky = SkyPoints();
        var pattern = _fit is { Status: FitStatus.Fitted }
            ? UnmodelledPattern.Find([.. sky.Where(s => s.Inclusion == Inclusion.Included && s.Residual is { Length: 2 })
                .Select(s => new PatternPoint(s.HourAngle * 12 / Math.PI, s.Declination * 180 / Math.PI, s.Residual![0], s.Residual[1]))], _options.Pattern)
            : null;
        if ((pattern is not null) != _patternOn)
        {
            _patternOn = pattern is not null;
            Raise(pattern is null ? "Pattern|Off" : $"Pattern|On ({pattern.Direction} leftover with {pattern.Against}, r {pattern.Correlation:+0.00;-0.00})");
        }

        var isSuspect = suspect != SuspectReason.None;
        var polar = PolarTrust.Evaluate(_fit, valid, errors, [.. _drift.Values], _options.PolarTrust, isSuspect);
        var measurement = MeasurementTrust.Evaluate(_fit, valid, Coverage(), errors, polar, PermanentPier, _options.MeasurementTrust, isSuspect, _sessionsAgree);
        var trust = $"trust|status={(measurement.Reached ? "MeasurementTrusted" : polar.Reached ? "PolarTrusted" : _fit?.Status.ToString() ?? "NoFit")}|polarNeeds={string.Join(",", polar.Missing)}|measurementNeeds={string.Join(",", measurement.Missing)}";
        if (trust != _trustLine)
        {
            _trustLine = trust;
            Detail?.Invoke(this, trust);
        }

        var result = new PointingModelResult(
            _frame.FrameId, _frame.Integrity, InFrame(Inclusion.Included).Count(), InFrame(Inclusion.Provisional).Count(), _fit, _time.GetUtcNow(),
            polar, measurement, suspect, Suspects(),
            new MoveDetectionState(moveOn, _movePrompt), sky, PredictionChecks(), _options.PolarTrust.MaxPredictionRmsArcsec, _preFitRms, _frames, _steps, NextSyncPlace(), pattern,
            _model!.Id, _models, _deleted, _records.Count, Carried, WithScoreInUse(suspect, valid))
        {
            MountDiffers = Differences(),
            RefractionMissing = _options.AddRefraction && _options.Celestial is not null && _options.Site?.Invoke() is not null
                ? InFrame(Inclusion.Included, Inclusion.Provisional).Count(r => r.Refraction is null) : 0,
            OfferSwitch = _offerSwitch,
            CanUndoSetup = _beforeAutomatic is not null,
            Copying = CopyWaiting()?.State,
            Unsaved = _library.Unsaved.Any(u => u.Id == _model.Id),
            Series = new(_frame.StartReason, _frame.StartedUtc),
            EarlierSyncs = _records.Count(r => r.FrameId != _frame.FrameId && r.Inclusion != Inclusion.Superseded),
            Asked = _frame.StartReason is "newSetup" or "poleAdjusted" or "reset" && !InFrame(Inclusion.Included, Inclusion.Provisional).Any()
                ? new(_frame.StartReason, _frame.StartedUtc)
                : null,
            NotUsed = new(InFrame(Inclusion.BelowAltitude).Count(), InFrame(Inclusion.NearPole).Count(), InFrame(Inclusion.AgedOut).Count()),
        };
        _result = result;
        if (_seen is { } before && before.Frame == _frame.FrameId && before.Integrity != _frame.Integrity)
            Line($"integrity|{before.Integrity}->{_frame.Integrity}|reason={_why}|frame={Short(_frame.FrameId)}");
        _seen = (_frame.FrameId, _frame.Integrity);
        ResultChanged?.Invoke(this, result);
    }

    /// <summary>
    /// Stops the worker after it has finished what is queued, saving the frame. A worker at a fit so long that the wait for it
    /// runs out is left to finish by itself: the queue is only closed, never taken from under it. It goes on saving until
    /// the mount's next connection takes the folder, and writes nothing after that.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Detach();
        _queue.CompleteAdding();
        // Called from one of the events, which are raised on the worker, there is no one to wait for.
        if (Thread.CurrentThread != _worker) _worker.Join(StopWait);
    }
}
