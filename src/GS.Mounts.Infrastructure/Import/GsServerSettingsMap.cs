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
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Infrastructure.Import;

/// <summary>A GSServer value that cannot be used.</summary>
internal sealed class RejectedValueException(string message) : Exception(message);

/// <summary>The values of the GSServer profile being imported, and which of them have been used.</summary>
/// <param name="chain">Places to look, the first that has a name winning.</param>
/// <param name="mode">The kind of mount the profile is for.</param>
internal sealed class GsServerValues(IReadOnlyList<Dictionary<string, string>> chain, AlignmentMode mode)
{
    public HashSet<string> Used { get; } = [];

    /// <summary>The names answered by GSServer's own defaults, the user's profile not having saved them.</summary>
    public SortedSet<string> Defaulted { get; } = new(StringComparer.Ordinal);

    /// <summary>What the user should know about what was, or was not, read.</summary>
    public List<string> Notes { get; } = [];

    public AlignmentMode Mode => mode;

    /// <summary>The slot's driver counts a northern declination axis the other way.</summary>
    public bool NorthernDeclinationMirrored { get; init; }

    /// <summary>
    /// The values go into the setup wizard's draft, where a turn the slot owes is made at once; in a saved slot it
    /// stays owed (<see cref="HemisphereTurn.Taking"/>).
    /// </summary>
    public bool Draft { get; init; }

    /// <summary>
    /// The slot the values go to, as it is before the import and with its site as values. Its own site and positions
    /// say what GSServer's position called Default is called here.
    /// </summary>
    public required SlotSettings Onto { get; init; }

    /// <summary>What GSServer's positions are called here, in their order, once that is worked out.</summary>
    public IReadOnlyList<string>? ParkNames { get; set; }

    public string? Text(string name)
    {
        var found = chain.FirstOrDefault(section => section.ContainsKey(name));
        if (found is null) return null;
        Used.Add(name);
        if (found != chain[0]) Defaulted.Add(name);
        return found[name].Trim();
    }

    public double? Number(string name) => Text(name) is not { } text
        ? null
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new RejectedValueException($"SkyTelescope.{name}: '{text}' is not a number");

    public bool? Switch(string name) => Text(name) is not { } text
        ? null
        : bool.TryParse(text, out var value)
            ? value
            : throw new RejectedValueException($"SkyTelescope.{name}: '{text}' is not True or False");
}

/// <summary>One thing to import: how it changes a slot, and the fields that show the change.</summary>
internal sealed record ImportItem(
    ImportGroup Group, Func<SlotSettings, SlotSettings> Apply,
    IReadOnlyList<(string Field, Func<SlotSettings, string> Show)> Fields);

/// <summary>
/// Where each GSServer setting goes, with its unit conversion. The names are those of GSServer's
/// Properties.SkyTelescope settings, as SkySettings uses them.
/// </summary>
internal static class GsServerSettingsMap
{
    internal const string NotSet = "not set";

    private static double SiderealDegreesPerSecond => TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;

    /// <summary>GSServer's switch, the driver setting it goes to, and the setup field that shows a driver takes it.</summary>
    // PPEC is switched from the hand control and has no setup field of its own: its companion's field shows it.
    private static readonly (string Setting, string Key, string Shown)[] DriverSwitches =
    [
        ("PpecOn", "pPec", "alternatePPec"), ("EncodersOn", "encoders", "encoders"),
        ("AllowAdvancedCommandSet", "advancedCommandSet", "advancedCommandSet")
    ];

    /// <summary>The table: each entry reads its GSServer settings and says what they change, or null if absent.</summary>
    private static readonly Func<GsServerValues, ImportItem?>[] Entries =
    [
        Site, Park, AutoHomeSensor, GuideRates, Pulses, Connection, Meridian, MeridianAction, Horizon, Sync,
        SyncPastMeridian, AxisTravel
    ];

    public static IEnumerable<Func<GsServerValues, ImportItem?>> For(IDriverSettingsSchema? driver) => Entries.Concat(
        DriverSwitches
            .Where(s => Has(driver, s.Shown))
            .Select(s => (Func<GsServerValues, ImportItem?>)(values => DriverSwitch(values, s.Setting, s.Key))))
        .Concat(driver?.Settings.Fields.Any(f => f.Key == St4Field) == true ? [St4Rate] : [])
        .Append(Has(driver, Steps1Field) && Has(driver, Steps2Field)
            ? values => Gearing(values, Has(driver, OffsetField))
            : NoGearing);

    private const string Steps1Field = "customStepsAxis1", Steps2Field = "customStepsAxis2";
    private const string OffsetField = "customRaTrackingOffset";

    private static bool Has(IDriverSettingsSchema? driver, string field) =>
        driver?.Settings.Fields.Any(f => f.Key == field) == true;

    // A mount re-geared by its owner: every slew, park and limit is wrong by the ratio without these.
    private static ImportItem? Gearing(GsServerValues values, bool offsetToo)
    {
        if (values.Switch("CustomGearing") != true) return null;
        var (ra, dec) = (values.Number("CustomRa360Steps"), values.Number("CustomDec360Steps"));
        var offset = offsetToo ? values.Number("CustomRaTrackingOffset") : null;
        if (ra is null || dec is null) throw Incomplete("CustomGearing, CustomRa360Steps and CustomDec360Steps");
        var (first, second) = (Whole("CustomRa360Steps", ra.Value, 1), Whole("CustomDec360Steps", dec.Value, 1));
        long? trim = offset is { } t ? Whole("CustomRaTrackingOffset", t, -100_000) : null;
        return new ImportItem(ImportGroup.Driver,
            slot =>
            {
                var driver = (JsonObject)slot.DriverSettings.DeepClone();
                driver[Steps1Field] = first;
                driver[Steps2Field] = second;
                if (trim is { } by) driver[OffsetField] = by;
                return slot with { DriverSettings = driver };
            },
            [
                ("Custom RA steps a revolution", s => s.DriverSettings[Steps1Field]?.ToString() ?? NotSet),
                ("Custom Dec steps a revolution", s => s.DriverSettings[Steps2Field]?.ToString() ?? NotSet),
                .. trim is null
                    ? Array.Empty<(string, Func<SlotSettings, string>)>()
                    : [("Custom RA tracking offset", s => s.DriverSettings[OffsetField]?.ToString() ?? NotSet)]
            ]);
    }

    private static ImportItem? NoGearing(GsServerValues values)
    {
        if (values.Switch("CustomGearing") == true)
            values.Notes.Add("GSServer uses custom gearing, which this mount's driver cannot be given here: set the " +
                             "steps a revolution before moving the mount");
        return null;
    }

    private static long Whole(string name, double value, long least) =>
        value == Math.Floor(value) && value >= least && value <= 100_000_000
            ? (long)value
            : throw new RejectedValueException($"SkyTelescope.{name}: {Show(value)} is not a number of steps");

    private const string St4Field = "st4GuideRate";

    // GSServer keeps the ST-4 guide rate as 0 to 4, which the controller numbers for 1, 0.75, 0.5, 0.25 and 0.125 of
    // sidereal; the driver's field holds the fraction.
    private static readonly string[] St4Rates = ["1", "0.75", "0.5", "0.25", "0.125"];

    internal static string Show(double? value) => value?.ToString("0.##########", CultureInfo.InvariantCulture) ?? NotSet;

    internal static string Show(AxisPosition p) => $"{Show(Math.Round(p.Axis1Degrees, 5))}, {Show(Math.Round(p.Axis2Degrees, 5))}";

    // Settings that mean something only together. Some saved without the rest, where GSServer's own defaults were not
    // found, are told of rather than silently left out.
    private static RejectedValueException Incomplete(string names) =>
        new($"SkyTelescope.{names}: not all are saved, so nothing is imported from them");

    // Latitude, Longitude, Elevation: degrees and metres, as here.
    private static ImportItem? Site(GsServerValues values)
    {
        var latitude = values.Number("Latitude");
        var longitude = values.Number("Longitude");
        var elevation = values.Number("Elevation");
        // A temperature no site may have is left behind rather than refused with the place.
        var temperature = values.Number("Temperature") is >= -50 and <= 60 and var air ? air : (double?)null;
        if (latitude is null && longitude is null) return null;
        if (latitude is null || longitude is null) throw Incomplete("Latitude and Longitude");
        return new ImportItem(ImportGroup.Site,
            slot => slot with
            {
                Site = new ObservingSite(latitude.Value, longitude.Value,
                    elevation ?? slot.Site?.Custom?.ElevationM ?? 0,
                    temperature ?? slot.Site?.Custom?.TemperatureC ?? ObservingSite.UsualTemperatureC)
            },
            [
                ("Latitude", s => Show(s.Site?.Custom?.LatitudeDeg)),
                ("Longitude", s => Show(s.Site?.Custom?.LongitudeDeg)),
                ("Elevation", s => Show(s.Site?.Custom?.ElevationM)),
                ("Temperature", s => Show(s.Site?.Custom?.TemperatureC))
            ]);
    }

    // AutoHomeAxisX and Y: where a German mount's home sensors are, in GSServer's application angles, as here.
    private static ImportItem? AutoHomeSensor(GsServerValues values)
    {
        if (values.Mode != AlignmentMode.GermanPolar) return null;
        var (first, second) = (values.Number("AutoHomeAxisX"), values.Number("AutoHomeAxisY"));
        if (first is null && second is null) return null;
        // GSServer saves only what was changed; the other is at its default.
        var (x, y) = (first ?? 90, second ?? 90);
        static bool Usable(double degrees) =>
            degrees is >= SlotSettings.LeastSensorDegrees and <= SlotSettings.MostSensorDegrees;
        if (!Usable(x) || !Usable(y))
            throw new RejectedValueException(
                $"SkyTelescope.AutoHomeAxisX and Y: {Show(x)}, {Show(y)} are not home sensor positions");
        return new ImportItem(ImportGroup.Park, slot => slot with { AutoHomeSensor = new AxisPosition(x, y) },
            [("Home sensor positions", s => s.AutoHomeSensor is { } at ? Show(at) : NotSet)]);
    }

    private sealed record StoredPosition(string? Name, double? X, double? Y);

    // GSServer's saved positions, refused as a whole if any of them cannot be trusted.
    private static List<StoredPosition> Stored(GsServerValues values)
    {
        var json = values.Text("ParkPositions");
        if (string.IsNullOrEmpty(json)) return [];
        List<StoredPosition?> stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<StoredPosition?>>(json) ?? [];
        }
        catch (JsonException e)
        {
            throw new RejectedValueException($"SkyTelescope.ParkPositions cannot be read: {e.Message}");
        }
        static bool Angle(double? degrees) => degrees is >= -360 and <= 360;
        if (stored.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name)))
            throw new RejectedValueException("SkyTelescope.ParkPositions: a position has no name");
        if (stored.Any(p => !Angle(p!.X) || !Angle(p.Y)))
            throw new RejectedValueException("SkyTelescope.ParkPositions: a position has no angle from -360 to 360");
        if (stored.Select(p => p!.Name).Distinct(StringComparer.Ordinal).Count() < stored.Count)
            throw new RejectedValueException("SkyTelescope.ParkPositions: two positions have the same name");
        return [.. stored.Select(p => p!)];
    }

    // GSServer's positions as a slot would save them, and the slot as it takes them.
    private static (SlotSettings Slot, IReadOnlyList<ParkPosition> Positions) Taken(
        GsServerValues values, IReadOnlyList<StoredPosition> stored, SlotSettings target, double latitude)
    {
        // Axis angles depend on the hemisphere the mount will be used in, and on how it counts.
        var stands = target.Site?.Custom?.LatitudeDeg ?? latitude;
        var mirrored = values.NorthernDeclinationMirrored;
        var geometry = new AxisGeometry(new GeometryOptions(values.Mode, stands)
        {
            NorthernDeclinationMirrored = mirrored
        });
        ParkPosition[] made =
            [.. stored.Select(p => new ParkPosition(p.Name!, ToMount(geometry, p.X!.Value, p.Y!.Value)))];
        // One note of the hemisphere serves everything saved, so these and the mount's own are made to go together.
        return values.Draft
            ? (HemisphereTurn.Follow(target, stands, mirrored), made)
            : HemisphereTurn.Taking(target, made, stands, mirrored);
    }

    // What GSServer's positions are called here: its Default is not this program's, and takes a number. Worked out
    // once, from the slot as it is before the import, so that the positions, the chosen one, the preview and the limits
    // agree though a site is imported too.
    private static IReadOnlyList<string> ParkNames(GsServerValues values, IReadOnlyList<StoredPosition> stored)
    {
        if (values.ParkNames is { } known) return known;
        var (slot, positions) = Taken(values, stored, values.Onto, values.Number("Latitude") ?? 0);
        return values.ParkNames = DefaultPark.Renamed(positions, slot.Park.Positions);
    }

    // The name here of the position GSServer calls this, or null if it has none.
    private static string? NameHere(GsServerValues values, List<StoredPosition> stored, string? name)
    {
        var at = stored.FindIndex(p => p.Name == name);
        return at < 0 ? null : ParkNames(values, stored)[at];
    }

    // ParkPositions is JSON. A German or altazimuth mount's are GSServer's application angles; a fork's are
    // azimuth and altitude, a negative azimuth meaning through the pole. ParkName selects one.
    private static ImportItem? Park(GsServerValues values)
    {
        var chosen = values.Text("ParkName");
        var stored = Stored(values);
        if (stored.Count == 0) return null;
        var latitude = values.Number("Latitude") ?? 0;
        var names = ParkNames(values, stored);
        var selected = NameHere(values, stored, chosen);

        SlotSettings Apply(SlotSettings target)
        {
            var (slot, taken) = Taken(values, stored, target, latitude);
            ParkPosition[] imported = [.. taken.Zip(names, (p, name) => p with { Name = name })];
            // A position GSServer does not have is the mount's own, and stays.
            ParkPosition[] positions =
            [
                .. slot.Park.Positions.Select(own => imported.FirstOrDefault(p => p.Name == own.Name) ?? own),
                .. imported.Where(p => slot.Park.Positions.All(own => own.Name != p.Name))
            ];
            return slot with
            {
                Park = slot.Park with
                {
                    Positions = positions,
                    Name = selected ?? slot.Park.Name
                }
            };
        }

        return new ImportItem(ImportGroup.Park, Apply,
        [
            ("Park position", s => DefaultPark.NameOf(s.Park)),
            .. names.Select(name => ($"Park position {name}", (Func<SlotSettings, string>)(s =>
                s.Park.Positions.FirstOrDefault(q => q.Name == name) is { } there ? Show(there.Position) : NotSet)))
        ]);
    }

    private static AxisPosition ToMount(AxisGeometry geometry, double x, double y)
    {
        if (geometry.Options.Mode != AlignmentMode.Polar) return geometry.AppToMount(new(x, y));

        // GSServer's Axes.AzAltToPolarPark, with its special case for the pole from LoadParkPositions.
        var latitude = geometry.Options.LatitudeDegrees;
        if (Math.Abs(x) < 0.00001 && Math.Abs(y - Math.Abs(latitude)) < 0.00001)
            return geometry.AppToMount(new(90, 90));
        var south = latitude < 0;
        var azimuth = Math.Abs(x);
        if (south) azimuth = Angles.Normalize360(azimuth + 180);
        var (hourAngle, declination) = CoordinateTransforms.ToHourAngle(new(azimuth, y), latitude);
        var primary = Range180(hourAngle * 15);
        var secondary = Range270(south ? -declination : declination);
        if (x < 0)
        {
            primary = Range180(primary + 180);
            secondary = Range270(180 - secondary);
        }
        return geometry.AppToMount(new(primary, secondary));
    }

    private static double Range180(double degrees)
    {
        var wrapped = Angles.Normalize360(degrees);
        return wrapped > 180 ? wrapped - 360 : wrapped;
    }

    private static double Range270(double degrees) => Angles.Normalize360(degrees + 90) - 90;

    // GuideRateOffsetX and Y are fractions of the tracking rate; here they are degrees a second of sidereal.
    private static ImportItem? GuideRates(GsServerValues values)
    {
        var ra = values.Number("GuideRateOffsetX");
        var dec = values.Number("GuideRateOffsetY");
        if (ra is null && dec is null) return null;
        if (ra is null || dec is null) throw Incomplete("GuideRateOffsetX and GuideRateOffsetY");
        var rates = new GuideRateSettings(ra.Value * SiderealDegreesPerSecond, dec.Value * SiderealDegreesPerSecond);
        return new ImportItem(ImportGroup.Guiding, slot => slot with { GuideRates = rates },
        [
            ("RA guide rate", s => Rate(s.GuideRates?.RightAscensionDegreesPerSecond)),
            ("Declination guide rate", s => Rate(s.GuideRates?.DeclinationDegreesPerSecond))
        ]);
    }

    // MinPulseRa and MinPulseDec are milliseconds; DecBacklash is motor steps, as here.
    private static ImportItem? Pulses(GsServerValues values)
    {
        var (ra, dec) = (values.Number("MinPulseRa"), values.Number("MinPulseDec"));
        var backlash = values.Number("DecBacklash");
        if (ra is null && dec is null && backlash is null) return null;
        int? Count(string name, double? value) => value is not { } v
            ? null
            : v == Math.Floor(v) && v is >= 0 and <= int.MaxValue
                ? (int)v
                : throw new RejectedValueException($"SkyTelescope.{name}: {Show(v)} is not a whole number");
        var (first, second, steps) =
            (Count("MinPulseRa", ra), Count("MinPulseDec", dec), Count("DecBacklash", backlash));
        return new ImportItem(ImportGroup.Guiding,
            slot => slot with
            {
                MinPulseRaMs = first ?? slot.MinPulseRaMs,
                MinPulseDecMs = second ?? slot.MinPulseDecMs,
                DecBacklashSteps = steps ?? slot.DecBacklashSteps
            },
            [
                ("Least RA pulse, ms", s => Show(s.MinPulseRaMs)),
                ("Least Dec pulse, ms", s => Show(s.MinPulseDecMs)),
                ("Dec backlash, steps", s => Show(s.DecBacklashSteps))
            ]);
    }

    internal static string Rate(double? degreesPerSecond) => degreesPerSecond is { } rate
        ? string.Create(CultureInfo.InvariantCulture,
            $"{rate / SiderealDegreesPerSecond * 100:0.####} % ({rate:0.######} \u00b0/s)")
        : NotSet;

    // Port is a COM port or an address and UDP port; BaudRate is an enumeration such as ps9600.
    private static ImportItem? Connection(GsServerValues values)
    {
        var port = values.Text("Port");
        var baudText = values.Text("BaudRate");
        if (string.IsNullOrEmpty(port)) return null;
        // GSServer's own speed where it saved none.
        var baud = 9600;
        if (baudText is not null && !int.TryParse(baudText.AsSpan(baudText.StartsWith("ps", StringComparison.Ordinal)
                ? 2 : 0), CultureInfo.InvariantCulture, out baud))
            throw new RejectedValueException($"SkyTelescope.BaudRate: '{baudText}' is not a speed");
        TransportSettings transport;
        if (port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
        {
            transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = port, Baud = baud };
        }
        else
        {
            var colon = port.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(port.AsSpan(colon + 1), CultureInfo.InvariantCulture, out var number))
                throw new RejectedValueException($"SkyTelescope.Port: '{port}' is neither a COM port nor an address");
            transport = new TransportSettings
            {
                Kind = TransportKind.Udp, Udp = new UdpEndpoint(port[..colon], number), Baud = baud
            };
        }
        // The same port is the same adapter: keep what finds it again if Windows renumbers the ports.
        SlotSettings Apply(SlotSettings slot) => slot with
        {
            Transport = transport.Kind == TransportKind.Serial && slot.Transport is { Kind: TransportKind.Serial } was
                        && string.Equals(was.FallbackPort, port, StringComparison.OrdinalIgnoreCase)
                ? was with { Baud = baud }
                : transport
        };
        return new ImportItem(ImportGroup.Connection, Apply, ConnectionFields);
    }

    /// <summary>The fields that show a connection.</summary>
    internal static IReadOnlyList<(string Field, Func<SlotSettings, string> Show)> ConnectionFields { get; } =
    [
        ("Connection", s => s.Transport is not { } t ? NotSet : t.Kind switch
        {
            TransportKind.Serial => t.FallbackPort ?? "USB adapter",
            TransportKind.Udp => $"{t.Udp?.Address}:{t.Udp?.Port}",
            _ => t.Kind.ToString()
        }),
        ("Baud rate", s => s.Transport is { } t ? Show(t.Baud) : NotSet),
        ("USB adapter", s => s.Transport?.Usb is { } usb
            ? string.Create(CultureInfo.InvariantCulture, $"{usb.Vid:X4}:{usb.Pid:X4} {usb.Serial}")
            : NotSet)
    ];

    private static LimitSettings Limits(SlotSettings slot) => slot.Limits ?? new LimitSettings();

    // HourAngleLimit, degrees past the meridian either way, is a German mount's.
    private static ImportItem? Meridian(GsServerValues values)
    {
        if (values.Mode != AlignmentMode.GermanPolar || values.Number("HourAngleLimit") is not { } limit) return null;
        return new ImportItem(ImportGroup.Limits,
            slot => slot with
            {
                Limits = Limits(slot) with { HourAngleLimitEastDegrees = limit, HourAngleLimitWestDegrees = limit }
            },
            [
                ("Flip Angle East of meridian", s => Show(s.Limits?.HourAngleLimitEastDegrees)),
                ("Flip Angle West of meridian", s => Show(s.Limits?.HourAngleLimitWestDegrees))
            ]);
    }

    // The park position a limit is told to use, by its name here, if it is one GSServer has; otherwise GSServer only
    // stops there.
    private static string? ParkFor(GsServerValues values, bool? park, string setting)
    {
        var name = values.Text(setting);
        if (park != true) return null;
        try
        {
            return NameHere(values, Stored(values), name);
        }
        catch (RejectedValueException)
        {
            return null; // Told of with the positions.
        }
    }

    internal static string Action(LimitAction action, string? park) => action switch
    {
        LimitAction.Park => $"Park at {park}",
        LimitAction.Nothing => "Nothing",
        _ => "Stop tracking"
    };

    // LimitPark and LimitTracking: what is done at the meridian limit. With neither on, the slot's own choice stays.
    private static ImportItem? MeridianAction(GsServerValues values)
    {
        var (park, tracking) = (values.Switch("LimitPark"), values.Switch("LimitTracking"));
        var beyond = values.Number("AxisTrackingLimit");
        var name = ParkFor(values, park, "ParkLimitName");
        if (park is null && tracking is null) return null;
        if (park != true && tracking != true)
        {
            values.Notes.Add("GSServer does nothing at its meridian limit: this mount's own choice there is left as it is");
            return null;
        }
        // Over the most a slot may hold, the settings check would refuse the whole item, action and park with it.
        if (beyond > LimitActionSettings.LargestTrackingLimit)
        {
            values.Notes.Add($"GSServer's tracking limit of {Show(beyond)}\u00b0 is more than GS.Mounts allows: " +
                             $"it is imported as {Show(LimitActionSettings.LargestTrackingLimit)}\u00b0");
            beyond = LimitActionSettings.LargestTrackingLimit;
        }
        return new ImportItem(ImportGroup.Limits,
            slot => slot with
            {
                LimitActions = slot.LimitActions with
                {
                    Meridian = name is null ? LimitAction.StopTracking : LimitAction.Park,
                    MeridianPark = name ?? slot.LimitActions.MeridianPark,
                    TrackingLimitDegrees = beyond ?? slot.LimitActions.TrackingLimitDegrees
                }
            },
            [
                ("At the meridian limit", s => Action(s.LimitActions.Meridian, s.LimitActions.MeridianPark)),
                ("Tracking past the limit", s => Show(s.LimitActions.TrackingLimitDegrees))
            ]);
    }

    // AxisHzTrackingLimit applies when any horizon switch is on. With none, the slot's own limit stays: taking it away
    // would leave a mount that had one with none.
    private static ImportItem? Horizon(GsServerValues values)
    {
        var (tracking, slewing) = (values.Switch("HzLimitTracking"), values.Switch("HzLimitSlewing"));
        var park = values.Switch("HzLimitPark");
        var altitude = values.Number("AxisHzTrackingLimit");
        var name = ParkFor(values, park, "ParkHzLimitName");
        if (tracking is null && slewing is null && park is null) return null;
        if (tracking != true && slewing != true && park != true)
        {
            values.Notes.Add("GSServer has no horizon limit switched on: this mount's own horizon limit is left as it is");
            return null;
        }
        if (altitude is not { } minimum) throw Incomplete("AxisHzTrackingLimit and its switches");
        return new ImportItem(ImportGroup.Limits,
            slot => slot with
            {
                Limits = Limits(slot) with { MinimumAltitudeDegrees = minimum },
                LimitActions = slot.LimitActions with
                {
                    Horizon = name is not null ? LimitAction.Park
                        : park == true || tracking == true ? LimitAction.StopTracking
                        : slot.LimitActions.Horizon,
                    HorizonPark = name ?? slot.LimitActions.HorizonPark,
                    HorizonLimitsSlews = slewing == true || slot.LimitActions.HorizonLimitsSlews
                }
            },
            [
                ("Lowest altitude", s => Show(s.Limits?.MinimumAltitudeDegrees)),
                ("At the horizon limit", s => Action(s.LimitActions.Horizon, s.LimitActions.HorizonPark)),
                ("Slews below the horizon refused", s => s.LimitActions.HorizonLimitsSlews ? "On" : "Off")
            ]);
    }

    private static ImportItem? Sync(GsServerValues values)
    {
        var on = values.Switch("SyncLimitOn");
        var limit = values.Number("SyncLimit");
        if (on == true && limit is null) throw Incomplete("SyncLimitOn and SyncLimit");
        if (on is null && limit is null) return null;
        var saved = on == false ? null : limit;
        return new ImportItem(ImportGroup.Limits, slot => slot with { SyncLimitDegrees = saved },
            [("Largest sync", s => Show(s.SyncLimitDegrees))]);
    }

    // On its own, so that a largest sync this program cannot use does not take it too.
    private static ImportItem? SyncPastMeridian(GsServerValues values) =>
        values.Switch("NoSyncPastMeridian") is not { } never
            ? null
            : new ImportItem(ImportGroup.Limits, slot => slot with { NoSyncPastMeridian = never },
                [("No sync past meridian", s => s.NoSyncPastMeridian ? "On" : "Off")]);

    // The travel of a fork or altazimuth mount's axes.
    private static ImportItem? AxisTravel(GsServerValues values)
    {
        if (values.Mode == AlignmentMode.GermanPolar) return null;
        var x = values.Number("AxisLimitX");
        var lower = values.Number("AxisLowerLimitY");
        var upper = values.Number("AxisUpperLimitY");
        if (x is null && lower is null && upper is null) return null;
        if (x is null || lower is null || upper is null)
            throw Incomplete("AxisLimitX, AxisLowerLimitY and AxisUpperLimitY");
        var travel = new AxisTravelSettings(x.Value, lower.Value, upper.Value);
        return new ImportItem(ImportGroup.Limits, slot => slot with { AxisTravel = travel },
        [
            ("Axis 1 travel", s => Show(s.AxisTravel?.Axis1Degrees)),
            ("Axis 2 lower", s => Show(s.AxisTravel?.Axis2LowerDegrees)),
            ("Axis 2 upper", s => Show(s.AxisTravel?.Axis2UpperDegrees))
        ]);
    }

    // St4Guiderate: 0 to 4, the controller's own numbers.
    private static ImportItem? St4Rate(GsServerValues values)
    {
        if (values.Number("St4Guiderate") is not { } number) return null;
        if (number != Math.Floor(number) || number < 0 || number >= St4Rates.Length)
            throw new RejectedValueException($"SkyTelescope.St4Guiderate: {Show(number)} is not an ST-4 rate (0 to 4)");
        var rate = St4Rates[(int)number];
        return new ImportItem(ImportGroup.Driver,
            slot =>
            {
                var driver = (JsonObject)slot.DriverSettings.DeepClone();
                driver[St4Field] = rate;
                return slot with { DriverSettings = driver };
            },
            [("St4Guiderate", s => s.DriverSettings[St4Field]?.ToString() ?? NotSet)]);
    }

    private static ImportItem? DriverSwitch(GsServerValues values, string setting, string field)
    {
        if (values.Switch(setting) is not { } on) return null;
        return new ImportItem(ImportGroup.Driver,
            slot =>
            {
                var driver = (JsonObject)slot.DriverSettings.DeepClone();
                driver[field] = on;
                return slot with { DriverSettings = driver };
            },
            [(setting, s => s.DriverSettings[field]?.ToString() ?? NotSet)]);
    }
}
