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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>The spiral search's figures, kept for the mount as GSServer keeps them.</summary>
/// <param name="WidthArcseconds">A step in right ascension, in seconds of arc.</param>
/// <param name="HeightArcseconds">A step in declination, in seconds of arc.</param>
/// <param name="Limits">Refuse points needing a meridian flip, and start afresh once moved out of reach.</param>
public sealed record SpiralSettings(int WidthArcseconds = 4800, int HeightArcseconds = 4800, bool Limits = true);
