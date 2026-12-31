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

/// <summary>
/// A notification: it shows until closed, and again once it has something else to say. One with a name is remembered
/// as closed by the window, so that it stays closed when its page is left and come back to.
/// </summary>
/// <param name="read">Those the window's user has closed; without it only the page remembers.</param>
public sealed class NoticeViewModel(ClosedNotices? read = null)
{
    private object? _about;
    private string? _of;
    private string? _where;
    private bool _told;

    public bool Showing { get; private set; } = true;

    /// <summary>Told what the notification is about each time the page is drawn.</summary>
    public void Show(object? about) => Show(about, null, null);

    /// <summary>Told what the notification is about each time the page is drawn.</summary>
    /// <param name="about">What it says, if that can change.</param>
    /// <param name="of">The name it is remembered by, or null to be remembered only by its page.</param>
    /// <param name="where">The address of the page in view.</param>
    public void Show(object? about, string? of, string? where)
    {
        _where = where;
        if (_told && Equals(about, _about) && of == _of) return;
        _told = true;
        _about = about;
        _of = of;
        Showing = of is null || read?.Has(of, about) != true;
        // Something else to say ends the memory of what was closed: the old said again is news as well.
        if (Showing && of is not null) read?.Forget(of);
    }

    public void Close()
    {
        Showing = false;
        if (_of is not null) read?.Add(_of, _about);
    }

    /// <summary>
    /// Its time is up. Nobody closed it, so it is not remembered: the page come back to says it again, for its time.
    /// </summary>
    public void Pass() => Showing = false;

    /// <summary>
    /// It is no longer drawn. Taken off a page that stays, its reason has gone, and the reason come again is news.
    /// Gone with a page that was left, it is still closed when the page is come back to.
    /// </summary>
    /// <param name="where">The address of the page in view now.</param>
    public void Gone(string? where)
    {
        if (_of is not null && where == _where) read?.Forget(_of);
    }
}

/// <summary>The named notifications a window's user has closed: one for each window, kept while it is open.</summary>
public sealed class ClosedNotices
{
    // By name, what each said when it was closed.
    private readonly Dictionary<string, object?> _closed = [];

    public bool Has(string of, object? about) => _closed.TryGetValue(of, out var said) && Equals(said, about);

    public void Add(string of, object? about) => _closed[of] = about;

    public void Forget(string of) => _closed.Remove(of);
}
