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

namespace GS.Mounts.Abstractions.Updates;

/// <summary>A release's notes made plain text. They come from the network, so they are only ever shown as text.</summary>
public static partial class ReleaseNotes
{
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(\*\*|__)(.+?)\1")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\w*])([*_])([^*_\s][^*_]*?)\1(?![\w*])")]
    private static partial Regex Italic();

    [GeneratedRegex(@"`([^`]*)`")]
    private static partial Regex Code();

    // The notes are anyone's to write: no more of them than this is looked at, or shown.
    private const int MostLine = 500, MostShown = 1500;

    /// <summary>The first lines of the notes without their Markdown, a list item's mark made a bullet.</summary>
    /// <param name="notes">The notes as published.</param>
    /// <param name="lines">How many lines to keep.</param>
    /// <returns>The text, and whether there was more than it holds.</returns>
    public static (string Text, bool More) Plain(string? notes, int lines = 10)
    {
        if (string.IsNullOrWhiteSpace(notes)) return ("", false);
        var kept = new List<string>();
        var cut = false;
        foreach (var raw in notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (kept.Count > lines) break;
            if (line.Length > MostLine) (line, cut) = (line[..MostLine] + "…", true);
            line = Regex.Replace(line, @"^(#{1,6}\s+|>\s?)", "");
            line = Regex.Replace(line, @"^[-*+]\s+", "• ");
            line = Link().Replace(line, "$1");
            line = Code().Replace(line, "$1");
            line = Bold().Replace(line, "$2");
            line = Italic().Replace(line, "$2");
            kept.Add(line.Trim());
        }
        var text = string.Join('\n', kept.Take(lines));
        if (text.Length > MostShown) (text, cut) = (text[..MostShown] + "…", true);
        return (text, cut || kept.Count > lines);
    }
}
