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

namespace GS.Mounts.WebUI.Layout;

/// <summary>
/// The language a page was loaded in, for the drawing that a server event starts. Such drawing otherwise runs in the
/// language of the thread that raised the event, and turned the menu's word for Notices into English on a Chinese page.
/// Made with its component, while the page is drawing itself.
/// </summary>
internal sealed class PageLanguage
{
    private readonly CultureInfo _numbers = CultureInfo.CurrentCulture, _words = CultureInfo.CurrentUICulture;

    /// <summary>The work, done in the page's language. To be given to InvokeAsync.</summary>
    public Func<Task> Keeping(Action work) => async () =>
    {
        // Set inside an async method, so that they end with it: the raising thread keeps its own.
        (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (_numbers, _words);
        work();
        await Task.CompletedTask;
    };
}
