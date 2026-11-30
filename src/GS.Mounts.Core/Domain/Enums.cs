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

/// <summary>A mount axis. Axis 1 is RA or azimuth; axis 2 is declination or altitude.</summary>
public enum Axis
{
    /// <summary>Right ascension or azimuth axis.</summary>
    Axis1 = 0,
    /// <summary>Declination or altitude axis.</summary>
    Axis2 = 1
}

/// <summary>Pointing state of the mount. Values match ASCOM's PierSide.</summary>
public enum PierSide
{
    /// <summary>Not known, or not meaningful for this mount.</summary>
    Unknown = -1,
    /// <summary>Normal pointing state: mount on the east side of the pier, looking west.</summary>
    East = 0,
    /// <summary>Through the pole: mount on the west side of the pier, looking east.</summary>
    West = 1
}

/// <summary>Mechanical arrangement of the mount. Values match ASCOM's AlignmentModes.</summary>
public enum AlignmentMode
{
    /// <summary>Altitude-azimuth.</summary>
    AltAz = 0,
    /// <summary>Equatorial fork.</summary>
    Polar = 1,
    /// <summary>German equatorial.</summary>
    GermanPolar = 2
}

/// <summary>Standard tracking rates. Values match ASCOM's DriveRates.</summary>
public enum TrackingRate
{
    /// <summary>Stars.</summary>
    Sidereal = 0,
    /// <summary>The Moon.</summary>
    Lunar = 1,
    /// <summary>The Sun.</summary>
    Solar = 2,
    /// <summary>King rate, which allows for average refraction.</summary>
    King = 3
}

/// <summary>How an auto home ended.</summary>
public enum AutoHomeEnd
{
    /// <summary>Both sensors were found and the position set.</summary>
    Succeeded,
    /// <summary>Stopped before it finished.</summary>
    Stopped,
    /// <summary>A sensor was not found within the search distance.</summary>
    SensorNotFound,
    /// <summary>A sensor could not be reset.</summary>
    SensorResetFailed,
    /// <summary>The search started again too many times.</summary>
    TooManyRestarts,
    /// <summary>The mount disconnected during the search.</summary>
    Disconnected,
    /// <summary>Anything else.</summary>
    Failed
}

/// <summary>The outcome of an auto home.</summary>
/// <param name="End">How it ended.</param>
/// <param name="Detail">What went wrong, for <see cref="AutoHomeEnd.Failed"/>.</param>
public sealed record AutoHomeOutcome(AutoHomeEnd End, string? Detail = null);

/// <summary>What kind of slew is in progress.</summary>
public enum SlewState
{
    /// <summary>Not slewing.</summary>
    None,
    /// <summary>Waiting for the settle time after a slew.</summary>
    Settling,
    /// <summary>Moving an axis at a requested rate.</summary>
    MoveAxis,
    /// <summary>Slewing to equatorial coordinates.</summary>
    RaDec,
    /// <summary>Slewing to horizontal coordinates.</summary>
    AltAz,
    /// <summary>Slewing to the park position.</summary>
    Park,
    /// <summary>Slewing to the home position.</summary>
    Home,
    /// <summary>Moved by a hand controller or the UI direction pad.</summary>
    HandPad
}

/// <summary>Direction of a guide pulse. Values match ASCOM's GuideDirections.</summary>
public enum GuideDirection
{
    /// <summary>Declination north.</summary>
    North = 0,
    /// <summary>Declination south.</summary>
    South = 1,
    /// <summary>Right ascension east.</summary>
    East = 2,
    /// <summary>Right ascension west.</summary>
    West = 3
}

/// <summary>Health of a slot's connection to its mount (spec section 7.6).</summary>
public enum LinkState
{
    /// <summary>No hardware connection.</summary>
    Disconnected,
    /// <summary>Connected and healthy.</summary>
    Connected,
    /// <summary>Repeated failures; polling slowed.</summary>
    Degraded,
    /// <summary>Stopping, reopening and resuming the transport.</summary>
    SerialFault
}

/// <summary>Tracking mode of a mount that tracks by itself. Values match the NexStar protocol.</summary>
public enum TrackingMode
{
    /// <summary>Not tracking.</summary>
    Off = 0,
    /// <summary>Altitude-azimuth tracking.</summary>
    AltAz = 1,
    /// <summary>Equatorial tracking, northern hemisphere.</summary>
    EquatorialNorth = 2,
    /// <summary>Equatorial tracking, southern hemisphere.</summary>
    EquatorialSouth = 3
}
