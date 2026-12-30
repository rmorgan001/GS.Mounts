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

/// <summary>What a GoTo would do if it were made now.</summary>
/// <param name="Problem">Why it would be refused; null if it would not. The rest then says nothing.</param>
/// <param name="Side">The side of the pier it would end on. An altazimuth mount has none.</param>
/// <param name="CounterweightUp">It would end with the counterweight up. Never so but for a German mount.</param>
/// <param name="Reason">Why that side; null when it would be refused.</param>
/// <param name="Guarded">The side was changed because the other would reach the meridian limit too soon.</param>
/// <param name="MinutesAhead">
/// The minutes of tracking from there to the meridian limit; null when nothing is done at one.
/// </param>
/// <param name="TurnsOver">
/// A German mount would end on the other side from where it stands: a meridian flip. Not so from or to the pole, where
/// it has no side.
/// </param>
public sealed record SlewPreview(
    string? Problem, PierSide Side, bool CounterweightUp, SideReason? Reason, bool Guarded, double? MinutesAhead,
    bool TurnsOver = false)
{
    /// <summary>The preview of a GoTo that would be refused.</summary>
    /// <param name="why">Why it would be.</param>
    public static SlewPreview Refused(string why) => new(why, PierSide.Unknown, false, null, false, null);
}
