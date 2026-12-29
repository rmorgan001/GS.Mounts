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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>A park position as a list offers it.</summary>
/// <param name="Name">Its name: <see cref="DefaultPark.Name"/> for the built-in one.</param>
/// <param name="Position">Its axis angles; null for the built-in one of a fork whose latitude is not known.</param>
public sealed record ParkChoice(string Name, AxisPosition? Position);

/// <summary>
/// The built-in park position, Default. It is worked out for the mount and never saved, so its name is reserved:
/// <see cref="ParkSettings.Name"/> null stands for it, and a limit or the watchdog holds <see cref="Name"/>. A position
/// that was saved under that name before it was reserved is given a number, "Default1" and so on.
/// </summary>
public static class DefaultPark
{
    /// <summary>Its name, the same in every language.</summary>
    public const string Name = "Default";

    /// <summary>The name is the reserved one, in any letter case and with any spaces round it.</summary>
    public static bool Is(string? name) =>
        name is not null && name.AsSpan().Trim().Equals(Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>What <see cref="ParkSettings.Name"/> holds for a name that was chosen: null for Default.</summary>
    public static string? Stored(string? name) => Is(name) ? null : name;

    /// <summary>
    /// The name of the position the mount parks at: the chosen one if it is saved, otherwise Default. Not for a wizard's
    /// draft, where "Home" may be chosen before it is saved. It is for settings already read and checked.
    /// </summary>
    public static string NameOf(ParkSettings park) =>
        park.Name is { } name && park.Positions.Any(p => p.Name == name) ? name : Name;

    /// <summary>
    /// The position a park name stands for: Default's own for the reserved name, otherwise the saved position of exactly
    /// that name. Null when there is none, and for no name: what that stands for is the caller's to say.
    /// It is for settings already read and checked.
    /// </summary>
    /// <param name="park">The slot's park positions.</param>
    /// <param name="name">The name to look up.</param>
    /// <param name="usual">Default's own position for the mount, or null when it is not known.</param>
    public static AxisPosition? Find(ParkSettings park, string? name, AxisPosition? usual) =>
        Is(name) ? usual : park.Positions.FirstOrDefault(p => p.Name == name)?.Position;

    /// <summary>"Default" and the lowest number from 1 that is not taken, letter case ignored.</summary>
    public static string NextName(IEnumerable<string> taken)
    {
        var names = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var number = 1; ; number++)
        {
            var name = Name + number.ToString(CultureInfo.InvariantCulture);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>
    /// Where it is for a kind of mount at a latitude. Only a fork's depends on the latitude: null for one without.
    /// </summary>
    public static AxisPosition? Position(AlignmentMode mode, double? latitude) =>
        mode == AlignmentMode.Polar && latitude is null
            ? null
            : DefaultPositions.Park(new AxisGeometry(new GeometryOptions(mode, latitude ?? 0)));

    /// <summary>Where it is for a slot's mount; null for a slot with none, and for a fork with no latitude.</summary>
    public static AxisPosition? PositionOf(SlotSettings slot, double? latitude) =>
        slot.IsConfigured ? Position(HemisphereTurn.ModeOf(slot), latitude) : null;

    /// <summary>
    /// The positions to choose from: Default first, then the saved ones in their order. It is for settings already read
    /// and checked.
    /// </summary>
    /// <param name="saved">The saved positions.</param>
    /// <param name="usual">Default's own position for the mount, or null when it is not known.</param>
    public static IReadOnlyList<ParkChoice> Choices(IReadOnlyList<ParkPosition> saved, AxisPosition? usual) =>
        [new ParkChoice(Name, usual), .. saved.Select(p => new ParkChoice(p.Name, p.Position))];

    /// <summary>
    /// The name each position is to have, in the same order: its own, unless that is the reserved one, which becomes
    /// "Default" and a number. An entry or a name that a file left null gives an empty one.
    /// </summary>
    /// <param name="positions">The positions, as they are named now.</param>
    /// <param name="onto">
    /// The positions of the mount they are to be added to. A numbered Default of its own at the same place gives its
    /// name, as the mount spells it, so that the same import twice adds nothing; the other numbers it has are left to
    /// it.
    /// </param>
    public static IReadOnlyList<string> Renamed(
        IReadOnlyList<ParkPosition> positions, IReadOnlyList<ParkPosition>? onto = null)
    {
        // A file may hold null for an entry or its name, here and in Settle.
        string[] names = [.. positions.Select(p => p?.Name ?? "")];
        var taken = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        ParkPosition[] own = [.. (onto ?? []).Where(p => p?.Name is not null)];
        for (var i = 0; i < names.Length; i++)
        {
            if (!Is(names[i])) continue;
            var at = positions[i].Position;
            var same = own.FirstOrDefault(
                p => Numbered(p.Name) && Same(p.Position, at) && !taken.Contains(p.Name));
            names[i] = same?.Name ?? NextName(taken.Concat(own.Select(p => p.Name)));
            taken.Add(names[i]);
        }
        return names;
    }

    /// <summary>
    /// The slot with no saved position under the reserved name (<see cref="Renamed"/>). What named one follows it, by
    /// its exact spelling and the first match, which is how a position is found. A reserved name that matches none is
    /// the built-in Default. All else is as it was, the parked state above all, and a slot with nothing to change
    /// comes back as the same object.
    /// </summary>
    /// <param name="slot">The slot, in which a file may have left null what is not to be null.</param>
    /// <param name="onto">The positions of the mount that the slot's are to be added to.</param>
    public static SlotSettings Settle(SlotSettings slot, IReadOnlyList<ParkPosition>? onto = null)
    {
        IReadOnlyList<ParkPosition> positions = slot.Park?.Positions ?? [];
        var names = Renamed(positions, onto);

        string? Follow(string? name, string? builtIn)
        {
            if (!Is(name)) return name;
            for (var i = 0; i < names.Count; i++)
                if (positions[i]?.Name == name)
                    return names[i];
            return builtIn;
        }

        if (slot.Park is { } park)
        {
            if (positions.Any(p => Is(p?.Name)))
            {
                park = park with
                {
                    Positions = [.. positions.Select((p, i) => Is(p?.Name) ? p! with { Name = names[i] } : p!)]
                };
            }
            var chosen = Follow(park.Name, null);
            if (chosen != park.Name) park = park with { Name = chosen };
            if (!ReferenceEquals(park, slot.Park)) slot = slot with { Park = park };
        }
        if (slot.LimitActions is { } actions)
        {
            var (meridian, horizon) = (Follow(actions.MeridianPark, Name), Follow(actions.HorizonPark, Name));
            if (meridian != actions.MeridianPark || horizon != actions.HorizonPark)
                slot = slot with { LimitActions = actions with { MeridianPark = meridian, HorizonPark = horizon } };
        }
        if (slot.Watchdog is { } watchdog)
        {
            var parkAt = Follow(watchdog.ParkName, Name);
            if (parkAt != watchdog.ParkName) slot = slot with { Watchdog = watchdog with { ParkName = parkAt } };
        }
        return slot;
    }

    // "Default" and a number.
    private static bool Numbered(string name) =>
        name.Length > Name.Length && name.StartsWith(Name, StringComparison.OrdinalIgnoreCase)
        && name.AsSpan(Name.Length).IndexOfAnyExceptInRange('0', '9') < 0;

    // The same place, to a hundredth of a degree; a full turn apart is the same.
    private static bool Same(AxisPosition a, AxisPosition b)
    {
        static bool Near(double a, double b) => Math.Abs(Angles.Normalize180(a - b)) < 0.01;
        return Near(a.Axis1Degrees, b.Axis1Degrees) && Near(a.Axis2Degrees, b.Axis2Degrees);
    }
}
