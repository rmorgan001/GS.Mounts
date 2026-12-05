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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Infrastructure.State;

/// <summary>Two reads, one for each axis, taken as one position.</summary>
public static class PairedRead
{
    /// <summary>The second read was sent more than two of the first's round trips after its reply came.</summary>
    public static bool IsApart(MountRequest first, MountRequest second, IMountClock clock)
    {
        var trip = clock.GetElapsedTime(first.SendStartTicks, first.CompleteTicks);
        return trip > TimeSpan.Zero && clock.GetElapsedTime(first.CompleteTicks, second.SendStartTicks) > trip * 2;
    }
}
