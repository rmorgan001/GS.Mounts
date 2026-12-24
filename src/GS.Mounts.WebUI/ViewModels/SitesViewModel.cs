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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One site in the table.</summary>
public sealed record SiteRow(
    int Id, string Name, string Decimal, string Dms, string Elevation, IReadOnlyList<int> Slots, string MapUrl = "",
    int HorizonPoints = 0);

/// <summary>One line of the horizon table, as typed.</summary>
public sealed class HorizonRow
{
    public string Azimuth { get; set; } = "";
    public string Altitude { get; set; } = "";
}

/// <summary>The sites page: the saved sites, one being added or edited, and one being deleted.</summary>
public sealed class SitesViewModel(ISiteManager sites) : ObservableObject
{
    private readonly Dictionary<string, string> _errors = [];
    private int? _editing;

    // The site as it was when the form opened on it.
    private Site? _opened;

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>What is wrong with the sites file, such as that changes are not being saved; null when nothing is.</summary>
    public string? Warning => sites.Warning;

    public IReadOnlyList<SiteRow> Rows =>
    [
        .. sites.GetAll().Select(s => new SiteRow(
            s.Id, s.Name,
            $"{Number(s.LatitudeDeg)}\u00b0, {Number(s.LongitudeDeg)}\u00b0",
            $"{CoordinateText.Dms(s.LatitudeDeg, CoordinateAxis.Latitude, Culture)}, "
            + CoordinateText.Dms(s.LongitudeDeg, CoordinateAxis.Longitude, Culture),
            $"{Number(s.ElevationM)} m", sites.SlotsUsing(s.Id), MapLink(s.LatitudeDeg, s.LongitudeDeg),
            s.Horizon?.Count ?? 0))
    ];

    /// <summary>Google Maps at the place typed in the form, or null while it cannot be read.</summary>
    public string? MapUrl =>
        CoordinateText.TryParse(Latitude, CoordinateAxis.Latitude, Culture, out var latitude)
        && CoordinateText.TryParse(Longitude, CoordinateAxis.Longitude, Culture, out var longitude)
            ? MapLink(latitude, longitude)
            : null;

    // Always a point for the decimal, whatever the culture: it is read by Google, not by the user.
    private static string MapLink(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"https://www.google.com/maps?q={latitude},{longitude}");

    /// <summary>The form is open.</summary>
    public bool Editing { get; private set; }

    /// <summary>The horizon table being edited, a line to a point.</summary>
    public List<HorizonRow> Horizon { get; } = [];

    /// <summary>The points the table holds that can be read, for the plot and the export; lines left empty or half typed are skipped.</summary>
    public IReadOnlyList<HorizonPoint> HorizonPreview
    {
        get
        {
            var points = new List<HorizonPoint>();
            foreach (var row in Horizon)
                if (Read(row.Azimuth) is { } az && Read(row.Altitude) is { } alt && az is >= 0 and <= 360 && alt is >= 0 and <= 90)
                    points.Add(new HorizonPoint(az == 360 ? 0 : az, alt));
            return [.. points.DistinctBy(p => p.AzimuthDegrees).OrderBy(p => p.AzimuthDegrees)];
        }
    }

    /// <summary>The preview as a plain text file, or null with nothing to write.</summary>
    public string? HorizonFile => HorizonPreview is { Count: > 0 } points ? HorizonProfile.Format(points) : null;

    /// <summary>A line added to the table.</summary>
    public void AddHorizonRow() => Horizon.Add(new HorizonRow());

    public void RemoveHorizonRow(HorizonRow row) => Horizon.Remove(row);

    /// <summary>Replaces the table with a text file's points. False, with the reason as the field's fault, if it cannot be read.</summary>
    public bool ImportHorizon(string text)
    {
        _errors.Remove(nameof(SiteInput.Horizon));
        try
        {
            var points = HorizonProfile.Parse(text);
            Horizon.Clear();
            Horizon.AddRange(points.Select(p => new HorizonRow { Azimuth = Number(p.AzimuthDegrees), Altitude = Number(p.AltitudeDegrees) }));
            return true;
        }
        catch (FormatException e)
        {
            _errors[nameof(SiteInput.Horizon)] = e.Message;
            return false;
        }
    }

    private static double? Read(string text) =>
        double.TryParse(text, NumberStyles.Float, Culture, out var value) && double.IsFinite(value) ? value : null;

    public string Name { get; set; } = "";
    public string Latitude { get; set; } = "";
    public string Longitude { get; set; } = "";
    public string Elevation { get; set; } = "";

    public string LatitudeAlso => Coordinates.Dms(Latitude, CoordinateAxis.Latitude);
    public string LongitudeAlso => Coordinates.Dms(Longitude, CoordinateAxis.Longitude);

    /// <summary>Turns coordinates typed in another form into decimal degrees.</summary>
    public void TidyCoordinates()
    {
        Latitude = Coordinates.Tidy(Latitude, CoordinateAxis.Latitude);
        Longitude = Coordinates.Tidy(Longitude, CoordinateAxis.Longitude);
    }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            _error = value;
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    private string? _error;

    /// <summary>What is wrong with each field, by the name it has in <see cref="SiteInput"/>.</summary>
    public IReadOnlyDictionary<string, string> FieldErrors => _errors;

    /// <summary>The refusal of a delete, while the user decides what to do about the linked slots.</summary>
    public SiteInUseException? InUse { get; private set; }

    private int _deleting;

    public void Add()
    {
        Open(null, "", "", "", "0");
        Horizon.Clear();
        _temperature = ObservingSite.UsualTemperatureC;
        Temperature = ViewModels.Temperature.Show(_temperature, _fahrenheit);
    }

    /// <summary>The temperature being edited, in the unit chosen.</summary>
    public string Temperature { get; set; } = "";

    /// <summary>The temperature is shown and typed in Fahrenheit; it is kept in Celsius either way.</summary>
    public bool Fahrenheit
    {
        get => _fahrenheit;
        set
        {
            if (value == _fahrenheit) return;
            var celsius = Celsius;
            _fahrenheit = value;
            if (!double.IsNaN(celsius)) Temperature = ViewModels.Temperature.Show(celsius, value);
        }
    }

    private bool _fahrenheit;
    private double _temperature;

    // What the box holds, or not a number.
    private double Celsius => Temperature == ViewModels.Temperature.Show(_temperature, _fahrenheit)
        ? _temperature
        : ViewModels.Temperature.Read(Temperature, _fahrenheit) ?? double.NaN;

    public void Edit(int id) => Try(() =>
    {
        var s = sites.Get(id) ?? throw new InvalidOperationException($"There is no site {id}");
        Open(id, s.Name, Number(s.LatitudeDeg), Number(s.LongitudeDeg), Number(s.ElevationM));
        _opened = s;
        Horizon.Clear();
        Horizon.AddRange((s.Horizon ?? []).Select(p => new HorizonRow
        {
            Azimuth = Number(p.AzimuthDegrees), Altitude = Number(p.AltitudeDegrees)
        }));
        _temperature = s.TemperatureC;
        Temperature = ViewModels.Temperature.Show(_temperature, _fahrenheit);
    });

    public void Cancel()
    {
        Editing = false;
        _errors.Clear();
        ErrorMessage = null;
    }

    /// <summary>Saves the form. False, with the faults, if it cannot be saved.</summary>
    public bool Save()
    {
        _errors.Clear();
        ErrorMessage = null;
        var latitude = Coordinate(Latitude, CoordinateAxis.Latitude, nameof(SiteInput.LatitudeDeg), "Latitude");
        var longitude = Coordinate(Longitude, CoordinateAxis.Longitude, nameof(SiteInput.LongitudeDeg), "Longitude");
        if (!double.TryParse(Elevation, NumberStyles.Float, Culture, out var elevation))
        {
            _errors[nameof(SiteInput.ElevationM)] = "Elevation must be a number of metres";
            elevation = double.NaN;
        }
        var horizon = new List<HorizonPoint>();
        foreach (var row in Horizon)
        {
            if (row.Azimuth.Trim().Length == 0 && row.Altitude.Trim().Length == 0) continue;
            if (Read(row.Azimuth) is { } az && Read(row.Altitude) is { } alt) horizon.Add(new HorizonPoint(az, alt));
            else
            {
                _errors[nameof(SiteInput.Horizon)] = $"Each horizon point needs an azimuth and an altitude in degrees: {row.Azimuth} {row.Altitude}";
                break;
            }
        }
        // Nothing is saved with a line of the table that cannot be read; the other faults show once it is put right.
        if (_errors.ContainsKey(nameof(SiteInput.Horizon))) return false;
        try
        {
            var input = new SiteInput(Name, latitude, longitude, elevation, Celsius, horizon);
            // A field that could not be read is not a number, so the manager refuses it along with any other fault.
            if (_editing is { } id) sites.Update(id, OverWhatIsSaved(input));
            else sites.Create(input);
            Editing = false;
            return true;
        }
        catch (SiteValidationException e)
        {
            foreach (var error in e.Errors) _errors.TryAdd(error.Field, error.Message);
            return false;
        }
        catch (Exception e)
        {
            // Whatever refused it, the message is for the person who typed.
            ErrorMessage = e.Message;
            return false;
        }
    }

    /// <summary>Deletes a site no slot uses; for one in use, sets <see cref="InUse"/>.</summary>
    public void Delete(int id) => Try(() =>
    {
        InUse = null;
        _deleting = id;
        try
        {
            sites.Delete(id);
        }
        catch (SiteInUseException e)
        {
            InUse = e;
        }
    });

    public void CancelDelete() => InUse = null;

    /// <summary>Gives each linked slot its own copy, then deletes.</summary>
    public void DetachAndDelete() => Try(() =>
    {
        sites.Delete(_deleting, SiteDeleteMode.DetachSlotsToCustom);
        InUse = null;
    });

    // Only what was changed here is written: another page may have saved the rest since this one opened the site.
    private SiteInput OverWhatIsSaved(SiteInput typed)
    {
        if (_opened is not { } was || sites.Get(was.Id) is not { } now) return typed;
        var horizonUntouched = Horizon.Select(r => (r.Azimuth, r.Altitude)).SequenceEqual(
            (was.Horizon ?? []).Select(p => (Number(p.AzimuthDegrees), Number(p.AltitudeDegrees))));
        return typed with
        {
            Name = Name == was.Name ? now.Name : typed.Name,
            LatitudeDeg = Latitude == Number(was.LatitudeDeg) ? now.LatitudeDeg : typed.LatitudeDeg,
            LongitudeDeg = Longitude == Number(was.LongitudeDeg) ? now.LongitudeDeg : typed.LongitudeDeg,
            ElevationM = Elevation == Number(was.ElevationM) ? now.ElevationM : typed.ElevationM,
            TemperatureC = Temperature == ViewModels.Temperature.Show(was.TemperatureC, _fahrenheit)
                ? now.TemperatureC
                : typed.TemperatureC,
            // None leaves the saved profile as it is.
            Horizon = horizonUntouched ? null : typed.Horizon
        };
    }

    private void Open(int? id, string name, string latitude, string longitude, string elevation)
    {
        Cancel();
        (_editing, _opened) = (id, null);
        (Name, Latitude, Longitude, Elevation, Editing) = (name, latitude, longitude, elevation, true);
    }

    private double Coordinate(string text, CoordinateAxis axis, string field, string name)
    {
        if (CoordinateText.TryParse(text, axis, Culture, out var degrees)) return degrees;
        _errors[field] = $"{name} must be a number of degrees";
        return double.NaN;
    }

    /// <summary>Takes the place a GPS read; the name and the air are left as they are.</summary>
    public void UsePlace(GpsFix fix)
    {
        Latitude = Number(fix.LatitudeDeg);
        Longitude = Number(fix.LongitudeDeg);
        if (fix.ElevationM is { } elevation) Elevation = Number(elevation);
    }

    private static string Number(double value) => value.ToString("0.######", Culture);

    private void Try(Action action)
    {
        ErrorMessage = null;
        try
        {
            action();
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }
}
