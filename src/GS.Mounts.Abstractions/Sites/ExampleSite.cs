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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Sites;

/// <summary>
/// The site a new installation starts with, for trying the simulator: not where anyone's real mount stands.
/// </summary>
public static class ExampleSite
{
    /// <summary>The driver the example site is there to try.</summary>
    public const string SimulatorDriver = "Simulator";

    /// <summary>The name it is saved under.</summary>
    public const string Name = "Launch Complex 39";

    // Kennedy Space Center, 28°36′30.2″N 80°36′15.6″W.
    /// <summary>Its latitude, north positive.</summary>
    public const double LatitudeDeg = 28.608389;

    /// <summary>Its longitude, east positive.</summary>
    public const double LongitudeDeg = -80.604333;

    /// <summary>Its elevation in metres: an estimate.</summary>
    public const double ElevationM = 3;

    /// <summary>A saved slot still simulated and standing at the example site, under whatever name.</summary>
    public static bool IsStillOn(SlotSettings saved, ISiteManager sites) =>
        saved.DriverId == SimulatorDriver && sites.Resolve(saved.Site) is { } place
        && Math.Abs(place.LatitudeDegrees - LatitudeDeg) < 1e-6
        && Math.Abs(place.LongitudeDegrees - LongitudeDeg) < 1e-6;

    /// <summary>A driver that moves a real mount.</summary>
    public static bool IsReal(string? driver) => driver is { Length: > 0 } && driver != SimulatorDriver;
}
