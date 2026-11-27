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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.State;

/// <summary>Read access to a slot's latest state. Reading never causes hardware I/O (spec section 10).</summary>
public interface IMountStateService
{
    /// <summary>The latest snapshot.</summary>
    MountSnapshot Current { get; }

    /// <summary>Raised after the snapshot is replaced; for user interfaces, which throttle it.</summary>
    event EventHandler<MountSnapshot>? Changed;
}
