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
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// Stay on top where the page is in the desktop window: that window is told, and puts itself on top. There is nothing
/// to find, so no title is looked for.
/// </summary>
/// <param name="tell">Tells the window whether to be on top.</param>
public sealed class HostPin(Action<bool> tell) : IWindowPin
{
    public bool IsSupported => true;

    public Task<nint> FindAndPinAsync(string title)
    {
        tell(true);
        return Task.FromResult((nint)1);
    }

    public bool Pin(nint window, bool onTop)
    {
        tell(onTop);
        return true;
    }
}
