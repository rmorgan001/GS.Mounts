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
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A mount as its last poll found it.</summary>
/// <param name="Connection">Which connection it is of: another object after each time the mount is connected.</param>
/// <param name="At">Where the axes stand, in mount angles.</param>
/// <param name="Stale">That is no longer up to date.</param>
/// <param name="Moving">It is slewing, parking, homing or moving at a rate.</param>
/// <param name="Tracking">It is tracking.</param>
/// <param name="Parked">It is parked.</param>
/// <param name="Fault">Its fault in words, or null.</param>
/// <param name="Linked">It answers.</param>
/// <param name="Stops">How many stops there have been: <see cref="PointingLayer.StopCount"/>.</param>
/// <param name="OtherClient">A client is connected that is not this server's own page.</param>
/// <param name="SupplyLow">Its supply voltage is low.</param>
/// <param name="Busy">What else is using it, one of <see cref="GymBusy"/>, or null.</param>
public sealed record GymMountInfo(
    object Connection, AxisPosition At, bool Stale, bool Moving, bool Tracking, bool Parked, string? Fault, bool Linked,
    long Stops, bool OtherClient, bool SupplyLow, string? Busy);

/// <summary>What else may be using a mount. Each is the name of the text that says so.</summary>
public static class GymBusy
{
    /// <summary>A PEC capture or training.</summary>
    public const string Pec = "GymBusyPec";
    /// <summary>A drift alignment.</summary>
    public const string Drift = "GymBusyDrift";
    /// <summary>A spiral search.</summary>
    public const string Spiral = "GymBusySpiral";
    /// <summary>A snap sequence.</summary>
    public const string Snap = "GymBusySnap";
    /// <summary>An auto home.</summary>
    public const string AutoHome = "GymBusyAutoHome";
}

/// <summary>A mount as a run of Gym sees it, so that a run can be tried without one.</summary>
public interface IGymMount
{
    /// <summary>What the last poll found; the mount itself is asked nothing. Null if it is not connected.</summary>
    GymMountInfo? Info();

    /// <summary>The options in force; null while what is saved is not what is in force.</summary>
    PointingOptions? InForce();

    /// <summary>Every setting as it is saved now.</summary>
    GymPrint Print();

    /// <summary>Keeps the mount for Gym until disposed.</summary>
    IDisposable Hold();

    /// <summary>Starts a move of both axes to mount angles. The task ends when the move does.</summary>
    Task MoveTo(AxisPosition target);

    /// <summary>Stops both axes and tracking at once, with no ramp.</summary>
    void StopNow();

    /// <summary>Brakes both axes in the usual way, then turns tracking off.</summary>
    void StopGently();

    /// <summary>Turns tracking on or off.</summary>
    void SetTracking(bool on);

    /// <summary>
    /// What the encoders on the axes read, in degrees, and where the motor counts say the axes are at that moment; null
    /// without encoders. Asks the mount, so only while it stands still.
    /// </summary>
    (AxisPosition Encoders, AxisPosition Counts)? ReadEncoders() => null;
}
