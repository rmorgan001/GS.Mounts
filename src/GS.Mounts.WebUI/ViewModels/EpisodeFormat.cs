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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The words of the details of each Amber or Red run.</summary>
public static class EpisodeFormat
{
    /// <summary>A time as seconds under a minute, minutes under an hour, and hours and minutes after.</summary>
    /// <param name="time">The time.</param>
    /// <param name="text">Says a text of the language, given its key and its arguments.</param>
    public static string Span(TimeSpan time, Func<string, object[], string> text) =>
        time < TimeSpan.FromMinutes(1) ? text("EpisodesSeconds", [(int)time.TotalSeconds])
        : time < TimeSpan.FromHours(1) ? text("EpisodesMinutes", [(int)time.TotalMinutes])
        : text("EpisodesHours", [(int)time.TotalHours, time.Minutes]);

    /// <summary>When a run began: the time of day if it was today, and the date with it if not.</summary>
    /// <param name="local">When it began, in the server's local time.</param>
    /// <param name="now">The local time now.</param>
    public static string When(DateTime local, DateTime now) =>
        local.Date == now.Date
            ? local.ToString("HH:mm", CultureInfo.CurrentCulture)
            : local.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
}
