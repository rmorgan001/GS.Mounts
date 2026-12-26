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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The server's gamepad: which mount it drives, which pad, and each action's button.</summary>
public sealed class GamepadViewModel(
    ISettingsService settings, IGamepadControl control, GS.Mounts.Abstractions.Monitoring.IMonitor? monitor = null)
{
    private void Note(string command, string detail = "") =>
        GS.Mounts.Abstractions.Monitoring.UiLog.Write(monitor, 0, command, detail);

    public static IReadOnlyList<GamepadAction> Actions { get; } = Enum.GetValues<GamepadAction>();

    public bool On => settings.Server.GamepadOn;

    /// <summary>The mount the pad drives, 1 to 6; 0 is none.</summary>
    public int Mount => settings.Server.GamepadMount;

    public string? Device => settings.Server.GamepadDevice;

    public IReadOnlyList<string> Devices => control.Devices;

    public IReadOnlyList<string> Pressed => control.Pressed;

    public GamepadAction? Learning => control.Learning;

    /// <summary>The action that lost its button to the last one learned, or null.</summary>
    public GamepadAction? LostButton => control.LostButton;

    public void SetOn(bool on)
    {
        settings.UpdateServer(s => s with { GamepadOn = on });
        Note("GamepadOn", on ? "on" : "off");
    }

    public void ChooseMount(int mount)
    {
        settings.UpdateServer(s => s with { GamepadMount = mount });
        Note("GamepadMount", mount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void ChooseDevice(string? device)
    {
        settings.UpdateServer(s => s with { GamepadDevice = string.IsNullOrEmpty(device) ? null : device });
        Note("GamepadDevice", string.IsNullOrEmpty(device) ? "any" : device);
    }

    /// <summary>The button an action has, or null.</summary>
    public string? ButtonOf(GamepadAction action) => settings.Server.GamepadButtons.GetValueOrDefault(action.ToString());

    public void Learn(GamepadAction action)
    {
        control.BeginLearn(action);
        Note("GamepadLearn", action.ToString());
    }

    public void CancelLearn()
    {
        // The panel cancels as it closes and as its page goes: only a learn that was under way is logged as ended.
        var learning = control.Learning is not null;
        control.CancelLearn();
        if (learning) Note("GamepadLearnCancelled");
    }

    public void Clear(GamepadAction action)
    {
        settings.UpdateServer(s => s with
        {
            GamepadButtons = s.GamepadButtons.Where(m => m.Key != action.ToString())
                .ToDictionary(m => m.Key, m => m.Value)
        });
        Note("GamepadClear", action.ToString());
    }

    /// <summary>Puts the usual mapping back.</summary>
    public void ResetButtons()
    {
        settings.UpdateServer(s => s with { GamepadButtons = GamepadDefaults.Buttons() });
        Note("GamepadResetButtons");
    }
}
