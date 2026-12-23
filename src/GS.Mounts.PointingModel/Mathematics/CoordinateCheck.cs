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
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.PointingModel.Mathematics;

/// <summary>
/// Whether the syncs were sent in the other kind of coordinates (J2000 or today's) from the one they were read as. Precession has
/// the shape of a polar error, so one moment's syncs fit either way; but it turns with the sky and the mount's own axis does not, so
/// syncs spread over time fit only the right reading. Syncs taken close together cannot show it, and are not accused.
/// </summary>
public static class CoordinateCheck
{
    // Six terms fit fewer than this almost as well either way, whatever they were.
    private const int FewestSyncs = 8;
    private const double Times = 1.5;
    private const double AtLeastArcsec = 5;

    /// <summary>The same syncs read the other way fit far better.</summary>
    public static bool OtherReadingFits(
        IReadOnlyList<PointingMeasurement> asRead, IReadOnlyList<PointingMeasurement> asOther, PointingFitSettings settings)
    {
        if (asRead.Count < FewestSyncs) return false;
        var quick = settings with { LeaveOneOut = false };
        var read = PointingFitter.Fit(asRead, quick).RmsArcsec;
        var other = PointingFitter.Fit(asOther, quick).RmsArcsec;
        return read > other * Times && read - other > AtLeastArcsec;
    }
}
