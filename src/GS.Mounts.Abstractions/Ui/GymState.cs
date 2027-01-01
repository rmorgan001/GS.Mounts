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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>How a run of Gym ended.</summary>
public enum GymEnd
{
    /// <summary>It has not.</summary>
    None,
    /// <summary>By itself, with everything done.</summary>
    Finished,
    /// <summary>Somebody or something stopped the mount.</summary>
    Stopped,
    /// <summary>The computer went to sleep.</summary>
    Slept,
    /// <summary>The mount was more than a degree off the path that was checked.</summary>
    LeftPath,
    /// <summary>The mount was past a limit.</summary>
    PastLimit,
    /// <summary>An axis told to move did not.</summary>
    NotMoving,
    /// <summary>The position was no longer up to date.</summary>
    Stale,
    /// <summary>The mount reported a fault.</summary>
    Fault,
    /// <summary>The mount could not be reached.</summary>
    LinkLost,
    /// <summary>Another program connected.</summary>
    OtherClient,
    /// <summary>The page was not heard from.</summary>
    PageLost,
    /// <summary>The page was closed or left for another tab.</summary>
    PageLeft,
    /// <summary>A move took far longer than it should.</summary>
    TooLong,
    /// <summary>A setting that matters to safety was changed.</summary>
    SettingChanged,
    /// <summary>Nobody answered whether they were still watching.</summary>
    NotWatching,
    /// <summary>The user said that the cables or the telescope were not clear.</summary>
    NotClear,
    /// <summary>The Gym tab was turned off.</summary>
    TabOff,
    /// <summary>The server was closing.</summary>
    Closing
}

/// <summary>What the user ticks before each run.</summary>
/// <param name="CablesFree">Cables are free through the whole movement.</param>
/// <param name="ClearsPier">The telescope clears the pier and the tripod.</param>
/// <param name="TightAndBalanced">The clutches are tight and the mount is balanced.</param>
/// <param name="PowerInReach">The power switch is in reach.</param>
/// <param name="LikeTheModel">The mount looks the same as the model.</param>
public sealed record GymTicks(
    bool CablesFree, bool ClearsPier, bool TightAndBalanced, bool PowerInReach, bool LikeTheModel)
{
    /// <summary>All five are made.</summary>
    public bool All => CablesFree && ClearsPier && TightAndBalanced && PowerInReach && LikeTheModel;
}
