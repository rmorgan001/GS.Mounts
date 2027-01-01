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
namespace GS.Mounts.Core.Gym;

/// <summary>Why the degrees of a gear map may no longer be those of the same teeth.</summary>
public enum GymMapDoubt
{
    /// <summary>They are, as far as is known.</summary>
    None,
    /// <summary>The mount was connected and was not parked, so its counts may have started afresh.</summary>
    NotParked,
    /// <summary>An auto home set the counts.</summary>
    AutoHome,
    /// <summary>The position jumped.</summary>
    Jumped,
    /// <summary>A sync or ReSync moved the counts by more than a degree.</summary>
    Synced,
    /// <summary>The user said that a clutch was released, or that the marks at home do not line up.</summary>
    Clutch
}
