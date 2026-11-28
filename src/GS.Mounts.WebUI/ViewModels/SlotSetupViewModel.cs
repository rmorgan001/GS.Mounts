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
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// One slot's settings as text a person edits. Numbers are in the language of the interface; an empty box means
/// none, where a setting may be absent.
/// </summary>
public sealed class SlotSetupViewModel : ObservableObject
{
    private readonly ISlotSetup _setup;
    private string? _error;
    private string _shownRa = "";
    private string _shownDec = "";

    public SlotSetupViewModel(ISlotSetup setup, int slot)
    {
        _setup = setup;
        Slot = slot;
        Load();
    }

    public int Slot { get; }

    public IReadOnlyList<DriverChoice> Drivers => _setup.Drivers;

    /// <summary>The chosen driver's own fields.</summary>
    public IReadOnlyList<DriverSettingField> DriverFields =>
        Drivers.FirstOrDefault(d => d.DriverId == DriverId)?.Fields ?? [];

    public bool Connected { get; private set; }

    public string? ErrorMessage
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    public string DriverId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ActiveIntervalMs { get; set; } = "";
    public string IdleIntervalMs { get; set; } = "";
    public string Latitude { get; set; } = "";
    public string Longitude { get; set; } = "";

    /// <summary>The latitude in the other form too, or empty if it cannot be read.</summary>
    public string LatitudeAlso => Also(Latitude, CoordinateAxis.Latitude);

    public string LongitudeAlso => Also(Longitude, CoordinateAxis.Longitude);
    public string Elevation { get; set; } = "";
    public EquatorialSystem EquatorialSystem { get; set; }
    public string MinimumAltitude { get; set; } = "";
    public string HourAngleEast { get; set; } = "";
    public string HourAngleWest { get; set; } = "";
    public string SyncLimit { get; set; } = "";
    public string GuideRateRa { get; set; } = "";
    public string GuideRateDec { get; set; } = "";

    /// <summary>The degrees a second that the percentage shown makes, or empty if it is not a number.</summary>
    public string GuideRateRaDegrees => Degrees(GuideRateRa);

    public string GuideRateDecDegrees => Degrees(GuideRateDec);
    public string ParkName { get; set; } = "";
    public IReadOnlyList<string> ParkNames { get; private set; } = [];
    public bool TrackAfterUnpark { get; set; }
    public ControlMode ControlMode { get; set; }
    public bool AllowRawCommands { get; set; }

    /// <summary>The driver's fields by key, as text; empty leaves the driver's default.</summary>
    public Dictionary<string, string> Fields { get; } = [];

    /// <summary>Reads the saved settings, discarding edits.</summary>
    public void Load()
    {
        var s = _setup.Get(Slot);
        Connected = _setup.IsConnected(Slot);
        DriverId = s.DriverId ?? "";
        DisplayName = s.DisplayName;
        ActiveIntervalMs = Text(s.PollIntervalActiveMs);
        IdleIntervalMs = Text(s.PollIntervalIdleMs);
        Latitude = Text(s.Site?.Custom?.LatitudeDeg);
        Longitude = Text(s.Site?.Custom?.LongitudeDeg);
        Elevation = Text(s.Site?.Custom?.ElevationM);
        EquatorialSystem = s.EquatorialSystem;
        MinimumAltitude = Text(s.Limits?.MinimumAltitudeDegrees);
        HourAngleEast = Text(s.Limits?.HourAngleLimitEastDegrees);
        HourAngleWest = Text(s.Limits?.HourAngleLimitWestDegrees);
        SyncLimit = Text(s.SyncLimitDegrees);
        GuideRateRa = _shownRa = Percent(s.GuideRates?.RightAscensionDegreesPerSecond);
        GuideRateDec = _shownDec = Percent(s.GuideRates?.DeclinationDegreesPerSecond);
        ParkName = s.Park.Name ?? "";
        ParkNames = [.. s.Park.Positions.Select(p => p.Name)];
        TrackAfterUnpark = s.Park.TrackAfterUnpark;
        ControlMode = s.ControlMode;
        AllowRawCommands = s.AllowRawCommands;
        Fields.Clear();
        foreach (var field in Drivers.SelectMany(d => d.Fields))
        {
            JsonNode? node = s.DriverSettings;
            foreach (var part in field.Key.Split('.')) node = (node as JsonObject)?[part];
            Fields[field.Key] = node is null ? field.Default ?? "" : AsShown(field, node);
        }
        ErrorMessage = null;
    }

    /// <summary>Saves the slot. False, with a message, if a value cannot be used.</summary>
    public bool Save()
    {
        try
        {
            _setup.Save(Edited());
            Load();
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person who typed them.
            ErrorMessage = e.Message;
            return false;
        }
    }

    private SlotSettings Edited()
    {
        var latitude = Coordinate(Latitude, CoordinateAxis.Latitude, "Latitude");
        var longitude = Coordinate(Longitude, CoordinateAxis.Longitude, "Longitude");
        SlotSite? site = latitude is null && longitude is null
            ? null
            : (SlotSite)new ObservingSite(
                latitude ?? throw new FormatException("Latitude is needed with longitude"),
                longitude ?? throw new FormatException("Longitude is needed with latitude"),
                Optional(Elevation, "Elevation") ?? 0);

        var altitude = Optional(MinimumAltitude, "Horizon limit");
        var east = Optional(HourAngleEast, "Flip Angle East of meridian");
        var west = Optional(HourAngleWest, "Flip Angle West of meridian");
        var limits = altitude is null && east is null && west is null
            ? null
            : new LimitSettings(altitude ?? -90, east ?? 0, west ?? 0);

        // A rate left as shown keeps its saved value, which may have more places than are shown.
        var saved = _setup.Get(Slot).GuideRates;
        var ra = GuideRateRa == _shownRa && saved is not null
            ? saved.RightAscensionDegreesPerSecond
            : FromPercent(Optional(GuideRateRa, "RA guide rate"));
        var dec = GuideRateDec == _shownDec && saved is not null
            ? saved.DeclinationDegreesPerSecond
            : FromPercent(Optional(GuideRateDec, "Declination guide rate"));
        var rates = ra is null && dec is null
            ? null
            : new GuideRateSettings(
                ra ?? throw new FormatException("Both guide rates are needed, or neither"),
                dec ?? throw new FormatException("Both guide rates are needed, or neither"));

        // Laid over the settings as they are now: the mount may have parked since the page was opened.
        var latest = _setup.Get(Slot);
        return latest with
        {
            DriverId = DriverId.Length == 0 ? null : DriverId,
            DisplayName = DisplayName.Trim(),
            PollIntervalActiveMs = Whole(ActiveIntervalMs, "Active poll interval"),
            PollIntervalIdleMs = Whole(IdleIntervalMs, "Idle poll interval"),
            Site = site,
            EquatorialSystem = EquatorialSystem,
            Limits = limits,
            SyncLimitDegrees = Optional(SyncLimit, "Sync limit"),
            GuideRates = rates,
            Park = latest.Park with
            {
                Name = ParkName.Length == 0 ? null : ParkName, TrackAfterUnpark = TrackAfterUnpark
            },
            ControlMode = ControlMode,
            AllowRawCommands = AllowRawCommands,
            // Another driver's settings mean nothing to this one.
            DriverSettings = DriverValues(latest.DriverId == DriverId ? latest.DriverSettings : [])
        };
    }

    // What is saved already, with the fields on show put in; anything else the driver saved is kept.
    private JsonObject DriverValues(JsonObject saved)
    {
        var values = (JsonObject)saved.DeepClone();
        foreach (var field in DriverFields)
        {
            var text = Fields.GetValueOrDefault(field.Key, "").Trim();
            var path = field.Key.Split('.');
            // A default on show is not a choice: it is saved only over something already saved.
            if (text == field.Default && Saved(saved, path) is null) continue;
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

    private static double? Coordinate(string text, CoordinateAxis axis, string name) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : CoordinateText.TryParse(text, axis, CultureInfo.CurrentCulture, out var degrees)
                ? degrees
                : throw new FormatException($"{name} must be degrees, or degrees:minutes:seconds");

    // Decimal degrees and degrees, minutes and seconds, whichever was typed.
    private static string Also(string text, CoordinateAxis axis)
    {
        var culture = CultureInfo.CurrentCulture;
        if (!CoordinateText.TryParse(text, axis, culture, out var degrees)) return "";
        return $"{degrees.ToString("0.######", culture)}\u00b0 \u00b7 {CoordinateText.Dms(degrees, axis, culture)}";
    }

    private static double Sidereal => TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;

    private static double? FromPercent(double? percent) => percent / 100 * Sidereal;

    private static string Percent(double? degreesPerSecond) =>
        degreesPerSecond is { } rate ? (rate / Sidereal * 100).ToString("0.####", CultureInfo.CurrentCulture) : "";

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
