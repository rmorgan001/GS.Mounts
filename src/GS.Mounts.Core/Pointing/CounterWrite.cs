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

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// One axis's position counter being written (a sync, a ReSync, auto home or the setting of the position at connect), as the pointing
/// model's raw frame needs it (spec section 3.1). Counts are the counter in steps, not wrapped.
/// </summary>
/// <param name="Axis">The axis.</param>
/// <param name="StepsBefore">The counter just before the write, as the writer last read it.</param>
/// <param name="StepsAfter">The counter as the write sets it.</param>
public readonly record struct CounterWrite(Axis Axis, long StepsBefore, long StepsAfter);
