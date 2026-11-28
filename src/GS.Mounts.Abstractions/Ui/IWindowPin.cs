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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>
/// Keeps a browser window above all others. A page cannot do that itself, so the server does, which works only for a
/// browser on its own computer and desktop.
/// </summary>
public interface IWindowPin
{
    /// <summary>This computer can do it.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Puts the window whose caption holds the text on top. Returns the window, or zero if none was found or changed.
    /// </summary>
    Task<nint> FindAndPinAsync(string title);

    /// <summary>Puts a window found earlier on top, or lets it go. False if it is no longer there.</summary>
    bool Pin(nint window, bool onTop);
}
