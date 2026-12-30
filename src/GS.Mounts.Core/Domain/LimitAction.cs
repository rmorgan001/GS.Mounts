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

/// <summary>What a tracking mount does on reaching a limit.</summary>
public enum LimitAction
{
    /// <summary>Stops, tracking included.</summary>
    StopTracking,
    /// <summary>Goes on tracking past it.</summary>
    Nothing,
    /// <summary>Stops, then parks at a chosen position.</summary>
    Park
}

/// <summary>A park position to go to on reaching a limit.</summary>
/// <param name="Name">Its saved name.</param>
/// <param name="Position">Where it is.</param>
/// <param name="Usual">
/// It is the mount's own usual position: the layer works that out as the park begins, for the latitude it then has.
/// </param>
public sealed record LimitPark(string Name, AxisPosition Position, bool Usual = false);
