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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>
/// The items of the left menu that can be hidden: their names, their order and the one rule for what shows. Settings is
/// not among them, so it always shows. Hiding is for room only: it keeps nobody out and switches nothing off.
/// </summary>
public static class MenuItems
{
    /// <summary>The names of the items that are not mounts, as the settings file has them. Not translated.</summary>
    public const string Overview = "overview", Sites = "sites", Notices = "notices", Logs = "logs",
        Support = "support", Donation = "donation";

    /// <summary>The name of the Settings item. It is not in <see cref="All"/>, as it cannot be hidden.</summary>
    public const string Settings = "settings";

    /// <summary>The name of a slot's item, such as "mount1".</summary>
    public static string Mount(int slot) => "mount" + slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>Every item that can be hidden, in the menu's order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Overview, .. Enumerable.Range(1, SlotSettings.SlotCount).Select(Mount), Sites, Notices, Logs, Support, Donation
    ];

    /// <summary>
    /// The list hides this item. The letter case of the list's entries is ignored, as a person may type them. The
    /// <paramref name="name"/> must be exactly as in <see cref="All"/>: no other can be hidden.
    /// </summary>
    public static bool IsHidden(IReadOnlyList<string> hidden, string name) =>
        All.Contains(name) && hidden.Any(entry => Same(entry, name));

    /// <summary>
    /// The list with one item shown or hidden, the rest of it as it was. A name not in <see cref="All"/> is not added.
    /// </summary>
    public static IReadOnlyList<string> With(IReadOnlyList<string> hidden, string name, bool shown)
    {
        // Only a hidden item can be shown, and only a shown one hidden: anything else leaves the list as it is.
        if (!All.Contains(name) || IsHidden(hidden, name) != shown) return hidden;
        return shown ? [.. hidden.Where(entry => !Same(entry, name))] : [.. hidden, name];
    }

    /// <summary>
    /// The items the menu shows: those not hidden, and every mount that is connected, hidden or not. A mount whose link
    /// is failing is still connected. No settings hide nothing.
    /// </summary>
    public static IReadOnlySet<string> Shown(ServerSettings? settings, IEnumerable<SlotOverview> mounts)
    {
        var hidden = settings?.HiddenMenuItems ?? [];
        var shown = All.Where(name => !IsHidden(hidden, name)).ToHashSet();
        shown.UnionWith(mounts.Where(m => m.Link != LinkState.Disconnected).Select(m => Mount(m.Slot)));
        return shown;
    }

    // An entry of a file spoiled by hand may be null, which matches nothing.
    private static bool Same(string? entry, string name) =>
        string.Equals(entry, name, StringComparison.OrdinalIgnoreCase);
}
