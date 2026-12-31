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
namespace GS.Mounts.Core.Domain;

/// <summary>
/// The words of every message about a limit. East and west are those of the two hour angle limits in the settings, so
/// that a message names the setting to look at.
/// </summary>
public static class LimitWords
{
    /// <summary>What the limit is called, to go before the word "limit".</summary>
    public static string Name(LimitKind kind) => kind switch
    {
        LimitKind.Horizon => "horizon",
        LimitKind.HourAngleEast => "east hour angle",
        LimitKind.HourAngleWest => "west hour angle",
        LimitKind.Axis1 => "axis 1",
        LimitKind.Axis2 => "axis 2",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown limit")
    };

    /// <summary>The fault of a mount stopped past the limit.</summary>
    public static string Passed(LimitKind kind) => $"The {Name(kind)} limit was passed; the mount was stopped";

    /// <summary>The notice of a mount that the limit sends to a park position.</summary>
    /// <param name="kind">The limit.</param>
    /// <param name="park">The name of the position.</param>
    public static string Parking(LimitKind kind, string park) =>
        $"The {Name(kind)} limit was reached; parking at {park}";

    /// <summary>Why a pulse that would end further past the limit is refused.</summary>
    public static string PulseRefused(LimitKind kind) => $"The pulse would pass the {Name(kind)} limit";

    /// <summary>Why a move by rate that would go further past a limit already passed is refused.</summary>
    public static string MoveRefused(LimitKind kind) => $"The move would go further past the {Name(kind)} limit";

    /// <summary>Why a slew or a move is refused.</summary>
    /// <param name="kind">The limit its target is outside; null where no one limit is the reason.</param>
    public static string Unreachable(LimitKind? kind) => $"The target is outside {TheLimit(kind)}";

    /// <summary>Why a slew under way ends short of a target that has moved out of reach.</summary>
    /// <param name="kind">The limit the target has passed; null where no one limit is the reason.</param>
    public static string Left(LimitKind? kind) => $"The target left {TheLimit(kind)}";

    /// <summary>Why a flip is refused.</summary>
    /// <param name="side">The side of the pier asked for.</param>
    /// <param name="kind">The limit the mount is outside; null where no one limit is the reason.</param>
    public static string FlipRefused(PierSide side, LimitKind? kind) =>
        $"SideOfPier: {side} is outside {TheLimit(kind)}";

    private static string TheLimit(LimitKind? kind) =>
        kind is { } known ? $"the {Name(known)} limit" : "the limits of the mount";
}
