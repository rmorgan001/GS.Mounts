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
using GS.Mounts.Core.Gym;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>The Gym tab, which exercises the gears of a bare mount.</summary>
public sealed record GymSettings
{
    /// <summary>The least <see cref="WatchMinutes"/> may be.</summary>
    public const int LeastWatchMinutes = 5;

    /// <summary>The most it may be.</summary>
    public const int MostWatchMinutes = 30;

    /// <summary>The most <see cref="RestSeconds"/> may be.</summary>
    public const int MostRestSeconds = 600;

    /// <summary>How far each axis may turn either side of where a run starts.</summary>
    public GymRange Range { get; init; } = GymRange.Start;

    /// <summary>A run asks whether anyone is still watching each time this many minutes have passed.</summary>
    public int WatchMinutes { get; init; } = 15;

    /// <summary>The rest between the loops of a run, in seconds.</summary>
    public int RestSeconds { get; init; } = 10;
}
