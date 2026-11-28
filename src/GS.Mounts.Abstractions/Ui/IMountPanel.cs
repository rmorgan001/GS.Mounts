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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>One slot as its dashboard shows it. Reading causes no hardware traffic.</summary>
/// <param name="Slot">Slot number.</param>
/// <param name="DisplayName">Name given to the slot.</param>
/// <param name="Connected">The mount is connected.</param>
/// <param name="ConnectedHere">The user interface is one of its clients.</param>
/// <param name="Clients">Connected clients.</param>
/// <param name="ControlMode">Who may command the slot.</param>
/// <param name="Snapshot">The latest state, or null when not connected.</param>
/// <param name="Stale">The position in the snapshot is too old to trust.</param>
/// <param name="Failure">Why the last motion failed, if it did.</param>
/// <param name="Capabilities">What the mount offers, or null when not connected.</param>
/// <param name="Mode">Mechanical arrangement, or null when not connected.</param>
/// <param name="Link">Link counters, or null when not connected.</param>
/// <param name="Pulses">The latest guide pulses, oldest first.</param>
/// <param name="SiteChangedBy">The client that changed the site, giving the slot its own copy, or null.</param>
/// <param name="MoveRates">The slot's rates for the direction buttons, in degrees a second.</param>
/// <param name="GuidePulses">The slot's guide pulses.</param>
/// <param name="Parking">The slot's park positions, the one chosen, and whether it is parked there.</param>
public sealed record MountPanelState(
    int Slot, string DisplayName, bool Connected, bool ConnectedHere, int Clients, ControlMode ControlMode,
    MountSnapshot? Snapshot, bool Stale, string? Failure, MountCapabilities? Capabilities, AlignmentMode? Mode,
    LinkStatistics? Link, IReadOnlyList<PulseEntry> Pulses, string? SiteChangedBy = null,
    IReadOnlyList<double>? MoveRates = null, IReadOnlyList<GuidePulse>? GuidePulses = null,
    ParkSettings? Parking = null);

/// <summary>
/// What a dashboard can do with its slot. The user interface commands whatever the control mode, which governs
/// ASCOM and API clients. Refusals are thrown, with a message fit to show.
/// </summary>
public interface IMountPanel
{
    /// <summary>The slot now.</summary>
    MountPanelState Read();

    /// <summary>Joins the slot's clients, connecting the mount if need be.</summary>
    void Connect();

    /// <summary>Leaves them.</summary>
    void Disconnect();

    /// <summary>Switches tracking.</summary>
    void SetTracking(bool on);

    /// <summary>Chooses the tracking rate.</summary>
    void SetTrackingRate(TrackingRate rate);

    /// <summary>Starts a slew to coordinates in the slot's equatorial system.</summary>
    void Slew(EquatorialCoordinates target);

    /// <summary>Syncs to coordinates.</summary>
    void Sync(EquatorialCoordinates position);

    /// <summary>Moves an axis until set to zero.</summary>
    void MoveAxis(Axis axis, double degreesPerSecond);

    /// <summary>Ends any motion.</summary>
    void Abort();

    /// <summary>
    /// An emergency stop of this mount, as STOP ALL gives every mount: it stops slewing, moving and tracking, and
    /// needs no connection of these pages' own.
    /// </summary>
    void EmergencyStop();

    /// <summary>
    /// How many times the mount has been told to stop from these pages or by STOP ALL. A move or pulse asked for
    /// before the latest of them must not be sent.
    /// </summary>
    long Stops { get; }

    /// <summary>Makes a saved park position the one Park goes to; null is the mount type's usual one.</summary>
    void ChoosePark(string? name);

    /// <summary>Saves a park position: a new one, or in place of the one named.</summary>
    void SaveParkPosition(string? previous, ParkPosition park);

    /// <summary>Removes a saved park position; if it was chosen, the usual one is.</summary>
    void DeleteParkPosition(string name);

    /// <summary>A slew to these coordinates would change the mount's side of the pier.</summary>
    bool WouldFlip(EquatorialCoordinates target);

    /// <summary>Starts parking.</summary>
    void Park();

    /// <summary>Unparks.</summary>
    void Unpark();

    /// <summary>Makes the present position the park position.</summary>
    void SetPark();

    /// <summary>Slews to the home position.</summary>
    void FindHome();

    /// <summary>Searches for the home sensors.</summary>
    void AutoHome();

    /// <summary>Sends a guide pulse.</summary>
    void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond);
}
