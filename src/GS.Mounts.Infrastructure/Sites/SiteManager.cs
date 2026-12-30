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
using GS.Mounts.Abstractions.Monitoring;
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Sites;

/// <summary>
/// The observing sites in sites.json (docs/specs/sites.md). Changes are made one at a time. Reading takes no lock,
/// so that a slot can look its site up while a change is being passed on.
/// </summary>
public sealed class SiteManager : ISiteManager
{
    /// <summary>The schema version this build writes.</summary>
    public const int CurrentVersion = 1;

    private const int LongestName = 64;

    // The sites in order of id, the next id to give out, and entries of the file that could not be used.
    private sealed record Data(int NextId, IReadOnlyList<Site> Sites, IReadOnlyList<JsonNode?> Unusable);

    /// <summary>Where the pages' changes to sites are logged. Set once the monitor exists; a site made before then is not.</summary>
    public IMonitor? Monitor { get; set; }

    private readonly Lock _changes = new();
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;
    private readonly JsonStore<Data> _store;

    /// <summary>Loads the sites in a folder, which is created if needed.</summary>
    /// <param name="directory">The folder of sites.json.</param>
    /// <param name="settings">The slots, which may link to sites.</param>
    /// <param name="time">The clock for the times of creation and change.</param>
    /// <param name="upgrading">Called before an upgrade changes the file.</param>
    /// <param name="memoryOnly">The file is read and never changed.</param>
    /// <param name="appVersion">The running version, which the file is to say wrote it; null writes none.</param>
    public SiteManager(
        string directory, ISettingsService settings, TimeProvider? time = null, Action? upgrading = null,
        bool memoryOnly = false, string? appVersion = null)
        : this(directory, settings, time, CurrentVersion, [], upgrading, memoryOnly, appVersion)
    {
    }

    /// <summary>No sites, and no file read for them or written.</summary>
    public static SiteManager InMemory(ISettingsService settings) => new(null, settings, null, CurrentVersion, []);

    /// <summary>Test seam: the version to write and the steps that lead to it.</summary>
    internal SiteManager(
        string? directory, ISettingsService settings, TimeProvider? time, int version,
        IReadOnlyList<ISettingsMigration> steps, Action? upgrading = null, bool memoryOnly = false,
        string? appVersion = null)
    {
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _store = new JsonStore<Data>(directory, "sites", version, steps, new Data(Following(1, [], []), [], []),
            Read, Write, upgrading, memoryOnly, appVersion: appVersion);
    }

    /// <summary>What loading changed or could not do, for the log.</summary>
    public IReadOnlyList<string> LoadMessages => _store.Messages;

    /// <summary>Changes are kept in memory only.</summary>
    public bool IsReadOnly => _store.IsReadOnly;

    /// <inheritdoc />
    public string? Warning
    {
        get
        {
            var unusable = _store.Value.Unusable.Count;
            var left = unusable == 0
                ? null
                : $"{(unusable == 1 ? "1 site" : $"{unusable} sites")} in sites.json cannot be used and "
                  + $"{(unusable == 1 ? "is" : "are")} left in the file. The log says why.";
            return _store.Warning is { } file ? left is null ? file : $"{file} {left}" : left;
        }
    }

    /// <inheritdoc />
    public bool WarningIsError => _store.Failed;

    /// <inheritdoc />
    public event EventHandler<SiteChange>? Changed;

    /// <inheritdoc />
    public IReadOnlyList<Site> GetAll() =>
        [.. _store.Value.Sites.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <inheritdoc />
    public Site? Get(int id) => _store.Value.Sites.FirstOrDefault(s => s.Id == id);

    /// <inheritdoc />
    public ObservingSite? Resolve(SlotSite? setting) => setting switch
    {
        { Mode: SiteMode.Linked, SiteId: { } id } => Get(id)?.ToObservingSite(),
        { Mode: SiteMode.Custom, Custom: { } own } => own.ToObservingSite(),
        _ => null
    };

    /// <inheritdoc />
    public double HorizonAltitude(SlotSite? setting, double azimuthDegrees) =>
        HorizonProfile.AltitudeAt(setting switch
        {
            { Mode: SiteMode.Linked, SiteId: { } id } => Get(id)?.Horizon,
            { Mode: SiteMode.Custom } => setting.Custom?.Horizon,
            _ => null
        }, azimuthDegrees);

    /// <inheritdoc />
    public IReadOnlyList<int> SlotsUsing(int id) =>
    [
        .. Enumerable.Range(1, SlotSettings.SlotCount)
            .Where(slot => _settings.GetSlot(slot).Site is { Mode: SiteMode.Linked } site && site.SiteId == id)
    ];

    /// <inheritdoc />
    public Site Create(SiteInput input)
    {
        Site made;
        lock (_changes)
        {
            var data = _store.Value;
            var valid = Valid(input, data, except: null);
            var id = Following(data.NextId, data.Sites, data.Unusable);
            var now = _time.GetUtcNow().UtcDateTime;
            made = new Site(
                id, valid.Name, valid.LatitudeDeg, valid.LongitudeDeg, valid.ElevationM, now, now,
                valid.TemperatureC, valid.Horizon is { Count: > 0 } ? valid.Horizon : null);
            _store.Save(data with { NextId = id + 1, Sites = [.. data.Sites, made] });
        }
        UiLog.Write(Monitor, 0, "CreateSite", $"{made.Id}|{made.Name}");
        Changed?.Invoke(this, new SiteChange(SiteChangeKind.Created, made.Id));
        return made;
    }

    /// <inheritdoc />
    public Site Update(int id, SiteInput input)
    {
        Site changed;
        lock (_changes)
        {
            var data = _store.Value;
            var old = Existing(id);
            var valid = Valid(input, data, except: id);
            changed = old with
            {
                Name = valid.Name, LatitudeDeg = valid.LatitudeDeg, LongitudeDeg = valid.LongitudeDeg,
                ElevationM = valid.ElevationM, TemperatureC = valid.TemperatureC,
                Horizon = valid.Horizon is null ? old.Horizon : valid.Horizon is { Count: > 0 } ? valid.Horizon : null,
                ModifiedUtc = _time.GetUtcNow().UtcDateTime
            };
            _store.Save(data with { Sites = [.. data.Sites.Select(s => s.Id == id ? changed : s)] });
        }
        // Outside the lock: a listener may read, change, or wait for a thread that is changing.
        UiLog.Write(Monitor, 0, "UpdateSite", $"{id}|{changed.Name}");
        Changed?.Invoke(this, new SiteChange(SiteChangeKind.Updated, id));
        return changed;
    }

    /// <inheritdoc />
    public void Delete(int id, SiteDeleteMode mode = SiteDeleteMode.RefuseIfInUse)
    {
        lock (_changes)
        {
            var site = Existing(id);
            var users = SlotsUsing(id);
            if (users.Count > 0 && mode == SiteDeleteMode.RefuseIfInUse) throw new SiteInUseException(users);
            var copy = SlotSite.Of(CustomSite.From(site.ToObservingSite(), site.Name) with { Horizon = site.Horizon });
            // The slots first: if the site then cannot be removed, they stand where they stood.
            foreach (var slot in users)
                // By the link alone, as in SlotsUsing: whatever else the setting holds, its site is going.
                _settings.UpdateSlot(slot, s =>
                    s.Site is { Mode: SiteMode.Linked } site && site.SiteId == id ? s with { Site = copy } : s);
            var data = _store.Value;
            _store.Save(data with { Sites = [.. data.Sites.Where(s => s.Id != id)] });
        }
        UiLog.Write(Monitor, 0, "DeleteSite", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Changed?.Invoke(this, new SiteChange(SiteChangeKind.Deleted, id));
    }

    private Site Existing(int id) => Get(id) ?? throw new SettingsException($"There is no site {id}");

    // The input as it will be saved, or every fault in it.
    private static SiteInput Valid(SiteInput input, Data data, int? except)
    {
        var name = input.Name?.Trim() ?? "";
        var errors = new List<SiteFieldError>();
        if (name.Length is 0 or > LongestName)
            errors.Add(new(nameof(SiteInput.Name), $"A name of 1 to {LongestName} characters is needed"));
        else if (data.Sites.Any(s => s.Id != except && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            errors.Add(new(nameof(SiteInput.Name), $"There is already a site with the name {name}"));
        if (input.LatitudeDeg is not (>= -90 and <= 90))
            errors.Add(new(nameof(SiteInput.LatitudeDeg), "Latitude must be between -90 and 90 degrees"));
        if (input.LongitudeDeg is not (>= -180 and <= 180))
            errors.Add(new(nameof(SiteInput.LongitudeDeg), "Longitude must be between -180 and 180 degrees"));
        if (input.ElevationM is not (>= -500 and <= 10000))
            errors.Add(new(nameof(SiteInput.ElevationM), "Elevation must be -500 to 10000 metres"));
        if (input.TemperatureC is not (>= -50 and <= 60))
            errors.Add(new(nameof(SiteInput.TemperatureC), "Temperature must be -50 to 60 degrees Celsius"));
        IReadOnlyList<HorizonPoint>? horizon = null;
        if (input.Horizon is not null)
        {
            try
            {
                // A list in JSON can hold a null, whatever its type says.
                if (input.Horizon.Any(p => p is null)) throw new ArgumentException("A point of the horizon is empty");
                horizon = HorizonProfile.Tidy(input.Horizon);
            }
            catch (ArgumentException e)
            {
                errors.Add(new(nameof(SiteInput.Horizon), e.Message));
            }
        }
        return errors.Count > 0
            ? throw new SiteValidationException(errors)
            : input with
            {
                Name = name, LongitudeDeg = input.LongitudeDeg == 180 ? -180 : input.LongitudeDeg, Horizon = horizon
            };
    }

    // An id no site has had: past the stored next one, every entry in the file, every link a slot holds and every
    // site a slot used before a program's push.
    private int Following(int stored, IEnumerable<Site> sites, IEnumerable<JsonNode?> unusable)
    {
        var used = sites.Select(s => s.Id)
            .Concat(unusable.Select(Id).OfType<int>())
            .Concat(Enumerable.Range(1, SlotSettings.SlotCount)
                .Select(slot => _settings.GetSlot(slot).Site)
                .SelectMany(site => new[] { site?.SiteId, site?.SiteBefore }).OfType<int>())
            .ToHashSet();
        var next = Math.Max(Math.Max(stored, 1), used.DefaultIfEmpty(0).Max() + 1L);
        // Past the highest number there is none: the lowest that nothing in the files uses.
        return next < int.MaxValue ? (int)next : Enumerable.Range(1, int.MaxValue - 1).First(id => !used.Contains(id));
    }

    private static int? Id(JsonNode? entry) =>
        (entry as JsonObject)?["id"] is JsonValue value && value.TryGetValue(out int id) ? id : null;

    // ---- The file ---------------------------------------------------------------------------------------

    private StoreContent<Data> Read(JsonObject root)
    {
        var messages = new List<string>();
        var sites = new List<Site>();
        var unusable = new List<JsonNode?>();
        // What is no list has no place in the file that is written; an entry that cannot be used stays in it.
        var dropped = new List<string>();
        if (root["sites"] is { } other and not JsonArray)
            dropped.Add($"The sites in sites.json are not a list and are left out: {SettingsJson.Show(other)}.");
        var list = root["sites"] as JsonArray ?? [];
        foreach (var entry in list)
        {
            try
            {
                var site = entry.Deserialize<Site>(SettingsJson.Options)
                           ?? throw new SettingsException("The entry is empty");
                if (site.Id < 1 || sites.Any(s => s.Id == site.Id))
                    throw new SettingsException("The site's number is missing or used twice");
                // Two of one name can only come from editing the file; the later one is told apart.
                var name = Unused(site.Name?.Trim() ?? "", sites);
                if (name != site.Name?.Trim()) messages.Add($"sites: {site.Name} is now called {name}");
                var valid = Valid(new SiteInput(
                        name, site.LatitudeDeg, site.LongitudeDeg, site.ElevationM, site.TemperatureC, site.Horizon),
                    new Data(1, sites, []), except: null);
                sites.Add(site with
                {
                    Name = valid.Name, LongitudeDeg = valid.LongitudeDeg,
                    Horizon = valid.Horizon is { Count: > 0 } ? valid.Horizon : null
                });
            }
            catch (Exception e) when (e is JsonException or SettingsException or InvalidOperationException)
            {
                messages.Add($"sites: an entry cannot be used and is left in the file. {e.Message} "
                             + SettingsJson.Show(entry));
                unusable.Add(entry?.DeepClone());
            }
        }
        var stored = root["nextId"] is JsonValue number && number.TryGetValue(out int next) ? next : 1;
        return new StoreContent<Data>(new Data(Following(stored, sites, unusable), sites, unusable), messages,
            Dropped: dropped);
    }

    private static string Unused(string name, List<Site> sites)
    {
        if (name.Length == 0) return name;
        var candidate = name;
        for (var i = 2; sites.Any(s => s.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    private static JsonObject Write(JsonObject file, Data data)
    {
        var before = file["sites"] as JsonArray;
        var entries = data.Sites.Select(site => SettingsJson.Merge(
                before?.FirstOrDefault(b => Id(b) == site.Id), SettingsJson.ToNode(site)))
            .Concat(data.Unusable.Select(u => u?.DeepClone()));
        file["nextId"] = data.NextId;
        file["sites"] = new JsonArray([.. entries]);
        return file;
    }
}
