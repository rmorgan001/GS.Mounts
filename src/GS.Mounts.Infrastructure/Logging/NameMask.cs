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
using System.Text.RegularExpressions;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// Hides the names of the user, the computer and the domain in what may leave the computer: the account of the
/// computer, the start of a session log, and the logs as a support package holds them. A name masked already is
/// left as it is.
/// </summary>
public static partial class NameMask
{
    /// <summary>The first and last letters of a name, with stars between.</summary>
    public static string Mask(string text) =>
        text.Length < 3 ? text : text[0] + new string('*', text.Length - 2) + text[^1];

    /// <summary>An account as Windows names it, COMPUTER\user, with each part masked.</summary>
    public static string Account(string name) => string.Join('\\', name.Split('\\').Select(Mask));

    /// <summary>
    /// A path, or any text, with the name after each \Users\ masked: with either stroke, and with the strokes doubled
    /// as a file of JSON has them.
    /// </summary>
    public static string Path(string text) => UserFolder().Replace(text, found => Mask(found.Value));

    // The name ends at the next stroke, at a character no folder's name may hold, or with the text.
    [GeneratedRegex("""(?<=[\\/]Users(?:\\\\|[\\/]))[^\\/:*?"<>|\r\n]+""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserFolder();
}
