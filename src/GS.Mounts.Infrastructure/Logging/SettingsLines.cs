using System.Collections;
using System.Globalization;
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// A settings object as GSServer's session log shows its settings: one Server|Server|Information entry per setting,
/// with the method set_Name and the value as the message, which is what the Tools site's logged-settings page reads.
/// </summary>
public static class SettingsLines
{
    /// <summary>Every setting of the object, nested settings named Parent.Child, in the order they are declared.</summary>
    public static IReadOnlyList<LogHeaderLine> Of(object? settings)
    {
        var lines = new List<LogHeaderLine>();
        if (settings is not null) Add(lines, "", settings, 0);
        return lines;
    }

    private static void Add(List<LogHeaderLine> lines, string prefix, object value, int depth)
    {
        foreach (var property in value.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead) continue;
            object? item;
            try { item = property.GetValue(value); }
            catch (Exception) { continue; }
            var name = prefix + property.Name;
            if (item is not null && depth < 4 && IsGroup(item))
            {
                Add(lines, name + ".", item, depth + 1);
                continue;
            }
            lines.Add(new LogHeaderLine(MonitorDevice.Server, MonitorCategory.Server, "set_" + name, Text(item)));
        }
    }

    // A nested settings record; strings, numbers, enums, dates and lists are values.
    private static bool IsGroup(object item) =>
        item is not (string or IEnumerable or Enum or DateTime or DateTimeOffset or TimeSpan or Guid)
        && !item.GetType().IsPrimitive && !item.GetType().IsValueType
        && item.GetType().Namespace?.StartsWith("GS.Mounts", StringComparison.Ordinal) == true;

    private static string Text(object? item) => item switch
    {
        null => "",
        string s => s,
        IEnumerable list => string.Join(", ", list.Cast<object?>().Select(Text)),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => item.ToString() ?? ""
    };
}
