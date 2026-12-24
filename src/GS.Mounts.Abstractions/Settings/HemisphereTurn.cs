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
using System.Text.Json.Nodes;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>
/// Park and home positions are axis angles, and mean another pose of the mount on the other side of the equator. Turned
/// so that it stands as it did against the pole.
/// </summary>
public static class HemisphereTurn
{
    /// <summary>The alignment a slot's driver settings name; German equatorial when they name none.</summary>
    public static AlignmentMode ModeOf(SlotSettings slot) =>
        slot.DriverSettings["mountType"] is JsonValue value && value.TryGetValue<string>(out var name)
        && Enum.TryParse<AlignmentMode>(name, true, out var mode)
            ? mode
            : AlignmentMode.GermanPolar;

    /// <summary>
    /// A slot moved to another latitude: what was at home stays at home, and across the equator the other positions are
    /// turned.
    /// </summary>
    public static SlotSettings Move(SlotSettings slot, double from, double to, bool mirrored)
    {
        var mode = ModeOf(slot);
        if (mode == AlignmentMode.AltAz || from == to) return slot;
        AxisGeometry At(double latitude) =>
            new(new GeometryOptions(mode, latitude) { NorthernDeclinationMirrored = mirrored });
        var (before, after) = (At(from), At(to));
        var across = from < 0 != to < 0;
        static double Within(double a) => a > 360 ? a - 360 : a < -360 ? a + 360 : a;
        AxisPosition Turned(AxisPosition p)
        {
            if (!across) return p;
            var turned = after.AppToMount(before.AppFromMount(p));
            return new(Within(turned.Axis1Degrees), Within(turned.Axis2Degrees));
        }
        AxisPosition? home = slot.HomePosition is null ? DefaultPositions.Home(before) : null;
        bool AtHome(AxisPosition p) => home is { } was && Math.Abs(p.Axis1Degrees - was.Axis1Degrees) < 0.01
                                       && Math.Abs(p.Axis2Degrees - was.Axis2Degrees) < 0.01;
        return slot with
        {
            Park = slot.Park with
            {
                Positions =
                [
                    .. slot.Park.Positions.Select(p =>
                        p with { Position = AtHome(p.Position) ? DefaultPositions.Home(after) : Turned(p.Position) })
                ]
            },
            HomePosition = slot.HomePosition is { } own ? Turned(own) : null
        };
    }

    /// <summary>
    /// The slot with its positions right for a latitude: turned if they were made for the other hemisphere, and noted
    /// as made for this one.
    /// </summary>
    public static SlotSettings Follow(SlotSettings slot, double latitude, bool mirrored)
    {
        var south = latitude < 0;
        if (slot.Park.South == south) return slot;
        var moved = slot;
        if (slot.Park.South is { } was)
        {
            // Only which side of the equator it was is known, which is all an equatorial mount's angles depend on.
            var size = Math.Max(Math.Abs(latitude), 1);
            moved = Move(slot, was ? -size : size, latitude, mirrored);
        }
        return moved with { Park = moved.Park with { South = south } };
    }
}
