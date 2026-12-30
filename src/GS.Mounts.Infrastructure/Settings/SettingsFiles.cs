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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>Settings written to JSON files and read back.</summary>
/// <param name="settings">The settings.</param>
/// <param name="drivers">The ids of the installed drivers.</param>
/// <param name="isConnected">Whether a slot's mount is connected or connecting.</param>
/// <param name="sites">The saved sites, one of which a file's site may be.</param>
/// <param name="schemas">The drivers' settings, to bring those in an older file up to date.</param>
public sealed class SettingsFiles(
    ISettingsService settings, IReadOnlyList<string> drivers, Func<int, bool> isConnected,
    ISiteManager? sites = null, IReadOnlyList<IDriverSettingsSchema>? schemas = null,
    ISecretStore? secrets = null, IMonitor? monitor = null) : ISettingsFiles
{
    private const string MountType = "GreenSwampMounts.Mount";
    private const string ServerType = "GreenSwampMounts.Server";
    private const int Version = 1;

    public string ExportSlot(int slot)
    {
        var saved = settings.GetSlot(slot);
        string? named = null;
        // A saved site's number means nothing elsewhere, so its values go, with its name to find it by.
        if (saved.Site is { Mode: SiteMode.Linked, SiteId: { } id } && sites?.Resolve(saved.Site) is { } place)
        {
            named = sites.Get(id)?.Name;
            saved = saved with
            {
                Site = SlotSite.Of(CustomSite.From(place) with { Horizon = sites.Get(id)?.Horizon })
            };
        }
        saved = saved with { Site = WithoutSiteBefore(saved.Site) };
        var file = new JsonObject
        {
            ["type"] = MountType, ["version"] = Version, ["slot"] = SettingsJson.ToNode(saved)
        };
        if (named is not null) file["savedSite"] = named;
        return file.ToJsonString(SettingsJson.Options);
    }

    public string ExportServer() => new JsonObject
    {
        ["type"] = ServerType, ["version"] = Version,
        ["server"] = SettingsJson.ToNode(settings.Server with { AccessCodeHash = null })
    }.ToJsonString(SettingsJson.Options);

    public void ImportSlot(int slot, string json)
    {
        if (isConnected(slot))
            throw new SettingsException($"Disconnect {SlotLabel.ChooserName(slot)} to import its settings");
        var read = ReadSlot(slot, json);
        settings.UpdateSlot(slot, now => Noted(AsItStands(read, now)));
        UiLog.Write(monitor, slot, "ImportSlotFile");
    }

    // The file as it is to be saved whole: a position saved as Default has a number, by the file's own names. Private,
    // so that an import onto a mount's own positions cannot be given it in place of ReadSlotOnto.
    private SlotSettings ReadSlot(int slot, string json) => DefaultPark.Settle(ReadSlotOnto(slot, json));

    /// <summary>
    /// Reads a mount's file as that mount's settings, checked as an import would, with nothing saved, for an import that
    /// adds its positions to that mount's own. A saved site the file names is linked if the place is the same. A
    /// position saved as Default still has that name: which number it takes depends on where the mount has its own, and
    /// only the import knows the angles the file's are saved at there. It is not to be saved as it is.
    /// </summary>
    /// <exception cref="SettingsException">The file cannot be used.</exception>
    public SlotSettings ReadSlotOnto(int slot, string json)
    {
        var file = Opened(json, MountType, "The file does not hold a mount's settings: it is not a mount file");
        // The slot it was written from does not matter, and a file written by hand may leave it out.
        if (file["slot"] is JsonObject held)
        {
            held["slot"] = slot;
            Migrate(held, slot);
        }
        var read = Held<SlotSettings>(file, "slot") with { Slot = slot };
        if (read.Park is null) throw new SettingsException("The file's park settings are missing");
        Require(SettingsValidator.Check(read).Concat(SettingsReader.NamingNoSavedDefault(read)));
        if (read.IsConfigured && !drivers.Contains(read.DriverId!))
            throw new SettingsException($"The file's driver, {read.DriverId}, is not installed");
        return read with { Site = WithoutSiteBefore(Linked(read.Site, SavedSite(file))) };
    }

    // The site used before a program's push is known by its number, which means nothing in a file.
    private static SlotSite? WithoutSiteBefore(SlotSite? site) =>
        site is null ? null : site with { SiteBefore = null };

    // How the mount stands now is not something a file can say, whichever mount the file was written from: whether it
    // is parked, and what its step count counts from, which PEC holds its curves against.
    private static SlotSettings AsItStands(SlotSettings read, SlotSettings now) => read with
    {
        Park = read.Park with { AtPark = now.Park.AtPark },
        Pec = (read.Pec ?? new PecSettings()).WithStepCountOf(now.Pec)
    };

    // Positions in a file that does not say which side of the equator they were made for, or a fork's at which
    // latitude, were made for the site that comes with them: noted before that site can be changed, as the server
    // does for its own file when it starts.
    private SlotSettings Noted(SlotSettings slot) =>
        (sites?.Resolve(slot.Site)?.LatitudeDegrees ?? slot.Site?.Custom?.LatitudeDeg) is { } latitude
            ? HemisphereTurn.Noted(slot, latitude)
            : slot;

    public void ImportServer(string json)
    {
        var file = Opened(json, ServerType, "The file does not hold the server's settings: it is not the server's file");
        var read = Held<ServerSettings>(file, "server");
        var now = settings.Server;
        // Who may reach this server is not taken from a file.
        read = read with { AccessCodeHash = now.AccessCodeHash, LanEnabled = now.LanEnabled };
        Require(SettingsValidator.Check(read));
        // The saved token is for the server it was made for, and is not sent to another. It goes before the new
        // server is saved: a message sent between the two would otherwise carry it there.
        var token = secrets is not null && !string.Equals(read.PhoneAlerts?.Ntfy?.Server, now.PhoneAlerts?.Ntfy?.Server,
            StringComparison.OrdinalIgnoreCase)
            ? secrets.Get(SecretNames.NtfyToken)
            : null;
        if (token is not null) secrets!.Set(SecretNames.NtfyToken, null);
        try
        {
            settings.UpdateServer(read);
        }
        catch when (token is not null)
        {
            // A file that is refused changes nothing.
            secrets!.Set(SecretNames.NtfyToken, token);
            throw;
        }
        UiLog.Write(monitor, 0, "ImportServerFile");
    }

    // As loading the settings file does, before the driver's version is stamped on what is saved.
    private void Migrate(JsonObject slot, int number)
    {
        try
        {
            new SettingsReader(schemas ?? []).MigrateDriver(slot, number);
        }
        catch (Exception e) when (e is MigrationException or ArgumentException)
        {
            throw new SettingsException($"The file cannot be used: {e.Message}");
        }
    }

    private static string? SavedSite(JsonObject file) => file["savedSite"] switch
    {
        null => null,
        JsonValue value when value.TryGetValue(out string? name) => name,
        _ => throw new SettingsException("The file cannot be read: the saved site's name is not text")
    };

    // The saved site of that name, if it is the same place; otherwise the file's values as they are.
    private SlotSite? Linked(SlotSite? site, string? name)
    {
        if (name is null || site?.Custom is not { } place) return site;
        var match = sites?.GetAll().FirstOrDefault(s =>
            s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            && s.LatitudeDeg == place.LatitudeDeg && s.LongitudeDeg == place.LongitudeDeg
            && s.ElevationM == place.ElevationM && s.TemperatureC == place.TemperatureC);
        return match is null ? SlotSite.Of(place with { Name = name }) : SlotSite.LinkedTo(match.Id);
    }

    private static JsonObject Opened(string json, string type, string wrong)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException e)
        {
            throw new SettingsException($"The file cannot be read: {e.Message}");
        }
        if (node is not JsonObject file || file["type"] is not JsonValue found
            || !found.TryGetValue(out string? what) || !what.StartsWith("GreenSwampMounts.", StringComparison.Ordinal))
            throw new SettingsException("The file is not a GS Mounts settings file");
        if (what != type) throw new SettingsException(wrong);
        if (file["version"] is not JsonValue number || !number.TryGetValue(out int version) || version > Version)
            throw new SettingsException("The file was written by a newer version, and cannot be read by this one");
        return file;
    }

    private static T Held<T>(JsonObject file, string name) where T : class
    {
        if (file[name] is not JsonObject held) throw new SettingsException("The file holds no settings");
        try
        {
            return held.Deserialize<T>(SettingsJson.Options)
                   ?? throw new SettingsException("The file holds no settings");
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new SettingsException($"The file cannot be read: {e.Message}");
        }
    }

    private static void Require(IEnumerable<SettingsProblem> problems)
    {
        SettingsProblem? first;
        try
        {
            first = problems.FirstOrDefault();
        }
        catch (NullReferenceException)
        {
            throw new SettingsException("A setting the file must have is missing");
        }
        if (first is not null) throw new SettingsException($"The file cannot be used: {first.Message}");
    }
}
