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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The settings and sites of one run, and the snapshots taken of them.</summary>
public sealed class ServerData : IDisposable
{
    private ServerData(
        SettingsService settings, SiteManager sites, SnapshotService? snapshots, VersionChangeResult change,
        VersionChangeNote note)
    {
        Change = change;
        Note = note;
        Settings = settings;
        Sites = sites;
        Snapshots = snapshots;
    }

    public SettingsService Settings { get; }
    public SiteManager Sites { get; }

    /// <summary>Null with an override or with every mount simulated, when none are taken.</summary>
    public SnapshotService? Snapshots { get; }

    /// <summary>What was done before the loading because another version ran last.</summary>
    public VersionChangeResult Change { get; }

    /// <summary>
    /// What is still to be said and done of a change of version: the one note of the data folder for this run. It holds
    /// nothing, and writes nothing, when no version's settings are kept.
    /// </summary>
    public VersionChangeNote Note { get; }

    /// <summary>
    /// Loads the data of a run. Before that, if the snapshot service keeps a set for each version, the settings of the
    /// running version are put in place if another ran last (docs/specs/settings-backups.md).
    /// </summary>
    /// <param name="location">Where to read and write, and whether to simulate every mount.</param>
    /// <param name="drivers">The installed drivers.</param>
    /// <param name="snapshots">Makes the snapshot service; asked only when snapshots are taken.</param>
    /// <param name="time">The clock for sites.</param>
    public static ServerData Open(
        DataLocation location, IReadOnlyList<IMountDriverFactory> drivers,
        Func<string, SnapshotService>? snapshots = null, TimeProvider? time = null)
    {
        var simulateAll = location.SimulateAll;
        var taking = location is { DataFolder: { } own, Overridden: false } && !simulateAll
            ? snapshots?.Invoke(own)
            : null;
        var change = VersionChangeResult.Nothing;
        var note = new VersionChangeNote(null);
        string? appVersion = null;
        // Before anything there is looked at: it can put other files in place, and finish what a stopped run began.
        if (taking is { Versions: { } versions, Version: { } version })
        {
            note = new VersionChangeNote(location.DataFolder);
            change = VersionChange.Apply(versions, location.DataFolder!, version, time, note);
            appVersion = version.ToString();
        }
        Action? upgrading = taking is null ? null : () => taking.Take("migration");
        var first = !simulateAll && location.DataFolder is { } fresh && FirstStart.Is(fresh);
        var hadSites = first && File.Exists(Path.Combine(location.DataFolder!, "sites.json"));
        var settings = location.DataFolder is { } folder
            ? new SettingsService(folder, drivers, upgrading, memoryOnly: simulateAll, appVersion: appVersion)
            : SettingsService.InMemory(drivers, location.Error);
        var sites = location.DataFolder is { } at
            ? new SiteManager(at, settings, time, upgrading, memoryOnly: simulateAll, appVersion: appVersion)
            : SiteManager.InMemory(settings);
        if (simulateAll) settings.ChangeInMemory(Simulated);
        // Before anything listens: it is how the installation starts, not a change to take a snapshot of.
        if (first && !settings.IsReadOnly && !sites.IsReadOnly) FirstStart.Create(settings, sites, hadSites);
        if (!settings.IsReadOnly) NoteHemispheres(settings, sites);
        if (taking is not null)
        {
            settings.SlotChanged += (_, _) => taking.Saved();
            settings.ServerChanged += (_, _) => taking.Saved();
            sites.Changed += (_, _) => taking.Saved();
        }
        return new ServerData(settings, sites, taking, change, note);
    }

    // The hemisphere each mount's positions were made for, and a fork's latitude, from a file that does not yet say:
    // noted before a site can be changed, so that a move across the equator, or of a fork, is known for what it is.
    // Nobody has seen the slot for it, so one that loading changed stays marked so.
    private static void NoteHemispheres(SettingsService settings, ISiteManager sites)
    {
        for (var slot = 1; slot <= SlotSettings.SlotCount; slot++)
        {
            var own = settings.GetSlot(slot);
            if (!own.IsConfigured || sites.Resolve(own.Site) is not { } site
                || ReferenceEquals(HemisphereTurn.Noted(own, site.LatitudeDegrees), own)) continue;
            try
            {
                settings.NoteSlot(slot, s => HemisphereTurn.Noted(s, site.LatitudeDegrees));
            }
            catch (SettingsException e)
            {
                // Noted at the next connection instead.
                System.Diagnostics.Trace.TraceWarning("Slot {0}'s hemisphere was not noted: {1}", slot, e.Message);
            }
        }
    }

    /// <summary>
    /// A configured slot as run on the simulator: its site, park, limits, guide rates, poll intervals and control
    /// mode stay, as does its mount type, with the steps of a turn from the original driver's settings if they give
    /// them.
    /// </summary>
    public static SlotSettings Simulated(SlotSettings slot)
    {
        if (!slot.IsConfigured) return slot;
        var simulator = new SimulatorDriverFactory().DriverId;
        // A simulated slot keeps all its own settings.
        if (slot.DriverId == simulator) return slot with { Transport = null };
        var values = new JsonObject();
        var original = slot.DriverSettings;
        if (original["mountType"] is JsonValue type && type.TryGetValue(out string? name)
            && Enum.TryParse<AlignmentMode>(name, ignoreCase: true, out var mode) && Enum.IsDefined(mode))
            values["mountType"] = mode.ToString();
        if (original["stepsPerRevolution"] is JsonValue turn && turn.TryGetValue(out long steps) && steps > 0)
            values["stepsPerRevolution"] = steps;
        return slot with { DriverId = simulator, Transport = null, DriverSettings = values };
    }

    /// <summary>
    /// Raises a warning for each thing loading had to change or leave out, such as a value reset to its default, and
    /// for this version's own settings if they were kept and not put in place. What is wrong with a whole file is the
    /// watcher's to raise. If it takes the first copy of this version's settings to tell whether its own were kept, the
    /// warning is raised when that is made, and only if they were.
    /// </summary>
    public void RaiseLoadWarnings(IAlertService alerts)
    {
        var ofSettings = 0;
        foreach (var message in Settings.LoadMessages.Where(m => !IsIn(m, Settings.Warning))) RaiseOfSettings(message);
        if (Change.KeptApart is { } kept) RaiseOfSettings(kept);
        var ofSites = 0;
        foreach (var message in Sites.LoadMessages.Where(m => !IsIn(m, Sites.Warning)))
            Raise(AlertCatalog.Load("sites", ++ofSites), message);
        Snapshots?.Versions?.TellOfKept((version, keptIn) => RaiseOfSettings(
            VersionChange.Kept(version == Snapshots.Version ? Change.WhyOwnNotPut : null, version, keptIn)));

        // The warning of a file can have more after it, such as which mounts are no longer taken to be parked.
        static bool IsIn(string message, string? warning) =>
            warning?.Contains(message, StringComparison.Ordinal) == true;

        void RaiseOfSettings(string message) => Raise(AlertCatalog.Load("settings", ++ofSettings), message);

        void Raise(string key, string message) =>
            alerts.Raise(key, AlertSeverity.Warning, null, "Settings", message, lasting: false);
    }

    public void Dispose() => Snapshots?.Dispose();
}
