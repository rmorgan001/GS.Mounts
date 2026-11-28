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
using GS.Mounts.Core.Astronomy;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>What a snap sequence is doing.</summary>
public enum SnapPhase
{
    /// <summary>No sequence.</summary>
    Idle,
    /// <summary>The port is on.</summary>
    Exposing,
    /// <summary>The wait after an exposure.</summary>
    Waiting,
    /// <summary>PHD2 is dithering and settling.</summary>
    Dithering,
    /// <summary>Held between exposures.</summary>
    Paused
}

/// <summary>One snap port's sequence.</summary>
/// <param name="Phase">What it is doing.</param>
/// <param name="PauseWanted">It pauses before the next exposure.</param>
/// <param name="Taken">Exposures finished.</param>
/// <param name="Loops">Exposures asked for.</param>
/// <param name="Error">Why the sequence or its last dither failed.</param>
public sealed record SnapPortStatus(
    SnapPhase Phase = SnapPhase.Idle, bool PauseWanted = false, int Taken = 0, int Loops = 0, string? Error = null)
{
    /// <summary>A sequence is under way.</summary>
    public bool Running => Phase != SnapPhase.Idle;
}

/// <summary>The snap ports of a connected mount that has them.</summary>
public sealed record SnapState(SnapPortStatus Port1, SnapPortStatus Port2);

/// <summary>What the charts need to know of a connected mount.</summary>
/// <param name="StepsPerRevolutionAxis1">Motor steps for one turn of axis 1.</param>
/// <param name="StepsPerRevolutionAxis2">Motor steps for one turn of axis 2.</param>
/// <param name="GuideRateRightAscension">Degrees a second.</param>
/// <param name="GuideRateDeclination">Degrees a second.</param>
/// <param name="BaseRates">The speeds the mount tracks at.</param>
public sealed record ChartScales(
    long StepsPerRevolutionAxis1, long StepsPerRevolutionAxis2, double GuideRateRightAscension,
    double GuideRateDeclination, BaseTrackingRates BaseRates);

/// <summary>The connection to PHD2.</summary>
public enum PhdLink
{
    /// <summary>Not asked for.</summary>
    Off,
    /// <summary>Being made.</summary>
    Connecting,
    /// <summary>Made.</summary>
    Connected,
    /// <summary>Refused or lost.</summary>
    Failed
}

/// <summary>PHD2's guiding error at one guide frame.</summary>
/// <param name="Number">Counts up from 1 as steps arrive.</param>
/// <param name="Utc">When it arrived.</param>
/// <param name="RaArcseconds">Error in right ascension.</param>
/// <param name="DecArcseconds">Error in declination.</param>
public sealed record PhdStep(long Number, DateTime Utc, double RaArcseconds, double DecArcseconds);

/// <summary>PHD2 as a slot's chart sees it.</summary>
/// <param name="Link">The connection.</param>
/// <param name="Message">Why it failed.</param>
/// <param name="Steps">The latest guide steps, oldest first.</param>
public sealed record PhdState(PhdLink Link, string? Message, IReadOnlyList<PhdStep> Steps)
{
    /// <summary>Not connected.</summary>
    public static PhdState Off { get; } = new(PhdLink.Off, null, []);
}
