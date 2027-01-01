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
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>Who may command a slot (spec section 12).</summary>
public enum ControlMode
{
    /// <summary>ASCOM clients and the mount API may both command.</summary>
    Shared,
    /// <summary>Only the mount API may command; ASCOM clients can still read.</summary>
    ApiExclusive,
    /// <summary>The mount API is read-only.</summary>
    AscomOnly
}

/// <summary>A named park position.</summary>
/// <param name="Name">Name shown to users.</param>
/// <param name="Position">Axis angles.</param>
public sealed record ParkPosition(string Name, [property: JsonRequired] AxisPosition Position);

/// <summary>A slot's park positions and state.</summary>
public sealed record ParkSettings
{
    /// <summary>Park positions.</summary>
    public IReadOnlyList<ParkPosition> Positions { get; init; } = [];

    /// <summary>Name of the selected park position, or null for the built-in one (<see cref="DefaultPark"/>).</summary>
    public string? Name { get; init; }

    /// <summary>The mount is parked. Kept so that it stays parked across restarts.</summary>
    public bool AtPark { get; init; }

    /// <summary>
    /// The positions were turned as the site crossed the equator, and the mount has not been parked since: Park would
    /// then swing a mount that was not set up again on the other side.
    /// </summary>
    public bool Turned { get; init; }

    /// <summary>Start tracking when an equatorial mount is unparked.</summary>
    public bool TrackAfterUnpark { get; init; } = true;

    /// <summary>
    /// South of the equator when the positions and the home position were made; null when that is not yet known.
    /// </summary>
    public bool? South { get; init; }

    /// <summary>
    /// The latitude a fork's positions were made for, which its home depends on; null when that is not yet known, and
    /// for any other kind of mount, whose angles depend only on the side of the equator.
    /// </summary>
    public double? Latitude { get; init; }
}

/// <summary>Limits enforced by the pointing layer.</summary>
/// <param name="MinimumAltitudeDegrees">Horizon limit.</param>
/// <param name="HourAngleLimitEastDegrees">Hour angle limit east of the meridian.</param>
/// <param name="HourAngleLimitWestDegrees">Hour angle limit west of the meridian.</param>
public sealed record LimitSettings(
    double MinimumAltitudeDegrees = -90, double HourAngleLimitEastDegrees = 15, double HourAngleLimitWestDegrees = 15)
{
    /// <summary>The least <see cref="KeepSideMaxMoveDegrees"/> may be.</summary>
    public const double SmallestKeepSideMove = 0.5;

    /// <summary>The most it may be.</summary>
    public const double LargestKeepSideMove = 15;

    /// <summary>
    /// How a German equatorial mount chooses its side of the pier for a GoTo to a target inside the hour angle limits.
    /// </summary>
    public GotoSide GotoSideNearMeridian { get; init; }

    /// <summary>
    /// A GoTo shorter than this across the sky keeps the side, for <see cref="GotoSide.NormalKeepSmall"/>.
    /// </summary>
    public double KeepSideMaxMoveDegrees { get; init; } = 5;
}

/// <summary>
/// What happens at a limit, as GSServer's limit settings. The defaults stop the mount at the horizon and hour angle
/// limits.
/// </summary>
public sealed record LimitActionSettings
{
    /// <summary>The furthest past the hour angle limit that tracking may be allowed.</summary>
    public const double LargestTrackingLimit = 15;

    /// <summary>A tracking or moving mount is watched; false lets it pass every limit.</summary>
    public bool On { get; init; } = true;

    /// <summary>How far past the hour angle limit a German equatorial mount may go on tracking, in degrees.</summary>
    public double TrackingLimitDegrees { get; init; }

    /// <summary>The most <see cref="TrackingLimitMarginMinutes"/> may be.</summary>
    public const double LargestTrackingMargin = 60;

    /// <summary>
    /// A GoTo avoids a side of the pier that would reach the end of tracking at the meridian within this many minutes,
    /// when the other would not. 0 for no such check.
    /// </summary>
    public double TrackingLimitMarginMinutes { get; init; } = 10;

    /// <summary>At the meridian limit, or a fork or altazimuth mount's axis limit.</summary>
    public LimitAction Meridian { get; init; }

    /// <summary>
    /// The park position for the meridian limit; <see cref="DefaultPark.Name"/> is the built-in one, null is none.
    /// </summary>
    public string? MeridianPark { get; init; }

    /// <summary>At the horizon limit.</summary>
    public LimitAction Horizon { get; init; }

    /// <summary>
    /// The park position for the horizon limit; <see cref="DefaultPark.Name"/> is the built-in one, null is none.
    /// </summary>
    public string? HorizonPark { get; init; }

    /// <summary>Slews below the horizon limit are refused.</summary>
    public bool HorizonLimitsSlews { get; init; } = true;
}

/// <summary>How far the axes of a fork or altazimuth mount can turn, in mount angles.</summary>
/// <param name="Axis1Degrees">Axis 1 travel either side of zero.</param>
/// <param name="Axis2LowerDegrees">Lowest axis 2 angle.</param>
/// <param name="Axis2UpperDegrees">Highest axis 2 angle.</param>
public sealed record AxisTravelSettings(double Axis1Degrees, double Axis2LowerDegrees, double Axis2UpperDegrees);

/// <summary>Guide rates.</summary>
/// <param name="RightAscensionDegreesPerSecond">RA guide rate.</param>
/// <param name="DeclinationDegreesPerSecond">Declination guide rate.</param>
public sealed record GuideRateSettings(double RightAscensionDegreesPerSecond, double DeclinationDegreesPerSecond);

/// <summary>One of the guide pulses a dashboard offers.</summary>
/// <param name="DegreesPerSecond">How fast the pulse guides.</param>
/// <param name="DurationMs">How long it lasts.</param>
/// <param name="IntervalMs">The pause before the next one while a button is held.</param>
public sealed record GuidePulse(double DegreesPerSecond, int DurationMs = 1000, int IntervalMs = 1000);

/// <summary>The settings of one slot (spec section 14.1).</summary>
public sealed record SlotSettings
{
    /// <summary>Number of slots; each has its own COM registration.</summary>
    public const int SlotCount = 6;

    /// <summary>How many move rates a slot has.</summary>
    public const int MoveRateCount = 10;

    /// <summary>The move rates of a slot whose user has chosen none.</summary>
    public static IReadOnlyList<double> DefaultMoveRates { get; } =
        Array.AsReadOnly(new[] { 0.004, 0.01, 0.03, 0.1, 0.25, 0.5, 1, 2, 3, 4 });

    /// <summary>The guide pulses of a slot whose user has chosen none: the usual move rates, each timed alike.</summary>
    public static IReadOnlyList<GuidePulse> DefaultGuidePulses { get; } =
        Array.AsReadOnly(DefaultMoveRates.Select(rate => new GuidePulse(rate)).ToArray());

    private readonly int _slot;

    /// <summary>Slot number, 1 to <see cref="SlotCount"/>.</summary>
    public required int Slot
    {
        get => _slot;
        init => _slot = value is >= 1 and <= SlotCount
            ? value
            : throw new ArgumentOutOfRangeException(nameof(Slot), value, $"Slots are numbered 1 to {SlotCount}");
    }

    /// <summary>Driver, or null while the slot is not configured.</summary>
    public string? DriverId { get; init; }

    /// <summary>A driver has been chosen.</summary>
    [JsonIgnore]
    public bool IsConfigured => !string.IsNullOrEmpty(DriverId);

    /// <summary>Name shown to users.</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>Connection to the mount.</summary>
    public TransportSettings? Transport { get; init; }

    /// <summary>Poll interval while slewing, guiding or moving an axis.</summary>
    public int PollIntervalActiveMs { get; init; } = 50;

    /// <summary>Poll interval while idle or tracking.</summary>
    public int PollIntervalIdleMs { get; init; } = 250;

    /// <summary>
    /// How many times the link tries to reconnect to a mount whose protocol keeps failing, stopping it each time,
    /// before the slot is disconnected. 1 to 20.
    /// </summary>
    public int ReconnectAttempts { get; init; } = 3;

    /// <summary>Observing site.</summary>
    public SlotSite? Site { get; init; }

    /// <summary>An ASCOM client may set the site, which gives the slot its own copy.</summary>
    public bool AllowClientSiteChanges { get; init; } = true;

    /// <summary>Home position in axis angles, or null for the default.</summary>
    public AxisPosition? HomePosition { get; init; }

    /// <summary>
    /// Where a German equatorial mount's home sensors are, in the axis angles GSServer's dialog shows, or null for
    /// 90, 90. Auto home sets the position counters to this when it has found them.
    /// </summary>
    public AxisPosition? AutoHomeSensor { get; init; }

    /// <summary>Where the health checks turn amber and red.</summary>
    public HealthSettings Health { get; init; } = new();

    /// <summary>What stops a mount whose clients have gone quiet.</summary>
    public WatchdogSettings Watchdog { get; init; } = new();

    /// <summary>
    /// Phones and tablets on the network may use this mount's hand control page. Off to start with, and a mount that is
    /// off is not on the network's list either. This computer is not affected.
    /// </summary>
    public bool PhoneAccess { get; init; }

    /// <summary>
    /// Which of the move rates (1 to <see cref="MoveRateCount"/>) the hand control's Guide chip moves at on a phone; null
    /// for the rate nearest to one times sidereal.
    /// </summary>
    public int? HandGuide { get; init; }

    /// <summary>The move rate of the Center chip; null for the nearest to 16 times sidereal.</summary>
    public int? HandCenter { get; init; }

    /// <summary>The move rate of the Find chip; null for the nearest to 128 times sidereal.</summary>
    public int? HandFind { get; init; }

    /// <summary>The move rate of the Slew chip; null for the fastest.</summary>
    public int? HandSlew { get; init; }

    /// <summary>The least angle a home sensor may be said to be at, as GSServer's list.</summary>
    public const double LeastSensorDegrees = 85;

    /// <summary>The most.</summary>
    public const double MostSensorDegrees = 95;

    /// <summary>Equinox of the coordinates clients use.</summary>
    public EquatorialSystem EquatorialSystem { get; init; } = EquatorialSystem.Topocentric;

    /// <summary>Park positions and the parked state.</summary>
    public ParkSettings Park { get; init; } = new();

    /// <summary>
    /// How far, in degrees, a position read from the mount may be beyond where the axes could have moved since the
    /// last good one before it is taken to be wrong.
    /// </summary>
    public double PositionJumpAllowanceDegrees { get; init; } = 0.5;

    /// <summary>Largest change a sync may make on either axis, or null for no limit.</summary>
    public double? SyncLimitDegrees { get; init; } = 30;

    /// <summary>A sync to coordinates is refused if it is on the other side of the meridian from where the mount points.</summary>
    public bool NoSyncPastMeridian { get; init; }

    /// <summary>Limits, or null for the driver's defaults.</summary>
    public LimitSettings? Limits { get; init; }

    /// <summary>Axis travel of a fork or altazimuth mount, or null for the defaults of its type.</summary>
    public AxisTravelSettings? AxisTravel { get; init; }

    /// <summary>Guide rates, or null for the driver's defaults.</summary>
    public GuideRateSettings? GuideRates { get; init; }

    /// <summary>What happens at a limit.</summary>
    public LimitActionSettings LimitActions { get; init; } = new();

    /// <summary>The mount API may send raw commands.</summary>
    public bool AllowRawCommands { get; init; }

    /// <summary>
    /// The pulses offered for the dashboard's guide buttons, apart from <see cref="GuideRates"/>, which ASCOM
    /// clients guide at.
    /// </summary>
    public IReadOnlyList<GuidePulse> GuidePulses { get; init; } = DefaultGuidePulses;

    /// <summary>The degrees a second offered for the dashboard's direction buttons.</summary>
    public IReadOnlyList<double> MoveRates { get; init; } = DefaultMoveRates;

    /// <summary>Allow for refraction when converting from and to J2000 coordinates; on as in GSServer.</summary>
    public bool Refraction { get; init; } = true;

    /// <summary>Ask before parking, as GSServer's park dialog does.</summary>
    public bool ConfirmPark { get; init; } = true;

    /// <summary>Ask before finding home, as GSServer's home dialog does.</summary>
    public bool ConfirmFindHome { get; init; } = true;

    /// <summary>Ask whether the mount is at its home position before connecting from the pages.</summary>
    public bool HomeWarning { get; init; } = true;

    /// <summary>The hand control's direction keys do nothing while a go to is under way.</summary>
    public bool DisableKeysOnGoTo { get; init; }

    /// <summary>How often an altazimuth mount is told where to go while tracking, in milliseconds.</summary>
    public int AltAzIntervalMs { get; init; } = 2500;

    /// <summary>The least right ascension guide pulse, in milliseconds; a shorter one is left out. GSServer's is 20.</summary>
    public int MinPulseRaMs { get; init; } = 20;

    /// <summary>The least declination guide pulse, in milliseconds; a shorter one is left out. GSServer's is 20.</summary>
    public int MinPulseDecMs { get; init; } = 20;

    /// <summary>How near the target, in degrees, a go to must end.</summary>
    public double GotoPrecisionDegrees { get; init; } = 0.001;

    /// <summary>
    /// A speeding up of right ascension tracking, in hundred-thousandths of the rate. GSServer's RA tracking offset.
    /// </summary>
    public int RaTrackingOffset { get; init; }

    /// <summary>
    /// What the mount may say it can do to ASCOM clients and the pages, for any driver. A driver's own limits stay.
    /// </summary>
    public MountCapabilities Can { get; init; } = new();

    /// <summary>The Charts tab is shown on the mount's pages.</summary>
    public bool ShowChartsTab { get; init; } = true;

    /// <summary>The Snap tab is shown on the mount's pages.</summary>
    public bool ShowSnapTab { get; init; } = true;

    /// <summary>The 3D model tab is shown on the mount's pages.</summary>
    public bool ShowModelTab { get; init; } = true;

    /// <summary>The Stats tab is shown on the mount's pages.</summary>
    public bool ShowStatsTab { get; init; } = true;

    /// <summary>
    /// The PEC tab is shown on the mount's pages, with the PEC button on its Actions card. Off to start with; off, no
    /// curve is captured or played.
    /// </summary>
    public bool ShowPecTab { get; init; }

    /// <summary>The Polar tab is shown on the mount's pages (an equatorial mount's; an alt-az mount has none).</summary>
    public bool ShowPolarTab { get; init; } = true;

    /// <summary>The Points tab, the pointing model, is shown on the mount's pages while the server's pointing model switch is on.</summary>
    public bool ShowPointsTab { get; init; } = true;

    /// <summary>The Gym tab is shown on the mount's pages. Off to start with; turning it off ends a run.</summary>
    public bool ShowGymTab { get; init; }

    /// <summary>Which notices show on this mount's own pages.</summary>
    public PageNoticeSettings PageNotices { get; init; } = new();

    /// <summary>The spiral search's steps and limits.</summary>
    public SpiralSettings Spiral { get; init; } = new();

    /// <summary>The telescope's sizes, which ASCOM applications and the spiral search use.</summary>
    public OpticsSettings Optics { get; init; } = new();

    /// <summary>The name ASCOM applications are told; null gives the usual one.</summary>
    public string? InstrumentName { get; init; }

    /// <summary>The description ASCOM applications are told; null gives the usual one.</summary>
    public string? InstrumentDescription { get; init; }

    /// <summary>The speeds the tracking rates stand for.</summary>
    public BaseTrackingRates BaseRates { get; init; } = new();

    /// <summary>Announce aloud what this mount does.</summary>
    public bool Voice { get; init; }

    /// <summary>
    /// Whether the voice speaks while the phone hand control is connected and the desktop is not. Off keeps the server's computer
    /// quiet for what is done from the phone.
    /// </summary>
    public bool VoiceWhenPhoneOnly { get; init; } = true;

    /// <summary>
    /// The mount's model as chosen in the setup wizard, which only the wizard shows; blank for one not in its list, and
    /// null where it was set up before this was saved.
    /// </summary>
    public string? MountModel { get; init; }

    /// <summary>How the mount's 3D view looks.</summary>
    public Model3DSettings Model3D { get; init; } = new();

    /// <summary>The Charts card.</summary>
    public ChartSettings Charts { get; init; } = new();

    /// <summary>The Snap card.</summary>
    public SnapSettings Snap { get; init; } = new();

    /// <summary>Where PHD2 listens, for the pulse chart and for dithering.</summary>
    public PhdSettings Phd { get; init; } = new();

    /// <summary>Software periodic error correction: capture and playback.</summary>
    public PecSettings Pec { get; init; } = new();

    /// <summary>The Polar tab: the pole-star clock and the drift alignment.</summary>
    public PolarSettings Polar { get; init; } = new();

    /// <summary>The Gym tab: how far it may turn the mount, and its pauses.</summary>
    public GymSettings Gym { get; init; } = new();

    /// <summary>
    /// Motor steps of extra declination travel given to a guide pulse that reverses direction, to take up the
    /// gears' backlash; 0 adds none.
    /// </summary>
    public int DecBacklashSteps { get; init; }

    /// <summary>The most steps of backlash that may be set.</summary>
    public const int LargestBacklashSteps = 100000;

    /// <summary>The longest <see cref="VoicePrefix"/>.</summary>
    public const int LongestVoicePrefix = 20;

    /// <summary>
    /// What is said at the start of each announcement. Null, the usual, is the slot's number; blank is nothing.
    /// </summary>
    public string? VoicePrefix { get; init; }

    /// <summary>The areas left unsaid when <see cref="Voice"/> is on; all are said unless listed.</summary>
    public IReadOnlyList<VoiceArea> VoiceMuted { get; init; } = [];

    /// <summary>The installed voice for its announcements, or empty for the computer's usual one.</summary>
    public string VoiceName { get; init; } = "";

    /// <summary>How loud its announcements are, 0 to 100 (GSServer's 50 to start with).</summary>
    public int VoiceVolume { get; init; } = 50;

    /// <summary>Who may command the slot.</summary>
    public ControlMode ControlMode { get; init; } = ControlMode.AscomOnly;

    /// <summary>Settings owned and validated by the driver.</summary>
    public JsonObject DriverSettings { get; init; } = [];
}
