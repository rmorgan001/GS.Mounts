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
using Microsoft.AspNetCore.Components;

namespace GS.Mounts.WebUI.Layout;

/// <summary>The notifications a window's pages have to show, gathered for the foot of the window.</summary>
public sealed class NoticeBoard
{
    private readonly List<Notice> _notices = [];

    /// <summary>One has come or gone, or says something else.</summary>
    public event Action? Changed;

    /// <summary>In the order they came.</summary>
    public IReadOnlyList<Notice> Notices => _notices;

    internal void Put(Notice notice)
    {
        if (!_notices.Contains(notice)) _notices.Add(notice);
        Changed?.Invoke();
    }

    internal void Remove(Notice notice)
    {
        if (_notices.Remove(notice)) Changed?.Invoke();
    }
}
