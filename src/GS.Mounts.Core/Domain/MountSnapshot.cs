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
namespace GS.Mounts.Core.Domain;

/// <summary>How far the position in a snapshot is to be trusted. Only a good one is acted on.</summary>
public enum PositionQuality
{
    /// <summary>Read whole and where the mount can have got to.</summary>
    Good,

    /// <summary>Its two axes were read too far apart to be taken as one position.</summary>
    Degraded,

    /// <summary>The latest read could not be right; this is the last that could.</summary>
    Held
}

/// <summary>Immutable state of one mount, replaced atomically after every poll and command (spec section 10).</summary>
/// <param name="Version">Increases with every replacement.</param>
/// <param name="SampleTicks">MountClock timestamp at which the mount measured its position.</param>
/// <param name="SampleUncertaintyMs">Uncertainty of the sample time.</param>
/// <param name="SampleUtc">UTC of the sample.</param>
/// <param name="Axis1">RA or azimuth axis.</param>
/// <param name="Axis2">Declination or altitude axis.</param>
/// <param name="RaDec">Equatorial position at the sample time.</param>
/// <param name="AltAz">Horizontal position at the sample time.</param>
/// <param name="SiderealTimeHours">Local sidereal time at the sample time.</param>
/// <param name="SideOfPier">Pointing state.</param>
/// <param name="Tracking">Tracking is on.</param>
/// <param name="TrackingRate">Selected tracking rate.</param>
/// <param name="RaRateOffset">ASCOM RightAscensionRate offset, seconds of RA per sidereal second.</param>
/// <param name="DecRateOffset">ASCOM DeclinationRate offset, arcseconds per second.</param>
/// <param name="Slew">Slew in progress.</param>
/// <param name="AtPark">Parked.</param>
/// <param name="AtHome">At the home position.</param>
/// <param name="IsPulseGuidingRa">An RA pulse is active.</param>
/// <param name="IsPulseGuidingDec">A declination pulse is active.</param>
/// <param name="Link">Connection health.</param>
/// <param name="FaultMessage">The current fault, if any.</param>
/// <param name="Quality">How far the position is to be trusted.</param>
/// <param name="Flipping">The slew in progress is a flip to the other side.</param>
/// <param name="AutoHoming">The slew in progress is an auto home.</param>
public sealed record MountSnapshot(
    long Version,
    long SampleTicks,
    double SampleUncertaintyMs,
    DateTime SampleUtc,
    AxisSample Axis1,
    AxisSample Axis2,
    EquatorialCoordinates RaDec,
    HorizontalCoordinates AltAz,
    double SiderealTimeHours,
    PierSide SideOfPier,
    bool Tracking,
    TrackingRate TrackingRate,
    double RaRateOffset,
    double DecRateOffset,
    SlewState Slew,
    bool AtPark,
    bool AtHome,
    bool IsPulseGuidingRa,
    bool IsPulseGuidingDec,
    LinkState Link,
    string? FaultMessage,
    PositionQuality Quality = PositionQuality.Good,
    bool Flipping = false,
    bool AutoHoming = false);
