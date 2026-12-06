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

/// <summary>A gamepad on the computer the server runs on, read as the names of the buttons held.</summary>
public interface IGamepadDevice
{
    /// <summary>The names of the pads that are connected.</summary>
    IReadOnlyList<string> Devices();

    /// <summary>
    /// The buttons held now, as "Button 1", "Button 2" and "Hat Up", "Hat Right", "Hat Down", "Hat Left"; null if the
    /// pad is not there. The pad is the one named, or the first if none is.
    /// </summary>
    IReadOnlySet<string>? Read(string? device);
}
