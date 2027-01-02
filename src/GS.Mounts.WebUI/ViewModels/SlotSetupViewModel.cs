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
using GS.Mounts.Abstractions;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A part of the setup page that has a dialog of its own.</summary>
public enum SetupPart
{
    MoveRates,
    PulseRates,
    Driver
}

/// <summary>A serial port offered on the setup page.</summary>
/// <param name="Port">Its name.</param>
/// <param name="Usb">It is a USB adapter with an identity of its own.</param>
/// <param name="Present">It is on the computer now.</param>
public sealed record PortOption(string Port, bool Usb, bool Present);

/// <summary>
/// One slot's settings as text a person edits. Numbers are in the language of the interface; an empty box means
/// none, where a setting may be absent.
/// </summary>
public sealed class SlotSetupViewModel : ObservableObject
{
    private readonly ISlotSetup _setup;
    private readonly ISiteManager? _sites;
    private string _choice = "";
    private string _shownPark = "";
    private (string, string, string, string, string, string) _shownSite;
    private bool _fahrenheit;
    private double _temperature = ObservingSite.UsualTemperatureC;
    private string _lastSyncLimit = "30";
    private string? _error;
    private string? _portsProblem;
    private const string NewSlotDriver = "Simulator";
    private const double NoAltitudeLimit = -90;
    private string _shownAltitude = "";
    private string _shownEast = "";
    private string _shownWest = "";
    private GotoSide _shownGotoSide;
    private string _shownKeepSideMove = "";
    private string _shownTrackingMargin = "";
    private string _shownRa = "";
    private string _shownDec = "";

    private readonly ISpeech? _speech;

    public SlotSetupViewModel(ISlotSetup setup, int slot, ISiteManager? sites = null, ISpeech? speech = null)
    {
        _connection = new ConnectionEntry(setup.SerialPorts, () => setup.Get(slot).Transport);
        _setup = setup;
        _sites = sites;
        _speech = speech;
        Slot = slot;
        try
        {
            Voices = speech?.Voices() ?? [];
        }
        catch (Exception)
        {
            // A computer without speech has no voices to offer.
            Voices = [];
        }
        Load();
    }

    /// <summary>There are speakers to speak through.</summary>
    public bool CanSpeak => _speech is not null;

    /// <summary>The installed voices.</summary>
    public IReadOnlyList<string> Voices { get; }

    /// <summary>The mount's voice, or empty for the computer's usual one.</summary>
    public string VoiceName { get; set; } = "";

    public int VoiceVolume { get; set; }

    /// <summary>Says something with the voice and volume chosen, saved or not.</summary>
    public void TryVoice(string words)
    {
        try
        {
            _speech?.Say(words, VoiceName, VoiceVolume);
            ErrorMessage = null;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }

    public int Slot { get; }

    /// <summary>The saved sites a slot can link to.</summary>
    public IReadOnlyList<Site> Sites => _sites?.GetAll() ?? [];

    /// <summary>A saved site's id as text, or empty for values of the slot's own.</summary>
    public string SiteChoice
    {
        get => _choice;
        set
        {
            // Leaving a saved site starts the slot's own values from the site's.
            if (value.Length == 0 && Chosen is { } site) Show(site.ToObservingSite(), site.Name);
            _choice = value;
        }
    }

    /// <summary>A saved site is chosen, present or not.</summary>
    public bool IsLinked => _choice.Length > 0;

    /// <summary>The chosen saved site is no longer there.</summary>
    public bool SiteMissing => IsLinked && Chosen is null;

    /// <summary>The chosen saved site, if it is there.</summary>
    public Site? Chosen => int.TryParse(_choice, CultureInfo.InvariantCulture, out var id) ? _sites?.Get(id) : null;

    /// <summary>The name of the slot's own site.</summary>
    public string SiteName { get; set; } = "";

    public bool AllowClientSiteChanges { get; set; }

    public IReadOnlyList<DriverChoice> Drivers => _setup.Drivers;

    /// <summary>The chosen driver's own fields.</summary>
    public IReadOnlyList<DriverSettingField> DriverFields =>
        Drivers.FirstOrDefault(d => d.DriverId == DriverId)?.Fields ?? [];

    /// <summary>The chosen driver's name, for the heading over its settings.</summary>
    public string DriverName => Drivers.FirstOrDefault(d => d.DriverId == DriverId)?.DisplayName ?? DriverId;

    public bool Connected { get; private set; }

    private MountFirmware? _firmware;

    private IReadOnlyList<string> _unsupported = [];

    /// <summary>The chosen driver's choice of command set, offered with the connection; null if it has none.</summary>
    public DriverSettingField? CommandSetField => DriverFields.FirstOrDefault(f => f.CommandSet);

    /// <summary>The driver's fields offered on the mount card itself.</summary>
    public IReadOnlyList<DriverSettingField> PageFields => [.. DriverFields.Where(f => f.OnPage)];

    /// <summary>The driver's other everyday fields, for the dialog of its settings.</summary>
    public IReadOnlyList<DriverSettingField> DialogFields =>
        [.. DriverFields.Where(f => !f.CommandSet && !f.Advanced && !f.OnPage)];

    /// <summary>The driver's seldom needed fields, for the page's advanced section.</summary>
    public IReadOnlyList<DriverSettingField> AdvancedFields => [.. DriverFields.Where(f => !f.CommandSet && f.Advanced)];

    /// <summary>Puts the advanced section's defaults in its boxes, to be saved like anything typed.</summary>
    public void ResetAdvanced()
    {
        PositionJumpAllowance = Text(new SlotSettings { Slot = Slot }.PositionJumpAllowanceDegrees);
        ResetFields(AdvancedFields);
        _setup.Announce(Slot, MountAnnouncement.DefaultsReset);
    }

    // A box locked while connected is left alone.
    private void ResetFields(IEnumerable<DriverSettingField> fields)
    {
        foreach (var field in fields.Where(f => !(Connected && f.LockedWhileConnected)))
            Fields[field.Key] = ShownDefault(field);
    }

    /// <summary>The connected mount's firmware lacks the advanced command set, so only the basic one can be used.</summary>
    public bool AdvancedUnsupported => Connected && _firmware is { AdvancedCommandSet: false };

    /// <summary>The connected mount is known not to support a setting of its driver, so that it does nothing.</summary>
    public bool Unsupported(DriverSettingField field) => Connected && _unsupported.Contains(field.Key);

    /// <summary>The connected mount's firmware version, if it says.</summary>
    public string? FirmwareVersion => _firmware?.Version;

    /// <summary>
    /// "True" for the advanced command set, "False" for the basic one: the one chosen, except that a mount without
    /// the advanced set shows the basic one. What was chosen is kept for a mount that has it.
    /// </summary>
    public string CommandSet
    {
        get => CommandSetField is not { } chosen ? ""
            : AdvancedUnsupported ? bool.FalseString : Fields.GetValueOrDefault(chosen.Key, "");
        set
        {
            if (CommandSetField is { } chosen && !AdvancedUnsupported) Fields[chosen.Key] = value;
        }
    }

    private readonly ConnectionEntry _connection;

    public bool NeedsConnection => Drivers.FirstOrDefault(d => d.DriverId == DriverId)?.UsesPort ?? false;

    /// <summary>No serial port was found.</summary>
    public bool NoPorts => _connection.NoPorts;

    /// <summary>Lists the serial ports again.</summary>
    public void RefreshPorts()
    {
        try
        {
            _connection.RefreshPorts();
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }

    /// <summary>Cable or network.</summary>
    public TransportKind ConnectionKind { get => _connection.Kind; set => _connection.Kind = value; }

    /// <summary>The serial port chosen.</summary>
    public string SerialPort { get => _connection.SerialPort; set => _connection.SerialPort = value; }

    /// <summary>The line speed.</summary>
    public string Baud { get => _connection.Baud; set => _connection.Baud = value; }

    /// <summary>The network address.</summary>
    public string NetworkAddress { get => _connection.NetworkAddress; set => _connection.NetworkAddress = value; }

    /// <summary>The network port.</summary>
    public string NetworkPort { get => _connection.NetworkPort; set => _connection.NetworkPort = value; }

    /// <summary>The serial ports to choose from.</summary>
    public IReadOnlyList<PortOption> PortOptions => _connection.PortOptions;

    /// <summary>The line speeds to choose from.</summary>
    public IReadOnlyList<string> BaudChoices => _connection.BaudChoices;

    /// <summary>
    /// Looks again whether the mount is connected, leaving what is typed. True if that has changed.
    /// </summary>
    public bool RefreshConnected()
    {
        var now = _setup.IsConnected(Slot);
        // The firmware is read while connecting, so it may be told after the connection is.
        var firmware = now ? _setup.Firmware(Slot) : null;
        var unsupported = now ? _setup.UnsupportedSettings(Slot) : [];
        if (now == Connected && firmware == _firmware && unsupported.SequenceEqual(_unsupported)) return false;
        (Connected, _firmware, _unsupported) = (now, firmware, unsupported);
        return true;
    }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            SetProperty(ref _error, value);
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    public string DriverId
    {
        get => _driver;
        set
        {
            if (value == _driver) return;
            _driver = value;
            FollowExampleSite();
            FollowHorizon();
            FollowPositions();
        }
    }

    private string _driver = "";
    private bool _exampleRemoved;

    /// <summary>The example site was taken away from a real mount, and none has been chosen in its place.</summary>
    public bool ExampleSiteRemoved => _exampleRemoved && _choice.Length == 0 && Latitude.Trim().Length == 0;

    // The example site is there to try the simulator: it goes when a real mount is chosen in its place, unless the
    // site has been changed on this page, and comes back with the simulator.
    private void FollowExampleSite()
    {
        var saved = _setup.Get(Slot);
        if (_sites is null || !ExampleSite.IsStillOn(saved, _sites)) return;
        if (ExampleSite.IsReal(_driver) && SiteBoxes == _shownSite)
        {
            _choice = "";
            Show(null, null);
            _exampleRemoved = true;
        }
        else if (_driver == ExampleSite.SimulatorDriver && ExampleSiteRemoved)
        {
            ShowSite(saved.Site);
            _exampleRemoved = false;
        }
    }

    // Setting up a mount: the slot has none yet, or has the simulator and is given a real one.
    private static bool SettingUp(SlotSettings saved, string driver) =>
        driver.Length > 0
        && (saved.DriverId is null
            || saved.DriverId == ExampleSite.SimulatorDriver && ExampleSite.IsReal(driver));

    // The horizon is the wizard's limit for a mount being set up, shown so that it can be taken off.
    private const string HorizonOffered = "0";

    private void FollowHorizon()
    {
        var saved = _setup.Get(Slot);
        // A horizon limit of the simulator's own goes with the slot; limits saved without one are offered it too.
        if (saved.Limits is { MinimumAltitudeDegrees: > NoAltitudeLimit }
            || saved.DriverId != ExampleSite.SimulatorDriver) return;
        if (SettingUp(saved, _driver) && MinimumAltitude == _shownAltitude) MinimumAltitude = HorizonOffered;
        else if (!SettingUp(saved, _driver) && MinimumAltitude == HorizonOffered) MinimumAltitude = _shownAltitude;
    }

    private bool _positionsSetAside, _positionsLost;

    /// <summary>
    /// The page has another kind of mount than the saved one, whose park positions it does not show. Set park here is
    /// not offered then: it would be for the saved one, and choose a new position in place of one not shown.
    /// </summary>
    public bool PositionsSetAside => _positionsSetAside;

    /// <summary>
    /// Saving removes the mount's park and home positions: they were made for the mount as it was set up before.
    /// </summary>
    public bool PositionsDropped => _positionsLost;

    /// <summary>
    /// Takes a value typed or chosen in one of the driver's boxes. A mount type that would change other settings with
    /// it is held in <see cref="AskedType"/> until agreed to.
    /// </summary>
    public void SetField(string key, string value)
    {
        if (key == MountTypeKey && WouldChangeOthers(value))
        {
            AskedType = value;
            return;
        }

        Fields[key] = value;
        FollowPositions();
    }

    /// <summary>The mount type chosen and waiting to be agreed to, or null.</summary>
    public string? AskedType { get; private set; }

    /// <summary>
    /// Takes a driver chosen on the page. One that would remove things from the mount is held in
    /// <see cref="AskedDriver"/> until agreed to.
    /// </summary>
    public void ChooseDriver(string value)
    {
        if (WouldLose(value))
        {
            AskedDriver = value;
            return;
        }

        DriverId = value;
    }

    /// <summary>The driver chosen and waiting to be agreed to, or null.</summary>
    public string? AskedDriver { get; private set; }

    /// <summary>The asked driver would remove park and home positions and axis travel, not only the parked mark.</summary>
    public bool AskedDriverDropsPositions => AskedDriver is { } driver && DropsPositions(_setup.Get(Slot), driver);

    /// <summary>Uses the asked driver.</summary>
    public void AcceptDriver()
    {
        if (AskedDriver is not { } driver) return;
        AskedDriver = null;
        DriverId = driver;
    }

    /// <summary>Leaves the driver as it was.</summary>
    public void CancelDriver() => AskedDriver = null;

    // What this choice would newly remove is asked about. A parked mount is no longer marked parked under any other
    // driver: asked on the step away from the saved one. The positions go with the first driver that cannot take them
    // over, by whatever steps it is reached.
    private bool WouldLose(string driver)
    {
        var saved = _setup.Get(Slot);
        if (_positionsSetAside || saved.DriverId is null || driver == saved.DriverId) return false;
        return saved.Park.AtPark && _driver == saved.DriverId
               || DropsPositions(saved, driver) && !DropsPositions(saved, _driver)
               && (saved.Park.Positions.Count > 0 || saved.HomePosition is not null || saved.AxisTravel is not null);
    }

    /// <summary>The park positions the asked type or driver would remove.</summary>
    public IReadOnlyList<string> PositionsAtStake => [.. _setup.Get(Slot).Park.Positions.Select(p => p.Name)];

    /// <summary>A home position of the mount's own would go too.</summary>
    public bool HomeAtStake => _setup.Get(Slot).HomePosition is not null;

    /// <summary>A limit or the watchdog parks at one of them. Default is not one of them: it stays.</summary>
    public bool LimitsAtStake
    {
        get
        {
            static bool Goes(string? park) => park is not null && !DefaultPark.Is(park);
            var saved = _setup.Get(Slot);
            var actions = saved.LimitActions;
            return actions.Meridian == LimitAction.Park && Goes(actions.MeridianPark)
                   || actions.Horizon == LimitAction.Park && Goes(actions.HorizonPark)
                   || Goes(saved.Watchdog.ParkName);
        }
    }

    /// <summary>Axis travel of the mount's own would go too: its figures are axis angles.</summary>
    public bool TravelAtStake => _setup.Get(Slot).AxisTravel is not null;

    /// <summary>The mount is parked, and would no longer be marked so.</summary>
    public bool ParkedAtStake => _setup.Get(Slot).Park.AtPark;

    /// <summary>Uses the asked mount type.</summary>
    public void AcceptType()
    {
        if (AskedType is not { } type) return;
        AskedType = null;
        Fields[MountTypeKey] = type;
        FollowPositions();
    }

    /// <summary>Leaves the mount type as it was.</summary>
    public void CancelType() => AskedType = null;

    private const string MountTypeKey = "mountType";

    private static AlignmentMode ModeNamed(string? name) =>
        Enum.TryParse<AlignmentMode>(name, true, out var mode) ? mode : AlignmentMode.GermanPolar;

    // Only the step away from the saved type is asked about: after it there is nothing more to lose.
    private bool WouldChangeOthers(string type)
    {
        var saved = _setup.Get(Slot);
        return !_positionsSetAside && saved.DriverId is not null && ModeNamed(type) != HemisphereTurn.ModeOf(saved)
               && (saved.Park.Positions.Count > 0 || saved.HomePosition is not null || saved.Park.AtPark
                   || saved.AxisTravel is not null);
    }

    // The mount type as the page has it; one that says nothing is German equatorial.
    private AlignmentMode ShownMode => ModeNamed(Fields.GetValueOrDefault(MountTypeKey));

    // Park and home positions are axis angles, and those saved for one kind of mount point elsewhere on another: a
    // real mount does not take over the simulator's, nor one type of mount another's. Axis travel is in axis angles
    // too. The wizard has the same rule.
    private bool DropsPositions(SlotSettings saved, string driver) =>
        saved.DriverId is not null && driver.Length > 0
        && (saved.DriverId == ExampleSite.SimulatorDriver && ExampleSite.IsReal(driver)
            || ShownMode != HemisphereTurn.ModeOf(saved));

    // What names Default stays, as Default is worked out for the mount there will be.
    private static SlotSettings WithoutPositions(SlotSettings slot)
    {
        static (LimitAction, string?) Left(LimitAction action, string? park) =>
            DefaultPark.Is(park) ? (action, park)
            : (action == LimitAction.Park ? LimitAction.StopTracking : action, null);
        var actions = slot.LimitActions;
        var (meridian, meridianPark) = Left(actions.Meridian, actions.MeridianPark);
        var (horizon, horizonPark) = Left(actions.Horizon, actions.HorizonPark);
        return slot with
        {
            Park = slot.Park with { Positions = [], Name = null, South = null, Latitude = null, Turned = false },
            HomePosition = null,
            AutoHomeSensor = null,
            AxisTravel = null,
            LimitActions = actions with
            {
                Meridian = meridian, MeridianPark = meridianPark, Horizon = horizon, HorizonPark = horizonPark
            },
            Watchdog = DefaultPark.Is(slot.Watchdog.ParkName) ? slot.Watchdog : slot.Watchdog with { ParkName = null }
        };
    }

    // What the page shows of them is what Save will leave. Default picked on the page and not saved yet stays too.
    private void FollowPositions()
    {
        var saved = _setup.Get(Slot);
        var aside = DropsPositions(saved, _driver);
        if (aside == _positionsSetAside) return;
        _positionsSetAside = aside;
        _positionsLost = aside && (saved.Park.Positions.Count > 0 || saved.HomePosition is not null);
        var shown = aside ? WithoutPositions(saved) : saved;
        _parks = shown.Park.Positions;
        ParkName = _shownPark = DefaultPark.NameOf(shown.Park);
        if (!DefaultPark.Is(MeridianPark))
            (MeridianAction, MeridianPark) = (shown.LimitActions.Meridian, shown.LimitActions.MeridianPark ?? "");
        if (!DefaultPark.Is(HorizonPark))
            (HorizonAction, HorizonPark) = (shown.LimitActions.Horizon, shown.LimitActions.HorizonPark ?? "");
        if (!DefaultPark.Is(WatchdogPark)) WatchdogPark = shown.Watchdog.ParkName ?? "";
        // Travel typed meanwhile is for the mount as it is chosen now, and stays.
        var (was, now) = (Travel(aside ? saved.AxisTravel : null), Travel(shown.AxisTravel));
        if ((Axis1Travel, Axis2Lower, Axis2Upper) == was) (Axis1Travel, Axis2Lower, Axis2Upper) = now;
    }

    private static (string, string, string) Travel(AxisTravelSettings? travel) =>
        (Text(travel?.Axis1Degrees), Text(travel?.Axis2LowerDegrees), Text(travel?.Axis2UpperDegrees));

    private void ShowSite(SlotSite? site)
    {
        _choice = site is { Mode: SiteMode.Linked, SiteId: { } linked }
            ? linked.ToString(CultureInfo.InvariantCulture)
            : "";
        Show(site?.Custom?.ToObservingSite(), site?.Custom?.Name);
    }
    public string DisplayName { get; set; } = "";
    public string ActiveIntervalMs { get; set; } = "";
    public string IdleIntervalMs { get; set; } = "";

    /// <summary>How many times a failed connection is reopened before the slot is disconnected, as typed.</summary>
    public string ReconnectAttempts { get; set; } = "";
    public string Latitude { get; set; } = "";
    public string Longitude { get; set; } = "";

    /// <summary>Turns coordinates typed in another form into decimal degrees.</summary>
    public void TidyCoordinates()
    {
        Latitude = Coordinates.Tidy(Latitude, CoordinateAxis.Latitude);
        Longitude = Coordinates.Tidy(Longitude, CoordinateAxis.Longitude);
    }

    /// <summary>The latitude in degrees, minutes and seconds, or empty if it cannot be read.</summary>
    public string LatitudeAlso => Coordinates.Dms(Latitude, CoordinateAxis.Latitude);

    public string LongitudeAlso => Coordinates.Dms(Longitude, CoordinateAxis.Longitude);
    public string Elevation { get; set; } = "";

    /// <summary>The site's temperature, in the unit chosen.</summary>
    public string Temperature { get; set; } = "";

    /// <summary>The temperature is shown and typed in Fahrenheit; it is kept in Celsius either way.</summary>
    public bool Fahrenheit
    {
        get => _fahrenheit;
        set
        {
            if (value == _fahrenheit) return;
            // A figure not edited is shown again from what it was read as, so that looking changes nothing.
            var untouched = Temperature == ViewModels.Temperature.Show(_temperature, _fahrenheit);
            var celsius = untouched ? _temperature : ViewModels.Temperature.Read(Temperature, _fahrenheit);
            var shownUntouched = _shownSite.Item6 == Temperature;
            _fahrenheit = value;
            if (celsius is { } known) Temperature = ViewModels.Temperature.Show(known, value);
            if (shownUntouched) _shownSite.Item6 = Temperature;
        }
    }

    /// <summary>A saved site's temperature, in the unit chosen.</summary>
    public string TemperatureOf(Site site) => ViewModels.Temperature.Show(site.TemperatureC, Fahrenheit);

    public bool Refraction { get; set; }

    // What the pages ask first, and the keys.
    public bool ConfirmPark { get; set; }
    public bool ConfirmFindHome { get; set; }
    public bool HomeWarning { get; set; }
    public bool DisableKeysOnGoTo { get; set; }

    private static readonly System.Reflection.PropertyInfo[] CanProperties =
        [.. typeof(MountCapabilities).GetProperties().Where(p => p.PropertyType == typeof(bool))];

    /// <summary>Each Can the mount may say it has, by its name; they apply whatever the driver.</summary>
    public Dictionary<string, bool> CanFlags { get; } = CanProperties.ToDictionary(p => p.Name, _ => true);

    /// <summary>Turns every Can on, to be saved or not like anything typed.</summary>
    public void ResetCan()
    {
        foreach (var name in CanFlags.Keys.ToList()) CanFlags[name] = true;
        _setup.Announce(Slot, MountAnnouncement.DefaultsReset);
    }

    private MountCapabilities Allowed()
    {
        var can = new MountCapabilities();
        foreach (var property in CanProperties) property.SetValue(can, CanFlags[property.Name]);
        return can;
    }

    /// <summary>The Charts tab is shown.</summary>
    public bool ShowChartsTab { get; set; } = true;

    /// <summary>The Snap tab is shown.</summary>
    public bool ShowSnapTab { get; set; } = true;

    /// <summary>The 3D model tab is shown.</summary>
    public bool ShowModelTab { get; set; } = true;

    /// <summary>The Stats tab is shown.</summary>
    public bool ShowStatsTab { get; set; } = true;

    /// <summary>The PEC tab, and its button on the Actions card, are shown.</summary>
    public bool ShowPecTab { get; set; }
    public bool ShowPolarTab { get; set; } = true;
    public bool ShowGymTab { get; set; }

    public bool ShowPointsTab { get; set; } = true;

    /// <summary>Critical notices show on this mount's pages.</summary>
    public bool NoticeCritical { get; set; } = true;

    /// <summary>Errors show on this mount's pages.</summary>
    public bool NoticeError { get; set; } = true;

    /// <summary>Warnings show on this mount's pages.</summary>
    public bool NoticeWarning { get; set; }

    // Guiding and go to figures.
    public string MinPulseRa { get; set; } = "";
    public string MinPulseDec { get; set; } = "";
    public string GotoPrecision { get; set; } = "";
    public string RaTrackingOffset { get; set; } = "";

    /// <summary>How often an altazimuth mount is told where to go, in milliseconds.</summary>
    public string AltAzInterval { get; set; } = "";

    // The telescope's sizes in millimetres, empty when not known.
    public string ApertureMm { get; set; } = "";
    public string FocalLengthMm { get; set; } = "";
    public string EyepieceStopMm { get; set; } = "";
    public string CameraWidthMm { get; set; } = "";
    public string CameraHeightMm { get; set; } = "";

    /// <summary>What ASCOM applications are told; empty gives the usual.</summary>
    public string InstrumentName { get; set; } = "";
    public string InstrumentDescription { get; set; } = "";
    /// <summary>Announce aloud what this mount does.</summary>
    public bool Voice { get; set; }

    /// <summary>Speak aloud while only the phone is connected.</summary>
    public bool VoiceWhenPhoneOnly { get; set; } = true;

    /// <summary>What is said before each announcement; the slot's number unless changed, and blank for nothing.</summary>
    public string VoicePrefix { get; set; } = "";

    private string UsualPrefix => Slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>Words as an announcement would say them with the prefix in the box.</summary>
    /// <param name="pattern">How a prefix, <c>{0}</c>, and the words, <c>{1}</c>, are put together.</param>
    /// <param name="words">The words.</param>
    public string Spoken(string pattern, string words) => VoicePrefix.Trim() is { Length: > 0 } prefix
        ? string.Format(CultureInfo.CurrentCulture, pattern, prefix, words)
        : words;

    private readonly HashSet<VoiceArea> _muted = [];

    /// <summary>This area is announced when voice is on.</summary>
    public bool Speaks(VoiceArea area) => !_muted.Contains(area);

    public void SetSpeaks(VoiceArea area, bool on)
    {
        if (on) _muted.Remove(area);
        else _muted.Add(area);
    }

    /// <summary>Settings from elsewhere have been taken in.</summary>
    public void AnnounceImported() => _setup.Announce(Slot, MountAnnouncement.SettingsImported);

    public string SiderealRate { get; set; } = "";
    public string SolarRate { get; set; } = "";
    public string LunarRate { get; set; } = "";
    public string KingRate { get; set; } = "";

    /// <summary>Puts the usual tracking rates in the boxes.</summary>
    public void ResetRates()
    {
        Show(new BaseTrackingRates());
        _setup.Announce(Slot, MountAnnouncement.DefaultsReset);
    }

    private void Show(BaseTrackingRates rates) =>
        (SiderealRate, SolarRate, LunarRate, KingRate) =
        (Text(rates.Sidereal), Text(rates.Solar), Text(rates.Lunar), Text(rates.King));

    /// <summary>Syncs are limited. Switched off and on again, the figure comes back.</summary>
    public bool SyncLimitOn
    {
        get => SyncLimit.Length > 0;
        set
        {
            if (value == SyncLimitOn) return;
            if (value) SyncLimit = _lastSyncLimit;
            else
            {
                _lastSyncLimit = SyncLimit;
                SyncLimit = "";
            }
        }
    }
    public EquatorialSystem EquatorialSystem { get; set; }
    public string MinimumAltitude { get; set; } = "";
    public string HourAngleEast { get; set; } = "";
    public string HourAngleWest { get; set; } = "";

    /// <summary>Which side of the pier a GoTo near the meridian ends on.</summary>
    public GotoSide GotoSide { get; set; }

    /// <summary>The options, in the order they are offered.</summary>
    public static IReadOnlyList<GotoSide> GotoSides { get; } =
        [GotoSide.NormalKeepSmall, GotoSide.Normal, GotoSide.KeepCurrent, GotoSide.Shortest];

    /// <summary>Degrees across the sky below which a GoTo keeps the side, as typed.</summary>
    public string KeepSideMove { get; set; } = "";

    /// <summary>
    /// <see cref="KeepSideMove"/> for a sentence on the page: the saved move while the box holds none that can be used.
    /// </summary>
    public string KeepSideMoveNamed =>
        UsableMove is { } degrees ? MoveNamed(degrees) : _shownKeepSideMove;

    /// <summary>A move that keeps the side, as a sentence on the page names it.</summary>
    public static string MoveNamed(double degrees) => Text(degrees);

    // The move as typed, or null if it is not a number in its range.
    private double? UsableMove =>
        double.TryParse(KeepSideMove, NumberStyles.Float, CultureInfo.CurrentCulture, out var degrees)
        && degrees is >= LimitSettings.SmallestKeepSideMove and <= LimitSettings.LargestKeepSideMove
            ? degrees
            : null;

    /// <summary>Minutes a GoTo keeps clear of the meridian limit, as typed.</summary>
    public string TrackingMargin { get; set; } = "";

    /// <summary>The mount type on the page is German equatorial, the only one with a side to choose.</summary>
    public bool German => ShownMode == AlignmentMode.GermanPolar;

    /// <summary>The move that keeps the side means something: the mount and the option chosen both use it.</summary>
    public bool KeepSideMoveUsed => German && GotoSide == GotoSide.NormalKeepSmall;

    /// <summary>Both flip angles are 0, so that a GoTo never has a choice of side.</summary>
    public bool NoFlipAngles => NeverAChoice(Angle(HourAngleEast), Angle(HourAngleWest));

    /// <summary>With these flip angles a GoTo never has a choice of side.</summary>
    public static bool NeverAChoice(double? east, double? west) => east == 0 && west == 0;

    private static double? Angle(string typed) =>
        double.TryParse(typed, NumberStyles.Float, CultureInfo.CurrentCulture, out var degrees) ? degrees : null;

    public string SyncLimit { get; set; } = "";

    /// <summary>A sync to coordinates across the meridian is refused.</summary>
    public bool NoSyncPastMeridian { get; set; }

    /// <summary>The position jump allowance in degrees, as typed.</summary>
    public string PositionJumpAllowance { get; set; } = "";

    /// <summary>A tracking or moving mount is watched for limits.</summary>
    public bool LimitsOn { get; set; } = true;
    /// <summary>Degrees of tracking past the hour angle limit.</summary>
    public string TrackingLimit { get; set; } = "0";
    /// <summary>At the meridian limit.</summary>
    public LimitAction MeridianAction { get; set; }
    /// <summary>The park position for it, "Default" for the built-in one, or empty.</summary>
    public string MeridianPark { get; set; } = "";
    /// <summary>At the horizon limit.</summary>
    public LimitAction HorizonAction { get; set; }
    /// <summary>The park position for it, "Default" for the built-in one, or empty.</summary>
    public string HorizonPark { get; set; } = "";
    /// <summary>Slews below the horizon limit are refused.</summary>
    public bool HorizonLimitsSlews { get; set; } = true;
    /// <summary>Axis 1 travel each way; the three travel boxes are filled together or left empty.</summary>
    public string Axis1Travel { get; set; } = "";
    /// <summary>The lower end of axis 2's travel.</summary>
    public string Axis2Lower { get; set; } = "";
    /// <summary>The upper end of axis 2's travel.</summary>
    public string Axis2Upper { get; set; } = "";

    /// <summary>The whole degrees tracking may pass the limit by, with the saved figure if between them.</summary>
    public IReadOnlyList<string> TrackingLimitChoices => Choices(0, 15, TrackingLimit);
    public string GuideRateRa { get; set; } = "";
    public string GuideRateDec { get; set; } = "";

    /// <summary>The degrees a second that the percentage shown makes, or empty if it is not a number.</summary>
    public string GuideRateRaDegrees => Degrees(GuideRateRa);

    /// <summary>The whole percentages, with the one chosen if it falls between them.</summary>
    public IReadOnlyList<string> GuideRateChoices(string current) => Choices(0, 100, current);

    /// <summary>The whole degrees a sync may be limited to, with the saved limit if it falls between them.</summary>
    public IReadOnlyList<string> SyncLimitChoices => Choices(20, 60, SyncLimit);

    /// <summary>The whole degrees past the meridian a flip may come, with the saved angle if between them.</summary>
    public IReadOnlyList<string> FlipAngleChoices(string current) => Choices(0, 45, current);

    /// <summary>The whole degrees of the horizon limit, with the saved one if it falls between them.</summary>
    public IReadOnlyList<string> AltitudeChoices => Choices(-45, 45, MinimumAltitude);

    /// <summary>50 to 250 ms in tens, with the saved interval if it is not one of them.</summary>
    public IReadOnlyList<string> ActiveIntervalChoices => Choices(50, 250, ActiveIntervalMs, step: 10);

    public string GuideRateDecDegrees => Degrees(GuideRateDec);
    /// <summary>One guide pulse as typed.</summary>
    public sealed class PulseRow
    {
        /// <summary>Degrees a second.</summary>
        public string Rate { get; set; } = "";
        /// <summary>Milliseconds.</summary>
        public string Duration { get; set; } = "";
        /// <summary>Milliseconds.</summary>
        public string Interval { get; set; } = "";
    }

    /// <summary>The pulses for the dashboard's guide buttons.</summary>
    public IReadOnlyList<PulseRow> PulseRows { get; } =
        [.. Enumerable.Range(0, SlotSettings.MoveRateCount).Select(_ => new PulseRow())];

    /// <summary>The rates for the dashboard's direction buttons, in degrees a second.</summary>
    public List<string> MoveRates { get; } = [.. Enumerable.Repeat("", SlotSettings.MoveRateCount)];

    /// <summary>The name of the park position chosen; "Default" for the built-in one.</summary>
    public string ParkName { get; set; } = DefaultPark.Name;

    /// <summary>
    /// Takes up saved park positions that have changed, leaving whatever else is being edited. A choice not yet
    /// saved stays if its position does, and Default always does.
    /// </summary>
    /// <param name="taken">The choice shown has been used: the saved one is shown now, whatever it was.</param>
    public void RefreshParks(bool taken = false)
    {
        var latest = _setup.Get(Slot);
        if (_positionsSetAside) latest = WithoutPositions(latest);
        _parks = latest.Park.Positions;
        // A position renamed or deleted: the choice is as saved, which a rename has carried over.
        string Kept(string shown, string? saved) =>
            shown.Length == 0 || DefaultPark.Is(shown) || ParkNames.Contains(shown) ? shown : saved ?? "";
        MeridianPark = Kept(MeridianPark, latest.LimitActions.MeridianPark);
        HorizonPark = Kept(HorizonPark, latest.LimitActions.HorizonPark);
        WatchdogPark = Kept(WatchdogPark, latest.Watchdog.ParkName);
        var chosen = DefaultPark.NameOf(latest.Park);
        ParkName = taken || ParkName == _shownPark ? chosen : Kept(ParkName, chosen);
        _shownPark = chosen;
    }

    private IReadOnlyList<ParkPosition> _parks = [];

    /// <summary>The names of the saved positions alone, without Default.</summary>
    public IReadOnlyList<string> ParkNames => [.. _parks.Select(p => p.Name)];

    /// <summary>
    /// The park positions to choose from: Default first, where it is for the mount type and the site on the page, then
    /// the saved ones.
    /// </summary>
    public IReadOnlyList<ParkChoice> ParkChoices =>
        DefaultPark.Choices(_parks, DefaultPark.Position(ShownMode, ShownLatitude));

    // The chosen saved site's latitude, or the one in the boxes; null while there is none that can be used.
    private double? ShownLatitude =>
        (Chosen?.LatitudeDeg ?? PlaceOrNull()?.Latitude) is { } latitude and >= -90 and <= 90 ? latitude : null;

    public bool TrackAfterUnpark { get; set; }
    public ControlMode ControlMode { get; set; }

    /// <summary>The client watchdog watches this mount.</summary>
    public bool WatchdogOn { get; set; }

    /// <summary>Phones and tablets on the network may use this mount's hand control page.</summary>
    public bool PhoneAccess { get; set; }

    /// <summary>
    /// Why no phone could reach this mount, to be said in a pop-up as Phone access is ticked: the name of the words,
    /// or null with nothing to say. Not saved. It goes when it is closed or the tick is taken off.
    /// </summary>
    public string? PhoneWarning { get; private set; }

    /// <summary>Phone access was ticked or unticked on the page. The tick is kept either way.</summary>
    /// <param name="on">Ticked.</param>
    /// <param name="missing">What keeps a phone out as things stand (<see cref="PhoneLinks.Missing"/>), or null.</param>
    public void TickPhoneAccess(bool on, string? missing)
    {
        PhoneAccess = on;
        PhoneWarning = on ? missing : null;
    }

    /// <summary>The warning was read.</summary>
    public void ClosePhoneWarning() => PhoneWarning = null;

    /// <summary>The move rate (1 up) each of the hand control's four chips moves at.</summary>
    public int HandGuide { get; set; } = 1;

    public int HandCenter { get; set; } = 1;

    public int HandFind { get; set; } = 1;

    public int HandSlew { get; set; } = 1;

    /// <summary>The move rates as the card shows them now, typed or not yet saved, to choose a chip's rate from.</summary>
    public IReadOnlyList<(int Number, string Text)> HandRateChoices => [.. MoveRates.Select((text, i) => (i + 1, text))];

    /// <summary>Seconds of silence after which a client's MoveAxis is stopped, as typed.</summary>
    public string WatchdogTimeout { get; set; } = "10";

    /// <summary>Minutes with no client or web page in use after which it acts, as typed; empty is never.</summary>
    public string WatchdogGone { get; set; } = "30";

    /// <summary>What it does then.</summary>
    public GoneAction WatchdogAction { get; set; }

    /// <summary>The park position it parks at, saved or "Default"; empty is the one chosen for the slot.</summary>
    public string WatchdogPark { get; set; } = "";

    /// <summary>Minutes before it acts that it warns, as typed.</summary>
    public string WatchdogWarn { get; set; } = "5";

    /// <summary>Using the web pages counts as being there.</summary>
    public bool WatchdogUi { get; set; } = true;

    /// <summary>A client whose program has exited is noticed within a second.</summary>
    public bool WatchdogProcesses { get; set; } = true;

    public bool AllowRawCommands { get; set; }

    /// <summary>The driver's fields by key, as text; empty leaves the driver's default.</summary>
    public Dictionary<string, string> Fields { get; } = [];

    /// <summary>
    /// Notes a part of the page as it stands, and returns what puts it back: for a dialog's Cancel.
    /// </summary>
    public Action Remember(SetupPart part)
    {
        switch (part)
        {
            case SetupPart.MoveRates:
                var rates = MoveRates.ToArray();
                return () =>
                {
                    for (var i = 0; i < rates.Length; i++) MoveRates[i] = rates[i];
                };
            case SetupPart.PulseRates:
                var rows = PulseRows.Select(r => (r.Rate, r.Duration, r.Interval)).ToArray();
                return () =>
                {
                    for (var i = 0; i < rows.Length; i++)
                        (PulseRows[i].Rate, PulseRows[i].Duration, PulseRows[i].Interval) = rows[i];
                };
            default:
                var fields = Fields.ToArray();
                return () =>
                {
                    foreach (var (key, value) in fields) Fields[key] = value;
                };
        }
    }

    /// <summary>Puts a dialog's defaults in its boxes, to be saved or cancelled like anything typed.</summary>
    public void ResetPart(SetupPart part)
    {
        var unchosen = new SlotSettings { Slot = Slot };
        switch (part)
        {
            case SetupPart.MoveRates:
                Show(unchosen.MoveRates);
                break;
            case SetupPart.PulseRates:
                Show(unchosen.GuidePulses);
                break;
            default:
                ResetFields(DialogFields);
                break;
        }
        _setup.Announce(Slot, MountAnnouncement.DefaultsReset);
    }

    private void Show(IReadOnlyList<double> rates)
    {
        for (var i = 0; i < MoveRates.Count; i++) MoveRates[i] = Text(rates[i]);
    }

    private void Show(IReadOnlyList<GuidePulse> pulses)
    {
        for (var i = 0; i < PulseRows.Count; i++)
            (PulseRows[i].Rate, PulseRows[i].Duration, PulseRows[i].Interval) =
                (Text(pulses[i].DegreesPerSecond), Text(pulses[i].DurationMs), Text(pulses[i].IntervalMs));
    }

    /// <summary>The site as typed, to send to another program; null while the latitude or longitude is not a number.</summary>
    public (double Latitude, double Longitude, double Elevation)? PlaceOrNull()
    {
        if (!double.TryParse(Latitude, NumberStyles.Float, CultureInfo.CurrentCulture, out var latitude)
            || !double.TryParse(Longitude, NumberStyles.Float, CultureInfo.CurrentCulture, out var longitude))
            return null;
        double.TryParse(Elevation, NumberStyles.Float, CultureInfo.CurrentCulture, out var elevation);
        return (latitude, longitude, elevation);
    }

    /// <summary>
    /// Puts a GPS position in the slot's own site, to be saved with the page. Its temperature and name stay, and so
    /// does the elevation if the receiver gave none.
    /// </summary>
    /// <param name="fix">The position.</param>
    public void UsePlace(GpsFix fix)
    {
        SiteChoice = "";
        Latitude = Text(fix.LatitudeDeg);
        Longitude = Text(fix.LongitudeDeg);
        if (fix.ElevationM is { } elevation) Elevation = Text(elevation);
    }

    /// <summary>What the last save changed that a connected mount does not take up yet, by resource key.</summary>
    public IReadOnlyList<string> WaitingForConnection { get; private set; } = [];

    /// <summary>Reads the saved settings, discarding edits.</summary>
    public void Load()
    {
        var s = _setup.Get(Slot);
        Connected = _setup.IsConnected(Slot);
        _firmware = Connected ? _setup.Firmware(Slot) : null;
        _unsupported = Connected ? _setup.UnsupportedSettings(Slot) : [];
        // A slot not yet set up is offered the simulator and a name; neither is saved until asked.
        // Not through the property: what is saved is shown as it is.
        _driver = s.DriverId ?? (Drivers.Any(d => d.DriverId == NewSlotDriver) ? NewSlotDriver : "");
        _exampleRemoved = false;
        _positionsSetAside = _positionsLost = false;
        AskedType = AskedDriver = null;
        DisplayName = SlotLabel.OwnName(Slot, s.DisplayName) ?? "";
        ActiveIntervalMs = Text(s.PollIntervalActiveMs);
        IdleIntervalMs = Text(s.PollIntervalIdleMs);
        ReconnectAttempts = Text(s.ReconnectAttempts);
        PositionJumpAllowance = Text(s.PositionJumpAllowanceDegrees);
        ShowSite(s.Site);
        AllowClientSiteChanges = s.AllowClientSiteChanges;
        _shownSite = SiteBoxes;
        EquatorialSystem = s.EquatorialSystem;
        var limits = s.Limits ?? new LimitSettings();
        // -90 degrees is no horizon limit, shown as none chosen.
        MinimumAltitude = _shownAltitude =
            limits.MinimumAltitudeDegrees <= NoAltitudeLimit ? "" : Text(limits.MinimumAltitudeDegrees);
        // A slot not yet set up starts with the wizard's limit.
        if (s.Limits is null && s.DriverId is null) MinimumAltitude = _shownAltitude = HorizonOffered;
        HourAngleEast = _shownEast = Text(limits.HourAngleLimitEastDegrees);
        HourAngleWest = _shownWest = Text(limits.HourAngleLimitWestDegrees);
        GotoSide = _shownGotoSide = limits.GotoSideNearMeridian;
        KeepSideMove = _shownKeepSideMove = Text(limits.KeepSideMaxMoveDegrees);
        SyncLimit = Text(s.SyncLimitDegrees);
        NoSyncPastMeridian = s.NoSyncPastMeridian;
        _lastSyncLimit = SyncLimit.Length > 0 ? SyncLimit : "30";
        var actions = s.LimitActions;
        LimitsOn = actions.On;
        TrackingLimit = Text(actions.TrackingLimitDegrees);
        TrackingMargin = _shownTrackingMargin = Text(actions.TrackingLimitMarginMinutes);
        // A limit that does not park may still name a position that an earlier version deleted.
        string Known(LimitAction action, string? name) =>
            action == LimitAction.Park || DefaultPark.Is(name) || s.Park.Positions.Any(p => p.Name == name) ? name ?? "" : "";
        (MeridianAction, MeridianPark) = (actions.Meridian, Known(actions.Meridian, actions.MeridianPark));
        (HorizonAction, HorizonPark) = (actions.Horizon, Known(actions.Horizon, actions.HorizonPark));
        HorizonLimitsSlews = actions.HorizonLimitsSlews;
        Axis1Travel = Text(s.AxisTravel?.Axis1Degrees);
        Axis2Lower = Text(s.AxisTravel?.Axis2LowerDegrees);
        Axis2Upper = Text(s.AxisTravel?.Axis2UpperDegrees);
        Refraction = s.Refraction;
        (ConfirmPark, ConfirmFindHome, HomeWarning, DisableKeysOnGoTo) = (s.ConfirmPark, s.ConfirmFindHome, s.HomeWarning, s.DisableKeysOnGoTo);
        (ShowChartsTab, ShowSnapTab, ShowModelTab, ShowStatsTab) = (s.ShowChartsTab, s.ShowSnapTab, s.ShowModelTab, s.ShowStatsTab);
        (ShowPecTab, ShowPolarTab) = (s.ShowPecTab, s.ShowPolarTab);
        (ShowPointsTab, ShowGymTab) = (s.ShowPointsTab, s.ShowGymTab);
        (NoticeCritical, NoticeError, NoticeWarning) =
            (s.PageNotices.Critical, s.PageNotices.Error, s.PageNotices.Warning);
        foreach (var property in CanProperties) CanFlags[property.Name] = (bool)property.GetValue(s.Can)!;
        // An earlier build kept the simulator's own switches with its driver settings; what was switched off shows here.
        if (s.DriverSettings["capabilities"] is JsonObject old)
            foreach (var property in CanProperties)
                if (old[char.ToLowerInvariant(property.Name[0]) + property.Name[1..]] is JsonValue v && v.TryGetValue<bool>(out var on) && !on)
                    CanFlags[property.Name] = false;
        AltAzInterval = s.AltAzIntervalMs.ToString(CultureInfo.CurrentCulture);
        (MinPulseRa, MinPulseDec) = (s.MinPulseRaMs.ToString(CultureInfo.CurrentCulture), s.MinPulseDecMs.ToString(CultureInfo.CurrentCulture));
        (GotoPrecision, RaTrackingOffset) = (Text(s.GotoPrecisionDegrees), s.RaTrackingOffset.ToString(CultureInfo.CurrentCulture));
        (ApertureMm, FocalLengthMm, EyepieceStopMm) = (Size(s.Optics.ApertureMm), Size(s.Optics.FocalLengthMm), Size(s.Optics.EyepieceStopMm));
        (CameraWidthMm, CameraHeightMm) = (Size(s.Optics.CameraWidthMm), Size(s.Optics.CameraHeightMm));
        (InstrumentName, InstrumentDescription) = (s.InstrumentName ?? "", s.InstrumentDescription ?? "");        _connection.Show(s.Transport);
        _portsProblem = _connection.PortsProblem;
        Voice = s.Voice;
        VoiceWhenPhoneOnly = s.VoiceWhenPhoneOnly;
        VoicePrefix = s.VoicePrefix ?? UsualPrefix;
        _muted.Clear();
        _muted.UnionWith(s.VoiceMuted);
        (VoiceName, VoiceVolume) = (s.VoiceName, s.VoiceVolume);
        Show(s.BaseRates);
        // With nothing saved the mount guides at half the sidereal rate, so that is what shows.
        GuideRateRa = _shownRa = Percent(s.GuideRates?.RightAscensionDegreesPerSecond ?? Sidereal / 2);
        GuideRateDec = _shownDec = Percent(s.GuideRates?.DeclinationDegreesPerSecond ?? Sidereal / 2);
        Show(s.MoveRates);
        Show(s.GuidePulses);
        ParkName = _shownPark = DefaultPark.NameOf(s.Park);
        _parks = s.Park.Positions;
        TrackAfterUnpark = s.Park.TrackAfterUnpark;
        ControlMode = s.ControlMode;
        Show(s.Health);
        WatchdogOn = s.Watchdog.On;
        PhoneAccess = s.PhoneAccess;
        // What is chosen, or for a chip with no choice the move rate nearest to what it was before.
        HandGuide = s.HandGuide is { } g && g <= s.MoveRates.Count ? g : HandStatus.DefaultNumber(0, s.MoveRates);
        HandCenter = s.HandCenter is { } c && c <= s.MoveRates.Count ? c : HandStatus.DefaultNumber(1, s.MoveRates);
        HandFind = s.HandFind is { } f && f <= s.MoveRates.Count ? f : HandStatus.DefaultNumber(2, s.MoveRates);
        HandSlew = s.HandSlew is { } w && w <= s.MoveRates.Count ? w : HandStatus.DefaultNumber(3, s.MoveRates);
        WatchdogTimeout = Text(s.Watchdog.MoveAxisTimeoutSeconds);
        WatchdogGone = s.Watchdog.GoneMinutes is { } gone ? Text(gone) : "";
        WatchdogAction = s.Watchdog.GoneAction;
        WatchdogPark = s.Watchdog.ParkName ?? "";
        WatchdogWarn = Text(s.Watchdog.WarnMinutes);
        WatchdogUi = s.Watchdog.UiCountsAsPresence;
        WatchdogProcesses = s.Watchdog.WatchProcesses;
        AllowRawCommands = s.AllowRawCommands;
        Fields.Clear();
        foreach (var field in Drivers.SelectMany(d => d.Fields))
        {
            JsonNode? node = s.DriverSettings;
            foreach (var part in field.Key.Split('.')) node = (node as JsonObject)?[part];
            Fields[field.Key] = node is null ? ShownDefault(field) : AsShown(field, node);
        }
        ErrorMessage = _portsProblem;
        _loaded = s;
        try
        {
            _asShown = Edited(s);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException)
        {
            _asShown = null;
        }
    }

    // The slot as it was read, and what saving the page untouched would have made of it.
    private SlotSettings? _loaded, _asShown;

    // What another page or the mount has saved since stays, unless this page changed it too.
    private SlotSettings Laid(SlotSettings latest)
    {
        // A slot not yet set up is offered a driver and a name that a comparison would take for saved ones.
        if (_loaded is not { IsConfigured: true } loaded || _asShown is not { } shown || ThreeWay.Same(latest, loaded))
            return Edited(latest);
        var typed = Edited(loaded);
        // No limits saved are the defaults the page shows: with those to compare, a limit changed on this page does not
        // take with it the others, saved elsewhere since.
        var (was, now) = typed.Limits is null || ThreeWay.Same(shown.Limits, typed.Limits)
            ? (shown, latest)
            : (WithLimits(shown), WithLimits(latest));
        var next = ThreeWay.Merge(was, typed, now, nameof(SlotSettings.Transport), nameof(SlotSettings.Site),
            nameof(SlotSettings.AxisTravel), nameof(SlotSettings.GuideRates));
        // Boxes emptied here do not take away a GoTo side chosen elsewhere since.
        if (next.Limits is null) next = next with { Limits = SideAlone(latest.Limits) };
        // One driver's settings mean nothing to another.
        if (typed.DriverId != shown.DriverId) return next with { DriverSettings = typed.DriverSettings };
        return latest.DriverId != shown.DriverId ? next with { DriverSettings = latest.DriverSettings } : next;
    }

    private static SlotSettings WithLimits(SlotSettings slot) =>
        slot with { Limits = slot.Limits ?? new LimitSettings() };

    // What is read once, at the connection.
    private static IEnumerable<string> Waiting(SlotSettings before, SlotSettings after)
    {
        if (before.GotoPrecisionDegrees != after.GotoPrecisionDegrees) yield return "GotoPrecision";
        if (before.MinPulseRaMs != after.MinPulseRaMs) yield return "MinPulseRa";
        if (before.MinPulseDecMs != after.MinPulseDecMs) yield return "MinPulseDec";
        if (before.RaTrackingOffset != after.RaTrackingOffset) yield return "RaTrackingOffset";
        if (before.AltAzIntervalMs != after.AltAzIntervalMs) yield return "AltAzInterval";
        if (!ThreeWay.Same(before.Can, after.Can)) yield return "CanSection";
    }

    /// <summary>The health thresholds that can be chosen.</summary>
    public IReadOnlyList<HealthRow> HealthRows { get; } =
    [
        new("freshness"), new("pollRate"), new("roundTrip"), new("linkErrors"), new("pulseLatency"),
        new("pulseAccuracy"), new("limits", hasRed: false)
    ];

    /// <summary>Puts every threshold back to its default; saved with the rest.</summary>
    public void ResetHealth()
    {
        Show(new HealthSettings());
        OnPropertyChanged(nameof(HealthRows));
    }

    private void Show(HealthSettings health)
    {
        void Boxes(int row, double amber, double? red)
        {
            HealthRows[row].Amber = Text(amber);
            HealthRows[row].Red = red is { } figure ? Text(figure) : "";
        }

        Boxes(0, health.FreshnessAmberIntervals, health.FreshnessRedSeconds);
        Boxes(1, health.PollRateAmberPercent, health.PollRateRedPercent);
        Boxes(2, health.RoundTripAmberFactor, health.RoundTripRedFactor);
        Boxes(3, health.LinkErrorsAmber, health.LinkErrorsRed);
        Boxes(4, health.PulseLatencyAmberPolls, health.PulseLatencyRedPolls);
        Boxes(5, health.PulseAccuracyAmberMs, health.PulseAccuracyRedMs);
        Boxes(6, health.LimitAmberDegrees, null);
    }

    private HealthSettings Thresholds()
    {
        double Amber(int row) => Number(HealthRows[row].Amber, $"Amber threshold {row + 1}");
        double Red(int row) => Number(HealthRows[row].Red, $"Red threshold {row + 1}");
        return new HealthSettings
        {
            FreshnessAmberIntervals = Amber(0),
            // Empty leaves the age at which a position is no longer used.
            FreshnessRedSeconds = HealthRows[0].Red.Trim().Length == 0 ? null : Red(0),
            PollRateAmberPercent = Amber(1), PollRateRedPercent = Red(1),
            RoundTripAmberFactor = Amber(2), RoundTripRedFactor = Red(2),
            LinkErrorsAmber = Amber(3), LinkErrorsRed = Red(3),
            PulseLatencyAmberPolls = Amber(4), PulseLatencyRedPolls = Red(4),
            PulseAccuracyAmberMs = Amber(5), PulseAccuracyRedMs = Red(5),
            LimitAmberDegrees = Amber(6)
        };
    }

    /// <summary>Saves the slot's own values as a new saved site, and links the slot to it.</summary>
    public bool SaveAsNewSite()
    {
        try
        {
            if (_sites is null) throw new InvalidOperationException("There are no saved sites here");
            var own = OwnSite() ?? throw new FormatException("A latitude and longitude are needed");
            var seen = own.WithHorizonOf(_sites.OwnCopy(_setup.Get(Slot).Site)).Horizon;
            // A name that a program's push gave is nobody's choice, so nobody is asked for another if it is taken.
            var name = PushedSiteName.Is(SiteName)
                ? PushedSiteName.Unused(SiteName, _sites.GetAll().Select(s => s.Name))
                : SiteName;
            var made = _sites.Create(new SiteInput(
                name, own.LatitudeDeg, own.LongitudeDeg, own.ElevationM, own.TemperatureC, seen));
            _choice = made.Id.ToString(CultureInfo.InvariantCulture);
            if (Save()) return true;
            // The slot would not take it, so there is nothing to keep it for.
            var refusal = ErrorMessage;
            _sites.Delete(made.Id);
            _choice = "";
            SetProperty(ref _error, refusal, nameof(ErrorMessage));
            return false;
        }
        catch (Exception e)
        {
            // Whatever refused it, the message is for the person who typed.
            ErrorMessage = e.Message;
            return false;
        }
    }

    /// <summary>Saves the slot. False, with a message, if a value cannot be used.</summary>
    public bool Save()
    {
        try
        {
            WaitingForConnection = [];
            var before = _setup.Get(Slot);
            _setup.Save(Slot, Laid);
            if (_setup.IsConnected(Slot)) WaitingForConnection = [.. Waiting(before, _setup.Get(Slot))];
            Load();
            if (!_setup.SavesAreKept)
                ErrorMessage = "This is not written to disk and is lost when the server closes: see the warning on " +
                               "the Overview page";
            _setup.Announce(Slot, MountAnnouncement.SettingsSaved);
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person who typed them.
            ErrorMessage = e.Message;
            return false;
        }
    }

    // Limits with the GoTo side and its small move as this page has them. What the page does not show, or shows as it
    // was loaded, is as saved now. So is a move that cannot be used in a greyed box, where nobody could put it right.
    private LimitSettings WithSide(LimitSettings limits, LimitSettings? saved)
    {
        saved ??= new LimitSettings();
        return limits with
        {
            GotoSideNearMeridian = German && GotoSide != _shownGotoSide ? GotoSide : saved.GotoSideNearMeridian,
            KeepSideMaxMoveDegrees = KeepSideMoveUsed && KeepSideMove != _shownKeepSideMove
                                     && (!NoFlipAngles || UsableMove is not null)
                ? Number(KeepSideMove, "Keep the side for moves under")
                : saved.KeepSideMaxMoveDegrees
        };
    }

    // Limits with every other box emptied: none are saved, unless a GoTo side or its small move has been chosen, which
    // is kept with the defaults of the rest.
    private LimitSettings? SideAlone(LimitSettings? saved)
    {
        var unchosen = new LimitSettings();
        var kept = WithSide(unchosen, saved);
        return kept == unchosen ? null : kept;
    }

    // The boxes laid over the settings as they are now: the mount may have parked since the page was opened.
    private SlotSettings Edited(SlotSettings latest)
    {
        if (DropsPositions(latest, _driver)) latest = WithoutPositions(latest);
        SlotSite? site = IsLinked
            ? SlotSite.LinkedTo(int.Parse(_choice, CultureInfo.InvariantCulture))
            : OwnSite() is { } own ? SlotSite.Of(own.WithHorizonOf(_sites?.OwnCopy(latest.Site))) : null;
        // The same values typed in another form change nothing: the site keeps what the boxes do not show, the saved
        // site it came from among it.
        if (site?.Custom is { } typed && latest.Site?.Custom == typed) site = latest.Site;

        var altitude = Optional(MinimumAltitude, "Horizon limit");
        var east = Optional(HourAngleEast, "Flip Angle East of meridian");
        var west = Optional(HourAngleWest, "Flip Angle West of meridian");
        var side = SideAlone(latest.Limits);
        // Defaults left on show are not choices.
        var untouched = latest.Limits is null && !SettingUp(latest, DriverId) && MinimumAltitude == _shownAltitude
                        && HourAngleEast == _shownEast && HourAngleWest == _shownWest && side is null;
        var unchosen = new LimitSettings();
        var limits = untouched ? null
            : altitude is null && east is null && west is null ? side
            : WithSide((latest.Limits ?? unchosen) with
            {
                MinimumAltitudeDegrees = altitude ?? NoAltitudeLimit,
                HourAngleLimitEastDegrees = east ?? unchosen.HourAngleLimitEastDegrees,
                HourAngleLimitWestDegrees = west ?? unchosen.HourAngleLimitWestDegrees
            }, latest.Limits);

        var one = Optional(Axis1Travel, "Axis 1 travel");
        var low = Optional(Axis2Lower, "Axis 2 lower travel");
        var high = Optional(Axis2Upper, "Axis 2 upper travel");
        const string together = "All three axis travel figures are needed, or none";
        var travel = one is null && low is null && high is null
            ? null
            : new AxisTravelSettings(
                one ?? throw new FormatException(together), low ?? throw new FormatException(together),
                high ?? throw new FormatException(together));

        // A rate left as shown keeps its saved value, which may have more places than are shown.
        var saved = latest.GuideRates;
        var ra = GuideRateRa == _shownRa && saved is not null
            ? saved.RightAscensionDegreesPerSecond
            : FromPercent(Optional(GuideRateRa, "RA guide rate"));
        var dec = GuideRateDec == _shownDec && saved is not null
            ? saved.DeclinationDegreesPerSecond
            : FromPercent(Optional(GuideRateDec, "Declination guide rate"));
        // Defaults left on show are not choices.
        if (saved is null && GuideRateRa == _shownRa && GuideRateDec == _shownDec) (ra, dec) = (null, null);
        var rates = ra is null && dec is null
            ? null
            : new GuideRateSettings(
                ra ?? throw new FormatException("Both guide rates are needed, or neither"),
                dec ?? throw new FormatException("Both guide rates are needed, or neither"));

        return latest with
        {
            DriverId = DriverId.Length == 0 ? null : DriverId,
            // Boxes left as shown, or not shown, keep the saved connection.
            Transport = NeedsConnection && _connection.Changed
                ? _connection.Typed(latest.Transport)
                : latest.Transport,
            DisplayName = DisplayName.Trim(),
            PollIntervalActiveMs = Whole(ActiveIntervalMs, "Active poll interval"),
            PollIntervalIdleMs = Whole(IdleIntervalMs, "Idle poll interval"),
            ReconnectAttempts = Whole(ReconnectAttempts, "Reconnect attempts"),
            PositionJumpAllowanceDegrees = Number(PositionJumpAllowance, "Position jump allowance"),
            // Left as they were shown, these keep what a client or the mount has saved since.
            Site = SiteBoxes == _shownSite ? latest.Site : site,
            AllowClientSiteChanges = AllowClientSiteChanges,
            Refraction = Refraction,
            ConfirmPark = ConfirmPark,
            ConfirmFindHome = ConfirmFindHome,
            HomeWarning = HomeWarning,
            DisableKeysOnGoTo = DisableKeysOnGoTo,
            Can = Allowed(),
            ShowChartsTab = ShowChartsTab,
            ShowSnapTab = ShowSnapTab,
            ShowModelTab = ShowModelTab,
            ShowStatsTab = ShowStatsTab,
            ShowPecTab = ShowPecTab,
            ShowPolarTab = ShowPolarTab,
            ShowPointsTab = ShowPointsTab,
            ShowGymTab = ShowGymTab,
            PageNotices = new PageNoticeSettings
            {
                Critical = NoticeCritical, Error = NoticeError, Warning = NoticeWarning
            },
            AltAzIntervalMs = Whole(AltAzInterval, "Altazimuth update interval"),
            MinPulseRaMs = Whole(MinPulseRa, "Least right ascension pulse"),
            MinPulseDecMs = Whole(MinPulseDec, "Least declination pulse"),
            GotoPrecisionDegrees = Number(GotoPrecision, "Go to precision"),
            RaTrackingOffset = Whole(RaTrackingOffset, "Right ascension tracking offset"),
            Optics = new OpticsSettings
            {
                ApertureMm = Optional(ApertureMm, "Aperture") ?? 0,
                FocalLengthMm = Optional(FocalLengthMm, "Focal length") ?? 0,
                EyepieceStopMm = Optional(EyepieceStopMm, "Eyepiece field stop") ?? 0,
                CameraWidthMm = Optional(CameraWidthMm, "Camera width") ?? 0,
                CameraHeightMm = Optional(CameraHeightMm, "Camera height") ?? 0
            },
            InstrumentName = InstrumentName.Trim().Length == 0 ? null : InstrumentName.Trim(),
            InstrumentDescription = InstrumentDescription.Trim().Length == 0 ? null : InstrumentDescription.Trim(),            Voice = Voice,
            VoiceWhenPhoneOnly = VoiceWhenPhoneOnly,
            VoiceMuted = [.. _muted.Order()],
            // The number left on show is not a choice.
            VoicePrefix = VoicePrefix.Trim() == UsualPrefix ? null : VoicePrefix.Trim(),
            VoiceName = VoiceName,
            VoiceVolume = VoiceVolume,
            BaseRates = new BaseTrackingRates(
                Number(SiderealRate, "Sidereal rate"), Number(LunarRate, "Lunar rate"),
                Number(SolarRate, "Solar rate"), Number(KingRate, "King rate")),
            EquatorialSystem = EquatorialSystem,
            Limits = limits,
            SyncLimitDegrees = Optional(SyncLimit, "Sync limit"),
            NoSyncPastMeridian = NoSyncPastMeridian,
            LimitActions = new LimitActionSettings
            {
                On = LimitsOn,
                TrackingLimitDegrees = Number(TrackingLimit, "Tracking limit"),
                Meridian = MeridianAction,
                MeridianPark = MeridianPark.Length == 0 ? null : MeridianPark,
                Horizon = HorizonAction,
                HorizonPark = HorizonPark.Length == 0 ? null : HorizonPark,
                HorizonLimitsSlews = HorizonLimitsSlews,
                TrackingLimitMarginMinutes = German && TrackingMargin != _shownTrackingMargin
                    ? Number(TrackingMargin, "Keep clear of the meridian limit by")
                    : latest.LimitActions.TrackingLimitMarginMinutes
            },
            AxisTravel = travel,
            GuideRates = rates,
            Park = latest.Park with
            {
                Name = ParkName == _shownPark ? latest.Park.Name : DefaultPark.Stored(ParkName),
                TrackAfterUnpark = TrackAfterUnpark
            },
            ControlMode = ControlMode,
            PhoneAccess = PhoneAccess,
            HandGuide = HandGuide,
            HandCenter = HandCenter,
            HandFind = HandFind,
            HandSlew = HandSlew,
            Watchdog = new WatchdogSettings
            {
                On = WatchdogOn,
                MoveAxisTimeoutSeconds = Whole(WatchdogTimeout, "MoveAxis timeout"),
                GoneMinutes = WatchdogGone.Trim().Length == 0 ? null : Whole(WatchdogGone, "Time before acting"),
                GoneAction = WatchdogAction,
                ParkName = WatchdogPark.Length == 0 ? null : WatchdogPark,
                WarnMinutes = Whole(WatchdogWarn, "Warning time"),
                UiCountsAsPresence = WatchdogUi,
                WatchProcesses = WatchdogProcesses
            },
            Health = Thresholds(),
            AllowRawCommands = AllowRawCommands,
            MoveRates = [.. MoveRates.Select((text, i) => Number(text, $"Move rate {i + 1}"))],
            GuidePulses =
            [
                .. PulseRows.Select((row, i) => new GuidePulse(
                    Number(row.Rate, $"Pulse {i + 1} rate"), Whole(row.Duration, $"Pulse {i + 1} duration"),
                    Whole(row.Interval, $"Pulse {i + 1} interval")))
            ],
            // Another driver's settings mean nothing to this one.
            DriverSettings = DriverValues(latest.DriverId == DriverId ? latest.DriverSettings : [])
        };
    }

    // What is saved already, with the fields on show put in; anything else the driver saved is kept.
    private JsonObject DriverValues(JsonObject saved)
    {
        var values = (JsonObject)saved.DeepClone();
        // The simulator's old switches are in the Can section now.
        values.Remove("capabilities");
        foreach (var field in DriverFields)
        {
            var text = Fields.GetValueOrDefault(field.Key, "").Trim();
            var path = field.Key.Split('.');
            // A default on show is not a choice: it is saved only over something already saved.
            if (text == ShownDefault(field) && Saved(saved, path) is null) continue;
            var owner = values;
            foreach (var part in path[..^1])
            {
                if (owner[part] is not JsonObject inner)
                {
                    if (text.Length == 0) break;
                    owner[part] = inner = [];
                }
                owner = inner;
            }
            if (text.Length == 0)
            {
                owner.Remove(path[^1]);
                continue;
            }
            owner[path[^1]] = field.Type switch
            {
                SettingFieldType.Boolean => JsonValue.Create(bool.Parse(text)),
                SettingFieldType.Integer => JsonValue.Create(Whole(text, field.Key)),
                SettingFieldType.Number => JsonValue.Create(Number(text, field.Key)),
                _ => JsonValue.Create(text)
            };
        }
        return values;
    }

    // A descriptor writes numbers with a point; the box holds them in the page's language.
    private static string ShownDefault(DriverSettingField field) =>
        field.Default is { } value ? AsShown(field, JsonValue.Create(value)) : "";

    private static JsonNode? Saved(JsonObject values, string[] path) =>
        path.Aggregate((JsonNode?)values, (node, part) => (node as JsonObject)?[part]);

    // A saved value as the page's editor holds it: numbers in the page's language, switches and choices as listed.
    private static string AsShown(DriverSettingField field, JsonNode node)
    {
        var saved = node.ToString();
        return field.Type switch
        {
            SettingFieldType.Number or SettingFieldType.Integer when double.TryParse(
                saved, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => Text(number),
            SettingFieldType.Boolean when bool.TryParse(saved, out var on) => on.ToString(),
            SettingFieldType.Choice => field.Choices?.FirstOrDefault(
                c => c.Equals(saved, StringComparison.OrdinalIgnoreCase)) ?? saved,
            _ => saved
        };
    }

    // Nothing known shows as an empty box.
    private static string Size(double millimetres) => millimetres > 0 ? Text(millimetres) : "";

    private (string, string, string, string, string, string) SiteBoxes =>
        (_choice, Latitude, Longitude, Elevation, SiteName, Temperature);

    // The values in the boxes, or null if the place is left empty.
    private CustomSite? OwnSite()
    {
        var latitude = Coordinate(Latitude, CoordinateAxis.Latitude, "Latitude");
        var longitude = Coordinate(Longitude, CoordinateAxis.Longitude, "Longitude");
        if (latitude is null && longitude is null) return null;
        var name = SiteName.Trim();
        return new CustomSite
        {
            Name = name.Length == 0 ? null : name,
            LatitudeDeg = latitude ?? throw new FormatException("Latitude is needed with longitude"),
            LongitudeDeg = longitude ?? throw new FormatException("Longitude is needed with latitude"),
            ElevationM = Optional(Elevation, "Elevation") ?? 0,
            TemperatureC = Temperature == ViewModels.Temperature.Show(_temperature, _fahrenheit)
                ? _temperature
                : ViewModels.Temperature.Read(Temperature, _fahrenheit)
                  ?? throw new FormatException("Temperature must be a number")
        };
    }

    private void Show(ObservingSite? site, string? name)
    {
        Latitude = Text(site?.LatitudeDegrees);
        Longitude = Text(site?.LongitudeDegrees);
        Elevation = Text(site?.ElevationMetres);
        SiteName = name ?? "";
        _temperature = site?.TemperatureC ?? ObservingSite.UsualTemperatureC;
        Temperature = ViewModels.Temperature.Show(_temperature, _fahrenheit);
    }

    private static double? Coordinate(string text, CoordinateAxis axis, string name) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : CoordinateText.TryParse(text, axis, CultureInfo.CurrentCulture, out var degrees)
                ? degrees
                : throw new FormatException($"{name} must be a number of degrees");

    private static IReadOnlyList<string> Choices(int from, int to, string current, int step = 1)
    {
        var values = Enumerable.Range(0, (to - from) / step + 1).Select(i => (double)(from + i * step)).ToList();
        var chosen = double.TryParse(current, NumberStyles.Float, CultureInfo.CurrentCulture, out var number)
            ? number
            : (double?)null;
        var texts = values.Select(n => n.ToString(CultureInfo.CurrentCulture)).ToList();
        if (chosen is { } odd && !texts.Contains(current))
            texts.Insert(values.Count(n => n < odd), current);
        return texts;
    }

    private static double Sidereal => TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;

    private static double? FromPercent(double? percent) => percent / 100 * Sidereal;

    private static string Percent(double? degreesPerSecond)
    {
        if (degreesPerSecond is not { } rate) return "";
        // A whole percentage that was saved rounded, as the setup wizard once saved half the rate, is shown whole.
        var percent = rate / Sidereal * 100;
        if (Math.Abs(percent - Math.Round(percent)) < 0.002) percent = Math.Round(percent);
        return percent.ToString("0.####", CultureInfo.CurrentCulture);
    }

    private static string Degrees(string percent) =>
        double.TryParse(percent, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && double.IsFinite(value)
            ? (value / 100 * Sidereal).ToString("0.######", CultureInfo.CurrentCulture)
            : "";

    private static string Text(double? value) => value?.ToString(CultureInfo.CurrentCulture) ?? "";

    private static double? Optional(string text, string name) =>
        string.IsNullOrWhiteSpace(text) ? null : Number(text, name);

    private static double Number(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new FormatException($"{name} must be a number");

    private static int Whole(string text, string name) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
            ? value
            : throw new FormatException($"{name} must be a whole number");
}
