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
namespace GS.Mounts.WebUI.Layout;

/// <summary>The tab chosen on the Notices page of a window, for the badge in its top bar.</summary>
public sealed class ChosenTab
{
    private int? _slot;

    /// <summary>Another tab, or none.</summary>
    public event Action? Changed;

    /// <summary>The mount of the tab, 0 for the server's, or null while the window shows no Notices page.</summary>
    public int? Slot
    {
        get => _slot;
        set
        {
            if (value == _slot) return;
            _slot = value;
            Changed?.Invoke();
        }
    }
}
