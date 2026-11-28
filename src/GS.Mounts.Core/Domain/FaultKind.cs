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

/// <summary>Why a mount was stopped.</summary>
public enum FaultKind
{
    /// <summary>Something else failed.</summary>
    Other,
    /// <summary>A limit was passed.</summary>
    Limit,
    /// <summary>A slew or a stop took too long.</summary>
    TimedOut,
    /// <summary>A guide pulse could not be ended and tracking restored.</summary>
    Pulse,
    /// <summary>The link to the mount failed.</summary>
    Link
}
