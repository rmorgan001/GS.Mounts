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
using System.Text.Json.Serialization;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>Where a slot's site comes from.</summary>
public enum SiteMode
{
    /// <summary>A saved site, whose present values the slot uses.</summary>
    Linked,
    /// <summary>The slot's own values.</summary>
    Custom
}

/// <summary>A slot's own site.</summary>
public sealed record CustomSite
{
    private readonly double _longitude;

    /// <summary>A name, if the user gave one.</summary>
    public string? Name { get; init; }

    /// <summary>Latitude in degrees, north positive.</summary>
    public double LatitudeDeg { get; init; }

    /// <summary>Longitude in degrees, east positive; 180 is held as -180.</summary>
    public double LongitudeDeg
    {
        get => _longitude;
        init => _longitude = value == 180 ? -180 : value;
    }

    /// <summary>Elevation in metres.</summary>
    public double ElevationM { get; init; }

    /// <summary>Usual temperature in degrees Celsius.</summary>
    public double TemperatureC { get; init; } = ObservingSite.UsualTemperatureC;

    /// <summary>
    /// What stands above the horizon there, carried from a saved site the slot no longer uses, or null for a flat
    /// horizon.
    /// </summary>
    public IReadOnlyList<HorizonPoint>? Horizon { get; init; }

    /// <summary>
    /// These values with the horizon of where the slot stood before, if it is still the same spot: within about 100 m.
    /// </summary>
    public CustomSite WithHorizonOf(CustomSite? before) => this with
    {
        Horizon = before is { Horizon: { } seen }
                  && Math.Abs(LatitudeDeg - before.LatitudeDeg) < 0.001
                  && Math.Abs(Math.IEEERemainder(LongitudeDeg - before.LongitudeDeg, 360)) < 0.001
            ? seen
            : null
    };

    /// <summary>
    /// The same place to within what writing it with fewer figures loses: about 30 m on the ground, and 1 m of height.
    /// </summary>
    public bool IsRoundingOf(CustomSite other) =>
        IsSamePlaceAs(other)
        && this with { LatitudeDeg = 0, LongitudeDeg = 0, ElevationM = 0 }
        == other with { LatitudeDeg = 0, LongitudeDeg = 0, ElevationM = 0 };

    /// <summary>
    /// The limits of <see cref="IsRoundingOf"/> for the place alone: name, temperature and horizon are not compared.
    /// </summary>
    public bool IsSamePlaceAs(CustomSite other) =>
        Math.Abs(LatitudeDeg - other.LatitudeDeg) < 0.0003
        && Math.Abs(Math.IEEERemainder(LongitudeDeg - other.LongitudeDeg, 360)) < 0.0003
        && Math.Abs(ElevationM - other.ElevationM) < 1;

    /// <summary>The site as the sky calculations use it.</summary>
    public ObservingSite ToObservingSite() => new(LatitudeDeg, LongitudeDeg, ElevationM, TemperatureC);

    /// <summary>A slot's own copy of a site.</summary>
    public static CustomSite From(ObservingSite site, string? name = null) => new()
    {
        Name = name, LatitudeDeg = site.LatitudeDegrees, LongitudeDeg = site.LongitudeDegrees,
        ElevationM = site.ElevationMetres, TemperatureC = site.TemperatureC
    };
}

/// <summary>A slot's site setting: a link to a saved site, or values of its own.</summary>
public sealed record SlotSite
{
    /// <summary>Which of the two.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<SiteMode>))]
    public SiteMode Mode { get; init; }

    /// <summary>The saved site, when linked.</summary>
    public int? SiteId { get; init; }

    /// <summary>The slot's own values, when not.</summary>
    public CustomSite? Custom { get; init; }

    /// <summary>
    /// The saved site a mount used before a client's push gave it this copy; null if none is known. A link or a copy
    /// made anew has none, so a change of the site anywhere else drops it. It is written to the settings file when it
    /// is null too: a key left out of a save would come back from the old file.
    /// </summary>
    public int? SiteBefore { get; init; }

    /// <summary>A link to a saved site.</summary>
    public static SlotSite LinkedTo(int id) => new() { Mode = SiteMode.Linked, SiteId = id };

    /// <summary>Values of the slot's own.</summary>
    public static SlotSite Of(CustomSite site) => new() { Mode = SiteMode.Custom, Custom = site };

    /// <summary>Values of the slot's own, without a name.</summary>
    public static implicit operator SlotSite(ObservingSite site) => Of(CustomSite.From(site));
}
