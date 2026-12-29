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

/// <summary>What the watchdog does when every client has gone quiet and the mount is left tracking.</summary>
public enum GoneAction
{
    /// <summary>Park the mount; if that fails, stop tracking and both axes and raise a Critical alert.</summary>
    Park,
    /// <summary>Stop tracking and any move, and stay where it is.</summary>
    StopTracking,
    /// <summary>Only raise an alert.</summary>
    AlertOnly
}

/// <summary>
/// What watches the clients of a slot, for an unattended mount (docs/specs/client-watchdog.md): a MoveAxis whose
/// client stops calling is stopped, and a mount left tracking with no client for a long time is parked.
/// </summary>
public sealed record WatchdogSettings
{
    /// <summary>The slot's watchdog is on; it is off until the owner turns it on. Off means nothing is watched or recorded.</summary>
    public bool On { get; init; }

    /// <summary>A MoveAxis whose client has made no call for this many seconds is stopped. 3 to 120.</summary>
    public int MoveAxisTimeoutSeconds { get; init; } = 10;

    /// <summary>
    /// A mount left tracking is acted on after this many minutes with no client call and no use of the web
    /// pages. 5 to 240; null is never.
    /// </summary>
    public int? GoneMinutes { get; init; } = 30;

    /// <summary>What it does then.</summary>
    public GoneAction GoneAction { get; init; } = GoneAction.Park;

    /// <summary>
    /// The park position to park at: a saved one, or <see cref="DefaultPark.Name"/> for the built-in one. Null is the
    /// one chosen for the slot.
    /// </summary>
    public string? ParkName { get; init; }

    /// <summary>A warning this many minutes before; 0 for none. 0 to 30, and below <see cref="GoneMinutes"/>.</summary>
    public int WarnMinutes { get; init; } = 5;

    /// <summary>A use of the web pages (a command, or Keep going) counts as someone being there.</summary>
    public bool UiCountsAsPresence { get; init; } = true;

    /// <summary>A client whose program has exited is noticed within a second (Rule 3). Only matters while on.</summary>
    public bool WatchProcesses { get; init; } = true;
}
