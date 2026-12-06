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
namespace GS.Mounts.Abstractions.Gamepad;

/// <summary>What the pages ask of the server's gamepad: which buttons are down, and learning a mapping.</summary>
public interface IGamepadControl
{
    /// <summary>The pads connected.</summary>
    IReadOnlyList<string> Devices { get; }

    /// <summary>The buttons held now.</summary>
    IReadOnlyList<string> Pressed { get; }

    /// <summary>The action waiting for a button to be pressed, or null.</summary>
    GamepadAction? Learning { get; }

    /// <summary>The action that lost its button to the last one learned, or null.</summary>
    GamepadAction? LostButton { get; }

    /// <summary>The next button pressed becomes the action's.</summary>
    void BeginLearn(GamepadAction action);

    /// <summary>Stops waiting for a button.</summary>
    void CancelLearn();
}
