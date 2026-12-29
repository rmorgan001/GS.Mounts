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
namespace GS.Mounts.Abstractions;

/// <summary>
/// How a slot is named everywhere (spec section 13.1): its name in the ASCOM Chooser, its ProgId, and a line saying
/// what it is. Registration with COM and the ASCOM Profile uses the same, so the three always agree.
/// </summary>
public static class SlotLabel
{
    /// <summary>
    /// The start of a telescope's ProgId; the slot number follows. The device type ends it, as ASCOM's tools expect.
    /// </summary>
    public const string ProgIdStart = "ASCOM.GS.Mount";

    /// <summary>The end of a telescope's ProgId.</summary>
    public const string ProgIdEnd = ".Telescope";

    private const string ChooserPrefix = "GS Mount ";

    /// <summary>What the Chooser calls a slot. Nothing the user sets changes it.</summary>
    public static string ChooserName(int slot) => ChooserPrefix + slot;

    /// <summary>The ProgId of a slot's telescope driver.</summary>
    public static string ProgId(int slot) => ProgIdStart + slot + ProgIdEnd;

    /// <summary>The ProgId of a slot's mount API.</summary>
    public static string ApiProgId(int slot) => $"GS.Mount{slot}.MountApi";

    /// <summary>The name builds before 2026-12-01 gave it, which ConformU refuses; removed when registering.</summary>
    public static string EarlierProgId(int slot) => $"ASCOM.GS.Mounts.Telescope{slot}";

    /// <summary>The name those builds gave a slot's mount API; removed when registering.</summary>
    public static string EarlierApiProgId(int slot) => $"GS.Mounts.MountApi{slot}";

    /// <summary>
    /// The name the user gave a slot's mount, or null if it has none. "Mount n", which earlier builds saved for a
    /// mount with no name, is none.
    /// </summary>
    public static string? OwnName(int slot, string? displayName)
    {
        var name = displayName?.Trim();
        return string.IsNullOrEmpty(name) || name == $"Mount {slot}" || name == ChooserName(slot) ? null : name;
    }

    /// <summary>
    /// A mount's title: <paramref name="mount"/>, the words it is called by, then the name the user gave it, if any.
    /// </summary>
    public static string Titled(string mount, int slot, string? displayName) =>
        OwnName(slot, displayName) is { } own ? $"{mount}: {own}" : mount;

    /// <summary>The mount's name, driver and port, or the words for a slot with no driver.</summary>
    public static string Details(int slot, string? displayName, string? driver, string? port, string notConfigured) =>
        driver is null
            ? notConfigured
            : string.Join(" · ",
                new[] { OwnName(slot, displayName), driver, port }.Where(part => !string.IsNullOrWhiteSpace(part)));
}
