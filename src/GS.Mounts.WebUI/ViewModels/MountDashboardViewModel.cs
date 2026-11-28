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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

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
    private double _pulseChosen;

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

    /// <summary>The mount's rates for guide pulses, in percent of the sidereal rate.</summary>
    public IReadOnlyList<double> PulseRates => State.PulseRates ?? SlotSettings.DefaultPulseRates;

    /// <summary>
    /// The percentage for this page's guide pulses: of the mount's pulse rates, the nearest to the one last
    /// chosen. Zero is the mount's own guide rate.
    /// </summary>
    public double PulseRate
    {
        get => _pulseChosen == 0 ? 0 : PulseRates.MinBy(rate => Math.Abs(rate - _pulseChosen));
        set => _pulseChosen = value;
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

    public void Pulse(GuideDirection direction, int milliseconds)
    {
        var sidereal = TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;
        double? speed = PulseRate == 0 ? null : PulseRate / 100 * sidereal;
        Try(() => _panel.PulseGuide(direction, milliseconds, speed));
    }

    /// <summary>
    /// A direction button has gone down. Returns at once, as a page does one thing at a time and STOP ALL must
    /// not wait for the mount.
    /// </summary>
    public Task StartMove(Axis axis, int sign)
    {
        var rate = sign * MoveRate;
        lock (_gate)
        {
            _held.Add(axis);
            _starts[(int)axis]++;
            return Send(() => _panel.MoveAxis(axis, rate));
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
        lock (_gate) _held.Clear();
        _panel.EmergencyStop();
    });

    /// <summary>Stops whatever this page set moving and has not stopped.</summary>
    public Task ReleaseMoves()
    {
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
    private void Try(Action action, bool keepMessage = false)
    {
        try
        {
            action();
            if (!keepMessage) ErrorMessage = null;
        }
        catch (Exception e)
        {
            // Whatever refused the command, the message is for the person who gave it.
            ErrorMessage = e.Message;
        }
        Refresh();
    }
}
