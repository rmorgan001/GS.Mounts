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

/// <summary>Tells the notices of what a page refused or failed to do.</summary>
public static class PageFailures
{
    /// <summary>Reports a page's failures under a mount, or under the server with no slot.</summary>
    public static Action<string> FailuresOf(this IServiceProvider services, int? slot) => message =>
        (services.GetService(typeof(IAlertService)) as IAlertService)?.Failed(slot, message);

    // A report that fails must change nothing for the page.
    internal static void Report(Action<string>? to, string message)
    {
        try
        {
            to?.Invoke(message);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A page's failure could not be reported: {0}", e.Message);
        }
    }
}
