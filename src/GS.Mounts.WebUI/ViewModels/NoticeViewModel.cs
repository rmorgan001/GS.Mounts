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
namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A notification: it shows until closed, and again once it has something else to say.</summary>
public sealed class NoticeViewModel
{
    private object? _about;

    public bool Showing { get; private set; } = true;

    /// <summary>Told what the notification is about each time the page is drawn.</summary>
    public void Show(object? about)
    {
        if (Equals(about, _about)) return;
        _about = about;
        Showing = true;
    }

    public void Close() => Showing = false;
}
