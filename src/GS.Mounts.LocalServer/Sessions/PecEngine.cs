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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pec;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Support;
using GS.Mounts.WebUI.ViewModels;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>Playback of a curve that is probably out of step with the worm was asked for without the owner agreeing.</summary>
public sealed class PecOutOfSyncException(string model, PecOutOfStep why) : InvalidOperationException(
    $"The PEC curve {model} is probably out of step with the worm: {PecEngine.Words(why)}. " +
    "Resync it, capture a new one, or confirm that it should be used anyway.")
{
    /// <summary>Why it is out of step, as far as is known.</summary>
    public PecOutOfStep Why { get; } = why;
}

/// <summary>
/// A slot's software periodic error correction: it captures the worm's error over 1 to 5 turns, fits and keeps
/// curves as model files, and plays the chosen one back through the pointing layer. Lives as long as the slot, so that
/// its models and choices outlast a connection; a capture or playback ends with the connection.
/// </summary>
public sealed class PecEngine : IDisposable
{
    /// <summary>Seconds in a sidereal day: the time one turn of the right ascension axis takes when tracking.</summary>
    public const double SiderealDaySeconds = 86164.0905;

    /// <summary>The live trace keeps this many points.</summary>
    public const int TraceKept = 1200;

    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { WriteIndented = true };
    private static readonly char[] Allowed = [' ', '-', '_', '.'];
    // Where a curve's file says its format: PecModel.FormatVersion as it is written.
    private const string FormatProperty = "formatVersion";

    private readonly int _slot;
    private readonly SessionServices _services;
    private readonly MountSession _session;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private readonly Random _seeing = new();
    private readonly Dictionary<string, PecModel> _models = new(StringComparer.OrdinalIgnoreCase);
    // The curve files left alone as the folder was read, by name: each file, and whether its format is newer. They are
    // not this build's to write over, for as long as they are there.
    private readonly Dictionary<string, (string File, bool Newer)> _left = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    private bool _disposed;

    // The mount last seen, and what was learned of it.
    private ActiveMount? _mount;
    private (double Period, double StepsPerCycle)? _worm;
    // What the mount said of its worm, and whether the worm period set for the slot took its place.
    private double? _wormReported;
    private PecWormSource _wormSource;
    private string? _unavailable;

    private Capture? _capture;
    private PecCaptureState _captureState = PecCaptureState.None;
    private PecPlaybackController? _playback;
    private ActiveMount? _playingOn;
    // The last auto home seen to succeed on the present connection, so that each is taken up once.
    private AutoHomeOutcome? _lastHome;
    private int _lastReSyncs;
    // The jumps of the step count that the session had counted when last looked at.
    private int _lastJumps;
    private bool _watching;
    // Curves captured during the present connection: their phase is the mount's whether or not it was parked.
    private readonly HashSet<string> _madeNow = new(StringComparer.OrdinalIgnoreCase);
    // 1 when tonight's curve is made and is to start playing.
    private int _playWhenFree;
    private long _looks;
    // The looks wholly finished, each with all before it, and those that finished ahead of one before them.
    private readonly Lock _finishing = new();
    private readonly HashSet<long> _finishedAhead = [];
    private long _looksFinished;
    // The error measured at the last capture, to hold the live figure against.
    private double? _beforeRms;
    // Writes of axis 1's step count heard from the mount being looked at, and when the last was: a sync is known of at
    // once, though the offset it changes is saved a moment later and the position read is as old as the last poll.
    private ActiveMount? _heard;
    private long _counterWrites;
    private long _counterWrittenTicks;

    // The live trace, for watching playback work.
    private readonly Queue<PecSample> _trace = new();
    private Baseline? _traceBase;
    // After a slew the line goes on from where it stopped: the new samples are moved to meet the last.
    private bool _traceJoin;
    private double _traceSeconds, _traceError;
    private long _lastPhdNumber;

    /// <summary>Starts looking after the slot's PEC.</summary>
    public PecEngine(int slot, SessionServices services, MountSession session)
    {
        (_slot, _services, _session) = (slot, services, session);
        _timer = new Timer(_ => Tick(), null, Every, Every);
    }

    /// <summary>The furthest from the celestial equator that PHD2 is used as a source: beyond it, it sees too little of the worm.</summary>
    public const double HighestPhdDeclination = 70;

    private string? Folder => _services.PecFolder is { } root
        ? Path.Combine(root, Infrastructure.Logging.LogFiles.FolderOf(_slot))
        : null;

    private PecSettings Settings => _services.Settings.GetSlot(_slot).Pec;

    // ---- What the tab reads ----------------------------------------------------------------------------------

    /// <summary>Everything the tab shows.</summary>
    public PecPanelState Read()
    {
        lock (_gate)
        {
            Load();
            var selected = _models.GetValueOrDefault(Settings.Model);
            var playback = _playback?.State ?? default;
            double? phase = null;
            if (_mount is { } mount && _worm is { } worm)
                phase = TryPhase(mount, worm.StepsPerCycle, Settings.StepOffset);
            var models = _models.Values.OrderByDescending(m => m.CreatedUtc)
                .Select(m => new PecModelSummary(m.Name, m.CreatedUtc, m.Source, m.Cycles, m.PeakToPeak(),
                    m.ResidualRmsArcseconds))
                .ToList();
            var why = selected is null ? PecOutOfStep.None : WhyOutOfSync(selected.Name);
            return new PecPanelState(_mount is not null && _unavailable is null, _unavailable, _worm?.Period,
                _worm?.StepsPerCycle, phase, _captureState, models, selected, playback)
            {
                Trace = [.. _trace],
                Watching = _watching,
                OutOfSync = why != PecOutOfStep.None,
                OutOfSyncWhy = why,
                SensorTied = selected?.Lineage.StartsWith(SensorLineage, StringComparison.Ordinal) == true,
                MountData = _mount is { } connected ? DataOf(connected) : null,
                BeforeRmsArcseconds = _beforeRms,
                HomeWouldSync = selected is not null && _playback is null && why != PecOutOfStep.None
                                && selected.Lineage.StartsWith(SensorLineage, StringComparison.Ordinal)
                                && _mount?.Driver is IHomeSensor { HasHomeSensor: true }
            };
        }
    }

    // The slot has set its own steps for a turn of axis 1.
    private bool CustomRevolution()
    {
        try
        {
            return _services.Settings.GetSlot(_slot).DriverSettings?["customStepsAxis1"] is { } node
                && double.TryParse(node.ToString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var steps) && steps > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // What PEC reads from the mount, as of now, for the back of the card.
    private PecMountData? DataOf(ActiveMount mount)
    {
        try
        {
            var snapshot = mount.State.Current;
            var revolution = ((IAxisActuator)mount.Driver).StepsPerRevolution(Axis.Axis1);
            return new PecMountData(revolution > 0 ? revolution : null, _worm?.StepsPerCycle, _wormSource,
                snapshot.Axis1.Steps, snapshot.Tracking, snapshot.TrackingRate, snapshot.Slew != SlewState.None,
                mount.Layer.AtPark, mount.Options.Geometry.Mode, mount.Options.Geometry.LatitudeDegrees,
                _session.ConnectedAtPark, mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded },
                mount.Layer.ReSyncCount,
                CustomRevolution());
        }
        catch (Exception)
        {
            // Not connected after all: the card shows dashes.
            return null;
        }
    }

    /// <summary>Whether playback can start, and whether it runs: for the Actions card's button.</summary>
    public PecStatus Status()
    {
        lock (_gate)
        {
            if (_playback is not null) return new PecStatus(true, true);
            Load();
            var chosen = _models.ContainsKey(Settings.Model);
            var own = _mount is { } connected ? PPecInTheWay(connected) : null;
            var ownOn = own is not null;
            var ready = _mount is not null && _worm is not null && _unavailable is null && _capture is null && chosen && !ownOn;
            var why = ready || _mount is null ? PecWhy.None
                : _unavailable is not null ? PecWhy.Unavailable
                : _capture is not null ? PecWhy.Busy
                : !chosen ? PecWhy.NoCurve
                : ownOn ? PecWhy.Unavailable
                : PecWhy.None;
            var outOfStep = ready ? WhyOutOfSync(Settings.Model) : PecOutOfStep.None;
            return new PecStatus(ready, false, outOfStep != PecOutOfStep.None, why, _unavailable ?? own)
            {
                OutOfSyncWhy = outOfStep
            };
        }
    }

    // ---- Capture --------------------------------------------------------------------------------------------

    /// <summary>Starts a capture of 1 to 5 worm turns.</summary>
    /// <param name="source">Where the errors come from.</param>
    /// <param name="cycles">Worm turns.</param>
    /// <param name="tonight">
    /// A curve for tonight only: named for it, and chosen and played as soon as it is made.
    /// </param>
    public void StartCapture(PecSource source, int cycles, bool tonight = false)
    {
        if (cycles is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(cycles), cycles, "1 to 5 worm turns");
        Begin(source, cycles, cycles, tonight, null);
    }

    /// <summary>
    /// Starts a resync of the chosen curve: errors are gathered for part of a worm turn, the curve is slid along the
    /// worm to where it fits them, saved there and played.
    /// </summary>
    /// <param name="source">Where the errors come from.</param>
    /// <param name="turns">Worm turns to gather: a half or one.</param>
    public void StartResync(PecSource source, double turns)
    {
        if (!(turns >= 0.5 && turns <= 1))
            throw new ArgumentOutOfRangeException(nameof(turns), turns, "A half or one worm turn");
        string name;
        lock (_gate)
        {
            Load();
            name = (_models.GetValueOrDefault(Settings.Model)
                    ?? throw new InvalidOperationException("Choose the curve to resync first")).Name;
        }
        Begin(source, 1, turns, false, name);
    }

    private void Begin(PecSource source, int cycles, double turns, bool tonight, string? resyncOf)
    {
        var mount = _session.Mount;
        _session.RequireNotHeld();
        // Looked at before anything is changed, so that a refused capture leaves a playing curve playing.
        lock (_gate) Check(mount, source, resyncOf);
        StopPlayback();
        string about;
        lock (_gate)
        {
            var worm = Check(mount, source, resyncOf);
            var snapshot = mount.State.Current;
            _capture = new Capture(source, cycles, worm.Period, worm.StepsPerCycle, Base(mount, snapshot),
                _services.Time.GetTimestamp(), LastPhd()) { Tonight = tonight, Turns = turns, ResyncOf = resyncOf };
            _captureState = new PecCaptureState(PecCaptureStage.Capturing, source, cycles, 0, 0, [],
                WormPhaseTracker.Cycles(snapshot.Axis1.Steps, Settings.StepOffset, worm.StepsPerCycle), null, null)
            {
                TargetTurns = turns, ResyncOf = resyncOf
            };
            if (!tonight && resyncOf is null) Settle(s => s with { CaptureCycles = cycles });
            about = string.Create(CultureInfo.InvariantCulture,
                $"worm {worm.StepsPerCycle:0} steps, {worm.Period:0.0} s (from the {(_wormSource == PecWormSource.Setting ? "worm period setting" : "mount")}); declination {snapshot.RaDec.DeclinationDegrees:0.0}°");
        }
        Log(resyncOf is not null
            ? $"PEC resync of {resyncOf} started: {turns:0.#} worm turn from {source}; {about}"
            : $"PEC capture started: {cycles} worm turns from {source}{(tonight ? ", to play tonight" : "")}; {about}");
    }

    // Whether a capture can begin now; the worm, if it can. Called with the lock held.
    private (double Period, double StepsPerCycle) Check(ActiveMount mount, PecSource source, string? resyncOf)
    {
        if (_capture is not null) throw new InvalidOperationException("A capture is already under way");
        var worm = Worm(mount) ?? throw new InvalidOperationException(_unavailable ?? "The worm is not known");
        RequireNoPPec(mount);
        RequireTracking(mount);
        switch (source)
        {
            case PecSource.Simulator when mount.Driver is not ISimulatedPeriodicError { HasPeriodicError: true }:
                throw new InvalidOperationException(
                    "Only the Simulator, with its periodic error above 0, can be its own source");
            case PecSource.PhdUnguided or PecSource.PhdGuided
                when _session.Phd.Read().Link != PhdLink.Connected:
                throw new InvalidOperationException("Connect to PHD2 first, on the Plots tab");
            case PecSource.PhdUnguided or PecSource.PhdGuided
                when Math.Abs(mount.State.Current.RaDec.DeclinationDegrees) > HighestPhdDeclination:
                throw new InvalidOperationException(
                    $"Track a star within {HighestPhdDeclination}° of the celestial equator: nearer the pole PHD2 sees too little of the worm");
        }
        if (resyncOf is not null && _models.GetValueOrDefault(resyncOf) is { StepsPerWormCycle: > 0 } curve
            && Math.Abs(curve.StepsPerWormCycle - worm.StepsPerCycle) > 1)
            throw new InvalidOperationException(
                $"{resyncOf} was made for a worm of {curve.StepsPerWormCycle:0} steps; this mount's has {worm.StepsPerCycle:0}");
        return worm;
    }

    /// <summary>A curve is being played.</summary>
    public bool IsPlaying
    {
        get { lock (_gate) return _playback is not null; }
    }

    /// <summary>A capture or resync is gathering now.</summary>
    public bool IsCapturing
    {
        get { lock (_gate) return _capture is not null; }
    }

    /// <summary>Ends a capture without a model.</summary>
    public void StopCapture()
    {
        lock (_gate)
        {
            if (_capture is null) return;
            End(PecCaptureStage.Failed, "Stopped", null);
        }
        Log("PEC capture stopped");
    }

    // ---- Models ---------------------------------------------------------------------------------------------

    /// <summary>Chooses the model played back; a playback under way takes it up at once.</summary>
    public void Select(string name)
    {
        string? why = null;
        lock (_gate)
        {
            Load();
            var model = _models.GetValueOrDefault(name) ?? throw new KeyNotFoundException($"No PEC model {name}");
            Settle(s => s with { Model = model.Name });
            if (_playback is { } playback)
            {
                // Checked as it would be before playing.
                if (OutOfSync(model.Name)) why = "is probably out of step with the worm";
                else if (model.StepsPerWormCycle > 0 && _worm is { } worm
                         && Math.Abs(model.StepsPerWormCycle - worm.StepsPerCycle) > 1) why = "was made for another worm";
                else playback.Model = ForPlayback(model);
            }
        }
        if (why is null) return;
        StopPlayback();
        Log(MonitorType.Warning, $"PEC playback stopped: {name} was chosen and {why}");
    }

    /// <summary>Renames a model.</summary>
    public void Rename(string name, string newName)
    {
        lock (_gate)
        {
            Load();
            var model = _models.GetValueOrDefault(name) ?? throw new KeyNotFoundException($"No PEC model {name}");
            var clean = Clean(newName);
            if (string.Equals(clean, model.Name, StringComparison.Ordinal)) return;
            var caseOnly = string.Equals(clean, model.Name, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && _models.ContainsKey(clean))
                throw new InvalidOperationException($"There is already a model called {clean}");
            var renamed = model with { Name = clean };
            // Refused before anything is changed if the old file cannot be judged, or the new name is a file's already.
            if (!caseOnly) RequireNotHeld(model.Name);
            Write(renamed);
            // File names ignore case: a name changed only in its case is the file just written, not one to erase.
            if (!caseOnly)
            {
                try
                {
                    Erase(model.Name);
                }
                catch
                {
                    // Left there, the file just written would stand in the way of the next try.
                    Attempt($"removing {clean}.json", () => Discard(clean));
                    throw;
                }
            }
            _models.Remove(model.Name);
            _models[clean] = renamed;
            if (_madeNow.Remove(model.Name)) _madeNow.Add(clean);
            if (string.Equals(Settings.Model, model.Name, StringComparison.OrdinalIgnoreCase))
            {
                Settle(s => s with { Model = clean });
                // The same curve under its new name: it goes on from the worm's phase as before.
                if (_playback is { } playback) playback.Model = ForPlayback(renamed);
            }
        }
    }

    /// <summary>Deletes a model, stopping playback first if it is the one playing.</summary>
    public void Delete(string name)
    {
        bool playing;
        lock (_gate)
        {
            Load();
            if (!_models.ContainsKey(name)) throw new KeyNotFoundException($"No PEC model {name}");
            // Before playback is stopped for nothing.
            RequireNotHeld(name);
            playing = _playback is not null
                      && string.Equals(_playback.Model.Name, name, StringComparison.OrdinalIgnoreCase);
        }
        if (playing) StopPlayback();
        lock (_gate)
        {
            Erase(name);
            _models.Remove(name);
            if (string.Equals(Settings.Model, name, StringComparison.OrdinalIgnoreCase)) Settle(s => s with { Model = "" });
        }
        Log($"PEC model {name} deleted");
    }

    /// <summary>A model as a file: this server's JSON, or EQMOD's PEC file that PEMPro reads.</summary>
    /// <returns>The file's name and its contents.</returns>
    public (string FileName, string Contents) Export(string name, bool pemPro)
    {
        lock (_gate)
        {
            Load();
            var model = _models.GetValueOrDefault(name) ?? throw new KeyNotFoundException($"No PEC model {name}");
            return pemPro
                ? (model.Name + EqmodPecFile.Extension, EqmodPecFile.Write(model))
                : (model.Name + ".json", Text(model));
        }
    }

    /// <summary>
    /// Takes a model file in, under a name of its own, and returns that name: this server's JSON, or an EQMOD PEC file
    /// from PEMPro or PECPrep.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is neither, or is in a newer format.</exception>
    public string Import(string contents, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var fallback = Path.GetFileNameWithoutExtension(fileName ?? "Imported");
        PecModel? model;
        if (EqmodPecFile.Looks(contents))
        {
            try
            {
                model = EqmodPecFile.Read(contents, fallback, _services.Time.GetUtcNow().UtcDateTime,
                    Settings.Harmonics);
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidOperationException($"That PEC file cannot be used: {e.Message}");
            }
        }
        else
        {
            try
            {
                model = JsonSerializer.Deserialize<PecModel>(UpToDate(contents), Json);
            }
            catch (JsonException e)
            {
                // The parser's own words (a literal, a line and byte) mean nothing to the person importing; they go to the log.
                Log(MonitorType.Warning, $"PEC import refused{(fileName is null ? "" : $" ({fileName})")}: {e.Message}");
                throw new InvalidOperationException(
                    "That is neither a PEC model saved by this server nor an EQMOD PEC file from PEMPro or PECPrep");
            }
        }
        // The number written in a way that the format was not told by.
        if (model?.FormatVersion > _services.PecFormat) throw new InvalidOperationException(NewerFile);
        if (model is null || model.A is null || model.B is null || !(model.WormPeriodSeconds > 0) || model.Harmonics == 0
            || !(model.StepsPerWormCycle >= 0) || model.A.Concat(model.B).Any(v => !double.IsFinite(v)))
            throw new InvalidOperationException("That is not a PEC model this server can play");
        lock (_gate)
        {
            Load();
            var name = Unique(Clean(string.IsNullOrWhiteSpace(model.Name) ? fallback : model.Name));
            // Made against some other step count: out of step until resynced here.
            model = model with { Name = name, Points = model.Points ?? [], Lineage = ImportedLineage };
            Write(model);
            _models[name] = model;
            Log($"PEC model {name} imported");
            return name;
        }
    }

    // ---- Playback -------------------------------------------------------------------------------------------

    /// <summary>Draws the mount's error as it is, with no curve playing; the chart is cleared when it stops.</summary>
    /// <param name="on">Start, or stop.</param>
    public void SetWatch(bool on)
    {
        lock (_gate)
        {
            if (on)
            {
                _ = _session.Mount;
                _watching = true;
            }
            else
            {
                _watching = false;
            }
        }
    }

    /// <summary>
    /// Ends the capture, playback and watching of a slot whose PEC tab is off, on a pool thread. Whoever saved the
    /// setting may hold this engine's lock or the mount's commands, and stopping a curve needs both: waited for in
    /// the save, two such threads could wait for each other for ever.
    /// </summary>
    public void TabSwitchedOff() =>
        ThreadPool.QueueUserWorkItem(_ => Attempt("ending PEC with its tab off", EndWithTabOff));

    // Looked at again under the lock that starting takes: what was started since the tab was switched on again goes on.
    internal void EndWithTabOff()
    {
        lock (_gate)
        {
            if (_disposed || TabOn) return;
            StopCapture();
            _watching = false;
        }
        StopPlayback(onlyWithTabOff: true);
    }

    private bool TabOn => _services.Settings.GetSlot(_slot).ShowPecTab;

    /// <summary>Starts or stops playback of the chosen model.</summary>
    /// <param name="on">Start, or stop.</param>
    /// <param name="evenIfOutOfSync">Start a curve that is probably out of step, as the owner agreed to.</param>
    /// <exception cref="PecOutOfSyncException">The curve is probably out of step and that was not agreed to.</exception>
    public void SetPlayback(bool on, bool evenIfOutOfSync = false)
    {
        if (!on)
        {
            StopPlayback();
            return;
        }
        var mount = _session.Mount;
        _session.RequireNotHeld();
        lock (_gate)
        {
            if (_capture is not null) throw new InvalidOperationException("A capture is under way");
            if (_playback is not null) return;
            RequireNoPPec(mount);
            Load();
            var model = _models.GetValueOrDefault(Settings.Model)
                        ?? throw new InvalidOperationException("Choose a PEC model first");
            if (!evenIfOutOfSync && WhyOutOfSync(model.Name) is var why and not PecOutOfStep.None)
                throw new PecOutOfSyncException(model.Name, why);
            var worm = Worm(mount) ?? throw new InvalidOperationException(_unavailable ?? "The worm is not known");
            if (model.StepsPerWormCycle > 0 && Math.Abs(model.StepsPerWormCycle - worm.StepsPerCycle) > 1)
                throw new InvalidOperationException(
                    $"The model was made for a worm of {model.StepsPerWormCycle:0} steps; this mount's has {worm.StepsPerCycle:0}");
            model = ForPlayback(model);
            var pec = Settings;
            _playback = new PecPlaybackController(
                new SessionMount(_session, mount, () => Settings.StepOffset, StepCountSettled, () => LongestCarried),
                model, _services.Time)
            {
                Gain = pec.Gain, PhaseShiftDegrees = pec.PhaseShiftDegrees,
                Report = (message, warning) => Log(warning ? MonitorType.Warning : MonitorType.Information, message)
            };
            // Said before it starts, so that nothing it reports comes first.
            Log(string.Create(CultureInfo.InvariantCulture,
                $"PEC playback started{(evenIfOutOfSync ? ", though the curve may be out of step: the owner chose to" : "")}: curve {model.Name}, gain {pec.Gain:0.00}, phase shift {pec.PhaseShiftDegrees:+0.0;-0.0;0.0}°, worm {model.StepsPerWormCycle:0} steps, step offset {pec.StepOffset}"));
            _playback.Start();
            _playingOn = mount;
            ResetTrace();
        }
        Reissue(mount);
    }

    /// <summary>How much of the curve playback corrects.</summary>
    public void SetGain(double gain)
    {
        if (!double.IsFinite(gain) || gain is < PecSettings.LeastGain or > PecSettings.MostGain)
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "Gain is from 0 to 1.2");
        lock (_gate)
        {
            Settle(s => s with { Gain = gain });
            if (_playback is { } playback) playback.Gain = gain;
        }
    }

    /// <summary>Moves the played curve along the worm.</summary>
    public void SetPhaseShift(double degrees)
    {
        if (!double.IsFinite(degrees) || degrees is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "-180 to 180 degrees");
        lock (_gate)
        {
            Settle(s => s with { PhaseShiftDegrees = degrees });
            if (_playback is { } playback) playback.PhaseShiftDegrees = degrees;
        }
    }

    /// <summary>Stops everything.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _timer.Dispose();
        lock (_gate) Hear(null);
        // The connection is going: nothing more is asked of its tracking.
        StopPlayback(reissue: false);
    }

    private void StopPlayback(bool reissue = true, bool onlyWithTabOff = false)
    {
        PecPlaybackController? playback;
        ActiveMount? mount;
        lock (_gate)
        {
            if (onlyWithTabOff && TabOn) return;
            (playback, _playback, mount, _playingOn) = (_playback, null, _playingOn, null);
        }
        if (playback is null) return;
        // Waits for the loop, which takes the correction away as it ends.
        playback.StopAsync().Wait(TimeSpan.FromSeconds(5));
        var did = playback.Summary;
        Log(string.Create(CultureInfo.InvariantCulture,
            $"PEC playback stopped after {did.Ran.TotalMinutes:0.0} min: {did.Turns} worm turns, largest correction {did.LargestCorrection:0.000}″/s, paused {did.Pauses} times, {did.FailedLooks} failed looks"));
        // A playback stopped because its mount has gone leaves nothing to send to.
        if (reissue && mount is not null && ReferenceEquals(mount, _session.ActiveOrNull)) Reissue(mount);
    }

    // A curve as playback is given it, whenever it is given one: a curve with no steps of its own (one made from time
    // alone; an EQMOD or PEMPro file always says its worm's steps) is played from this mount's worm, never from a
    // clock, which would start its phase again at nothing. Called with the lock held, the worm known.
    private PecModel ForPlayback(PecModel model) => model.StepsPerWormCycle > 0
        ? model
        : model with
        {
            StepsPerWormCycle = (_worm ?? throw new InvalidOperationException(_unavailable ?? "The worm is not known"))
                .StepsPerCycle
        };

    // The tracking the mount should have, sent again after the correction was switched.
    private void Reissue(ActiveMount mount) => Attempt("sending the tracking again", mount.Layer.ReissueRates);

    // ---- The look every half second -------------------------------------------------------------------------

    private void Tick()
    {
        if (!_gate.TryEnter()) return;
        (bool Stop, bool Start) wanted = default;
        var disposed = false;
        // Which look this is, counted as it ends and so in the order the looks came.
        long look;
        try
        {
            disposed = _disposed;
            if (!disposed) wanted = Look();
        }
        catch (Exception e)
        {
            Log(MonitorType.Warning, $"PEC: {e.Message}");
        }
        finally
        {
            look = Interlocked.Increment(ref _looks);
            _gate.Exit();
        }
        try
        {
            if (disposed) return;
            // Outside the lock: stopping waits for playback's loop, and starting takes the lock itself.
            if (wanted.Stop) StopPlayback();
            if (wanted.Start) Attempt("starting PEC playback on connecting", () => SetPlayback(true));
            if (Interlocked.Exchange(ref _playWhenFree, 0) == 1)
                Attempt("starting tonight's PEC", () => SetPlayback(true));
        }
        finally
        {
            Finished(look);
        }
    }

    // A look has done all it set going. What it does outside the lock can outlast the looks that come after it, so
    // one that finishes ahead of an earlier look waits here to be counted until that one has finished too.
    private void Finished(long look)
    {
        lock (_finishing)
        {
            _finishedAhead.Add(look);
            while (_finishedAhead.Remove(_looksFinished + 1)) _looksFinished++;
        }
    }

    /// <summary>
    /// The looks ended so far. They come one at a time, so the second to end after a moment began after it, and has
    /// seen all that was so at that moment: the tests wait for that, where there is nothing else to wait for.
    /// </summary>
    internal long Looks => Interlocked.Read(ref _looks);

    /// <summary>
    /// How many of the looks, in the order they came, have wholly finished: each has ended, and whatever it set going
    /// outside the lock, a stop of playback or a start of it, has been made or refused as well. It never passes a
    /// look still at that, however many later ones have finished. So once it reaches <see cref="Looks"/> as that was
    /// at some moment, and two more, nothing a look decided before that moment is still on its way: the tests wait
    /// for that where they show that playback was not started unasked.
    /// </summary>
    internal long LooksFinished
    {
        get { lock (_finishing) return _looksFinished; }
    }

    /// <summary>
    /// The longest playback carries the worm on from where it last knew it to be, while a sync's offset is not yet
    /// saved. A test makes it longer than any wait of its own, so that how fast the computer is decides nothing.
    /// </summary>
    internal TimeSpan LongestCarried { get; set; } = TimeSpan.FromSeconds(5);

    // Called with the lock held: follows the connection, gathers a capture and keeps the trace.
    private (bool Stop, bool Start) Look()
    {
        var (stop, start) = (false, false);
        var mount = _session.ActiveOrNull;
        if (!ReferenceEquals(mount, _mount))
        {
            // A new connection: its worm is learned afresh, and what belonged to the last one ends.
            _mount = mount;
            Hear(mount);
            _worm = null;
            (_wormReported, _wormSource) = (null, PecWormSource.Unknown);
            _unavailable = null;
            _madeNow.Clear();
            _beforeRms = null;
            _watching = false;
            _lastHome = mount?.Layer.AutoHomeOutcome;
            _lastReSyncs = mount?.Layer.ReSyncCount ?? 0;
            _lastJumps = _session.StepCountJumps;
            ResetTrace();
            if (_capture is not null) End(PecCaptureStage.Failed, "The mount disconnected", null);
            stop = _playback is not null;
            if (mount is not null)
            {
                Worm(mount);
                // With its tab off nothing is played unasked, though the engine lives on from when the tab was on.
                start = _worm is not null && Settings is { PlayOnConnect: true, Model.Length: > 0 };
                if (start && !TabOn)
                {
                    start = false;
                    Log("PEC playback not started on connecting: the PEC tab is off");
                }
                // Read in before the curve is judged: one not yet read has no lineage to hold against the slot's, and
                // would pass for in step at the first connection after the server starts.
                if (start) Load();
                var why = start ? WhyOutOfSync(Settings.Model) : PecOutOfStep.None;
                if (why != PecOutOfStep.None)
                {
                    // Not played by itself: the owner is asked on the PEC tab or the Actions card.
                    start = false;
                    Log(MonitorType.Warning,
                        $"PEC playback not started on connecting: {Words(why)}, so the curve is probably out of step");
                }
                else if (start)
                {
                    // A curve judged poor when it was made is as poor at every connection after: the owner may still play it.
                    if (_models.GetValueOrDefault(Settings.Model) is { } chosen && Poor(chosen))
                    {
                        start = false;
                        Log(MonitorType.Warning, string.Create(CultureInfo.InvariantCulture,
                            $"PEC playback not started on connecting: {chosen.Name} explains only {chosen.Explained * 100:0}% of the errors it was made from. Capture again, or start playback if it looks right."));
                    }
                }
            }
        }
        // However they were saved, by the slider or by Reset to defaults, the curve playing takes them.
        if (_playback is { } running)
        {
            var saved = Settings;
            (running.Gain, running.PhaseShiftDegrees) = (saved.Gain, saved.PhaseShiftDegrees);
        }
        if (mount is null) return (stop, start);
        MountSnapshot snapshot;
        try
        {
            snapshot = mount.State.Current;
        }
        catch (PositionStaleException)
        {
            return (stop, start);
        }
        // What the step count counts from is kept by the session, which hears of each of these as it happens, with or
        // without this engine: here is only what they mean for what is being made or played.
        // An auto home sets the step count from the home sensor: it now counts from the sensor's place.
        if (mount.Layer.AutoHomeOutcome is { End: AutoHomeEnd.Succeeded } home && !ReferenceEquals(home, _lastHome))
        {
            _lastHome = home;
            var lineage = SensorPlace(_services.Settings.GetSlot(_slot));
            // The counters were set afresh: what was made or resynced this connection counted from before.
            _madeNow.Clear();
            // A curve playing that does not count from the sensor is now out of step with the worm.
            if (_playback is { } playing && playing.Model.Lineage != lineage)
            {
                stop = true;
                Log(MonitorType.Warning, "PEC playback stopped: auto home moved the step count from under the curve playing");
            }
        }
        // A ReSync sets the step count to Home's or a park position's, as if the mount had started there.
        var reSyncs = mount.Layer.ReSyncCount;
        if (reSyncs != _lastReSyncs)
        {
            _lastReSyncs = reSyncs;
            _madeNow.Clear();
            if (_capture is not null) End(PecCaptureStage.Failed, "ReSync moved the step count during the capture", null);
            if (_playback is not null)
            {
                stop = true;
                Log(MonitorType.Warning, "PEC playback stopped: ReSync moved the step count from under the curve playing");
            }
        }
        // The count changed with no write of it through the server, as when the controller lost its power and the link
        // got over it by itself: it no longer runs on from what it was. The session counts each such jump before the
        // position that shows it is given out, so none is gathered or drawn across one. Asked after the position was
        // taken, for that reason.
        var jumps = _session.StepCountJumps;
        if (jumps != _lastJumps)
        {
            _lastJumps = jumps;
            _madeNow.Clear();
            _traceBase = null;
            if (_capture is not null) End(PecCaptureStage.Failed, "The step count jumped during the capture", null);
            if (_playback is not null)
            {
                stop = true;
                Log(MonitorType.Warning, "PEC playback stopped: the step count jumped from under the curve playing");
            }
        }
        // A sync rewrote the step count: what is being gathered, or drawn, no longer runs on from where it started. The
        // write is heard of as it is made, and the offset is saved a moment after: whichever is seen first ends it, or
        // the sync's size would be taken for worm turns made.
        var offset = Settings.StepOffset;
        var writes = Interlocked.Read(ref _counterWrites);
        if (_capture is { } broken && (broken.Base.Offset != offset || broken.Base.Writes != writes))
        {
            End(PecCaptureStage.Failed, "A sync moved the step count during the capture", null);
            Log(MonitorType.Warning, "PEC capture ended: a sync moved the step count during it");
        }
        if (_traceBase is { } drawn && (drawn.Offset != offset || drawn.Writes != writes)) _traceBase = null;
        if (_capture is { } capture) Gather(mount, snapshot, capture);
        Trace(mount, snapshot);
        return (stop, start);
    }

    private void Gather(ActiveMount mount, MountSnapshot snapshot, Capture capture)
    {
        var interrupted = snapshot.Slew != SlewState.None ? "A slew interrupted the capture"
            : !snapshot.Tracking ? "Tracking stopped during the capture"
            : snapshot.TrackingRate != TrackingRate.Sidereal ? "The capture needs the sidereal rate"
            : null;
        if (interrupted is not null)
        {
            End(PecCaptureStage.Failed, interrupted, null);
            Log(MonitorType.Warning, $"PEC capture ended: {interrupted}");
            return;
        }
        capture.Positions.Add(Where(snapshot, capture.Base));
        if (capture.Positions.Count > 40) capture.Positions.RemoveAt(0);
        var seconds = Seconds(snapshot.SampleUtc, capture.Base);
        switch (capture.Source)
        {
            case PecSource.Simulator:
            {
                var simulated = (ISimulatedPeriodicError)mount.Driver;
                var at = capture.Positions[^1];
                // What a guide camera would see: the worm's error, where the motor has taken the axis, some
                // seeing, and a slow drift as from polar misalignment.
                var error = simulated.PeriodicErrorArcseconds(WormPhaseTracker.Wrap(at.Cycles)) + at.Ahead
                            + Gaussian(0.4) + 0.02 * seconds;
                capture.Samples.Add(new PecSample(seconds, at.Cycles, error));
                break;
            }
            default:
            {
                var declination = snapshot.RaDec.DeclinationDegrees;
                foreach (var step in _session.Phd.Read().Steps.Where(s => s.Number > capture.LastPhd))
                {
                    capture.LastPhd = step.Number;
                    if (step.Utc < capture.Base.Utc) continue;
                    var at = Interpolate(capture.Positions, step.Utc, capture.Base);
                    if (at is null) continue;
                    var seen = PhdError(step.RaArcseconds, declination);
                    // Guiding, the star stays put while the mount's own movement takes the error out: the error is
                    // what is left less what the mount was moved.
                    var error = capture.Source == PecSource.PhdGuided ? seen - at.Value.Ahead : seen;
                    capture.Samples.Add(new PecSample(Seconds(step.Utc, capture.Base), at.Value.Cycles, error));
                }
                break;
            }
        }
        var startCycles = capture.Base.Cycles;
        var done = Math.Abs(capture.Positions[^1].Cycles - startCycles);
        _captureState = _captureState with
        {
            CyclesDone = done, ElapsedSeconds = _services.Time.GetElapsedTime(capture.Started).TotalSeconds,
            Samples = [.. capture.Samples]
        };
        if (done >= capture.Turns) Finish(capture);
    }

    private void Finish(Capture capture)
    {
        if (capture.ResyncOf is { } curve)
        {
            Resync(capture, curve);
            return;
        }
        try
        {
            var fit = PecCurveFitter.Fit(capture.Samples, Settings.Harmonics);
            var direction = Math.Sign(capture.Positions[^1].Cycles - capture.Base.Cycles);
            var name = Unique(capture.Tonight
                ? $"Tonight {DateTime.Now:yyyy-MM-dd HH.mm}"
                : $"{DateTime.Now:yyyy-MM-dd HH.mm} {capture.Source} {capture.Cycles}x");
            var model = PecCurveFitter.ToModel(fit, name, _services.Time.GetUtcNow().UtcDateTime,
                capture.Source.ToString(), capture.Period, capture.StepsPerCycle, 0, direction, capture.Cycles)
                with { Lineage = Settings.Lineage };
            Write(model);
            _models[name] = model;
            _madeNow.Add(name);
            _beforeRms = PecDrawing.Rms(capture.Samples);
            // A shift chosen for another curve has nothing to do with this one, which was made where the worm is.
            Settle(s => s with { Model = name, PhaseShiftDegrees = 0 });
            var poor = capture.Tonight && Poor(model);
            End(PecCaptureStage.Done, poor
                ? string.Create(CultureInfo.InvariantCulture,
                    $"Kept, but not played: the curve explains only {model.Explained * 100:0}% of the errors. Capture again, or start playback if it looks right.")
                : null, name);
            // Started once the look that finished the capture has let go of the engine.
            if (capture.Tonight && !poor) _playWhenFree = 1;
            Log($"PEC model {name}: {model.PeakToPeak():0.0}\" peak to peak, {model.ResidualRmsArcseconds:0.00}\" RMS left, drift {model.DriftArcsecondsPerSecond:0.000}\"/s");
        }
        catch (Exception e) when (EndsCapture(e))
        {
            End(PecCaptureStage.Failed, e.Message, null);
            Log(MonitorType.Warning, $"PEC capture could not be fitted: {e.Message}");
        }
    }

    // What can stop a curve being made or saved. One not taken here would leave the capture to be finished again at
    // every look, and each would write one more file.
    private static bool EndsCapture(Exception e) => e is ArgumentException or InvalidOperationException or IOException
        or UnauthorizedAccessException or SettingsException;

    // Slides the curve along the worm to where the errors just gathered say it now is.
    private void Resync(Capture capture, string name)
    {
        try
        {
            var model = _models.GetValueOrDefault(name)
                        ?? throw new InvalidOperationException($"{name} was deleted during the resync");
            var steps = model.StepsPerWormCycle > 0 ? model.StepsPerWormCycle : capture.StepsPerCycle;
            // The samples count turns from step zero; the curve counts them from its own phase zero.
            var zero = model.ZeroPhaseSteps / steps;
            var found = PecResync.Find(model, [.. capture.Samples.Select(s => s with { Cycles = s.Cycles - zero })]);
            _captureState = _captureState with { Resync = found };
            if (!found.Good)
            {
                var why = found.Inverted ? "The errors fit the curve only upside down: the source's sign is the other way"
                    : found.Ambiguous ? "The curve fits in more than one place: resync over a whole worm turn"
                    : found.Explained < PecResyncResult.LeastExplained
                        ? $"The curve explains only {found.Explained:P0} of the errors: capture a new one"
                        : $"The errors are {found.Gain:0.00} times the curve's size: capture a new one";
                End(PecCaptureStage.Failed, why, null);
                Log(MonitorType.Warning, $"PEC resync of {name} not used: {why}");
                return;
            }
            var moved = PecResync.Apply(model, found.ShiftDegrees, steps) with { Lineage = Settings.Lineage };
            // Before the first of the two files is written, or a refusal of the second would leave the first behind.
            RequireOwn(name);
            // The curve as it was is kept beside it, with what it counted from, so that a resync can be gone back on.
            var before = model with { Name = Unique(Clean(name + " before resync")) };
            Write(before);
            _models[before.Name] = before;
            // Part of a turn measured by itself reads low: the figure to hold the live one against is a whole turn's.
            _beforeRms = capture.Turns < 1 ? PecResync.WholeTurnRms(model, found) : PecDrawing.Rms(capture.Samples);
            try
            {
                Write(moved);
            }
            catch
            {
                // The curve is as it was, and a copy of it would be one more at every resync tried.
                Attempt($"removing {before.Name}", () =>
                {
                    Erase(before.Name);
                    _models.Remove(before.Name);
                });
                throw;
            }
            _models[name] = moved;
            // In step with the worm again, for this connection and, the mount parked, the next.
            _madeNow.Add(name);
            // The resync has found where the curve goes: a shift made to get by until now would move it off again.
            Settle(s => s with { Model = name, PhaseShiftDegrees = 0 });
            End(PecCaptureStage.Done, null, name);
            _playWhenFree = 1;
            Log($"PEC curve {name} resynced: moved {(found.ShiftDegrees > 180 ? found.ShiftDegrees - 360 : found.ShiftDegrees):+0.0;-0.0;0.0} degrees along the worm, explaining {found.Explained:P0} of the errors at {found.Gain:0.00} times its size");
        }
        catch (Exception e) when (EndsCapture(e))
        {
            End(PecCaptureStage.Failed, e.Message, null);
            Log(MonitorType.Warning, $"PEC resync of {name} could not be made: {e.Message}");
        }
    }

    private void End(PecCaptureStage stage, string? message, string? model)
    {
        // However it ended, how far it got.
        if (_capture is { } ended)
        {
            var turned = ended.Positions.Count > 0 ? Math.Abs(ended.Positions[^1].Cycles - ended.Base.Cycles) : 0;
            Log(string.Create(CultureInfo.InvariantCulture,
                $"PEC {(ended.ResyncOf is null ? "capture" : "resync")} summary: {message ?? "curve made"}; {ended.Samples.Count} samples, {turned:0.00} of {ended.Turns:0.#} turns, {_services.Time.GetElapsedTime(ended.Started).TotalSeconds:0} s"));
        }
        _captureState = _captureState with { Stage = stage, Message = message, ModelName = model };
        _capture = null;
    }

    // The error now, west positive, for watching the correction at work.
    private void Trace(ActiveMount mount, MountSnapshot snapshot)
    {
        // Watched only while a capture, a resync or playback is under way: otherwise there is nothing to watch, and the
        // chart is left empty until there is.
        if (_capture is null && _playback is null && !_watching)
        {
            if (_trace.Count > 0 || _traceBase is not null) ResetTrace();
            return;
        }
        if (_worm is not { } worm || snapshot.Slew != SlewState.None || !snapshot.Tracking)
        {
            // A slew moves the axis: what it is ahead by starts again afterwards. What is drawn stays, as it was, until
            // then.
            _traceBase = null;
            return;
        }
        if (_traceBase is null)
        {
            // Started again: the times and what it is ahead by count from a new start, so the line goes on from the last
            // sample drawn rather than back to the left over it.
            _traceBase = Base(mount, snapshot, worm.StepsPerCycle);
            (_traceSeconds, _traceError) = (0, 0);
            _traceJoin = _trace.Count > 0;
        }
        var at = Where(snapshot, _traceBase);
        if (mount.Driver is ISimulatedPeriodicError { HasPeriodicError: true } simulated)
        {
            Add(Seconds(snapshot.SampleUtc, _traceBase), at.Cycles,
                simulated.PeriodicErrorArcseconds(WormPhaseTracker.Wrap(at.Cycles)) + at.Ahead + Gaussian(0.4), true);
            return;
        }
        foreach (var step in _session.Phd.Read().Steps.Where(s => s.Number > _lastPhdNumber))
        {
            _lastPhdNumber = step.Number;
            if (step.Utc >= _traceBase.Utc)
                Add(Seconds(step.Utc, _traceBase), at.Cycles,
                    PhdError(step.RaArcseconds, snapshot.RaDec.DeclinationDegrees), false);
        }

        // The error of the Simulator is measured from the start, so it is moved to meet the last; PHD2's is its own.
        void Add(double seconds, double cycles, double error, bool fromStart)
        {
            if (_traceJoin)
            {
                var last = _trace.Last();
                _traceSeconds = last.Seconds + 0.5 - seconds;
                _traceError = fromStart ? last.ErrorArcseconds - error : 0;
                _traceJoin = false;
            }
            _trace.Enqueue(new PecSample(seconds + _traceSeconds, cycles, error + _traceError));
            if (_trace.Count > TraceKept) _trace.Dequeue();
        }
    }

    // A curve that accounts for less than half of what it was made from: kept and chosen, never started unasked. The
    // share is the curve's own, so it is known at every later connection. A curve brought in from a file has one too,
    // from the fit made as it was read or as it was saved, and is judged by it as any other.
    private static bool Poor(PecModel model) => model.Explained < PecResyncResult.LeastExplained;

    // The step count's writes are listened for on the mount looked at, and on no other. Called with the lock held.
    private void Hear(ActiveMount? mount)
    {
        if (_heard is { } old) old.Layer.CounterWritten -= OnCounterWritten;
        _heard = mount;
        if (mount is not null) mount.Layer.CounterWritten += OnCounterWritten;
    }

    // Raised on the writing thread, which may hold the layer's locks: nothing is waited for here.
    private void OnCounterWritten(object? sender, CounterWrite write)
    {
        if (write.Axis != Axis.Axis1) return;
        Interlocked.Exchange(ref _counterWrittenTicks, DateTime.UtcNow.Ticks);
        Interlocked.Increment(ref _counterWrites);
    }

    // Whether a position read at a moment and the offset saved now belong together: every write of the step count has
    // had its offset saved, and the position was read after the last of them.
    private bool StepCountSettled(DateTime sampleUtc) =>
        sampleUtc.Ticks > Interlocked.Read(ref _counterWrittenTicks) && _session.StepCountSaved;

    private void ResetTrace()
    {
        _trace.Clear();
        _traceBase = null;
        _traceJoin = false;
        (_traceSeconds, _traceError) = (0, 0);
        _lastPhdNumber = LastPhd();
    }

    // A curve not made during this connection, with a mount that was not parked when it connected: the step count
    // started afresh, or the axis may have been moved, so the worm's phase is probably not the curve's.
    // A curve knows what its step count counted from; one made before that was kept falls back to whether the mount
    // was parked when it connected.
    private bool OutOfSync(string name) => WhyOutOfSync(name) != PecOutOfStep.None;

    // Why a curve is out of step, as far as is known; None when it is in step. A curve's step count stopped counting
    // from what the mount's does at some one moment, and what happened then is the reason given: the session saves it
    // with the slot's settings as it saves the new lineage, so it is known at every later connection, and the session
    // says whether it was during this one. With nothing saved, the count ended before such things were kept, or so
    // many have ended since that it is forgotten: not parked, this connection would have started it afresh anyway;
    // parked, no reason is claimed.
    private PecOutOfStep WhyOutOfSync(string name)
    {
        if (_mount is null || _madeNow.Contains(name)) return PecOutOfStep.None;
        var lineage = _models.GetValueOrDefault(name)?.Lineage ?? "";
        if (lineage.Length == 0) return _session.ConnectedAtPark ? PecOutOfStep.None : PecOutOfStep.NotParked;
        // The settings first: what they say ended now was noted by the session before it was saved.
        var saved = Settings;
        if (lineage == saved.Lineage) return PecOutOfStep.None;
        if (lineage == ImportedLineage) return PecOutOfStep.Imported;
        var now = _session.LineageEndedNow(lineage);
        return saved.EndedBy(lineage) switch
        {
            PecLineageEnding.NotParked => now ? PecOutOfStep.NotParked : PecOutOfStep.NotParkedEarlier,
            PecLineageEnding.Jumped => now ? PecOutOfStep.Jumped : PecOutOfStep.JumpedEarlier,
            PecLineageEnding.ReSync => now ? PecOutOfStep.ReSync : PecOutOfStep.ReSyncEarlier,
            PecLineageEnding.AutoHome => now ? PecOutOfStep.AutoHome : PecOutOfStep.AutoHomeEarlier,
            _ => _session.ConnectedAtPark ? PecOutOfStep.NotKnown : PecOutOfStep.NotParked
        };
    }

    /// <summary>Why a curve is out of step, for the session log and for a refusal, which are not translated.</summary>
    internal static string Words(PecOutOfStep why) => why switch
    {
        PecOutOfStep.NotParked => "the mount was not parked when it connected",
        PecOutOfStep.Jumped => "the mount's step count jumped during this connection",
        PecOutOfStep.ReSync => "a ReSync has set the step count afresh during this connection",
        PecOutOfStep.AutoHome => "an auto home has set the step count from the home sensor during this connection",
        PecOutOfStep.Imported => "the curve was imported",
        PecOutOfStep.NotParkedEarlier => "the mount was not parked when an earlier connection was made",
        PecOutOfStep.JumpedEarlier => "the mount's step count jumped during an earlier connection",
        PecOutOfStep.ReSyncEarlier => "a ReSync set the step count afresh during an earlier connection",
        PecOutOfStep.AutoHomeEarlier =>
            "an auto home set the step count from the home sensor during an earlier connection",
        _ => "the step count has started afresh since the curve was made"
    };

    /// <summary>What a step count that started afresh counts from: something new each time.</summary>
    internal static string NewRun() => "run:" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>What a step count set by an auto home counts from: the home sensor, at the place saved for it.</summary>
    public const string SensorLineage = "sensor:";

    /// <summary>What an imported curve's step count counted from: unknown here.</summary>
    public const string ImportedLineage = "imported";

    // The sensor's saved place is part of it: moved, the counters it sets mean something else.
    internal static string SensorPlace(SlotSettings slot) => slot.AutoHomeSensor is { } at
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{SensorLineage}{at.Axis1Degrees:0.####},{at.Axis2Degrees:0.####}")
        : SensorLineage + "90,90";

    // ---- The worm -------------------------------------------------------------------------------------------

    // The worm's period and steps, asked of the mount once a connection, or worked out from the period set.
    private (double Period, double StepsPerCycle)? Worm(ActiveMount mount)
    {
        if (_worm is not null || _unavailable is not null) return _worm;
        if (mount.Options.Geometry.Mode == AlignmentMode.AltAz)
        {
            _unavailable = "PEC needs an equatorial mount";
            return null;
        }
        var revolution = ((IAxisActuator)mount.Driver).StepsPerRevolution(Axis.Axis1);
        double? steps = null;
        try
        {
            steps = (mount.Driver as IMountInformation)?.ReadMountInformation().WormStepsAxis1;
        }
        catch (Exception e)
        {
            // Disconnected while it was being asked: there is nothing to report, and the next look sees it has gone.
            if (!ReferenceEquals(_session.ActiveOrNull, mount)) return null;
            Log(MonitorType.Warning, $"PEC: the mount did not say how many steps its worm has: {e.Message}");
        }
        _wormReported = steps;
        var period = Settings.WormPeriodSeconds;
        if (period > 0) steps = revolution * period / SiderealDaySeconds;
        _wormSource = period > 0 ? PecWormSource.Setting : steps is > 0 ? PecWormSource.Mount : PecWormSource.Unknown;
        if (steps is not > 0)
        {
            _unavailable = "The mount does not say how many steps its worm has: set its worm period on the back of the PEC card";
            return null;
        }
        _worm = (steps.Value / revolution * SiderealDaySeconds, steps.Value);
        return _worm;
    }

    private static double? TryPhase(ActiveMount mount, double stepsPerCycle, long offset)
    {
        try
        {
            return WormPhaseTracker.Phase(mount.State.Current.Axis1.Steps, offset, stepsPerCycle);
        }
        catch (PositionStaleException)
        {
            return null;
        }
    }

    private const string PPecFirst = "Turn the mount's PPEC off first: with both on, the same error is corrected twice";

    private const string PPecTrainingFirst =
        "Stop the mount's PPEC training first, or wait for it to finish: the mount is learning the same error";

    // Why the mount's own PPEC keeps the server's playback or capture from starting, or null: it is on, or the mount is
    // training it, which the controller goes on doing from one connection to the next.
    private static string? PPecInTheWay(ActiveMount mount) => mount.Driver switch
    {
        IPPec { CanPPec: true, PPecOn: true } => PPecFirst,
        IPPec { CanPPec: true, PPecTraining: true } => PPecTrainingFirst,
        _ => null
    };

    private static void RequireNoPPec(ActiveMount mount)
    {
        if (PPecInTheWay(mount) is { } why) throw new InvalidOperationException(why);
    }

    private static void RequireTracking(ActiveMount mount)
    {
        var snapshot = mount.State.Current;
        if (!snapshot.Tracking || snapshot.Slew != SlewState.None)
            throw new InvalidOperationException("Track a star first: the mount must be tracking and not slewing");
        if (snapshot.TrackingRate != TrackingRate.Sidereal)
            throw new InvalidOperationException("A capture needs the sidereal tracking rate");
    }

    // PHD2's right ascension distance is positive where it would pulse west: the mount is behind, which is east. It is an
    // angle on the sky, and the axis turns through more to move a star that far the nearer the pole.
    private double PhdError(double arcseconds, double declination) => (Settings.ReversePhd ? 1 : -1) * arcseconds
        / Math.Cos(Math.Min(Math.Abs(declination), HighestPhdDeclination) * Math.PI / 180);

    // ---- Where the axis is ----------------------------------------------------------------------------------

    /// <summary>Where a capture or trace started.</summary>
    private sealed record Baseline(
        DateTime Utc, double Degrees, double Cycles, double StepsPerCycle, int West, long Offset, long Writes);

    /// <summary>The axis at a moment: its worm turns and how far the motor has it ahead of pure sidereal tracking.</summary>
    private readonly record struct Position(DateTime Utc, double Cycles, double Ahead);

    private Baseline Base(ActiveMount mount, MountSnapshot snapshot, double? stepsPerCycle = null)
    {
        var offset = Settings.StepOffset;
        var worm = stepsPerCycle ?? _worm!.Value.StepsPerCycle;
        return new(snapshot.SampleUtc, snapshot.Axis1.Degrees,
            WormPhaseTracker.Cycles(snapshot.Axis1.Steps, offset, worm), worm,
            // Axis 1 turns the other way in the south.
            mount.Options.Geometry.LatitudeDegrees < 0 ? -1 : 1, offset, Interlocked.Read(ref _counterWrites));
    }

    private static Position Where(MountSnapshot snapshot, Baseline base_)
    {
        var seconds = Seconds(snapshot.SampleUtc, base_);
        var ahead = base_.West * (snapshot.Axis1.Degrees - base_.Degrees) * 3600
                    - TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) * seconds;
        return new Position(snapshot.SampleUtc,
            WormPhaseTracker.Cycles(snapshot.Axis1.Steps, base_.Offset, base_.StepsPerCycle), ahead);
    }

    // Where the axis was at a moment between two polls.
    private static Position? Interpolate(List<Position> positions, DateTime utc, Baseline base_)
    {
        if (positions.Count == 0) return null;
        if (utc <= positions[0].Utc) return positions[0];
        for (var i = 1; i < positions.Count; i++)
        {
            if (utc > positions[i].Utc) continue;
            var (a, b) = (positions[i - 1], positions[i]);
            var f = (utc - a.Utc).TotalSeconds / Math.Max(1e-6, (b.Utc - a.Utc).TotalSeconds);
            return new Position(utc, a.Cycles + f * (b.Cycles - a.Cycles), a.Ahead + f * (b.Ahead - a.Ahead));
        }
        // A frame newer than the latest poll: carried on at the worm's rate.
        var last = positions[^1];
        var on = (utc - last.Utc).TotalSeconds;
        var rate = positions.Count > 1
            ? (last.Cycles - positions[0].Cycles) / Math.Max(1e-6, (last.Utc - positions[0].Utc).TotalSeconds)
            : 0;
        _ = base_;
        return last with { Utc = utc, Cycles = last.Cycles + rate * on };
    }

    private static double Seconds(DateTime utc, Baseline base_) => (utc - base_.Utc).TotalSeconds;

    private long LastPhd() => _session.Phd.Read().Steps is { Count: > 0 } steps ? steps[^1].Number : 0;

    private double Gaussian(double sigma)
    {
        var u = 1 - _seeing.NextDouble();
        var v = _seeing.NextDouble();
        return sigma * Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
    }

    // ---- Files ----------------------------------------------------------------------------------------------

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (Folder is { } folder && Directory.Exists(folder))
            foreach (var file in Directory.GetFiles(folder, "*.json"))
                Load(file);
        SayLeft();
    }

    // Reads one curve file in, or notes it as a newer or an older file that is left as it is.
    private void Load(string file)
    {
        // The file's name is the model's, so that renaming and deleting find the file again.
        var name = Path.GetFileNameWithoutExtension(file);
        try
        {
            switch (FormatSteps.Of(file, FormatProperty, _services.PecFormat, out _, _services.PecWait))
            {
                case FormatOf.Newer:
                    Leave(newer: true);
                    return;
                case FormatOf.Older:
                    FormatSteps.BringUpToDate(file, FormatProperty, _services.PecFormat, _services.PecSteps);
                    break;
            }
            var model = JsonSerializer.Deserialize<PecModel>(File.ReadAllText(file), Json);
            // The number written in a way that the format was not told by.
            if (model is not null && model.FormatVersion != _services.PecFormat)
                Leave(newer: model.FormatVersion > _services.PecFormat);
            // A file with no coefficients at all is passed over, and the files after it are still read.
            else if (model is { A: not null, B: not null, Harmonics: > 0 })
                _models[name] = model with { Name = name, Points = model.Points ?? [] };
        }
        catch (SettingsException e)
        {
            Log(MonitorType.Warning, $"PEC: {e.Message}");
            Leave(newer: false);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // It may be of any format, a newer one too: Unique and Write leave every file that is not a model's alone.
            Log(MonitorType.Warning, $"PEC: {Path.GetFileName(file)} could not be read: {e.Message}");
        }

        void Leave(bool newer) => _left[name] = (Path.GetFileName(file), newer);
    }

    // Says which files are left as they are, all in one alert, or that there are none now.
    private void SayLeft(bool again = false, bool news = false)
    {
        var key = AlertCatalog.PecFiles(_slot);
        if (_left.Count == 0)
        {
            _services.Alerts?.Resolve(key);
            return;
        }
        List<string> newer = [.. _left.Values.Where(f => f.Newer).Select(f => f.File)];
        List<string> older = [.. _left.Values.Where(f => !f.Newer).Select(f => f.File)];
        List<string> said = [];
        if (newer.Count > 0)
            said.Add(newer.Count == 1
                ? $"The PEC curve file {newer[0]} was written by a newer version of GS.Mounts and is left as it is"
                : $"The PEC curve files {Listed(newer)} were written by a newer version of GS.Mounts " +
                  "and are left as they are");
        if (older.Count > 0)
            said.Add(older.Count == 1
                ? $"The PEC curve file {older[0]} could not be brought up to date and is left as it is"
                : $"The PEC curve files {Listed(older)} could not be brought up to date and are left as they are");
        var message = string.Join(". ", said);
        Log(MonitorType.Warning, message);
        // Said again: an unread alert is changed where it stands. One that was read is over, and names what was so
        // then; the new one in its place is news only if a newer file has been found. A quiet one cannot carry news.
        if (again && _services.Alerts is { } alerts
            && !alerts.All().Any(a => a.Key == key && !a.Resolved && !a.Acknowledged && !(news && a.Quiet)))
            alerts.Resolve(key);
        _services.Alerts?.Note(key, AlertSeverity.Warning, _slot, "Settings", message, quiet: again && !news);
    }

    // Looks at the disk before the files left alone are consulted. One that has gone is forgotten, and so is a newer one
    // that has given way to a file in a format this build knows, so that nothing is refused as newer for it and the
    // alert no longer names it. The file of the name asked about is waited for if another program holds it, and named
    // if it is a newer one that the alert does not name. The others are tried once: one that is held stays named.
    // Nothing is read into the list, or changed on the disk.
    private void LookAgain(string name)
    {
        if (Folder is not { } folder) return;
        List<string> gone =
        [
            .. _left.Where(f => Path.Combine(folder, f.Value.File) is var path
                                && (IsGone(path) || (f.Value.Newer && !_left.Comparer.Equals(f.Key, name)
                                                                  && FormatAt(path, once: true) == FileFormat.Known)))
                .Select(f => f.Key)
        ];
        var format = FormatAt(Path.Combine(folder, name + ".json"));
        var named = _left.TryGetValue(name, out var left) && left.Newer && !gone.Contains(name, _left.Comparer);
        if (named && format == FileFormat.Known) gone.Add(name);
        foreach (var one in gone) _left.Remove(one);
        var found = !named && format == FileFormat.Newer;
        // The file's own name, which may differ in its case from the one asked about.
        if (found)
        {
            var file = Directory.GetFiles(folder, name + ".json").FirstOrDefault() ?? name + ".json";
            _left[name] = (Path.GetFileName(file), true);
        }
        if (gone.Count > 0 || found) SayLeft(again: true, news: found);
    }

    private enum FileFormat { CannotTell, Known, Newer }

    // Told as it is when the folder is read: by the number alone, and by the curve where that does not say newer.
    private FileFormat FormatAt(string path, bool once = false)
    {
        var format = FormatSteps.Of(path, FormatProperty, _services.PecFormat, out _, _services.PecWait, once);
        if (format is FormatOf.Newer) return FileFormat.Newer;
        if (format is FormatOf.Missing) return FileFormat.CannotTell;
        try
        {
            if (JsonSerializer.Deserialize<PecModel>(File.ReadAllText(path), Json) is { } model)
                return model.FormatVersion > _services.PecFormat ? FileFormat.Newer : FileFormat.Known;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        // An older file need not have the shape of a curve as this build reads one.
        return format is FormatOf.Older ? FileFormat.Known : FileFormat.CannotTell;
    }

    // Whether there is a curve at a path that this build could read into its list.
    private bool IsCurve(string path)
    {
        try
        {
            return FormatAt(path) == FileFormat.Known
                   && JsonSerializer.Deserialize<PecModel>(File.ReadAllText(path), Json) is { Harmonics: > 0 };
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Only a file that is certainly not there: one that cannot be asked after is taken to be there still.
    private static bool IsGone(string path)
    {
        try
        {
            File.GetAttributes(path);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Listed(List<string> files)
    {
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return $"{string.Join(", ", files.SkipLast(1))} and {files[^1]}";
    }

    // Whether a name is that of a file that is left as it is. The folder is looked in as well: a newer file may have
    // been put there since it was read.
    private bool IsLeft(string name) => _left.ContainsKey(name) || NewerAt(name);

    private bool NewerAt(string name) => Folder is { } folder && FormatSteps.Of(
        Path.Combine(folder, name + ".json"), FormatProperty, _services.PecFormat, out _, _services.PecWait)
        == FormatOf.Newer;

    /// <summary>What there is on the disk under a curve's name.</summary>
    private enum FileIs
    {
        /// <summary>Nothing.</summary>
        Missing,
        /// <summary>The file of the model of that name, in this build's format.</summary>
        Own,
        /// <summary>The model's, but another program will not let it be read, so that it cannot be judged.</summary>
        Held,
        /// <summary>
        /// A file of no model, whatever is in it, or one that has taken the place of a model's and cannot be used.
        /// </summary>
        Other
    }

    // Nothing but a model's own file is ever written over or deleted.
    private FileIs FileOf(string name)
    {
        if (Folder is not { } folder) return FileIs.Missing;
        var path = Path.Combine(folder, name + ".json");
        LookAgain(name);
        // A curve's own file is judged by what is in it now, though it is also named as left alone.
        if (_left.ContainsKey(name) && !_models.ContainsKey(name)) return FileIs.Other;
        if (!Path.Exists(path)) return FileIs.Missing;
        // Telling the format also waits a while for a file that another program holds for a moment.
        if (!_models.ContainsKey(name) || NewerAt(name)) return FileIs.Other;
        try
        {
            return JsonSerializer.Deserialize<PecModel>(File.ReadAllText(path), Json) is { } model
                   && model.FormatVersion == _services.PecFormat
                ? FileIs.Own
                : FileIs.Other;
        }
        catch (JsonException)
        {
            return FileIs.Other;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return FileIs.Held;
        }
    }

    // Refuses if a curve's file is there and cannot be judged.
    private void RequireNotHeld(string name)
    {
        if (FileOf(name) == FileIs.Held) throw IsHeld(name);
    }

    private static InvalidOperationException IsHeld(string name) => new(
        $"The PEC curve file {name}.json is held by another program, or cannot be read: nothing was changed");

    // Refuses if a curve cannot be written under a name: only a free name, or the curve's own file, will do.
    private void RequireOwn(string name)
    {
        var file = FileOf(name);
        if (file == FileIs.Held) throw IsHeld(name);
        if (file != FileIs.Other) return;
        if (IsLeft(name))
            throw new InvalidOperationException(
                $"There is already a PEC curve file {name}.json, which this version cannot use and leaves as it is");
        // Put there, or freed, since the folder was read.
        if (!_models.ContainsKey(name) && Folder is { } folder && IsCurve(Path.Combine(folder, name + ".json")))
            throw new InvalidOperationException($"There is already a PEC curve file {name}.json, which is not in " +
                                                "the list until GS.Mounts is restarted: nothing was changed");
        throw new InvalidOperationException(
            $"There is already a file {name}.json that is not a PEC curve this version can read, " +
            "and it is left as it is");
    }

    private const string NewerFile = "That PEC curve file was written by a newer version of GS.Mounts";

    // A curve's JSON given for import, in this build's format. Told before the rest is read, as a newer one may have
    // another shape.
    private string UpToDate(string contents)
    {
        int format;
        using (var document = JsonDocument.Parse(contents))
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(FormatProperty, out var number)) format = 1;
            else if (number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out format)) return contents;
        }
        if (format > _services.PecFormat) throw new InvalidOperationException(NewerFile);
        if (format == _services.PecFormat) return contents;
        try
        {
            var root = JsonNode.Parse(contents)!.AsObject();
            for (; format < _services.PecFormat; format++) _services.PecSteps.First(s => s.From == format).Apply(root);
            root[FormatProperty] = format;
            return root.ToJsonString();
        }
        catch (Exception e)
        {
            Log(MonitorType.Warning, $"PEC import refused: no step from format {format}, or it failed: {e.Message}");
            throw new InvalidOperationException("That PEC curve file could not be brought up to date");
        }
    }

    // A curve as its file has it, which says the format this build writes.
    private string Text(PecModel model) =>
        JsonSerializer.Serialize(model with { FormatVersion = _services.PecFormat }, Json);

    // Throws IOException if it cannot be written, and the file is then as it was. One that another program has open for
    // a moment, to back it up or to look for a virus, is waited for: a curve can be a night's work.
    private void Write(PecModel model)
    {
        if (Folder is not { } folder) return;
        // Whoever writes, and whatever was put in the folder since it was read.
        RequireOwn(model.Name);
        var path = Path.Combine(folder, model.Name + ".json");
        var temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(temporary, Text(model));
            FormatSteps.MoveOver(temporary, path, _services.PecWait);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Attempt($"removing {model.Name}.json.tmp", () => File.Delete(temporary));
            throw new IOException($"The PEC curve file {model.Name}.json could not be written: another program may " +
                                  $"have it open. {e.Message}", e);
        }
    }

    // Takes away the file of a curve that was written a moment ago.
    private void Discard(string name)
    {
        if (Folder is { } folder) File.Delete(Path.Combine(folder, name + ".json"));
    }

    private void Erase(string name)
    {
        if (Folder is not { } folder) return;
        var file = FileOf(name);
        if (file == FileIs.Held) throw IsHeld(name);
        if (file == FileIs.Other)
        {
            Log(MonitorType.Warning, NewerAt(name)
                ? $"PEC: {name}.json was written by a newer version of GS.Mounts and is not deleted"
                : $"PEC: {name}.json is no longer a curve this version can read and is not deleted");
            return;
        }
        // The name is the file's, as loaded or as written.
        var path = Path.Combine(folder, name + ".json");
        if (File.Exists(path)) File.Delete(path);
    }

    // A model's name is its file's: letters, digits, spaces and . - _ only.
    private static string Clean(string name)
    {
        var kept = new string([.. (name ?? "").Where(c => char.IsLetterOrDigit(c) || Allowed.Contains(c))]).Trim(' ', '.');
        if (kept.Length == 0) throw new ArgumentException("A PEC model needs a name of letters, digits, spaces and . - _");
        return kept.Length > 80 ? kept[..80].TrimEnd(' ', '.') : kept;
    }

    private string Unique(string name)
    {
        var candidate = name;
        // A number after a space: brackets are not kept in a model's name, and the name is its file's.
        for (var n = 2; _models.ContainsKey(candidate) || FileOf(candidate) != FileIs.Missing; n++)
            candidate = $"{name} {n}";
        return candidate;
    }

    private void Settle(Func<PecSettings, PecSettings> change) =>
        _services.Settings.UpdateSlot(_slot, s => s with { Pec = change(s.Pec) });

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log(MonitorType.Warning, $"PEC: {what}: {e.Message}");
        }
    }

    private void Log(string message) => Log(MonitorType.Information, message);

    private void Log(MonitorType type, string message) =>
        _services.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Server, type, _slot, message);

    private sealed class Capture(
        PecSource source, int cycles, double period, double stepsPerCycle, Baseline base_, long started, long lastPhd)
    {
        public PecSource Source { get; } = source;
        public int Cycles { get; } = cycles;
        public double Period { get; } = period;
        public double StepsPerCycle { get; } = stepsPerCycle;
        public Baseline Base { get; } = base_;
        public long Started { get; } = started;
        public long LastPhd { get; set; } = lastPhd;
        public bool Tonight { get; init; }
        public double Turns { get; init; } = cycles;
        public string? ResyncOf { get; init; }
        public List<Position> Positions { get; } = [];
        public List<PecSample> Samples { get; } = [];
    }

    /// <summary>The slot's mount as playback sees it.</summary>
    private sealed class SessionMount(
        MountSession session, ActiveMount mount, Func<long> stepOffset, Func<DateTime, bool> settled,
        Func<TimeSpan> longestCarried) : IPecMount
    {
        // The steps last worked out from a position and an offset that belonged together. Playback's looks alone use it.
        private (long Steps, DateTime Utc)? _last;

        public long GetRaMotorSteps()
        {
            var sample = mount.State.Current;
            var now = DateTime.UtcNow;
            var revolution = ((IAxisActuator)mount.Driver).StepsPerRevolution(Axis.Axis1);
            // A sync rewrites the step count without moving the worm. Until its offset is saved and the position has been
            // read again, one is from before it and the other from after, and the phase would be out by the sync's size:
            // the worm is taken to have gone on from where it was last known to be.
            // For so long at most: the longest the last steps known are carried on for.
            var longest = longestCarried();
            if (_last is { } last && now - last.Utc < longest && !settled(sample.SampleUtc))
                return last.Steps + Carried(sample, (now - last.Utc).TotalSeconds, longest.TotalSeconds, revolution);
            // Carried on to now at the axis's rate, as the sample may be most of a poll old.
            var steps = sample.Axis1.Steps - stepOffset() + Carried(sample, (now - sample.SampleUtc).TotalSeconds, 2, revolution);
            _last = (steps, now);
            return steps;
        }

        private static long Carried(MountSnapshot sample, double seconds, double most, double revolution) =>
            (long)Math.Round(sample.Axis1.RateDegreesPerSecond * Math.Clamp(seconds, 0, most) / 360 * revolution);

        public void SetRaRateOffsetArcsecPerSec(double arcsecPerSec)
        {
            // Zero is always allowed: it is how playback lets go.
            if (arcsecPerSec != 0) session.RequireNotHeld();
            mount.Layer.PecRate = arcsecPerSec;
        }

        public bool IsTracking => mount.Layer.Tracking && !mount.Layer.AtPark;

        public bool IsSlewing => mount.State.Current.Slew != SlewState.None;
    }
}
