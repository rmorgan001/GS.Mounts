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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A park position as typed.</summary>
public sealed class ParkEditor
{
    /// <summary>The name it was saved under, or null for a new one.</summary>
    public string? Original { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Degrees.</summary>
    public string Axis1 { get; set; } = "";

    public string Axis2 { get; set; } = "";
}

/// <summary>What a spiral search has done with a point.</summary>
public enum SpiralPointState
{
    /// <summary>Not yet gone to.</summary>
    Clear,
    /// <summary>Gone to and left.</summary>
    Visited,
    /// <summary>Where the search is.</summary>
    Current
}

/// <summary>One mount's telemetry and controls.</summary>
public sealed partial class MountDashboardViewModel : ObservableObject, IDisposable
{
    private readonly IMountPanel _panel;
    // Axes this page set moving and has not stopped.
    private readonly HashSet<Axis> _held = [];
    private readonly Lock _gate = new();
    // How often each axis's button has gone down.
    private readonly int[] _starts = new int[2];
    // The last move command sent, so that a stop never overtakes the start it answers.
    private Task _moves = Task.CompletedTask;
    private MountPanelState _state;
    private string? _error;
    private double _chosen = 1;
    private bool _oneClick;
    // The pad button a click set moving.
    private IReadOnlyList<(Axis Axis, int Sign)>? _latched;
    private readonly Lock _spiralGate = new();
    private SpiralSearch? _spiral;
    private int _spiralAt;
    private readonly HashSet<int> _visited = [];
    private const int UsualPulseMs = 1000;
    // The guide buttons that are down.
    private readonly Dictionary<GuideDirection, CancellationTokenSource> _pulsing = [];

    public MountDashboardViewModel(IMountPanel panel)
    {
        _panel = panel;
        _state = panel.Read();
    }

    public MountPanelState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    /// <summary>Why the last command was refused, or null.</summary>
    public string? ErrorMessage
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    public string TargetRightAscension { get; set; } = "";

    public string TargetDeclination { get; set; } = "";

    /// <summary>The mount's saved park positions.</summary>
    public IReadOnlyList<ParkPosition> ParkPositions => State.Parking?.Positions ?? [];

    /// <summary>The position Park goes to, or empty for the mount type's usual one.</summary>
    public string ParkName => State.Parking?.Name ?? "";

    /// <summary>The position being added or edited, or null.</summary>
    public ParkEditor? ParkEdit { get; private set; }

    public void AddPark()
    {
        ErrorMessage = null;
        ParkEdit = new ParkEditor();
    }

    public void EditPark(string name)
    {
        if (ParkPositions.FirstOrDefault(p => p.Name == name) is not { } park) return;
        ErrorMessage = null;
        ParkEdit = new ParkEditor
        {
            Original = name,
            Name = name,
            Axis1 = park.Position.Axis1Degrees.ToString(CultureInfo.CurrentCulture),
            Axis2 = park.Position.Axis2Degrees.ToString(CultureInfo.CurrentCulture)
        };
    }

    /// <summary>Puts where the mount is now into the position being edited.</summary>
    public void UseCurrentPosition() => Try(() =>
    {
        if (ParkEdit is not { } edit) return;
        var now = Connected();
        edit.Axis1 = Math.Round(now.Axis1.Degrees, 4).ToString(CultureInfo.CurrentCulture);
        edit.Axis2 = Math.Round(now.Axis2.Degrees, 4).ToString(CultureInfo.CurrentCulture);
    });

    /// <summary>Saves the position being edited, and closes it if that is accepted.</summary>
    public void SavePark()
    {
        if (ParkEdit is not { } edit) return;
        if (Try(() => _panel.SaveParkPosition(edit.Original,
                new ParkPosition(edit.Name, new AxisPosition(Number(edit.Axis1, "Axis 1"), Number(edit.Axis2, "Axis 2"))))))
            ParkEdit = null;
    }

    public void CancelPark() => ParkEdit = null;

    public void DeletePark(string name) => Try(() => _panel.DeleteParkPosition(name));

    /// <summary>Chooses where Park goes; empty is the usual position.</summary>
    public void ChoosePark(string name) => Try(() => _panel.ChoosePark(name.Length == 0 ? null : name));

    /// <summary>The GoTo dialog, which asks for the target, is showing.</summary>
    public bool GoToOpen { get; private set; }

    public void OpenGoTo()
    {
        ErrorMessage = null;
        GoToOpen = true;
    }

    public void CloseGoTo() => GoToOpen = false;

    /// <summary>Slews to the target typed in the dialog.</summary>
    public void ConfirmSlew() => Confirm(() => _panel.Slew(Target()));

    /// <summary>Syncs the mount to the target typed in the dialog.</summary>
    public void ConfirmSync() => Confirm(() => _panel.Sync(Target()));

    // Closed first, so that a second click finds nothing to confirm; open again, with the reason, if refused.
    private void Confirm(Action command)
    {
        lock (_gate)
        {
            if (!GoToOpen) return;
            GoToOpen = false;
        }
        if (!Try(command)) GoToOpen = true;
    }

    /// <summary>The mount's guide pulses to choose from.</summary>
    public IReadOnlyList<GuidePulse> GuidePulses => State.GuidePulses ?? SlotSettings.DefaultGuidePulses;

    /// <summary>
    /// The pulse the guide buttons send: 1 to 10 for one of <see cref="GuidePulses"/>, or 0 for the mount's own
    /// guide rate.
    /// </summary>
    public int PulseChoice { get; set; }

    /// <summary>How long a pulse lasts and the pause before the next, in milliseconds.</summary>
    public (int DurationMs, int IntervalMs) PulseTiming =>
        Chosen is { } pulse ? (pulse.DurationMs, pulse.IntervalMs) : (UsualPulseMs, UsualPulseMs);

    private GuidePulse? Chosen =>
        PulseChoice >= 1 && PulseChoice <= GuidePulses.Count ? GuidePulses[PulseChoice - 1] : null;

    /// <summary>Sends the chosen pulse once.</summary>
    public void PulseOnce(GuideDirection direction) =>
        Pulse(direction, PulseTiming.DurationMs, Chosen?.DegreesPerSecond);

    /// <summary>
    /// A guide button has gone down: sends the chosen pulse, and another after each pulse and its interval until
    /// <see cref="StopPulses"/>. Ends by itself if a pulse is refused.
    /// </summary>
    public Task StartPulses(GuideDirection direction)
    {
        var (duration, interval) = PulseTiming;
        var speed = Chosen?.DegreesPerSecond;
        var released = new CancellationTokenSource();
        lock (_gate)
        {
            if (_pulsing.Remove(direction, out var before)) before.Cancel();
            _pulsing[direction] = released;
        }
        return Task.Run(() => Repeat(direction, duration, interval, speed, released.Token));
    }

    /// <summary>A guide button has come up. The pulse under way finishes.</summary>
    public void StopPulses(GuideDirection direction)
    {
        lock (_gate)
        {
            if (_pulsing.Remove(direction, out var released)) released.Cancel();
        }
    }

    private void StopAllPulses()
    {
        foreach (var direction in Enum.GetValues<GuideDirection>()) StopPulses(direction);
    }

    private async Task Repeat(
        GuideDirection direction, int duration, int interval, double? speed, CancellationToken released)
    {
        try
        {
            // The first goes even if the button is already up again: that was a click.
            while (Pulse(direction, duration, speed))
            {
                await Task.Delay(duration + interval, released);
                // A pulse may run a little long, and the next one on its axis would be refused.
                for (var waited = 0; waited < 100 && Pulsing(direction); waited++) await Task.Delay(10, released);
                released.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            // Let go.
        }
    }

    private bool Pulsing(GuideDirection direction)
    {
        var snapshot = _panel.Read().Snapshot;
        return direction is GuideDirection.North or GuideDirection.South
            ? snapshot?.IsPulseGuidingDec == true
            : snapshot?.IsPulseGuidingRa == true;
    }

    /// <summary>The mount's rates to choose from.</summary>
    public IReadOnlyList<double> MoveRates => State.MoveRates ?? SlotSettings.DefaultMoveRates;

    /// <summary>
    /// Degrees per second for the direction buttons: of the mount's rates, the nearest to the one last chosen.
    /// </summary>
    public double MoveRate
    {
        get => MoveRates.MinBy(rate => Math.Abs(rate - _chosen));
        set => _chosen = value;
    }

    public void Refresh() => State = _panel.Read();

    [RelayCommand]
    private void Connect() => Try(_panel.Connect);

    [RelayCommand]
    private void Disconnect() => Try(_panel.Disconnect);

    [RelayCommand]
    private void ToggleTracking() => Try(() => _panel.SetTracking(!(State.Snapshot?.Tracking ?? false)));

    public void SetTrackingRate(TrackingRate rate) => Try(() => _panel.SetTrackingRate(rate));

    [RelayCommand]
    private void Slew() => Try(() => _panel.Slew(Target()));

    [RelayCommand]
    private void Sync() => Try(() => _panel.Sync(Target()));

    [RelayCommand]
    private void Abort() => Try(() =>
    {
        StopAllPulses();
        Unlatch();
        lock (_gate) _held.Clear();
        _panel.Abort();
    });

    [RelayCommand]
    private void Park() => Try(_panel.Park);

    [RelayCommand]
    private void Unpark() => Try(_panel.Unpark);

    [RelayCommand]
    private void SetPark() => Try(_panel.SetPark);

    [RelayCommand]
    private void FindHome() => Try(_panel.FindHome);

    [RelayCommand]
    private void AutoHome() => Try(_panel.AutoHome);

    /// <summary>One pulse, at the mount's guide rate unless a speed is given. False if it was refused.</summary>
    public bool Pulse(GuideDirection direction, int milliseconds, double? degreesPerSecond = null) =>
        Try(() => _panel.PulseGuide(direction, milliseconds, degreesPerSecond));

    /// <summary>The left and right buttons move axis 1 the other way.</summary>
    public bool FlipEastWest { get; set; }

    /// <summary>The up and down buttons move axis 2 the other way.</summary>
    public bool FlipNorthSouth { get; set; }

    /// <summary>
    /// A click starts a direction button's move and the next click, on any of them, stops it, as GSServer's
    /// One Click Start.
    /// </summary>
    public bool OneClick
    {
        get => _oneClick;
        set
        {
            _oneClick = value;
            if (!value && Unlatch() is { } moving) _ = StopMoves(moving);
        }
    }

    /// <summary>This button's move was started by a click and goes on.</summary>
    public bool IsLatched(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        lock (_gate) return ReferenceEquals(_latched, moves);
    }

    /// <summary>A direction button of the pad has gone down.</summary>
    public Task Press(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        (Axis Axis, int Sign)[] turned =
        [
            .. moves.Select(m => (m.Axis, (m.Axis == Axis.Axis1 ? FlipEastWest : FlipNorthSouth) ? -m.Sign : m.Sign))
        ];
        if (!OneClick) return StartMoves(turned);
        if (Unlatch() is { } moving) return StopMoves(moving);
        lock (_gate) _latched = moves;
        return StartMoves(turned);
    }

    /// <summary>The same button has come up. With one click, that changes nothing.</summary>
    public Task Release(IReadOnlyList<(Axis Axis, int Sign)> moves) =>
        OneClick ? Task.CompletedTask : StopMoves(moves);

    private IReadOnlyList<(Axis Axis, int Sign)>? Unlatch()
    {
        lock (_gate)
        {
            var moving = _latched;
            _latched = null;
            return moving;
        }
    }

    /// <summary>A step of the spiral search in right ascension, in seconds of arc. Applies at the next New.</summary>
    public int SpiralWidthArcseconds { get; set; } = 4800;

    /// <summary>A step of the spiral search in declination, in seconds of arc. Applies at the next New.</summary>
    public int SpiralHeightArcseconds { get; set; } = 4800;

    /// <summary>Refuse points needing a meridian flip, and start afresh once moved out of reach.</summary>
    public bool SpiralLimits { get; set; } = true;

    /// <summary>The point of the search last gone to; 0 is its centre.</summary>
    public int SpiralIndex => _spiralAt;

    /// <summary>The search's reach in degrees, to a tenth, or 0 without a search.</summary>
    public double SpiralDistanceDegrees
    {
        get
        {
            lock (_spiralGate) return _spiral is null ? 0 : Math.Round(_spiral.ReachDegrees, 1);
        }
    }

    /// <summary>Where a point of the search is, or null without a search or beyond a pole.</summary>
    public EquatorialCoordinates? SpiralPoint(int index)
    {
        lock (_spiralGate)
        {
            try
            {
                return _spiral?.At(index);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    public SpiralPointState SpiralStateOf(int index)
    {
        lock (_spiralGate)
        {
            if (_spiral is null) return SpiralPointState.Clear;
            if (index == _spiralAt) return SpiralPointState.Current;
            return _visited.Contains(index) ? SpiralPointState.Visited : SpiralPointState.Clear;
        }
    }

    /// <summary>A new search centred where the mount points, with tracking on. The mount does not move.</summary>
    public void SpiralNew() => Try(() =>
    {
        lock (_spiralGate) Lay(Connected());
    });

    /// <summary>Forgets the search.</summary>
    public void SpiralClear()
    {
        lock (_spiralGate)
        {
            _spiral = null;
            _spiralAt = 0;
            _visited.Clear();
        }
    }

    /// <summary>Slews to the next point outwards.</summary>
    public void SpiralOut() => Try(() => SpiralMove(1));

    /// <summary>Slews to the point before.</summary>
    public void SpiralIn() => Try(() => SpiralMove(-1));

    /// <summary>Slews to any point of the search.</summary>
    public void SpiralGoTo(int index) => Try(() =>
    {
        lock (_spiralGate)
        {
            if (_spiral is null) throw new InvalidOperationException("There is no spiral yet: choose New");
            GoToPoint(index, Connected());
        }
    });

    private MountSnapshot Connected() =>
        _panel.Read().Snapshot ?? throw new InvalidOperationException("The mount is not connected");

    // Called with _spiralGate held.
    private void Lay(MountSnapshot now)
    {
        if (SpiralWidthArcseconds is < 1 or > 36000 || SpiralHeightArcseconds is < 1 or > 36000)
            throw new InvalidOperationException("A spiral step is 1 to 36000 arc seconds");
        if (!now.Tracking) _panel.SetTracking(true);
        _spiral = new SpiralSearch(now.RaDec, SpiralWidthArcseconds / 3600.0, SpiralHeightArcseconds / 3600.0);
        _spiralAt = 0;
        _visited.Clear();
    }

    // Called with _spiralGate held.
    private void GoToPoint(int index, MountSnapshot now)
    {
        var target = _spiral!.At(index);
        if (SpiralLimits && _panel.WouldFlip(target))
            throw new InvalidOperationException("That point of the spiral needs a meridian flip");
        if (!now.Tracking) _panel.SetTracking(true);
        _panel.Slew(target);
        if (index != _spiralAt) _visited.Add(_spiralAt);
        _spiralAt = index;
    }

    public double CameraWidthMm { get; set; }
    public double CameraHeightMm { get; set; }
    public double EyepieceStopMm { get; set; }
    public double FocalLengthMm { get; set; } = 1260;

    /// <summary>The step the calculator last found, in seconds of arc; 0 before it has.</summary>
    public int CalculatedWidth { get; private set; }

    public int CalculatedHeight { get; private set; }

    public void CalculateCamera() => Calculate(() =>
        (FieldOfView.Camera(CameraWidthMm, FocalLengthMm), FieldOfView.Camera(CameraHeightMm, FocalLengthMm)));

    public void CalculateEyepiece() => Calculate(() =>
    {
        var side = FieldOfView.Eyepiece(EyepieceStopMm, FocalLengthMm);
        return (side, side);
    });

    /// <summary>Takes the calculated step for the search.</summary>
    public void AcceptCalculation()
    {
        if (CalculatedWidth <= 0 || CalculatedHeight <= 0) return;
        (SpiralWidthArcseconds, SpiralHeightArcseconds) = (CalculatedWidth, CalculatedHeight);
    }

    private void Calculate(Func<(int Width, int Height)> sum) => Try(() =>
    {
        (CalculatedWidth, CalculatedHeight) = (0, 0);
        if (FocalLengthMm is not > 0) throw new InvalidOperationException("The focal length is needed");
        var (width, height) = sum();
        if (width <= 0 || height <= 0) throw new InvalidOperationException("The sizes in millimetres are needed");
        (CalculatedWidth, CalculatedHeight) = (width, height);
    });

    // As GSServer SpiralMove, with its limits.
    private void SpiralMove(int step)
    {
        lock (_spiralGate)
        {
            var now = Connected();
            if (_spiral is null
                || (SpiralLimits && SpiralSearch.Separation(now.RaDec, _spiral.Centre) > _spiral.ReachDegrees))
                Lay(now);
            var next = _spiralAt + step;
            if (next < 0) throw new InvalidOperationException("This is the centre of the spiral");
            if (next > SpiralSearch.Last) throw new InvalidOperationException("This is the end of the spiral");
            GoToPoint(next, now);
        }
    }

    /// <summary>
    /// A direction button has gone down. Returns at once, as a page does one thing at a time and STOP ALL must
    /// not wait for the mount.
    /// </summary>
    public Task StartMove(Axis axis, int sign) => StartMoves([(axis, sign)]);

    /// <summary>
    /// A button that moves along one axis or, on a diagonal, both has gone down. If either axis is refused,
    /// neither is left moving.
    /// </summary>
    public Task StartMoves(IReadOnlyList<(Axis Axis, int Sign)> moves)
    {
        var rate = MoveRate;
        lock (_gate)
        {
            foreach (var (axis, _) in moves)
            {
                _held.Add(axis);
                _starts[(int)axis]++;
            }
            return Send(() => Move(moves, rate));
        }
    }

    /// <summary>The same button has come up.</summary>
    public Task StopMoves(IReadOnlyList<(Axis Axis, int Sign)> moves) =>
        Task.WhenAll(moves.Select(move => StopMove(move.Axis)));

    private void Move(IReadOnlyList<(Axis Axis, int Sign)> moves, double rate)
    {
        var started = new List<Axis>();
        try
        {
            foreach (var (axis, sign) in moves)
            {
                _panel.MoveAxis(axis, sign * rate);
                started.Add(axis);
            }
        }
        catch
        {
            Unlatch();
            // An axis that will not stop here stays held, so the button's release tries again.
            foreach (var axis in started)
            {
                try
                {
                    _panel.MoveAxis(axis, 0);
                }
                catch (Exception)
                {
                    // The refusal that began this is the one to report.
                }
            }
            throw;
        }
    }

    /// <summary>
    /// A direction button has come up, or the pointer has left it. The axis stays held until a stop gets through,
    /// so that leaving the page tries again.
    /// </summary>
    public Task StopMove(Axis axis)
    {
        lock (_gate)
        {
            if (!_held.Contains(axis)) return Task.CompletedTask;
            var start = _starts[(int)axis];
            return Send(() =>
            {
                _panel.MoveAxis(axis, 0);
                lock (_gate)
                {
                    // Not if the button has gone down again meanwhile.
                    if (_starts[(int)axis] == start) _held.Remove(axis);
                }
            }, stopping: true);
        }
    }

    /// <summary>
    /// The page's stop button: an emergency stop of this mount alone, whoever set it moving. It does not wait
    /// behind the page's other commands.
    /// </summary>
    public void Stop() => Try(() =>
    {
        StopAllPulses();
        Unlatch();
        lock (_gate) _held.Clear();
        _panel.EmergencyStop();
    });

    /// <summary>Stops whatever this page set moving and has not stopped, and its repeating pulses.</summary>
    public Task ReleaseMoves()
    {
        StopAllPulses();
        Unlatch();
        Axis[] held;
        lock (_gate) held = [.. _held];
        return Task.WhenAll(held.Select(StopMove));
    }

    /// <summary>The page is closing, perhaps with a button down.</summary>
    public void Dispose() => ReleaseMoves().Wait(TimeSpan.FromSeconds(15));

    // Called with _gate held.
    private Task Send(Action command, bool stopping = false) => _moves = _moves.ContinueWith(
        _ => Try(command, keepMessage: stopping), CancellationToken.None, TaskContinuationOptions.None,
        TaskScheduler.Default);

    private EquatorialCoordinates Target() => new(
        Number(TargetRightAscension, "Right ascension"), Number(TargetDeclination, "Declination"));

    private static double Number(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            ? value
            : throw new FormatException($"{name} must be a number");

    // A stop that follows by itself leaves any message where the user can read it.
    private bool Try(Action action, bool keepMessage = false)
    {
        try
        {
            action();
            if (!keepMessage) ErrorMessage = null;
            Refresh();
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the command, the message is for the person who gave it.
            ErrorMessage = e.Message;
        }
        Refresh();
        return false;
    }
}
