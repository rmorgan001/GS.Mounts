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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Import;

/// <summary>Import from GSServer (docs/specs/gsserver-import.md), another mount or a file (docs/specs/mount-import.md).</summary>
/// <param name="settings">Where the slot is saved.</param>
/// <param name="monitor">The log.</param>
/// <param name="isRunning">Whether a slot's mount is connected.</param>
/// <param name="localAppData">The user's local application data folder, where GSServer keeps its settings.</param>
/// <param name="installFolders">Where GSServer may be installed, for the values the user never changed.</param>
/// <param name="drivers">The installed drivers, for the options they can take.</param>
/// <param name="sites">The saved sites, one of which an imported site becomes; without them the slot keeps it.</param>
/// <param name="isSlewing">Whether a slot's mount is on its way somewhere.</param>
/// <param name="readFile">
/// Reads a mount's file as that slot's settings, a position saved as Default still under that name
/// (<see cref="SettingsFiles.ReadSlotOnto"/>); without it no file is imported.
/// </param>
public sealed class GsServerImport(
    ISettingsService settings, IMonitor monitor, Func<int, bool> isRunning, string localAppData,
    IReadOnlyList<string> installFolders, IReadOnlyList<IDriverSettingsSchema>? drivers = null,
    ISiteManager? sites = null, Func<int, bool>? isSlewing = null,
    Func<int, string, SlotSettings>? readFile = null) : IGsServerImport
{
    private const string Properties = "GS.Server.Properties.";
    private const string Sky = Properties + "SkyTelescope";
    private const string ProgramConfig = "GS.Server.exe.config";
    private const string GsServer = "GSServer";
    // How near a saved site must be to count as the same place.
    private const double SameDegrees = 0.000001;
    private const double SameMetres = 1;

    private sealed class Mapped(
        int slot, ImportSource source, string origin, IReadOnlyList<ImportGroupPreview> groups, ImportReport report,
        IReadOnlyList<ImportItem> items, (string? Driver, string? Type) target,
        IReadOnlyList<ParkPosition> parks) : IImportPreview
    {
        /// <summary>The slot's driver and kind of mount when this was read.</summary>
        public (string? Driver, string? Type) Target => target;
        /// <summary>
        /// The slot's park positions when this was read, with what applying it has made of them since.
        /// </summary>
        public IReadOnlyList<ParkPosition> Parks { get; set; } = parks;
        /// <summary>What the settings came from, as the log and a site made for them say it.</summary>
        public string Origin => origin;
        public int Slot => slot;
        public ImportSource Source => source;
        public IReadOnlyList<ImportGroupPreview> Groups => groups;
        public ImportReport Report => report;
        public IReadOnlyList<ImportItem> Items => items;
        /// <summary>What applying it changed, while it can still be undone.</summary>
        public (SlotSettings Before, SlotSettings After, IReadOnlyList<ParkPosition> Parks, int? Site)? Done { get; set; }
    }

    public IReadOnlyList<ImportSource> Find() => GsServerConfig.Find(localAppData);

    public IImportPreview Preview(int slot, ImportSource source) =>
        Map(settings.GetSlot(slot), source, GsServerConfig.Load(source.Path));

    public IImportPreview PreviewContent(int slot, string name, string content) =>
        Map(settings.GetSlot(slot), new ImportSource(name, "unknown", DateTime.UtcNow), GsServerConfig.Parse(name, content));

    public IReadOnlyList<ImportSource> Mounts(int slot) => [.. Enumerable.Range(1, SlotSettings.SlotCount)
        .Where(n => n != slot).Select(settings.GetSlot).Where(s => s.IsConfigured)
        .Select(s => new ImportSource(
            string.IsNullOrWhiteSpace(s.DisplayName)
                ? SlotLabel.ChooserName(s.Slot)
                : $"{SlotLabel.ChooserName(s.Slot)} · {s.DisplayName}",
            "", DateTime.UtcNow, s.Slot))];

    public IImportPreview PreviewMount(int slot, ImportSource source) =>
        CopyMount(settings.GetSlot(slot), source);

    private Mapped CopyMount(SlotSettings target, ImportSource source, bool draft = false)
    {
        var slot = target.Slot;
        var from = source.Slot is { } n && n != slot && settings.GetSlot(n) is { IsConfigured: true } found
            ? found
            : throw new SettingsException($"{source.Path} is not a mount that is set up, so nothing is imported");
        return Copy(target, source, SlotLabel.ChooserName(from.Slot), Resolved(from), _ => true, draft);
    }

    public IImportPreview PreviewFile(int slot, string name, string content)
    {
        if (readFile is null) throw new SettingsException("Settings files cannot be imported here");
        var from = Resolved(readFile(slot, content));
        // What the file leaves out was only filled in with a default in reading it.
        var written = (JsonNode.Parse(content)?["slot"] as JsonObject)?.Select(p => p.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return Copy(settings.GetSlot(slot), new ImportSource(name, "", DateTime.UtcNow), name, from, written.Contains);
    }

    // Another mount's settings, or a file's, as the groups of an import. Positions and limits are for one kind of
    // mount, and the driver's options mean something only to the same driver.
    private Mapped Copy(
        SlotSettings own, ImportSource source, string origin, SlotSettings from, Func<string, bool> holds,
        bool draft = false)
    {
        from = Named(from, Resolved(own), draft);
        var number = own.Slot;
        var newer = DriverOf(from) is { } schema && Version(from) > schema.SettingsVersion;
        var entries = MountSettingsMap.From(
            from, from.DriverId == own.DriverId && own.IsConfigured && !newer,
            (slot, position) => Turned(from, slot, position),
            (slot, positions) => Settled(from, slot, positions, draft),
            holds);
        var (kept, groups, rejected, notes) = Prepare(
            own, entries, origin, (group, slot, target) => BlockedCopy(group, slot, target, from, origin));
        if (!own.IsConfigured) notes.Add("This mount has no driver yet; choose one before importing its settings");
        else if (from.DriverId != own.DriverId)
            notes.Add($"{origin} uses a different driver, so its driver options are not imported");
        else if (newer)
            notes.Add($"{origin}'s driver options are from a newer version of the driver, so they are not imported");
        Tell(notes, Resolved(own), from, origin, groups, draft);
        return new Mapped(number, source, origin, groups, new ImportReport([], rejected, notes), kept, Kind(own),
            own.Park.Positions);
    }

    // The source with a number for each position it has saved as Default, one that is free on the given slot as well or
    // the one the slot has at the same place, and with what names it. The slot's own site says which place is the same,
    // whether or not a site is imported with them, and the angles are looked for as they are saved on it.
    private SlotSettings Named(SlotSettings source, SlotSettings onto, bool draft)
    {
        var park = source.Park;
        var (slot, saved) = Settled(source, onto,
            [.. park.Positions.Select(p => p with { Position = Turned(source, onto, p.Position) })], draft);
        var named = DefaultPark.Settle(source with { Park = park with { Positions = saved } }, slot.Park.Positions);
        return named with
        {
            Park = named.Park with
            {
                Positions = [.. park.Positions.Zip(named.Park.Positions, (p, now) => p with { Name = now.Name })]
            }
        };
    }

    private static int Version(SlotSettings slot) =>
        slot.DriverSettings["version"] is JsonValue value && value.TryGetValue(out int version) ? version : 1;

    // Axis angles depend on the hemisphere the mount stands in, and on how its driver counts: a position is taken as
    // where the source's mount would stand, and turned into what drives this one there.
    private AxisPosition Turned(SlotSettings from, SlotSettings onto, AxisPosition position)
    {
        if (!Enum.TryParse<AlignmentMode>(MountType(onto, DriverOf(onto)) ?? MountType(from, DriverOf(from)), true,
                out var mode))
            mode = AlignmentMode.GermanPolar;
        if (mode == AlignmentMode.AltAz) return position;
        AxisGeometry At(SlotSettings slot, double latitude) => new(new GeometryOptions(mode, latitude)
        {
            NorthernDeclinationMirrored = DriverOf(slot)?.NorthernDeclinationMirrored == true
        });
        var turned = At(onto, Latitude(onto, from)).AppToMount(At(from, MadeFor(from, onto)).AppFromMount(position));
        static double Within(double degrees) => degrees > 360 ? degrees - 360 : degrees < -360 ? degrees + 360 : degrees;
        return new(Within(turned.Axis1Degrees), Within(turned.Axis2Degrees));
    }

    // A slot as it takes positions turned for where it stands, and those positions as they are saved with it. In the
    // setup wizard's draft a turn the slot owes is made at once; in a saved slot it stays owed, as the mount may be
    // connected or parked.
    private (SlotSettings, IReadOnlyList<ParkPosition>) Settled(
        SlotSettings from, SlotSettings slot, IReadOnlyList<ParkPosition> positions, bool draft)
    {
        var (latitude, mirrored) = (Latitude(slot, from), DriverOf(slot)?.NorthernDeclinationMirrored == true);
        return draft
            ? (HemisphereTurn.Follow(slot, latitude, mirrored), positions)
            : HemisphereTurn.Taking(slot, positions, latitude, mirrored);
    }

    // Where a slot stands; with no site of its own, where the other does.
    private static double Latitude(SlotSettings slot, SlotSettings other) =>
        slot.Site?.Custom?.LatitudeDeg ?? other.Site?.Custom?.LatitudeDeg ?? 0;

    // A latitude in the hemisphere the source's positions were made for, which is not where it stands now if it has
    // crossed the equator and not connected since.
    private static double MadeFor(SlotSettings from, SlotSettings onto) =>
        HemisphereTurn.MadeFor(from, Latitude(from, onto));

    // What the preview's tables do not show by themselves.
    private void Tell(
        List<string> notes, SlotSettings own, SlotSettings from, string origin,
        IReadOnlyList<ImportGroupPreview> groups, bool draft)
    {
        // A position of the source's as it is saved on a slot.
        AxisPosition Saved(SlotSettings onto, AxisPosition position) =>
            Settled(from, onto, [new ParkPosition("", Turned(from, onto, position))], draft).Item2[0].Position;
        if (groups.Any(g => g is { Group: ImportGroup.Park, Blocked: null })
            && from.Park.Positions.Any(p => Saved(own, p.Position) != p.Position
                                            || Saved(own with { Site = from.Site }, p.Position) != p.Position))
            notes.Add($"{origin}'s park positions are turned for this mount's driver or hemisphere: check each one " +
                      "before leaving the mount to park there");

        var unset = new (string What, bool Kept)[]
        {
            ("site", from.Site is null && own.Site is not null),
            ("park positions", from.Park.Positions.Count == 0 && own.Park.Positions.Count > 0),
            ("home sensor positions", from.AutoHomeSensor is null && own.AutoHomeSensor is not null),
            ("guide rates", from.GuideRates is null && own.GuideRates is not null),
            ("connection", from.Transport is null && own.Transport is not null),
            ("limits", from.Limits is null && own.Limits is not null),
            ("axis travel", from.AxisTravel is null && own.AxisTravel is not null)
        }.Where(u => u.Kept).Select(u => u.What).ToList();
        if (unset.Count > 0)
            notes.Add($"{origin} has none of its own set for these, so this mount keeps its own: " +
                      string.Join(", ", unset));

        if (from.Transport is not { } transport) return;
        foreach (var other in Enumerable.Range(1, SlotSettings.SlotCount).Where(n => n != own.Slot)
                     .Select(settings.GetSlot).Where(s => s.IsConfigured && s.Transport is { } t && Same(t, transport)))
            notes.Add($"{(transport.Kind == TransportKind.Udp ? "That network address" : transport.FallbackPort)} " +
                      $"is also set for {SlotLabel.ChooserName(other.Slot)}: only one of them can be connected at a time");
    }

    private static bool Same(TransportSettings one, TransportSettings other) =>
        one.Kind == other.Kind && (one.Kind == TransportKind.Udp
            ? one.Udp is not null && one.Udp == other.Udp
            : !string.IsNullOrEmpty(one.FallbackPort)
              && string.Equals(one.FallbackPort, other.FallbackPort, StringComparison.OrdinalIgnoreCase));

    private string? BlockedCopy(
        ImportGroup group, SlotSettings slot, IDriverSettingsSchema? driver, SlotSettings from, string origin)
    {
        if (group == ImportGroup.Connection && isRunning(slot.Slot))
            return $"Disconnect {SlotLabel.ChooserName(slot.Slot)} to change its connection";
        if (group is not (ImportGroup.Park or ImportGroup.Limits)) return null;
        if (!slot.IsConfigured) return NoDriver(slot.Slot);
        var (here, there) = (MountType(slot, driver), MountType(from, drivers?.FirstOrDefault(d => d.DriverId == from.DriverId)));
        return here is null || there is null || here.Equals(there, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{origin}'s settings are for a {there} mount; this slot is {here}";
    }

    private static string NoDriver(int slot) =>
        $"Choose and save a driver for {SlotLabel.ChooserName(slot)} first: park positions and limits are for one " +
        "kind of mount";

    private (string? Driver, string? Type) Kind(SlotSettings slot) => (slot.DriverId, MountType(slot, DriverOf(slot)));

    // A mount that reports its own type is not known until it connects.
    private static string? MountType(SlotSettings slot, IDriverSettingsSchema? driver) =>
        slot.DriverSettings.FirstOrDefault(p => p.Key.Equals("mountType", StringComparison.OrdinalIgnoreCase))
            .Value?.ToString()
        ?? (driver?.Settings.Fields.Any(f => f.Key == "mountType") == true ? nameof(AlignmentMode.GermanPolar) : null);

    private Mapped Map(SlotSettings target, ImportSource source, GsServerConfig user, bool draft = false)
    {
        var number = target.Slot;
        // Without its mount section every value would be a default, not this user's.
        if (!user.User.Keys.Any(k => k.StartsWith(Sky, StringComparison.Ordinal)))
            throw new SettingsException($"{source.Path} holds no GSServer mount settings, so nothing is imported");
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
        ], mode)
        {
            NorthernDeclinationMirrored = DriverOf(target)?.NorthernDeclinationMirrored == true, Draft = draft,
            Onto = Resolved(target)
        };

        // A fork in Left mode counts its axes the other way about, so its angles mean somewhere else here.
        var left = mode == AlignmentMode.Polar
                   && string.Equals(values.Text("PolarMode"), "Left", StringComparison.OrdinalIgnoreCase);
        if (left)
            notes.Add("GSServer's polar mode is Left, and its axis angles do not mean the same here: set park " +
                      "positions and limits by hand");

        var (items, groups, rejected, needed) = Prepare(
            target, GsServerSettingsMap.For(DriverOf(target)).Select(entry => (Func<ImportItem?>)(() => entry(values))),
            GsServer, (group, slot, driver) => Blocked(group, slot, driver, mode, left));

        var unmapped = user.User
            .Where(s => s.Key != Properties + "Profile" && !s.Key.StartsWith(Sky, StringComparison.Ordinal))
            .SelectMany(s => s.Value.Keys.Select(name => $"{Short(s.Key)}.{name}"))
            .Concat(own.Keys.Where(k => !values.Used.Contains(k) && k != "AlignmentMode")
                .Select(name => $"SkyTelescope.{name}"))
            .Order(StringComparer.Ordinal).ToList();
        if (user.User.Keys.Count(k => k.StartsWith(Sky + ".", StringComparison.Ordinal)) > 1)
            notes.Add($"Only the settings of GSServer's current mount type, {mode}, were read");
        notes.AddRange(needed);
        notes.AddRange(values.Notes);
        if (values.Defaulted.Count > 0)
            notes.Add("Not saved in your GSServer settings, so GSServer's defaults are used: " +
                      string.Join(", ", values.Defaulted));
        return new Mapped(number, source, GsServer, groups, new ImportReport(unmapped, rejected, notes), items,
            Kind(target), target.Park.Positions);
    }

    // What each entry would change in the slot, checked as the slot would be saved, and grouped.
    private (List<ImportItem> Items, List<ImportGroupPreview> Groups, List<string> Rejected, List<string> Notes) Prepare(
        SlotSettings saved, IEnumerable<Func<ImportItem?>> entries, string origin,
        Func<ImportGroup, SlotSettings, IDriverSettingsSchema?, string?> blocked)
    {
        var slot = Resolved(saved);
        var driver = drivers?.FirstOrDefault(d => d.DriverId == slot.DriverId);
        var items = new List<ImportItem>();
        var rejected = new List<string>();
        var withSite = slot;
        var parks = new List<ImportItem>();
        var notes = new List<string>();
        foreach (var entry in entries)
        {
            try
            {
                if (entry() is not { } item) continue;
                SettingsProblem? Problem(SlotSettings onto)
                {
                    var before = SettingsValidator.Check(onto).Select(p => p.Message).ToHashSet();
                    return SettingsValidator.Check(item.Apply(onto)).FirstOrDefault(p => !before.Contains(p.Message));
                }
                // A limit action may park at a position that arrives with it.
                var together = parks.Aggregate(withSite, (s, i) => i.Apply(s));
                if (Problem(together) is { } problem)
                {
                    rejected.Add($"{item.Fields[0].Field} {item.Fields[0].Show(item.Apply(together))}: {problem.Message}");
                    continue;
                }
                const string needsParks = "Import the park positions together with the limits: the limit actions park at one of them";
                if (item.Group == ImportGroup.Limits && Problem(withSite) is not null && !notes.Contains(needsParks))
                    notes.Add(needsParks);
                var changed = item.Apply(withSite);
                items.Add(item);
                if (item.Group == ImportGroup.Park) parks.Add(item);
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
                    Matching(place) is { } match ? $"linked to {match.Name}" : $"new site {UnusedName(origin)}"));
            return new ImportGroupPreview(group.Key, changes, blocked(group.Key, slot, driver), alone);
        }).ToList();
        return (items, groups, rejected, notes);
    }

    private IDriverSettingsSchema? DriverOf(SlotSettings slot) =>
        drivers?.FirstOrDefault(d => d.DriverId == slot.DriverId);

    private static string? Find(GsServerConfig config, string section, string name) =>
        config.User.GetValueOrDefault(section)?.GetValueOrDefault(name);

    private static string Short(string section)
    {
        var at = section.LastIndexOf("Properties.", StringComparison.Ordinal);
        return at < 0 ? section : section[(at + "Properties.".Length)..];
    }

    private string? Blocked(
        ImportGroup group, SlotSettings slot, IDriverSettingsSchema? driver, AlignmentMode mode, bool left)
    {
        if (group == ImportGroup.Connection && isRunning(slot.Slot))
            return $"Disconnect {SlotLabel.ChooserName(slot.Slot)} to change its connection";
        if (group is not (ImportGroup.Park or ImportGroup.Limits)) return null;
        if (!slot.IsConfigured) return NoDriver(slot.Slot);
        if (left) return "GSServer's polar mode is Left: its positions and limits do not mean the same here";
        var type = MountType(slot, driver);
        return type is null || type.Equals(mode.ToString(), StringComparison.OrdinalIgnoreCase)
            ? null
            : $"GSServer's settings are for a {mode} mount; this slot is {type}";
    }

    public (SlotSettings Settings, IReadOnlyList<ImportGroup> Groups, ImportReport Report) Fill(
        SlotSettings draft, ImportSource source)
    {
        var read = source.Slot is null
            ? Map(draft, source, GsServerConfig.Load(source.Path), draft: true)
            : CopyMount(draft, source, draft: true);
        List<ImportGroup> chosen = [.. read.Groups.Where(g => g.Blocked is null).Select(g => g.Group)];
        var filled = read.Items.Where(i => chosen.Contains(i.Group)).OrderBy(i => i.Group)
            .Aggregate(Resolved(draft), (s, i) => i.Apply(s));
        // The draft keeps whatever link it had, unless a site is being imported.
        // The wizard shows no preview, so why a group was left out is told with the rest.
        var report = read.Report with
        {
            Notes = [.. read.Report.Notes, .. read.Groups.Select(g => g.Blocked).OfType<string>().Distinct()]
        };
        Log(read.Slot, $"{read.Origin} read into the setup wizard from {read.Source.Path}; groups " +
                       string.Join(", ", chosen));
        LogLeftOut(read.Slot, read.Origin, report);
        return (filled with { Site = chosen.Contains(ImportGroup.Site) ? filled.Site : draft.Site }, chosen, report);
    }

    public void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups)
    {
        var read = (Mapped)preview;
        // A connection blocked by a connected mount stays in, so that the save is refused rather than part done.
        var chosen = read.Groups
            .Where(g => groups.Contains(g.Group)
                        && (g.Blocked is null || g.Group == ImportGroup.Connection && isRunning(read.Slot)))
            .Select(g => g.Group).ToHashSet();
        if (chosen.Count == 0) return;
        // A park under way would end at the old position and be recorded at the new one.
        if ((chosen.Contains(ImportGroup.Park) || chosen.Contains(ImportGroup.Site))
            && isSlewing?.Invoke(read.Slot) == true)
            throw new SettingsException(
                $"{SlotLabel.ChooserName(read.Slot)} is slewing: import its park positions and site once it has stopped");
        var items = read.Items.Where(i => chosen.Contains(i.Group)).OrderBy(i => i.Group).ToList();
        var before = Resolved(settings.GetSlot(read.Slot));
        var (link, made) = Link(chosen.Contains(ImportGroup.Site), before, items, read.Origin);
        SlotSettings after, stood = before;
        try
        {
            var saved = settings.UpdateSlot(read.Slot, slot =>
            {
                stood = slot;
                // Positions, limits and driver options were read for the mount the preview was shown for.
                if ((chosen.Contains(ImportGroup.Park) || chosen.Contains(ImportGroup.Limits)
                                                       || chosen.Contains(ImportGroup.Driver))
                    && Kind(slot) != read.Target)
                    throw new SettingsException(
                        $"The driver or mount type of {SlotLabel.ChooserName(read.Slot)} has changed since these " +
                        "settings were read: read them again");
                // The names of the positions imported, and what names one, were worked out beside those there were then:
                // one saved since could be written over, or be taken for the one a limit is to park at.
                if ((chosen.Contains(ImportGroup.Park) || chosen.Contains(ImportGroup.Limits))
                    && !SameParks(slot.Park.Positions, read.Parks))
                    throw new SettingsException(
                        $"The park positions of {SlotLabel.ChooserName(read.Slot)} have changed since these settings " +
                        "were read: read them again");
                var changed = items.Aggregate(Resolved(slot), (s, i) => i.Apply(s));
                // The slot keeps whatever link it had, unless a site is being imported.
                return changed with
                {
                    Site = link ?? (chosen.Contains(ImportGroup.Site) ? changed.Site : slot.Site)
                };
            });
            read.Done = (stood, saved, read.Parks, made);
            // Groups that take no position are imported beside ones saved since, which are still to be refused.
            if (SameParks(stood.Park.Positions, read.Parks)) read.Parks = saved.Park.Positions;
            after = Resolved(saved);
        }
        catch (SettingsException)
        {
            // Nothing else was saved, so the site made for it goes too.
            if (made is { } id) sites!.Delete(id);
            throw;
        }
        if (link is not null)
            Log(read.Slot, $"Imported site: {(made is null ? "linked to" : "created")} {sites!.Get(link.SiteId!.Value)?.Name}");

        UiLog.Write(monitor, read.Slot, "ImportSettings", $"{read.Origin}|{string.Join(',', chosen.Order())}");
        Log(read.Slot, read.Origin == GsServer
            ? string.Format(CultureInfo.InvariantCulture, "Imported from GSServer: {0}, version {1}; groups {2}",
                read.Source.Path, read.Source.Version, string.Join(", ", chosen.Order()))
            : $"Imported from {read.Origin}; groups {string.Join(", ", chosen.Order())}");
        foreach (var field in items.SelectMany(i => i.Fields))
        {
            var (was, now) = (field.Show(before), field.Show(after));
            if (was != now) Log(read.Slot, $"Imported {field.Field}: {was} -> {now}");
        }
        LogLeftOut(read.Slot, read.Origin, read.Report);
    }

    // The same names at the same angles. Their order says nothing: saving a position again moves it to the end.
    private static bool SameParks(IReadOnlyList<ParkPosition> one, IReadOnlyList<ParkPosition> other) =>
        one.OrderBy(p => p.Name, StringComparer.Ordinal)
            .SequenceEqual(other.OrderBy(p => p.Name, StringComparer.Ordinal));

    public void Undo(IImportPreview preview)
    {
        var read = (Mapped)preview;
        if (read.Done is not var (before, after, parks, site))
            throw new SettingsException("There is nothing of this import to undo");
        var name = SlotLabel.ChooserName(read.Slot);
        var (was, now) = (SettingsJson.ToNode(before).AsObject(), SettingsJson.ToNode(after).AsObject());
        var touched = was.Select(p => p.Key).Where(k => !JsonNode.DeepEquals(was[k], now[k])).ToList();
        try
        {
            if ((touched.Contains("park") || touched.Contains("site")) && isSlewing?.Invoke(read.Slot) == true)
                throw new SettingsException($"{name} is slewing: undo the import once it has stopped");
            settings.UpdateSlot(read.Slot, slot =>
            {
                var current = SettingsJson.ToNode(slot).AsObject();
                var standing = SettingsJson.ToNode(AsImported(slot, after)).AsObject();
                foreach (var key in touched)
                {
                    if (!JsonNode.DeepEquals(standing[key], now[key]))
                        throw new SettingsException(
                            $"{name}'s settings have been changed since this import, so it is not undone");
                    current[key] = was[key]?.DeepClone();
                }
                var undone = current.Deserialize<SlotSettings>(SettingsJson.Options)!;
                // Parked or not as the mount is now; but a mark that the import's own save dropped, as for another
                // connection, comes back. The save refuses another park position for one that is parked.
                var forgotten = before.Park.AtPark && !after.Park.AtPark;
                return undone with { Park = undone.Park with { AtPark = slot.Park.AtPark || forgotten } };
            });
        }
        catch (SettingsException e)
        {
            Log(read.Slot, $"Undo of the import from {read.Origin} refused: {e.Message}");
            throw;
        }
        read.Done = null;
        read.Parks = parks;
        if (site is { } made)
        {
            try
            {
                sites!.Delete(made);
            }
            catch (SiteInUseException)
            {
                // Another mount has taken it up since, so it stays.
            }
        }
        UiLog.Write(monitor, read.Slot, "UndoImport", read.Origin);
        Log(read.Slot, $"Undone the import from {read.Origin}: {string.Join(", ", touched)} put back");
    }

    // The slot with what the mount's own work writes among the park settings put back as the import left it: whether
    // it is parked, and the position chosen by a park that a limit or the watchdog made. Neither is a change made since.
    private static SlotSettings AsImported(SlotSettings slot, SlotSettings after)
    {
        var park = slot.Park with { AtPark = after.Park.AtPark };
        if (park.Name != after.Park.Name && ParksByItself(slot).Any(name => DefaultPark.Stored(name) == park.Name))
            park = park with { Name = after.Park.Name };
        return slot with { Park = park };
    }

    // The positions that the server parks the mount at without being asked to.
    private static IEnumerable<string> ParksByItself(SlotSettings slot)
    {
        var limits = slot.LimitActions;
        if (limits is { On: true, Meridian: LimitAction.Park, MeridianPark: { } meridian }) yield return meridian;
        if (limits is { On: true, Horizon: LimitAction.Park, HorizonPark: { } horizon }) yield return horizon;
        if (slot.Watchdog is { On: true, GoneAction: GoneAction.Park, ParkName: { } gone }) yield return gone;
    }

    private void LogLeftOut(int slot, string origin, ImportReport report)
    {
        if (report.Unmapped.Count > 0)
            Log(slot, "GSServer settings not imported: " + string.Join(", ", report.Unmapped));
        foreach (var rejected in report.Rejected) Log(slot, $"{origin} value not imported: {rejected}");
        foreach (var note in report.Notes) Log(slot, $"{origin} import note: {note}");
    }

    // A linked site as values, so that it can be compared and the mount's positions turned for it. Positions whose
    // hemisphere is not noted were made for the site as it is, which is noted before an import can change the site.
    private SlotSettings Resolved(SlotSettings slot)
    {
        if (slot.Site is { Mode: SiteMode.Linked } && sites?.Resolve(slot.Site) is { } place)
            slot = slot with { Site = place };
        return slot.Site?.Custom is { } stands ? HemisphereTurn.Noted(slot, stands.LatitudeDeg) : slot;
    }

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

    private string UnusedName(string origin)
    {
        var taken = sites!.GetAll().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = $"Imported from {origin}";
        for (var i = 2; taken.Contains(name); i++) name = $"Imported from {origin} ({i})";
        return name;
    }

    // The saved site an imported place stands for, made if there is none; also the id of one made here.
    private (SlotSite? Link, int? Made) Link(bool wanted, SlotSettings slot, IEnumerable<ImportItem> items, string origin)
    {
        if (!wanted || sites is null) return (null, null);
        var after = items.Where(i => i.Group == ImportGroup.Site).Aggregate(slot, (s, i) => i.Apply(s));
        if (after.Site?.Custom is not { } place) return (null, null);
        if (Matching(place) is { } match) return (SlotSite.LinkedTo(match.Id), null);
        var made = sites.Create(
            new SiteInput(
                UnusedName(origin), place.LatitudeDeg, place.LongitudeDeg, place.ElevationM, place.TemperatureC)).Id;
        return (SlotSite.LinkedTo(made), made);
    }

    private void Log(int slot, string message) => monitor.Log(
        MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, slot, message);
}
