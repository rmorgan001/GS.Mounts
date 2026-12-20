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
/// Which of the readings the phone's Home page shows, chosen on its Settings page. Every one is shown until it is switched off; what
/// is switched off is kept in the phone's own storage.
/// </summary>
public static class HcShownItems
{
    /// <summary>The readings that can be chosen, in the order the Home page shows them.</summary>
    public static IReadOnlyList<string> All { get; } =
        ["Ra", "Dec", "Az", "Alt", "PierSide", "Axis1", "Axis2", "Clients", "Headroom", "Tracking"];

    /// <summary>Where the phone keeps the choice.</summary>
    public const string StorageKey = "gs-hc-hidden";

    /// <summary>The readings switched off, from what was kept: a comma list; anything that is not a reading is ignored.</summary>
    public static HashSet<string> Hidden(string? kept) =>
        (kept ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => All.Contains(name, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);

    /// <summary>What to keep for the readings switched off, in the order of <see cref="All"/>.</summary>
    public static string Keep(IEnumerable<string> hidden)
    {
        var off = hidden.ToHashSet(StringComparer.Ordinal);
        return string.Join(',', All.Where(off.Contains));
    }
}
