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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Import;

/// <summary>Import from GSServer (docs/specs/gsserver-import.md).</summary>
/// <param name="settings">Where the slot is saved.</param>
/// <param name="monitor">The log.</param>
/// <param name="isRunning">Whether a slot's mount is connected.</param>
/// <param name="localAppData">The user's local application data folder, where GSServer keeps its settings.</param>
/// <param name="installFolders">Where GSServer may be installed, for the values the user never changed.</param>
/// <param name="drivers">The installed drivers, for the options they can take.</param>
/// <param name="sites">The saved sites, one of which an imported site becomes; without them the slot keeps it.</param>
/// <param name="isSlewing">Whether a slot's mount is on its way somewhere.</param>
public sealed class GsServerImport(
    ISettingsService settings, IMonitor monitor, Func<int, bool> isRunning, string localAppData,
    IReadOnlyList<string> installFolders, IReadOnlyList<IDriverSettingsSchema>? drivers = null,
    ISiteManager? sites = null, Func<int, bool>? isSlewing = null) : IGsServerImport
{
    private const string Properties = "GS.Server.Properties.";
    private const string Sky = Properties + "SkyTelescope";
    private const string ProgramConfig = "GS.Server.exe.config";
    private const string ImportedSite = "Imported from GSServer";
    // How near a saved site must be to count as the same place.
    private const double SameDegrees = 0.000001;
    private const double SameMetres = 1;

    private sealed class Mapped(
        int slot, ImportSource source, IReadOnlyList<ImportGroupPreview> groups, ImportReport report,
        IReadOnlyList<ImportItem> items) : IImportPreview
    {
        public int Slot => slot;
        public ImportSource Source => source;
        public IReadOnlyList<ImportGroupPreview> Groups => groups;
        public ImportReport Report => report;
        public IReadOnlyList<ImportItem> Items => items;
    }

    public IReadOnlyList<ImportSource> Find() => GsServerConfig.Find(localAppData);

    public IImportPreview Preview(int slot, ImportSource source) =>
        Map(slot, source, GsServerConfig.Load(source.Path));

    public IImportPreview PreviewContent(int slot, string name, string content) =>
        Map(slot, new ImportSource(name, "unknown", DateTime.UtcNow), GsServerConfig.Parse(name, content));

    private IImportPreview Map(int number, ImportSource source, GsServerConfig user)
    {
        if (!user.User.Keys.Any(k => k.StartsWith(Properties, StringComparison.Ordinal)))
            throw new SettingsException($"{source.Path} holds no GSServer settings, so nothing is imported");
        var notes = new List<string>();
        var program = GsServerConfig.Empty;
        var installed = installFolders.Select(f => Path.Combine(f, ProgramConfig)).FirstOrDefault(File.Exists);
        if (installed is null)
            notes.Add($"{ProgramConfig} was not found, so only values saved by the user are imported");
        else
            program = GsServerConfig.Load(installed);

        var current = Find(user, Properties + "Profile", "Current") ?? Find(user, Sky, "AlignmentMode");
        if (string.IsNullOrEmpty(current)) current = "algGermanPolar";
        var mode = current switch
        {
            "algAltAz" => AlignmentMode.AltAz,
            "algPolar" => AlignmentMode.Polar,
            _ => AlignmentMode.GermanPolar
        };
        // GSServer keeps one section for each kind of mount; versions before that kept one for all.
        var own = user.User.GetValueOrDefault($"{Sky}.{current}") ?? user.User.GetValueOrDefault(Sky) ?? [];
        var values = new GsServerValues(
        [
            own,
            program.Program.GetValueOrDefault($"{Properties}Profiles.{mode}") ?? [],
            program.User.GetValueOrDefault($"{Sky}.{current}") ?? [],
            program.User.GetValueOrDefault(Sky) ?? []
        ], mode);

        var saved = settings.GetSlot(number);
        var slot = Resolved(saved);
        var driver = drivers?.FirstOrDefault(d => d.DriverId == slot.DriverId);
        var items = new List<ImportItem>();
        var rejected = new List<string>();
        var withSite = slot;
        foreach (var entry in GsServerSettingsMap.For(driver))
        {
            try
            {
                if (entry(values) is not { } item) continue;
                var changed = item.Apply(withSite);
                var before = SettingsValidator.Check(withSite).Select(p => p.Message).ToHashSet();
                if (SettingsValidator.Check(changed).FirstOrDefault(p => !before.Contains(p.Message)) is { } problem)
                {
                    rejected.Add($"{item.Fields[0].Field} {item.Fields[0].Show(changed)}: {problem.Message}");
                    continue;
                }
                items.Add(item);
                // The positions that follow are turned for the site that comes with them.
                if (item.Group == ImportGroup.Site) withSite = changed;
            }
            catch (RejectedValueException e)
            {
                rejected.Add(e.Message);
            }
        }

        var groups = items.GroupBy(i => i.Group).OrderBy(g => g.Key).Select(group =>
        {
            var after = group.Aggregate(group.Key == ImportGroup.Site ? slot : withSite, (s, i) => i.Apply(s));
            List<ImportChange> Changes(SlotSettings next) => group.SelectMany(i => i.Fields)
                .Select(f => new ImportChange(f.Field, f.Show(slot), f.Show(next))).ToList();
            var changes = Changes(after);
            // What the same group gives if the site is not imported with it, where that differs.
            var alone = group.Key == ImportGroup.Site ? null : Changes(group.Aggregate(slot, (s, i) => i.Apply(s)));
            if (alone is not null && alone.SequenceEqual(changes)) alone = null;
            if (group.Key == ImportGroup.Site && sites is not null && after.Site?.Custom is { } place)
                changes.Add(new ImportChange("Saved site", Described(saved.Site),
                    Matching(place) is { } match ? $"linked to {match.Name}" : $"new site {UnusedName()}"));
            return new ImportGroupPreview(group.Key, changes, Blocked(group.Key, slot, driver, mode), alone);
        }).ToList();

        var unmapped = user.User
            .Where(s => s.Key != Properties + "Profile" && !s.Key.StartsWith(Sky, StringComparison.Ordinal))
            .SelectMany(s => s.Value.Keys.Select(name => $"{Short(s.Key)}.{name}"))
            .Concat(own.Keys.Where(k => !values.Used.Contains(k) && k != "AlignmentMode")
                .Select(name => $"SkyTelescope.{name}"))
            .Order(StringComparer.Ordinal).ToList();
        if (user.User.Keys.Count(k => k.StartsWith(Sky + ".", StringComparison.Ordinal)) > 1)
            notes.Add($"Only the settings of GSServer's current mount type, {mode}, were read");
        return new Mapped(number, source, groups, new ImportReport(unmapped, rejected, notes), items);
    }

    private static string? Find(GsServerConfig config, string section, string name) =>
        config.User.GetValueOrDefault(section)?.GetValueOrDefault(name);

    private static string Short(string section)
    {
        var at = section.LastIndexOf("Properties.", StringComparison.Ordinal);
        return at < 0 ? section : section[(at + "Properties.".Length)..];
    }

    private string? Blocked(ImportGroup group, SlotSettings slot, IDriverSettingsSchema? driver, AlignmentMode mode)
    {
        if (group == ImportGroup.Connection && isRunning(slot.Slot))
            return $"Disconnect {SlotLabel.ChooserName(slot.Slot)} to change its connection";
        if (group is not (ImportGroup.Park or ImportGroup.Limits) || !slot.IsConfigured) return null;
        // A mount that reports its own type is not known until it connects.
        var type = slot.DriverSettings["mountType"]?.ToString()
                   ?? (driver?.Settings.Fields.Any(f => f.Key == "mountType") == true
                       ? nameof(AlignmentMode.GermanPolar) : null);
        return type is null || type.Equals(mode.ToString(), StringComparison.OrdinalIgnoreCase)
            ? null
            : $"GSServer's settings are for a {mode} mount; this slot is {type}";
    }

    public void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups)
    {
        var read = (Mapped)preview;
        // A connection blocked by a connected mount stays in, so that the save is refused rather than part done.
        var chosen = read.Groups
            .Where(g => groups.Contains(g.Group) && (g.Blocked is null || g.Group == ImportGroup.Connection))
            .Select(g => g.Group).ToHashSet();
        if (chosen.Count == 0) return;
        // A park under way would end at the old position and be recorded at the new one.
        if ((chosen.Contains(ImportGroup.Park) || chosen.Contains(ImportGroup.Site))
            && isSlewing?.Invoke(read.Slot) == true)
            throw new SettingsException(
                $"{SlotLabel.ChooserName(read.Slot)} is slewing: import its park positions and site once it has stopped");
        var items = read.Items.Where(i => chosen.Contains(i.Group)).OrderBy(i => i.Group).ToList();
        var before = Resolved(settings.GetSlot(read.Slot));
        var (link, made) = Link(chosen.Contains(ImportGroup.Site), before, items);
        SlotSettings after;
        try
        {
            after = Resolved(settings.UpdateSlot(read.Slot, slot =>
            {
                var changed = items.Aggregate(Resolved(slot), (s, i) => i.Apply(s));
                // The slot keeps whatever link it had, unless a site is being imported.
                return changed with
                {
                    Site = link ?? (chosen.Contains(ImportGroup.Site) ? changed.Site : slot.Site)
                };
            }));
        }
        catch (SettingsException)
        {
            // Nothing else was saved, so the site made for it goes too.
            if (made is { } id) sites!.Delete(id);
            throw;
        }
        if (link is not null)
            Log(read.Slot, $"Imported site: {(made is null ? "linked to" : "created")} {sites!.Get(link.SiteId!.Value)?.Name}");

        Log(read.Slot, string.Format(CultureInfo.InvariantCulture,
            "Imported from GSServer: {0}, version {1}; groups {2}", read.Source.Path, read.Source.Version,
            string.Join(", ", chosen.Order())));
        foreach (var field in items.SelectMany(i => i.Fields))
        {
            var (was, now) = (field.Show(before), field.Show(after));
            if (was != now) Log(read.Slot, $"Imported {field.Field}: {was} -> {now}");
        }
        if (read.Report.Unmapped.Count > 0)
            Log(read.Slot, "GSServer settings not imported: " + string.Join(", ", read.Report.Unmapped));
        foreach (var rejected in read.Report.Rejected) Log(read.Slot, "GSServer value not imported: " + rejected);
    }

    // A linked site as values, so that it can be compared and the mount's positions turned for it.
    private SlotSettings Resolved(SlotSettings slot) =>
        slot.Site is { Mode: SiteMode.Linked } && sites?.Resolve(slot.Site) is { } place
            ? slot with { Site = place }
            : slot;

    private string Described(SlotSite? site) => site switch
    {
        null => "not set",
        { Mode: SiteMode.Linked, SiteId: { } id } => $"linked to {sites?.Get(id)?.Name ?? $"site {id}"}",
        _ => "custom"
    };

    // Close enough to make no difference to refraction.
    private const double SameDegreesCelsius = 0.5;

    private Site? Matching(CustomSite place) => sites!.GetAll().FirstOrDefault(s =>
        Math.Abs(s.LatitudeDeg - place.LatitudeDeg) <= SameDegrees
        && Math.Abs(s.LongitudeDeg - place.LongitudeDeg) <= SameDegrees
        && Math.Abs(s.ElevationM - place.ElevationM) <= SameMetres
        && Math.Abs(s.TemperatureC - place.TemperatureC) <= SameDegreesCelsius);

    private string UnusedName()
    {
        var taken = sites!.GetAll().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = ImportedSite;
        for (var i = 2; taken.Contains(name); i++) name = $"{ImportedSite} ({i})";
        return name;
    }

    // The saved site an imported place stands for, made if there is none; also the id of one made here.
    private (SlotSite? Link, int? Made) Link(bool wanted, SlotSettings slot, IEnumerable<ImportItem> items)
    {
        if (!wanted || sites is null) return (null, null);
        var after = items.Where(i => i.Group == ImportGroup.Site).Aggregate(slot, (s, i) => i.Apply(s));
        if (after.Site?.Custom is not { } place) return (null, null);
        if (Matching(place) is { } match) return (SlotSite.LinkedTo(match.Id), null);
        var made = sites.Create(
            new SiteInput(
                UnusedName(), place.LatitudeDeg, place.LongitudeDeg, place.ElevationM, place.TemperatureC)).Id;
        return (SlotSite.LinkedTo(made), made);
    }

    private void Log(int slot, string message) => monitor.Log(
        MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, slot, message);
}
