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
using GS.Mounts.Core.Astronomy;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>What the pole-star clock shows now, for a slot's site, as the server worked it out.</summary>
/// <param name="Available">There is a clock to show: the mount is not altitude-azimuth and its site is known.</param>
/// <param name="Reading">The star's place, or null when not available.</param>
/// <param name="SiteName">The site's name; empty if it has none.</param>
/// <param name="LatitudeDegrees">The site's latitude.</param>
/// <param name="LongitudeDegrees">The site's longitude, east positive.</param>
/// <param name="Utc">The time the reading is for.</param>
/// <param name="RaOffsetFromHomeDegrees">How far the right ascension axis is from home, or null when not known.</param>
/// <param name="RaAwayFromHome">The offset is more than the tolerance set on the card's back.</param>
/// <param name="TrackingOn">The mount is tracking.</param>
/// <param name="Busy">The mount is slewing, so it cannot be asked to turn to home.</param>
/// <param name="Settings">The settings the reading was made with, saved on the card's back.</param>
/// <param name="DriftRunning">A drift alignment is running, so no advice to move the mount is given.</param>
public sealed record PoleClockState(
    bool Available, PoleClockReading? Reading, string SiteName, double LatitudeDegrees, double LongitudeDegrees,
    DateTime Utc, double? RaOffsetFromHomeDegrees, bool RaAwayFromHome, bool TrackingOn, bool Busy,
    PoleClockSettings Settings, bool DriftRunning = false)
{
    /// <summary>Nothing to show.</summary>
    public static PoleClockState None { get; } = new(
        false, null, "", 0, 0, default, null, false, false, false, new PoleClockSettings());
}
