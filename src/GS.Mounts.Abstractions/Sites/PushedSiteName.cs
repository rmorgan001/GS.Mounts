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
using System.Text.RegularExpressions;

namespace GS.Mounts.Abstractions.Sites;

/// <summary>The name a mount's own copy of a site gets when a program writes it.</summary>
public static partial class PushedSiteName
{
    /// <summary>
    /// The name for a push at this time, by the clock the time is given in: month, day, then the 24-hour time, the
    /// same in every language and region.
    /// </summary>
    public static string Of(DateTimeOffset local) =>
        $"Site ({local.ToString("MM-dd HH-mm-ss", CultureInfo.InvariantCulture)})";

    /// <summary>Whether a name is one <see cref="Of"/> gives, with nothing added to it.</summary>
    public static bool Is(string? name) => name is not null && Form().IsMatch(name);

    /// <summary>
    /// The name if it is not taken, and otherwise with the lowest number from 2 after it that is free. Names are
    /// compared without regard to letter case, as saved sites are.
    /// </summary>
    public static string Unused(string name, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name;
        for (var i = 2; used.Contains(candidate); i++) candidate = $"{name} ({i})";
        return candidate;
    }

    [GeneratedRegex(@"^Site \([0-9]{2}-[0-9]{2} [0-9]{2}-[0-9]{2}-[0-9]{2}\)\z")]
    private static partial Regex Form();
}
