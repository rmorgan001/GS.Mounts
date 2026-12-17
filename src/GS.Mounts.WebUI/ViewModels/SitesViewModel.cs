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
    int Id, string Name, string Decimal, string Dms, string Elevation, IReadOnlyList<int> Slots, string MapUrl = "");

/// <summary>The sites page: the saved sites, one being added or edited, and one being deleted.</summary>
public sealed class SitesViewModel(ISiteManager sites) : ObservableObject
{
    private readonly Dictionary<string, string> _errors = [];
    private int? _editing;

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    public IReadOnlyList<SiteRow> Rows =>
    [
        .. sites.GetAll().Select(s => new SiteRow(
            s.Id, s.Name,
            $"{Number(s.LatitudeDeg)}\u00b0, {Number(s.LongitudeDeg)}\u00b0",
            $"{CoordinateText.Dms(s.LatitudeDeg, CoordinateAxis.Latitude, Culture)}, "
            + CoordinateText.Dms(s.LongitudeDeg, CoordinateAxis.Longitude, Culture),
            $"{Number(s.ElevationM)} m", sites.SlotsUsing(s.Id), MapLink(s.LatitudeDeg, s.LongitudeDeg)))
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
        try
        {
            var input = new SiteInput(Name, latitude, longitude, elevation, Celsius);
            // A field that could not be read is not a number, so the manager refuses it along with any other fault.
            if (_editing is { } id) sites.Update(id, input);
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

    private void Open(int? id, string name, string latitude, string longitude, string elevation)
    {
        Cancel();
        _editing = id;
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
