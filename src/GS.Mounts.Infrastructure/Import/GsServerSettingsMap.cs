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

    public AlignmentMode Mode => mode;

    /// <summary>The slot's driver counts a northern declination axis the other way.</summary>
    public bool NorthernDeclinationMirrored { get; init; }

    public string? Text(string name)
    {
        var found = chain.FirstOrDefault(section => section.ContainsKey(name));
        if (found is null) return null;
        Used.Add(name);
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

    /// <summary>GSServer's switch and the driver field it goes to, where a driver has one.</summary>
    private static readonly (string Setting, string Field)[] DriverSwitches =
        [("PpecOn", "pPec"), ("EncodersOn", "encoders"), ("AllowAdvancedCommandSet", "advancedCommandSet")];

    /// <summary>The table: each entry reads its GSServer settings and says what they change, or null if absent.</summary>
    private static readonly Func<GsServerValues, ImportItem?>[] Entries =
    [
        Site, Park, AutoHomeSensor, GuideRates, Connection, Meridian, Horizon, Sync, AxisTravel
    ];

    public static IEnumerable<Func<GsServerValues, ImportItem?>> For(IDriverSettingsSchema? driver) => Entries.Concat(
        DriverSwitches
            .Where(s => driver?.Settings.Fields.Any(f => f.Key == s.Field) == true)
            .Select(s => (Func<GsServerValues, ImportItem?>)(values => DriverSwitch(values, s.Setting, s.Field))))
        .Concat(driver?.Settings.Fields.Any(f => f.Key == St4Field) == true ? [St4Rate] : []);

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

    private sealed record StoredPosition(string? Name, double X, double Y);

    // ParkPositions is JSON. A German or altazimuth mount's are GSServer's application angles; a fork's are
    // azimuth and altitude, a negative azimuth meaning through the pole. ParkName selects one.
    private static ImportItem? Park(GsServerValues values)
    {
        var json = values.Text("ParkPositions");
        var selected = values.Text("ParkName");
        if (string.IsNullOrEmpty(json)) return null;
        List<StoredPosition> stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<StoredPosition>>(json) ?? [];
        }
        catch (JsonException e)
        {
            throw new RejectedValueException($"SkyTelescope.ParkPositions cannot be read: {e.Message}");
        }
        if (stored.Count == 0) return null;
        if (stored.Any(p => string.IsNullOrWhiteSpace(p.Name)))
            throw new RejectedValueException("SkyTelescope.ParkPositions: a position has no name");
        var latitude = values.Number("Latitude") ?? 0;
        var mode = values.Mode;

        var mirrored = values.NorthernDeclinationMirrored;
        SlotSettings Apply(SlotSettings slot)
        {
            // Axis angles depend on the hemisphere the mount will be used in, and on how it counts.
            var geometry = new AxisGeometry(new GeometryOptions(mode, slot.Site?.Custom?.LatitudeDeg ?? latitude)
            {
                NorthernDeclinationMirrored = mirrored
            });
            ParkPosition[] positions =
                [.. stored.Select(p => new ParkPosition(p.Name!, ToMount(geometry, p.X, p.Y)))];
            return slot with
            {
                Park = slot.Park with
                {
                    Positions = positions,
                    Name = positions.Any(p => p.Name == selected) ? selected : slot.Park.Name
                }
            };
        }

        return new ImportItem(ImportGroup.Park, Apply,
        [
            ("Park position", s => s.Park.Name ?? NotSet),
            .. stored.Select(p => ($"Park position {p.Name}", (Func<SlotSettings, string>)(s =>
                s.Park.Positions.FirstOrDefault(q => q.Name == p.Name) is { } there ? Show(there.Position) : NotSet)))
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
        var baud = 115200;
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
        return new ImportItem(ImportGroup.Connection, slot => slot with { Transport = transport }, ConnectionFields);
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
        ("Baud rate", s => s.Transport is { } t ? Show(t.Baud) : NotSet)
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

    // AxisHzTrackingLimit applies when either horizon switch is on; -90 means no horizon limit here.
    private static ImportItem? Horizon(GsServerValues values)
    {
        var tracking = values.Switch("HzLimitTracking");
        var slewing = values.Switch("HzLimitSlewing");
        var altitude = values.Number("AxisHzTrackingLimit");
        if (tracking is null && slewing is null) return null;
        var on = tracking == true || slewing == true;
        if (on && altitude is null) throw Incomplete("AxisHzTrackingLimit and its switches");
        var minimum = on ? altitude!.Value : -90;
        return new ImportItem(ImportGroup.Limits,
            slot => slot with { Limits = Limits(slot) with { MinimumAltitudeDegrees = minimum } },
            [("Lowest altitude", s => Show(s.Limits?.MinimumAltitudeDegrees))]);
    }

    private static ImportItem? Sync(GsServerValues values)
    {
        var on = values.Switch("SyncLimitOn");
        var limit = values.Number("SyncLimit");
        var meridian = values.Switch("NoSyncPastMeridian");
        if (on == true && limit is null) throw Incomplete("SyncLimitOn and SyncLimit");
        if (on is null && limit is null && meridian is null) return null;
        var saved = on == false ? null : limit;
        return new ImportItem(ImportGroup.Limits,
            slot => slot with
            {
                SyncLimitDegrees = on is null && limit is null ? slot.SyncLimitDegrees : saved,
                NoSyncPastMeridian = meridian ?? slot.NoSyncPastMeridian
            },
            [("Largest sync", s => Show(s.SyncLimitDegrees)), ("No sync past meridian", s => s.NoSyncPastMeridian ? "On" : "Off")]);
    }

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
