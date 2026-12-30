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
/// so that it stands as it did against the pole. A fork's home is level toward the equator, so it depends on the
/// latitude itself: the latitude a fork's positions were made for is noted too, and one at home is kept at home.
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
    /// A fork's park positions that are its usual home or park as versions before 0.1.10 worked them out between the
    /// equator and about 10 degrees north: the same place in the sky reached through the pole, which is outside a
    /// fork's travel. Each with the usual position of now that it stands for. One is known by its angles, to a
    /// hundredth of a degree, at the latitude the positions were made for; any other position is one somebody chose.
    /// </summary>
    public static IReadOnlyList<(ParkPosition Was, AxisPosition Now)> ThroughThePole(SlotSettings slot, double latitude)
    {
        if (ModeOf(slot) != AlignmentMode.Polar) return [];
        var fork = new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, latitude));
        // A mount with a home of its own has no usual home for a position to be at, as when its positions are moved.
        var home = slot.HomePosition is null ? DefaultPositions.EarlierHome(fork) : null;
        var park = DefaultPositions.EarlierPark(fork);
        if (home is null && park is null) return [];
        AxisPosition? Now(AxisPosition p) =>
            home is { } wasHome && Near(p, wasHome) ? DefaultPositions.Home(fork)
            : park is { } wasPark && Near(p, wasPark) ? DefaultPositions.Park(fork)
            : null;
        return [.. slot.Park.Positions.Select(p => (Was: p, Now: Now(p.Position))).Where(p => p.Now is not null)
            .Select(p => (p.Was, p.Now!.Value))];
    }

    /// <summary>
    /// The slot with those positions as the usual ones of now. Whoever saves it sees first that its mount is not
    /// parked at one of them: a parked mount stands at the angles it was parked at.
    /// </summary>
    public static SlotSettings OffThePole(SlotSettings slot, double latitude)
    {
        var found = ThroughThePole(slot, latitude);
        if (found.Count == 0) return slot;
        AxisPosition Now(ParkPosition p) =>
            found.FirstOrDefault(f => ReferenceEquals(f.Was, p)) is { Was: not null } one ? one.Now : p.Position;
        return slot with
        {
            Park = slot.Park with { Positions = [.. slot.Park.Positions.Select(p => p with { Position = Now(p) })] }
        };
    }

    /// <summary>The same position, to a hundredth of a degree on each axis.</summary>
    public static bool Near(AxisPosition a, AxisPosition b) =>
        Math.Abs(a.Axis1Degrees - b.Axis1Degrees) < 0.01 && Math.Abs(a.Axis2Degrees - b.Axis2Degrees) < 0.01;

    /// <summary>
    /// A slot moved to another latitude: what was at home stays at home, and across the equator the other positions are
    /// turned. A fork's usual home or park as an earlier version worked it out is the usual one all the same, and is
    /// put right first (<see cref="OffThePole"/>).
    /// </summary>
    public static SlotSettings Move(SlotSettings slot, double from, double to, bool mirrored)
    {
        var mode = ModeOf(slot);
        if (mode == AlignmentMode.AltAz || from == to) return slot;
        slot = OffThePole(slot, from);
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
        bool AtHome(AxisPosition p) => home is { } was && Near(p, was);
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
    /// The latitude a fork's positions were made for, if it is noted and lies on the side of the equator that is noted;
    /// null for any other mount.
    /// </summary>
    public static double? MadeAt(SlotSettings slot) =>
        ModeOf(slot) == AlignmentMode.Polar && slot.Park is { Latitude: { } at, South: { } south } && at < 0 == south
            ? at
            : null;

    /// <summary>
    /// A latitude to take a slot's positions as made for, when it stands at another: the one noted for a fork;
    /// otherwise the latitude it stands at, or the same distance the other side of the equator if its positions are
    /// noted as made there, which is all an equatorial mount's angles depend on.
    /// </summary>
    public static double MadeFor(SlotSettings slot, double latitude)
    {
        if (MadeAt(slot) is { } at) return at;
        if (slot.Park.South is not { } was || was == latitude < 0) return latitude;
        var size = Math.Max(Math.Abs(latitude), 1);
        return was ? -size : size;
    }

    /// <summary>
    /// The slot's positions are not noted as made for this latitude, or one of a fork's is still as an earlier version
    /// worked the usual one out (<see cref="ThroughThePole"/>), so <see cref="Follow"/> would change it.
    /// </summary>
    public static bool Owed(SlotSettings slot, double latitude) =>
        Unnoted(slot, latitude) || ThroughThePole(slot, MadeFor(slot, latitude)).Count > 0;

    private static bool Unnoted(SlotSettings slot, double latitude) =>
        slot.Park.South != latitude < 0
        || (ModeOf(slot) == AlignmentMode.Polar && slot.Park.Latitude != latitude);

    /// <summary>
    /// The slot with what is not yet noted of its positions taken to be as the latitude it stands at: the side of the
    /// equator, and for a fork on that side the latitude. For a file that does not say, before a site can be changed.
    /// </summary>
    public static SlotSettings Noted(SlotSettings slot, double latitude)
    {
        var south = slot.Park.South ?? latitude < 0;
        var at = slot.Park.Latitude
                 ?? (ModeOf(slot) == AlignmentMode.Polar && south == latitude < 0 ? latitude : (double?)null);
        return south == slot.Park.South && at == slot.Park.Latitude
            ? slot
            : slot with { Park = slot.Park with { South = south, Latitude = at } };
    }

    /// <summary>
    /// The slot with its positions right for a latitude: turned if they were made for the other hemisphere, a fork's
    /// park position at home moved to the home of this latitude, one that is still as an earlier version worked the
    /// usual one out put right, and all noted as made for it.
    /// </summary>
    public static SlotSettings Follow(SlotSettings slot, double latitude, bool mirrored)
    {
        if (!Owed(slot, latitude)) return slot;
        var made = MadeFor(slot, latitude);
        var right = OffThePole(slot, made);
        // With no side of the equator noted there is nothing to say where they were made.
        return Marked(right.Park.South is null ? right : Move(right, made, latitude, mirrored), latitude);
    }

    // The slot with its positions noted as made for a latitude.
    private static SlotSettings Marked(SlotSettings slot, double latitude) => slot with
    {
        Park = slot.Park with
        {
            South = latitude < 0,
            Latitude = ModeOf(slot) == AlignmentMode.Polar ? latitude : slot.Park.Latitude
        }
    };

    /// <summary>
    /// A saved slot that is given positions made for the latitude it stands at, and those positions as they are saved
    /// with it. A turn the slot owes stays owed: its mount may be connected, and keeps its angles until it next
    /// connects, or parked, and stands where it was parked. So its own positions and what is noted of them are left,
    /// and the new ones are turned back to what is noted, for the turn to take them all together when it is made. With
    /// nothing owed, or no side of the equator noted, the slot is only noted as made for where it stands: a position
    /// of its own that is still as an earlier version worked the usual one out may be the one its mount is parked at,
    /// and is left for the connection too.
    /// </summary>
    public static (SlotSettings Slot, IReadOnlyList<ParkPosition> Positions) Taking(
        SlotSettings slot, IReadOnlyList<ParkPosition> positions, double latitude, bool mirrored)
    {
        var made = MadeFor(slot, latitude);
        if (made == latitude) return (Unnoted(slot, latitude) ? Marked(slot, latitude) : slot, positions);
        var back = Move(slot with { Park = slot.Park with { Positions = positions } }, latitude, made, mirrored);
        return (slot, back.Park.Positions);
    }
}
