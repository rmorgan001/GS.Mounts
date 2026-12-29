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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>Everything about a mount and its owner's choices that the pointing layer works from.</summary>
public sealed record PointingOptions
{
    private static double HalfSidereal => TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 7200;

    /// <summary>Axis geometry.</summary>
    public required GeometryOptions Geometry { get; init; }

    /// <summary>Observing site.</summary>
    public required ObservingSite Site { get; init; }

    /// <summary>Home position in mount angles.</summary>
    public required AxisPosition HomePosition { get; init; }

    /// <summary>Selected park position in mount angles.</summary>
    public required AxisPosition ParkPosition { get; init; }

    /// <summary>What the mount offers.</summary>
    public MountCapabilities Capabilities { get; init; } = new();

    /// <summary>The saved parked state.</summary>
    public bool AtPark { get; init; }

    /// <summary>Start tracking when an equatorial mount is unparked.</summary>
    public bool TrackAfterUnpark { get; init; } = true;

    /// <summary>
    /// The longest a stop or a new command waits for a motion to end after it has been told to. A motion stuck where
    /// cancelling cannot reach it is let go of then, and the mount is free for what comes next.
    /// </summary>
    public TimeSpan MotionEndLimit { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Largest change a sync may make on either axis, or null for no limit.</summary>
    public double? SyncLimitDegrees { get; init; } = 30;

    /// <summary>A sync to coordinates is refused if it is on the other side of the meridian from where the mount points.</summary>
    public bool NoSyncPastMeridian { get; init; }

    /// <summary>Horizon limit, or null for none.</summary>
    public double? MinimumAltitudeDegrees { get; init; }

    /// <summary>The speeds the tracking rates stand for.</summary>
    public BaseTrackingRates BaseRates { get; init; } = new();

    /// <summary>Conversions from and to J2000 allow for the air's refraction.</summary>
    public bool Refraction { get; init; }

    /// <summary>RA guide rate; GSServer's default is half the sidereal rate.</summary>
    public double GuideRateRightAscensionDegreesPerSecond { get; init; } = HalfSidereal;

    /// <summary>Declination guide rate.</summary>
    public double GuideRateDeclinationDegreesPerSecond { get; init; } = HalfSidereal;

    /// <summary>A tracking or moving mount is watched for limits.</summary>
    public bool LimitsOn { get; init; } = true;

    /// <summary>How far past the hour angle limit a German mount may go on tracking, in degrees.</summary>
    public double TrackingLimitDegrees { get; init; }

    /// <summary>
    /// The minutes of tracking a GoTo wants ahead of it, up to the hour angle limit and the allowance past it. A German
    /// mount avoids a side with less, when the other has enough. 0 for no such check.
    /// </summary>
    public double TrackingLimitMarginMinutes { get; init; }

    /// <summary>What a tracking mount does at its meridian or axis limit.</summary>
    public LimitAction MeridianAction { get; init; }

    /// <summary>Where it parks, if that is the action; null only stops.</summary>
    public LimitPark? MeridianPark { get; init; }

    /// <summary>What a tracking mount does at the horizon limit.</summary>
    public LimitAction HorizonAction { get; init; }

    /// <summary>Where it parks, if that is the action; null only stops.</summary>
    public LimitPark? HorizonPark { get; init; }

    /// <summary>Slews below the horizon limit are refused.</summary>
    public bool HorizonLimitsSlews { get; init; } = true;

    /// <summary>Extra declination steps for a guide pulse that reverses direction; 0 adds none.</summary>
    public int DecBacklashSteps { get; init; }

    /// <summary>Fastest rate of a move-axis command.</summary>
    public double MaximumAxisRate { get; init; } = 4;

    /// <summary>Equinox of the coordinates clients use.</summary>
    public EquatorialSystem EquatorialSystem { get; init; } = EquatorialSystem.Topocentric;

    /// <summary>Slew tuning.</summary>
    public SlewOptions Slew { get; init; } = new();

    /// <summary>Time between altazimuth tracking updates.</summary>
    public TimeSpan AltAzInterval { get; init; } = AltAzTracker.DefaultInterval;

    /// <summary>The least right ascension guide pulse; a shorter one is left out.</summary>
    public int MinPulseRaMilliseconds { get; init; } = 20;

    /// <summary>The least declination guide pulse; a shorter one is left out.</summary>
    public int MinPulseDecMilliseconds { get; init; } = 20;

    /// <summary>Right ascension tracking is sped up by this many hundred-thousandths.</summary>
    public int RaTrackingOffset { get; init; }
}
