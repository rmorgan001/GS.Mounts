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
using GS.Mounts.Abstractions.Gamepad;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels;

namespace GS.Mounts.LocalServer.Gamepad;

/// <summary>
/// The one gamepad of the server. Its buttons are mapped once for every mount, and the mount it drives is chosen,
/// since a pad cannot be shared. The buttons act as the hand control's do.
/// </summary>
public sealed class GamepadController(
    ISettingsService settings, ISlotDirectory slots, IGamepadDevice device,
    GS.Mounts.Abstractions.Monitoring.IMonitor? monitor = null)
    : IGamepadControl, IDisposable
{
    // North and south drive axis 2; east and west drive axis 1; a diagonal drives both, as the hand control's pad.
    private static readonly Dictionary<GamepadAction, (Axis Axis, int Sign)[]> Directions = new()
    {
        [GamepadAction.Up] = [(Axis.Axis2, 1)],
        [GamepadAction.Down] = [(Axis.Axis2, -1)],
        [GamepadAction.Left] = [(Axis.Axis1, 1)],
        [GamepadAction.Right] = [(Axis.Axis1, -1)],
        [GamepadAction.NorthWest] = [(Axis.Axis1, 1), (Axis.Axis2, 1)],
        [GamepadAction.NorthEast] = [(Axis.Axis1, -1), (Axis.Axis2, 1)],
        [GamepadAction.SouthWest] = [(Axis.Axis1, 1), (Axis.Axis2, -1)],
        [GamepadAction.SouthEast] = [(Axis.Axis1, -1), (Axis.Axis2, -1)]
    };

    private readonly Dictionary<GamepadAction, IReadOnlyList<(Axis Axis, int Sign)>> _held = [];
    private HashSet<string> _before = [];
    private MountDashboardViewModel? _view;
    private int _mount;

    /// <inheritdoc />
    public IReadOnlyList<string> Devices => device.Devices();

    /// <inheritdoc />
    public IReadOnlyList<string> Pressed => [.. device.Read(settings.Server.GamepadDevice) ?? new HashSet<string>()];

    /// <inheritdoc />
    public GamepadAction? Learning { get; private set; }

    /// <summary>The move rate of the mount being driven, or 0 if none is.</summary>
    public double CurrentMoveRate => _view?.MoveRate ?? 0;

    /// <inheritdoc />
    public void BeginLearn(GamepadAction action)
    {
        LostButton = null;
        Learning = action;
    }

    /// <inheritdoc />
    public GamepadAction? LostButton { get; private set; }

    /// <inheritdoc />
    public void CancelLearn() => Learning = null;

    /// <summary>Looks at the pad and acts on what has changed since the last look.</summary>
    public async Task PollAsync()
    {
        var server = settings.Server;
        var now = device.Read(server.GamepadDevice);
        if (now is null)
        {
            // A pad that has gone must not leave a mount moving.
            await ReleaseHeld();
            _before = [];
            return;
        }
        var pressed = now.Where(b => !_before.Contains(b)).ToList();
        var released = _before.Where(b => !now.Contains(b)).ToList();
        _before = [.. now];

        if (Learning is { } learning)
        {
            // A button let go while learning is not seen again: what it held is let go now.
            await ReleaseHeld();
            if (pressed.Count > 0) Learn(learning, pressed[0]);
            return;
        }

        var mount = server.GamepadOn ? server.GamepadMount : 0;
        if (mount != _mount) await Choose(mount);
        if (_view is null) return;

        // A button given to two actions does the first, and does not stop the pad altogether.
        var actions = new Dictionary<string, GamepadAction>();
        foreach (var (name, button) in server.GamepadButtons)
            if (Enum.TryParse<GamepadAction>(name, out var known)) actions.TryAdd(button, known);
        foreach (var button in released)
            if (actions.TryGetValue(button, out var action) && _held.Remove(action, out var moves))
                await _view.Release(moves);
        foreach (var button in pressed)
            if (actions.TryGetValue(button, out var action))
                await Do(_view, action);
    }

    private void Learn(GamepadAction action, string button)
    {
        // A button is one action's: the one that had it is left without, and the page says so.
        LostButton = settings.Server.GamepadButtons.Where(m => m.Value == button && m.Key != action.ToString())
            .Select(m => Enum.TryParse<GamepadAction>(m.Key, out var lost) ? lost : (GamepadAction?)null).FirstOrDefault();
        settings.UpdateServer(saved =>
        {
            var map = saved.GamepadButtons.Where(m => m.Value != button && m.Key != action.ToString())
                .ToDictionary(m => m.Key, m => m.Value);
            map[action.ToString()] = button;
            return saved with { GamepadButtons = map };
        });
        GS.Mounts.Abstractions.Monitoring.UiLog.Write(monitor, 0, "GamepadLearned", $"{action}|{button}");
        Learning = null;
    }

    private async Task Choose(int mount)
    {
        await ReleaseHeld();
        var old = _view;
        _view = null;
        _mount = mount;
        if (old is not null) await Task.Run(old.Dispose);
        if (mount != 0) _view = new MountDashboardViewModel(slots.GamepadPanel(mount));
    }

    private async Task ReleaseHeld()
    {
        var held = _held.ToArray();
        _held.Clear();
        if (_view is null) return;
        foreach (var (_, moves) in held) await _view.Release(moves);
    }

    private async Task Do(MountDashboardViewModel view, GamepadAction action)
    {
        if (Directions.TryGetValue(action, out var moves))
        {
            _held[action] = moves;
            await view.Press(moves);
            return;
        }
        switch (action)
        {
            case GamepadAction.Stop:
                await ReleaseHeld();
                await Task.Run(view.Stop);
                break;
            case GamepadAction.Abort: await Task.Run(() => view.AbortCommand.Execute(null)); break;
            case GamepadAction.Tracking: await Task.Run(() => view.ToggleTrackingCommand.Execute(null)); break;
            case GamepadAction.Park: await Task.Run(() => view.ParkCommand.Execute(null)); break;
            case GamepadAction.Home: await Task.Run(() => view.FindHomeCommand.Execute(null)); break;
            case GamepadAction.SpeedUp: Step(view, 1); break;
            case GamepadAction.SpeedDown: Step(view, -1); break;
            case GamepadAction.RateSidereal: await Task.Run(() => view.SetTrackingRate(TrackingRate.Sidereal)); break;
            case GamepadAction.RateLunar: await Task.Run(() => view.SetTrackingRate(TrackingRate.Lunar)); break;
            case GamepadAction.RateSolar: await Task.Run(() => view.SetTrackingRate(TrackingRate.Solar)); break;
            case GamepadAction.RateKing: await Task.Run(() => view.SetTrackingRate(TrackingRate.King)); break;
            case GamepadAction.SpiralIn: await Task.Run(view.SpiralIn); break;
            case GamepadAction.SpiralOut: await Task.Run(view.SpiralOut); break;
            case GamepadAction.NewSpiral: await Task.Run(view.SpiralNew); break;
        }
    }

    private static void Step(MountDashboardViewModel view, int step)
    {
        var rates = view.MoveRates;
        var at = rates.ToList().IndexOf(view.MoveRate);
        view.MoveRate = rates[Math.Clamp(at + step, 0, rates.Count - 1)];
    }

    /// <summary>Lets go of whatever is held.</summary>
    public void Dispose()
    {
        // A mount must not be left moving.
        Task.Run(ReleaseHeld).Wait(TimeSpan.FromSeconds(2));
        _view?.Dispose();
        _view = null;
    }
}
