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

    /// <summary>
    /// The user of a page has closed a message on it, and so has read what it said: the notice of it is marked read,
    /// unless the owner has chosen that closing only takes a message off the page. Never throws.
    /// </summary>
    /// <param name="services">The page's services.</param>
    /// <param name="where">The page's address, which names its mount if it is a mount's.</param>
    /// <param name="said">What the message said. Anything but words is nothing a notice tells of.</param>
    public static void Closed(this IServiceProvider services, string? where, object? said)
    {
        if (said is not string words || words.Length == 0) return;
        try
        {
            if ((services.GetService(typeof(AlertPreferences)) as AlertPreferences)?.ClosingReads == false) return;
            (services.GetService(typeof(IAlertService)) as IAlertService)?.FailureRead(MountOf(where), words);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A page's closed message could not be marked read: {0}", e.Message);
        }
    }

    /// <summary>
    /// The level of the notice that tells of a message on a page, or null where none does, so that the message can be
    /// drawn in that notice's colour. Never throws.
    /// </summary>
    /// <param name="services">The page's services.</param>
    /// <param name="where">The page's address, which names its mount if it is a mount's.</param>
    /// <param name="said">What the message says. Anything but words is nothing a notice tells of.</param>
    public static AlertSeverity? LevelOfSaid(this IServiceProvider services, string? where, object? said)
    {
        if (said is not string words || words.Length == 0) return null;
        try
        {
            return (services.GetService(typeof(IAlertService)) as IAlertService)?.LevelOf(MountOf(where), words);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("The level of a page's message could not be told: {0}", e.Message);
            return null;
        }
    }

    /// <summary>The mount whose page an address is, as "mount/2/pec" and "hc/2" are of mount 2, or null.</summary>
    public static int? MountOf(string? where) =>
        where?.Split('/') is ["mount" or "hc", var number, ..] && AlertsViewModel.SlotNamed(number) is > 0 and var slot
            ? slot
            : null;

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
