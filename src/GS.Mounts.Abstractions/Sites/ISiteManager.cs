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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Sites;

/// <summary>What a user gives of a site; the manager assigns the rest.</summary>
/// <param name="Name">Common name, unique without regard to case.</param>
/// <param name="LatitudeDeg">Latitude in degrees, north positive.</param>
/// <param name="LongitudeDeg">Longitude in degrees, east positive.</param>
/// <param name="ElevationM">Elevation in metres.</param>
/// <param name="TemperatureC">Usual temperature in degrees Celsius.</param>
/// <param name="Horizon">
/// The horizon profile. Null on an update leaves the site's as it is, so a change of place does not lose it; an
/// empty list clears it.
/// </param>
public sealed record SiteInput(
    string Name, double LatitudeDeg, double LongitudeDeg, double ElevationM,
    double TemperatureC = ObservingSite.UsualTemperatureC, IReadOnlyList<HorizonPoint>? Horizon = null);

/// <summary>What to do about slots linked to a site being deleted.</summary>
public enum SiteDeleteMode
{
    /// <summary>Refuse, naming the slots.</summary>
    RefuseIfInUse,
    /// <summary>Give each linked slot its own copy of the values, then delete.</summary>
    DetachSlotsToCustom
}

/// <summary>What happened to a site.</summary>
public enum SiteChangeKind
{
    /// <summary>It is new.</summary>
    Created,
    /// <summary>Its values changed.</summary>
    Updated,
    /// <summary>It is gone.</summary>
    Deleted
}

/// <summary>A change to one site.</summary>
public sealed record SiteChange(SiteChangeKind Kind, int Id);

/// <summary>What is wrong with one field of a site.</summary>
public sealed record SiteFieldError(string Field, string Message);

/// <summary>A site that cannot be saved, and why, field by field.</summary>
public sealed class SiteValidationException(IReadOnlyList<SiteFieldError> errors)
    : SettingsException(string.Join(". ", errors.Select(e => e.Message)))
{
    /// <summary>The faults, one or more to a field.</summary>
    public IReadOnlyList<SiteFieldError> Errors => errors;
}

/// <summary>A site that slots are linked to cannot be deleted.</summary>
public sealed class SiteInUseException(IReadOnlyList<int> slots) : SettingsException(
    $"The site is used by {string.Join(", ", slots.Select(s => $"{SlotLabel.ChooserName(s)}"))}")
{
    /// <summary>The slots linked to it.</summary>
    public IReadOnlyList<int> Slots => slots;
}

/// <summary>The saved observing sites. Changes are made one at a time.</summary>
public interface ISiteManager
{
    /// <summary>Every site, by name.</summary>
    IReadOnlyList<Site> GetAll();

    /// <summary>One site, or null.</summary>
    Site? Get(int id);

    /// <summary>Saves a new site under a new id.</summary>
    /// <exception cref="SiteValidationException">A field cannot be used.</exception>
    Site Create(SiteInput input);

    /// <summary>Changes a site, keeping its id.</summary>
    /// <exception cref="SiteValidationException">A field cannot be used.</exception>
    /// <exception cref="SettingsException">There is no such site, or it cannot be written.</exception>
    Site Update(int id, SiteInput input);

    /// <summary>Removes a site.</summary>
    /// <exception cref="SiteInUseException">Slots are linked to it and the mode refuses.</exception>
    void Delete(int id, SiteDeleteMode mode = SiteDeleteMode.RefuseIfInUse);

    /// <summary>The slots linked to a site.</summary>
    IReadOnlyList<int> SlotsUsing(int id);

    /// <summary>A site was created, changed or deleted.</summary>
    event EventHandler<SiteChange>? Changed;

    /// <summary>What the user should know about the sites file, or null.</summary>
    string? Warning { get; }

    /// <summary>The warning is of something that failed, not only of something limited.</summary>
    bool WarningIsError => false;

    /// <summary>
    /// The altitude of the horizon at an azimuth where a slot's site is: its saved site's profile, and 0 for a
    /// slot with its own values, none, or a site with no profile.
    /// </summary>
    double HorizonAltitude(SlotSite? setting, double azimuthDegrees) => 0;

    /// <summary>The place a slot's setting stands for, or null if it has none or its site is gone.</summary>
    ObservingSite? Resolve(SlotSite? setting);

    /// <summary>
    /// A slot's site as values of its own, with the name and horizon it has, or null if there is no site.
    /// </summary>
    CustomSite? OwnCopy(SlotSite? setting) => setting switch
    {
        { Mode: SiteMode.Linked, SiteId: { } id } when Get(id) is { } site =>
            CustomSite.From(site.ToObservingSite(), site.Name) with { Horizon = site.Horizon },
        { Mode: SiteMode.Custom } => setting.Custom,
        _ => null
    };
}
