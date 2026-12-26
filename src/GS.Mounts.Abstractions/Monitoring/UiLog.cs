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
using System.Collections;
using System.Reflection;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>
/// What the user did at the pages, as the session log keeps it: device Ui, category Interface, type Information, and
/// the entry's method "Execute" with the command's name first, as the mount panel writes its own. Never put a secret or
/// a value that might be one in a detail: say that it was set, not what it was set to.
/// </summary>
public static class UiLog
{
    /// <summary>Writes one user action. A slot of 0 is the server's.</summary>
    public static void Write(IMonitor? monitor, int slot, string command, string detail = "") =>
        monitor?.Log(MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Information, slot,
            detail.Length == 0 ? command : $"{command}|{detail}", "Execute");

    /// <summary>
    /// Writes what the user only looked at or how a control was held: device Ui, category Interface, type Data, so that it
    /// is gathered only while the monitor runs or writes its own log, and the session log is left as it was.
    /// </summary>
    public static void Data(IMonitor? monitor, int slot, string what, string detail = "")
    {
        if (monitor is null || !monitor.Wants(MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Data)) return;
        monitor.Log(MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Data, slot,
            detail.Length == 0 ? what : $"{what}|{detail}", "View");
    }

    /// <summary>
    /// The names of the settings that a change altered, such as "Polar,Site", for a detail that says what was saved
    /// without saying the values. Lists are compared by what they hold.
    /// </summary>
    public static string Changed<T>(T before, T after) where T : class
    {
        var names = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.CanRead && !Same(p.GetValue(before), p.GetValue(after)))
            .Select(p => p.Name);
        return string.Join(',', names);
    }

    private static bool Same(object? a, object? b)
    {
        if (Equals(a, b)) return true;
        if (a is null || b is null || a is string || b is string) return false;
        // Before the kinds are compared: a list read from the settings file is an array, and the same list built
        // by a page is of another kind.
        if (a is IEnumerable x && b is IEnumerable y)
        {
            var left = x.Cast<object?>().ToList();
            var right = y.Cast<object?>().ToList();
            return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));
        }
        if (a.GetType() != b.GetType()) return false;
        // A record that holds a list is not equal to its copy by Equals: compare what it holds.
        var type = a.GetType();
        return !type.IsPrimitive && !type.IsEnum && type.Namespace?.StartsWith("GS.Mounts", StringComparison.Ordinal) == true
               && type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                   .Where(p => p.GetIndexParameters().Length == 0 && p.CanRead)
                   .All(p => Same(p.GetValue(a), p.GetValue(b)));
    }
}
