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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;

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
/// <param name="SitePush">The site a program gave the mount, while it still stands; otherwise null.</param>
/// <param name="MoveRates">The slot's rates for the direction buttons, in degrees a second.</param>
/// <param name="GuidePulses">The slot's guide pulses.</param>
/// <param name="Parking">The slot's park positions, the one chosen, and whether it is parked there.</param>
/// <param name="Latitude">The latitude in use, or the saved site's when not connected; null if there is none.</param>
/// <param name="Snap">The snap ports, or null when not connected or the mount has none.</param>
/// <param name="Scales">What the charts need of a connected mount, or null when not connected.</param>
/// <param name="HomeSensor">The connected mount has home sensors to search for.</param>
/// <param name="AutoHomeProgress">How far an auto home under way has got, 0 to 100, or null if none is.</param>
/// <param name="AutoHomeSensor">The slot's saved sensor positions, or null for 90, 90.</param>
/// <param name="AutoHomeOutcome">How the last auto home ended, or null if none has or one is under way.</param>
/// <param name="NorthernDeclinationMirrored">See <see cref="Drivers.DriverCapabilities.NorthernDeclinationMirrored"/>.</param>
/// <param name="FlipAvailable">The mount stands where it can be flipped to the other side now.</param>
/// <param name="Coordinates">The coordinates the connected mount's positions are given in, or null.</param>
/// <param name="PPec">The periodic error correction, or null when not connected or the mount has none.</param>
/// <param name="Optics">The telescope's saved sizes.</param>
/// <param name="Spiral">The spiral search's saved steps and limits.</param>
/// <param name="Choices">What the mount's pages ask first and disable, as set up.</param>
/// <param name="Home">Where home is, in mount angles; null while not connected.</param>
/// <param name="UsualPark">
/// Where the built-in park position, Default, is, in mount angles, connected or not; null for a slot with no driver,
/// and for a fork with no site while not connected.
/// </param>
/// <param name="Speed1">Axis 1 as measured from its positions, or null when not connected or stale.</param>
/// <param name="Speed2">The same for axis 2.</param>
/// <param name="Meridian">A German mount set against its hour angle limits, or null.</param>
/// <param name="Supply">The supply as the mount last reported it, or null.</param>
/// <param name="Guiding">The guide pulses just arrived, or null when not connected.</param>
/// <param name="Headroom">The nearest limit, or null when parked, not connected or there is none.</param>
/// <param name="Health">How the link is doing, or null before a position or when not connected.</param>
/// <param name="Watchdog">What the client watchdog sees, or null when it is off or the mount is not connected.</param>
/// <param name="MeridianTest">
/// <see cref="IMountPanel.MeridianTest"/> can be done: the connected mount is a Simulator, and a German one.
/// </param>
/// <param name="PastLimit">The moves by hand that would go further past a limit already passed.</param>
/// <param name="Sky">Which of the phone's direction buttons are turned round to go where their letters say.</param>
public sealed record MountPanelState(
    int Slot, string DisplayName, bool Connected, bool ConnectedHere, int Clients, ControlMode ControlMode,
    MountSnapshot? Snapshot, bool Stale, string? Failure, MountCapabilities? Capabilities, AlignmentMode? Mode,
    LinkStatistics? Link, IReadOnlyList<PulseEntry> Pulses, SitePushView? SitePush = null,
    IReadOnlyList<double>? MoveRates = null, IReadOnlyList<GuidePulse>? GuidePulses = null,
    ParkSettings? Parking = null, double? Latitude = null, SnapState? Snap = null, ChartScales? Scales = null,
    bool HomeSensor = false, int? AutoHomeProgress = null, AxisPosition? AutoHomeSensor = null,
    AutoHomeOutcome? AutoHomeOutcome = null, bool NorthernDeclinationMirrored = false,
    bool FlipAvailable = false, EquatorialSystem? Coordinates = null, PPecState? PPec = null,
    OpticsSettings? Optics = null, PanelChoices? Choices = null,
    SpiralSettings? Spiral = null, AxisPosition? Home = null, AxisPosition? UsualPark = null,
    AxisReading? Speed1 = null, AxisReading? Speed2 = null, MeridianReading? Meridian = null,
    SupplyReading? Supply = null, GuideActivity? Guiding = null, LimitHeadroom? Headroom = null, LinkHealth? Health = null,
    WatchdogLine? Watchdog = null, bool MeridianTest = false, PastLimitMoves PastLimit = default,
    SkyTurns Sky = default);

/// <summary>
/// The phone's pad is marked N, S, E and W. N and W turn their axis the positive way of
/// <see cref="IMountPanel.MoveAxis"/> unless turned here, because on this side of the pier or in this hemisphere that
/// would take them the other way on the sky. Neither is turned for an altazimuth mount.
/// </summary>
/// <param name="EastWest">W and E are turned round.</param>
/// <param name="NorthSouth">N and S are turned round.</param>
public readonly record struct SkyTurns(bool EastWest, bool NorthSouth)
{
    /// <summary>A button's sign for this axis, turned if it has to be.</summary>
    public int Turn(Axis axis, int sign) => (axis == Axis.Axis1 ? EastWest : NorthSouth) ? -sign : sign;
}

/// <summary>Each axis and way of <see cref="IMountPanel.MoveAxis"/> that a limit already passed refuses.</summary>
public readonly record struct PastLimitMoves(bool Axis1Plus, bool Axis1Minus, bool Axis2Plus, bool Axis2Minus)
{
    /// <summary>Whether a move of this axis, this way, is refused.</summary>
    public bool Has(Axis axis, int sign) => (axis, sign > 0) switch
    {
        (Axis.Axis1, true) => Axis1Plus,
        (Axis.Axis1, false) => Axis1Minus,
        (_, true) => Axis2Plus,
        _ => Axis2Minus
    };
}

/// <summary>What the state bar says of the client watchdog.</summary>
/// <param name="Clients">Each client that has called, with its program's name if known.</param>
/// <param name="ActingInSeconds">Seconds until it acts, once its warning is up; otherwise null.</param>
/// <param name="Action">What it will do.</param>
/// <param name="State">What its wait for an absent client is doing, or what it last did.</param>
/// <param name="Hold">What holds it off, when the state is held.</param>
/// <param name="Minutes">The gone-time when armed; how long ago it acted when it has.</param>
/// <param name="ActsAt">The computer's time it will act, while armed with no program calling; otherwise null.</param>
public sealed record WatchdogLine(IReadOnlyList<WatchdogClient> Clients, int? ActingInSeconds, GoneAction Action,
    WatchdogState State = WatchdogState.Off, WatchdogHold Hold = WatchdogHold.None, int Minutes = 0,
    DateTime? ActsAt = null);

/// <summary>What the watchdog's wait for an absent client is doing, or what it last did.</summary>
public enum WatchdogState
{
    /// <summary>The watchdog is off for this mount.</summary>
    Off,

    /// <summary>The gone-time is off: only MoveAxis is watched.</summary>
    MovesOnly,

    /// <summary>No client has called, so there is nobody to miss.</summary>
    NoClient,

    /// <summary>The mount is parked.</summary>
    Parked,

    /// <summary>The mount is not tracking or moving.</summary>
    NotTracking,

    /// <summary>Something else has the mount in hand.</summary>
    Held,

    /// <summary>Waiting for the clients to be gone long enough.</summary>
    Armed,

    /// <summary>It parked the mount, and nobody has been there since.</summary>
    DidPark,

    /// <summary>It stopped tracking, and nobody has been there since.</summary>
    DidStopTracking,

    /// <summary>It raised an alert only, and nobody has been there since.</summary>
    DidAlert,

    /// <summary>A park or a stop of tracking did not complete.</summary>
    Failed,

    /// <summary>Its own park, or stop of tracking, is under way.</summary>
    Acting
}

/// <summary>What the watchdog waits for before it counts a client as gone.</summary>
public enum WatchdogHold
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>An auto home.</summary>
    AutoHome,

    /// <summary>A PEC capture.</summary>
    PecCapture,

    /// <summary>A drift alignment that is running by itself.</summary>
    DriftAlignment,

    /// <summary>A run of Gym.</summary>
    Gym
}

/// <summary>One ASCOM client as the state bar shows it.</summary>
/// <param name="Name">Its program's name, or null if that is not known.</param>
/// <param name="SecondsAgo">Seconds since it last called; 0 while a call runs.</param>
public sealed record WatchdogClient(string? Name, int SecondsAgo);

/// <summary>The setup choices that change what a mount's pages do.</summary>
/// <param name="ConfirmPark">Park asks first.</param>
/// <param name="ConfirmFindHome">Find home asks first.</param>
/// <param name="DisableKeysOnGoTo">The direction keys do nothing during a go to.</param>
/// <param name="ShowChartsTab">The Charts tab is shown.</param>
/// <param name="ShowSnapTab">The Snap tab is shown.</param>
/// <param name="ShowModelTab">The 3D model tab is shown.</param>
/// <param name="ShowStatsTab">The Stats tab is shown.</param>
/// <param name="HomeWarning">Connecting asks about the home position first.</param>
/// <param name="ParkedOnReturn">The mount was left parked and will be taken to be at its park position.</param>
/// <param name="ShowPolarTab">The Polar tab is shown.</param>
/// <param name="ShowPecTab">The PEC tab, and the PEC button on the Actions card, are shown.</param>
/// <param name="ShowPointsTab">The Points tab is shown.</param>
/// <param name="PointingOn">The mount's pointing model is running, so there is something for the Points tab to show.</param>
/// <param name="WatchdogOn">The client watchdog is switched on for the mount.</param>
/// <param name="ShowGymTab">The Gym tab is shown. Never on the phone.</param>
public sealed record PanelChoices(
    bool ConfirmPark, bool ConfirmFindHome, bool HomeWarning, bool DisableKeysOnGoTo, bool ShowChartsTab = true,
    bool ShowSnapTab = true, bool ShowModelTab = true, bool ShowStatsTab = true, bool ParkedOnReturn = false,
    bool ShowPecTab = false, bool ShowPolarTab = true, bool ShowPointsTab = true, bool PointingOn = false,
    bool WatchdogOn = false, bool ShowGymTab = false);

/// <summary>A mount's periodic error correction.</summary>
/// <param name="On">The correction is on.</param>
/// <param name="Training">The mount is training.</param>
public sealed record PPecState(bool On, bool Training);

/// <summary>
/// What a dashboard can do with its slot. The user interface commands whatever the control mode, which governs
/// ASCOM and API clients. Refusals are thrown, with a message fit to show.
/// </summary>
public interface IMountPanel
{
    /// <summary>The slot now.</summary>
    MountPanelState Read();

    /// <summary>
    /// Says something a button on a page did, if the mount's voice and that area are on. Never fails.
    /// </summary>
    void Announce(MountAnnouncement what, string? detail = null) { }

    /// <summary>
    /// A direction button of the hand control has gone down, for the log: the button (Left, Right, Up, Down, NE, NW,
    /// SE or SW, as drawn on the pad) and the speed, counted from 1. Never fails.
    /// </summary>
    void NoteHandMove(string button, int speed) { }

    /// <summary>An axis that the hand control set moving has been told to stop, for the log. Never fails.</summary>
    void NoteHandStop(Axis axis) { }

    /// <summary>The hand control's speed has been changed, for the log. Never fails.</summary>
    void NoteHandSpeed(int speed, bool faster) { }

    /// <summary>
    /// A held axis was let go because the page stopped saying that a finger was on its button, for the log. Never fails.
    /// </summary>
    void NoteHandLost(Axis axis) { }

    /// <summary>An emergency all stop was asked for on a phone: said in the log with the device and address.</summary>
    void NoteHandEmergency(string who) { }

    /// <summary>Joins the slot's clients, connecting the mount if need be.</summary>
    void Connect();

    /// <summary>Leaves them.</summary>
    void Disconnect();

    /// <summary>Someone is here: the client watchdog starts its wait again.</summary>
    void KeepGoing() { }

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

    /// <summary>
    /// Makes a park position the one Park goes to: a saved one, or the built-in one for null or its name, Default, in
    /// any letter case.
    /// </summary>
    void ChoosePark(string? name);

    /// <summary>
    /// Saves a park position: a new one, or in place of the one named. The built-in one, Default, cannot be changed,
    /// and its name cannot be given to another.
    /// </summary>
    void SaveParkPosition(string? previous, ParkPosition park);

    /// <summary>
    /// Removes a saved park position; if it was chosen, the built-in one, Default, is. That one cannot be removed.
    /// </summary>
    void DeleteParkPosition(string name);

    /// <summary>
    /// What a slew to these coordinates would do now, or null if that cannot be told. The mount is asked nothing and
    /// nothing moves.
    /// </summary>
    SlewPreview? PreviewSlew(EquatorialCoordinates target) => null;

    /// <summary>
    /// A slew to these coordinates that keeps the side of the pier where it can, as <see cref="SlewKeepingSide"/>
    /// makes it, would change the side.
    /// </summary>
    bool WouldFlip(EquatorialCoordinates target);

    /// <summary>
    /// Slews to these coordinates on the side of the pier the mount is on, where that side reaches them, whatever the
    /// mount's GoTo side setting. A point of a spiral search is slewed to in this way.
    /// </summary>
    void SlewKeepingSide(EquatorialCoordinates target) => Slew(target);

    /// <summary>
    /// Slews to where the mount points, on the normal side of the pier, with the counterweight down, whatever the
    /// mount's GoTo side setting. A German mount with its counterweight up turns over for it: a meridian flip.
    /// </summary>
    void SlewToNormalSide() { }

    /// <summary>Starts parking.</summary>
    void Park();

    /// <summary>Unparks.</summary>
    void Unpark();

    /// <summary>
    /// Saves where the mount is now as the chosen park position, over what it was. With Default chosen, which never
    /// changes, it is saved as a new position, "Default1" or the next free number, and that one is chosen.
    /// </summary>
    void SetPark();

    /// <summary>Slews to the home position.</summary>
    void FindHome();

    /// <summary>
    /// Tells the mount it is at home, or at a park position, without moving it.
    /// </summary>
    /// <param name="home">The home position, and not a park position.</param>
    /// <param name="park">The park position's name; null or Default, in any letter case, is the built-in one.</param>
    void ReSync(bool home, string? park = null) => throw new NotSupportedException("This mount cannot be resynced");

    /// <summary>
    /// Sets a simulated German mount up to try which side of the pier a GoTo near the meridian takes: tells it, without
    /// a slew, that it stands at a test park beside the pier, with the counterweight almost level, switches tracking on
    /// and marks the log. No park position is saved. The slew is for the user to start.
    /// </summary>
    /// <param name="parkWest">The park is on the west side of the pier, and not the east.</param>
    /// <param name="minutesEast">How long before it crosses the meridian the target is.</param>
    /// <returns>
    /// The target, in the coordinates that <see cref="Slew"/> takes; null, with nothing done, for any other mount.
    /// </returns>
    EquatorialCoordinates? MeridianTest(bool parkWest, int minutesEast) => null;

    /// <summary>Searches for the home sensors, with the choices of GSServer's dialog.</summary>
    /// <param name="maximumDegrees">How far to search on each axis.</param>
    /// <param name="declinationOffsetDegrees">The side saddle offset of a German equatorial mount, or 0.</param>
    void AutoHome(int maximumDegrees = 100, int declinationOffsetDegrees = 0);

    /// <summary>Keeps the spiral search's steps and limits for the mount.</summary>
    void SaveSpiral(SpiralSettings spiral) => throw new NotSupportedException();

    /// <summary>Saves where a German equatorial mount's home sensors are; null is 90, 90.</summary>
    void SaveAutoHomeSensor(AxisPosition? sensor) =>
        throw new NotSupportedException("The home sensor positions cannot be saved here");

    /// <summary>
    /// Links the mount again to the saved site it used before a program changed its site, as that site is now. Refused
    /// while the mount slews or is parked, while a drift alignment runs, and when there is no such site.
    /// </summary>
    void GoBackToSavedSite() => throw new NotSupportedException("This mount cannot go back to its saved site");

    /// <summary>
    /// Slews to the same position from the other side of the pier, or for other mounts the other way round, within
    /// the limits.
    /// </summary>
    void FlipSideOfPier() => throw new NotSupportedException("This mount cannot change its side of the pier");

    /// <summary>Asks the connected mount about itself.</summary>
    GS.Mounts.Abstractions.Drivers.MountInformation ReadMountInformation() =>
        throw new NotSupportedException("This mount gives no information");

    /// <summary>Sends a guide pulse.</summary>
    void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond);

    /// <summary>Starts the exposure sequence of snap port 1 or 2 with the saved settings.</summary>
    void StartSnap(int port) => throw new NotSupportedException("This mount has no snap ports");

    /// <summary>Pauses a port's sequence before its next exposure, or goes on.</summary>
    void PauseSnap(int port) { }

    /// <summary>Ends a port's sequence and switches the port off.</summary>
    void StopSnap(int port) { }

    /// <summary>PHD2's connection and guide steps for this slot.</summary>
    PhdState ReadPhd() => PhdState.Off;

    /// <summary>Starts connecting to PHD2 at the saved address.</summary>
    void ConnectPhd() { }

    /// <summary>Disconnects from PHD2.</summary>
    void DisconnectPhd() { }

    /// <summary>Whether PEC can be switched on, and whether it is, without the curves and traces.</summary>
    PecStatus ReadPecStatus() => default;

    /// <summary>The slot's software PEC: its capture, its models and its playback.</summary>
    PecPanelState ReadPec() => PecPanelState.None;

    /// <summary>The pole-star clock for the slot's site, made with the settings saved on the Polar tab.</summary>
    PoleClockState ReadPoleClock() => PoleClockState.None;

    /// <summary>
    /// Turns the right ascension axis to its home position, tracking off and the declination axis left where it is,
    /// as a normal slew: it can be stopped like any.
    /// </summary>
    void RotateRaToHome() => throw new NotSupportedException("This mount cannot turn its right ascension axis home");

    /// <summary>Starts gathering a new curve. Playback stops while it runs.</summary>
    /// <param name="source">Where the errors come from.</param>
    /// <param name="cycles">Worm turns to gather, 1 to 5.</param>
    /// <param name="tonight">Name the curve for tonight, choose it and start playing it once it is made.</param>
    void StartPecCapture(PecSource source, int cycles, bool tonight = false) =>
        throw new NotSupportedException("This mount has no software PEC");

    /// <summary>
    /// Finds where along the worm the chosen curve now is, from a half or one worm turn of errors, moves it there and
    /// plays it.
    /// </summary>
    void StartPecResync(PecSource source, double turns) =>
        throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Ends a capture without making a model.</summary>
    void StopPecCapture() { }

    /// <summary>Chooses the model played back.</summary>
    void SelectPecModel(string name) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Gives a saved model a new name.</summary>
    void RenamePecModel(string name, string newName) =>
        throw new NotSupportedException("This mount has no software PEC");

    /// <summary>
    /// A saved model as a file to download: this server's JSON, or, for PEMPro, an EQMOD PEC file.
    /// </summary>
    /// <returns>The file's name and contents.</returns>
    (string FileName, string Contents) ExportPecModel(string name, bool pemPro) =>
        throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Takes in a model file, JSON or an EQMOD PEC file from PEMPro; returns the name it is kept under.</summary>
    string ImportPecModel(string contents, string fileName) =>
        throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Deletes a saved model; if it was playing, playback stops.</summary>
    void DeletePecModel(string name) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Starts or stops playback of the chosen model.</summary>
    /// <param name="on">Start, or stop.</param>
    /// <param name="evenIfOutOfSync">
    /// Start a curve that is probably out of step with the worm, as the owner has been asked and agreed.
    /// </param>
    void SetPecPlayback(bool on, bool evenIfOutOfSync = false) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Starts or stops drawing the mount's error, with no curve playing.</summary>
    void SetPecWatch(bool on) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>How much of the curve playback corrects, 0 to 1.2.</summary>
    void SetPecGain(double gain) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Moves the played curve along the worm, -180 to 180 degrees.</summary>
    void SetPecPhaseShift(double degrees) => throw new NotSupportedException("This mount has no software PEC");

    /// <summary>Switches the client watchdog, as the box on the Setup page does; its other settings stay.</summary>
    void SetWatchdog(bool on) => throw new NotSupportedException();

    /// <summary>Switches periodic error correction, and keeps the choice for later connections.</summary>
    void SetPPec(bool on) => throw new NotSupportedException("This mount has no pPEC");

    /// <summary>Starts training periodic error correction, for which the mount must be tracking, or stops it.</summary>
    void SetPPecTraining(bool on) => throw new NotSupportedException("This mount has no pPEC");

    /// <summary>Writes points of a chart to the log.</summary>
    void LogChart(string chart, IReadOnlyList<string> points) { }

    /// <summary>The drift alignment as the card shows it.</summary>
    DriftState ReadDrift() => DriftState.None;

    /// <summary>Starts a drift alignment stage: it checks PHD2 and the mount and asks for the slew to be confirmed.</summary>
    void StartDrift(DriftStage stage) => throw new NotSupportedException("This mount has no drift alignment");

    /// <summary>The person confirms the slew the stage asked about.</summary>
    void ConfirmDriftSlew() { }

    /// <summary>The knob was turned: measure the stage again.</summary>
    void MeasureDriftAgain() { }

    /// <summary>Ends the stage, puts PHD2's declination guide mode back and stops any slew it began.</summary>
    void StopDrift() { }

    /// <summary>How a run of Gym stands, or how the last one ended.</summary>
    GymState ReadGym() => new();

    /// <summary>
    /// Every reason why a run of Gym would be refused now, were the risks agreed to. Nothing is started.
    /// </summary>
    IReadOnlyList<GymReason> WhyNotGym(GymRequest request) => [];

    /// <summary>Starts a run of Gym. Returns every reason why not; none if it has started.</summary>
    IReadOnlyList<GymReason> StartGym(GymRequest request) => throw new NotSupportedException("This mount has no Gym");

    /// <summary>Stops the mount at once and ends the run. Stops the mount too when there is no run.</summary>
    void StopGym() => throw new NotSupportedException("This mount has no Gym");

    /// <summary>Answers the question that a run of Gym asks.</summary>
    void AnswerGym(bool yes) => throw new NotSupportedException("This mount has no Gym");

    /// <summary>Saves how far each axis may turn in Gym. Refused during a run.</summary>
    void SaveGymRange(GymRange range) => throw new NotSupportedException("This mount has no Gym");

    /// <summary>The browser tab that a run was started in is there, and can be seen or not. Said once a second, and not logged.</summary>
    void GymHere(Guid page, bool visible) { }

    /// <summary>A browser tab has gone: a run that was started in it ends.</summary>
    void GymLeft(Guid page) { }

    /// <summary>
    /// Marks where each axis that turns now is, on the gear map; between two moves, those that the last one turned.
    /// Returns the marks made: none if nothing has moved yet.
    /// </summary>
    IReadOnlyList<GymMark> MarkGymSpot() => throw new NotSupportedException("This mount has no Gym");

    /// <summary>The gear map as it is now. The mount is asked nothing.</summary>
    GymMapView ReadGymMap() => GymMapView.Empty;

    /// <summary>The places that were marked in Gym since its map was begun, the newest first.</summary>
    IReadOnlyList<GymSpot> ReadGymSpots() => [];

    /// <summary>Takes away every mark of a place. Refused while a run is on.</summary>
    /// <param name="spot">The place, as <see cref="ReadGymSpots"/> gave it.</param>
    void RemoveGymSpot(GymSpot spot) => throw new NotSupportedException("This mount has no Gym");

    /// <summary>The last minutes of the run that is on, or of the last one, oldest first.</summary>
    IReadOnlyList<GymSample> ReadGymTrace() => [];

    /// <summary>The runs kept, newest first.</summary>
    IReadOnlyList<GymPastRun> ReadGymRuns() => [];

    /// <summary>The user says that a clutch was released, so that the gear map may no longer line up.</summary>
    void GymClutchReleased() => throw new NotSupportedException("This mount has no Gym");

    /// <summary>
    /// The moves of each test as a run would make them. The mount is told nothing. Empty with no mount connected.
    /// </summary>
    IReadOnlyList<GymPlan> PreviewGym(GymRequest request) => [];

    /// <summary>Clears the gear map. Refused while a run is on.</summary>
    void StartNewGymMap() => throw new NotSupportedException("This mount has no Gym");

    /// <summary>Tries again to put PHD2's declination guide mode back where an earlier drift alignment could not.</summary>
    void RestoreDriftGuiding() { }

    /// <summary>The pointing model as its card shows it; <see cref="PointingModelState.Off"/> while the server's switch is off.</summary>
    PointingModelState ReadPointingModel() => PointingModelState.Off;

    /// <summary>
    /// The mount's polar error as the pointing model has it, for the 3D view: null unless MA and ME are both determined. A light read, since
    /// the 3D view asks each time it draws.
    /// </summary>
    PolarErrorState? ReadPolarError() => null;

    /// <summary>The pole was adjusted by hand: the pointing model starts a new frame, since MA and ME have changed.</summary>
    void PointingPoleAdjusted() { }

    /// <summary>Answers the pointing model's move prompt: the mount moved or was re-aligned, or the telescope changed. Either starts a new frame.</summary>
    void PointingMoveAnswer(bool telescopeChanged) { }

    /// <summary>Includes a measurement the pointing model set aside (it is then kept against every later check), or sets one aside.</summary>
    void PointingSetIncluded(Guid id, bool include) { }

    /// <summary>Starts a new setup in the pointing model: the old frame is kept and never fitted with the new.</summary>
    void NewPointingSetup() { }

    /// <summary>Makes another pointing model the active one.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingSelectModel(Guid id) { }

    /// <summary>Makes a pointing model and uses it.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingNewModel(string name, string telescope) { }

    /// <summary>Changes a pointing model's name, telescope, note and whether it is on a permanent pier.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingChangeModel(Guid id, string name, string telescope, string note, bool permanentPier) { }

    /// <summary>Copies a pointing model with its measurements.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingCopyModel(Guid id, string name) { }

    /// <summary>Deletes a pointing model; <see cref="PointingUndoDelete"/> brings it back for 30 days.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingDeleteModel(Guid id) { }

    /// <summary>Resets the active pointing model: a new setup starts and nothing is carried from the ones before.</summary>
    void PointingResetModel() { }

    /// <summary>Deletes one earlier series of the active model. It cannot be undone from the app.</summary>
    void PointingDeleteSeries(Guid series) => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Starts a new series that an earlier one's syncs join once new syncs agree with them.</summary>
    void PointingCopyForward(Guid series) => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Gives up the copy that is waiting; the new series stays.</summary>
    void PointingCancelCopyForward() => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Undoes the sync series begun by hand, moving its syncs into the one before.</summary>
    void PointingUndoSeries() => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>A pointing model as a file to download: its name and contents.</summary>
    /// <exception cref="KeyNotFoundException">There is no such model, or the mount's model is not running.</exception>
    (string Name, string Contents) PointingExportModel(Guid id) => throw new KeyNotFoundException("There is no pointing model");

    /// <summary>Adds a pointing model from an exported file.</summary>
    /// <exception cref="InvalidDataException">The file is not a sound model.</exception>
    void PointingImportModel(string contents) => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Uses the active pointing model with this mount though it was made on another, starting a new setup.</summary>
    void PointingUseWithThisMount() => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Keeps the active pointing model after the telescope was said to have changed.</summary>
    void PointingKeepModel() => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Merges an automatically started pointing setup back into the one before.</summary>
    void PointingUndoSetup() => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Sets or clears a pointing model's default site; the mount's site does not change.</summary>
    void PointingSetModelSite(Guid id, int? siteId) => throw new NotSupportedException("This mount has no pointing model");

    /// <summary>Brings a deleted pointing model back.</summary>
    /// <exception cref="InvalidOperationException">Refused, with nothing changed; the message says why.</exception>
    void PointingUndoDelete(Guid id) { }

    /// <summary>Notes that the person looked at or held something, for the monitor only: it changes nothing.</summary>
    void NoteView(string what, string detail = "") { }

    /// <summary>A command from the pages failed: logged as an error, with what was asked and why it failed.</summary>
    void NoteFailure(string command, Exception error) { }
}
