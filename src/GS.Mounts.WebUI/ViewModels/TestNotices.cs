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
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// Notices made on request, one of each kind a page shows, to try how they show and how they close. A developer's
/// tool: nothing has gone wrong when it is used.
/// </summary>
public static class TestNotices
{
    /// <summary>The category of each.</summary>
    public const string Category = "Test";

    // One for the run, so that each is new however many pages make them: a repeat of one unread would only be counted.
    private static int _made;

    /// <summary>
    /// Makes a critical notice, an error and a warning, all of the server and each new, and gives the words of a
    /// message for the page to show at its foot and to tell the notices of, as it does a failure of its own.
    /// </summary>
    public static string Make(IAlertService alerts)
    {
        Note(alerts, AlertSeverity.Critical,
            "a critical notice. It stays in the corner of the page until it is closed.");
        Note(alerts, AlertSeverity.Error, "an error. It shows in the corner of the page for 15 seconds.");
        Note(alerts, AlertSeverity.Warning,
            "a warning. It shows in the corner only if warnings are shown as pop-up messages.");
        return $"Test notice {Interlocked.Increment(ref _made)}: a message on the page. It stays until it is closed.";
    }

    private static void Note(IAlertService alerts, AlertSeverity severity, string what)
    {
        var number = Interlocked.Increment(ref _made);
        alerts.Note(AlertCatalog.Test(number), severity, null, Category, $"Test notice {number}: {what}");
    }
}
