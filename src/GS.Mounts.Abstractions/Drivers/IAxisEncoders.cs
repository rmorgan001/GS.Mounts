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

namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A driver of mounts that may have encoders on the axes, which show where an axis is and not what its motor did.</summary>
public interface IAxisEncoders
{
    /// <summary>
    /// What an axis's encoder reads, in degrees from a place of its own; null without one. Reads through the link, so
    /// not for frequent use.
    /// </summary>
    double? ReadEncoderDegrees(Axis axis);
}
