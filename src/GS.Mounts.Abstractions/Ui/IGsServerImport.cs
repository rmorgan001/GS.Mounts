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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>Settings that are imported together, by choice.</summary>
public enum ImportGroup
{
    /// <summary>Latitude, longitude and elevation.</summary>
    Site,
    /// <summary>Park positions and the selected one.</summary>
    Park,
    /// <summary>Guide rates.</summary>
    Guiding,
    /// <summary>Port or network address, and speed.</summary>
    Connection,
    /// <summary>Horizon, meridian, sync and axis limits.</summary>
    Limits,
    /// <summary>The driver's own options.</summary>
    Driver
}

/// <summary>Where settings are imported from: a GSServer settings file, another mount, or a GS Mounts file.</summary>
/// <param name="Path">Where it is, or its name if the user chose it in the browser, or the mount's name.</param>
/// <param name="Version">The GSServer version that wrote it, if known.</param>
/// <param name="LastWritten">When it was last written, UTC.</param>
/// <param name="Slot">The mount, when the settings are another mount's.</param>
public sealed record ImportSource(string Path, string Version, DateTime LastWritten, int? Slot = null);

/// <summary>One field as it is and as it would be.</summary>
public sealed record ImportChange(string Field, string Current, string Imported);

/// <summary>What importing one group would change.</summary>
/// <param name="Group">The group.</param>
/// <param name="Changes">Its fields.</param>
/// <param name="Blocked">Why it cannot be imported now, or null.</param>
/// <param name="WithoutSite">The fields as they would be if the site were not imported too, where that differs.</param>
public sealed record ImportGroupPreview(
    ImportGroup Group, IReadOnlyList<ImportChange> Changes, string? Blocked,
    IReadOnlyList<ImportChange>? WithoutSite = null);

/// <summary>What an import leaves out.</summary>
/// <param name="Unmapped">GSServer settings with nowhere to go here.</param>
/// <param name="Rejected">Values that cannot be used, with the reason.</param>
/// <param name="Notes">Anything else the user should know.</param>
public sealed record ImportReport(
    IReadOnlyList<string> Unmapped, IReadOnlyList<string> Rejected, IReadOnlyList<string> Notes);

/// <summary>A file read and mapped for a slot, with nothing changed yet.</summary>
public interface IImportPreview
{
    /// <summary>The slot it is for.</summary>
    int Slot { get; }

    /// <summary>The file.</summary>
    ImportSource Source { get; }

    /// <summary>The groups that have something to import.</summary>
    IReadOnlyList<ImportGroupPreview> Groups { get; }

    /// <summary>What is left out.</summary>
    ImportReport Report { get; }
}

/// <summary>
/// Imports a slot's settings from GSServer, whose files are only ever read, from another mount, or from a file
/// that a mount's settings were exported to.
/// </summary>
public interface IGsServerImport
{
    /// <summary>The newest settings file of each GSServer installation found, newest first.</summary>
    IReadOnlyList<ImportSource> Find();

    /// <summary>Reads a file that <see cref="Find"/> returned.</summary>
    /// <exception cref="Settings.SettingsException">It cannot be read.</exception>
    IImportPreview Preview(int slot, ImportSource source);

    /// <summary>Reads a file the user chose.</summary>
    /// <exception cref="Settings.SettingsException">It cannot be read.</exception>
    IImportPreview PreviewContent(int slot, string name, string content);

    /// <summary>The other mounts that are set up, whose settings may be copied to this one.</summary>
    IReadOnlyList<ImportSource> Mounts(int slot);

    /// <summary>Reads another mount's settings, which are not changed, for the slot.</summary>
    /// <exception cref="Settings.SettingsException">There is no such mount.</exception>
    IImportPreview PreviewMount(int slot, ImportSource source);

    /// <summary>Reads a file that a mount's settings were exported to.</summary>
    /// <exception cref="Settings.SettingsException">It cannot be used.</exception>
    IImportPreview PreviewFile(int slot, string name, string content);

    /// <summary>
    /// A slot's settings not yet saved, with what <see cref="Find"/> or <see cref="Mounts"/> returned put in them.
    /// Blocked groups are left out. Nothing is saved and no site is made. The report says what was left out and why.
    /// </summary>
    /// <exception cref="Settings.SettingsException">It cannot be read.</exception>
    (SlotSettings Settings, IReadOnlyList<ImportGroup> Groups, ImportReport Report) Fill(
        SlotSettings draft, ImportSource source);

    /// <summary>
    /// Saves the chosen groups to the slot in one change. A blocked group is skipped, except a connection blocked
    /// by a connected mount, which refuses the whole save.
    /// </summary>
    /// <exception cref="Settings.SettingsException">The slot would not accept them.</exception>
    void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups);

    /// <summary>Puts back what applying this preview changed, leaving what has been changed since.</summary>
    /// <exception cref="Settings.SettingsException">Something it set has been changed since.</exception>
    void Undo(IImportPreview preview) => throw new Settings.SettingsException("This import cannot be undone");
}
