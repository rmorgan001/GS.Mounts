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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>What was done with the live files at a start.</summary>
public enum VersionChangeKind
{
    /// <summary>Nothing: the same version as before, or live files that this cannot judge.</summary>
    Nothing,

    /// <summary>Another version's live files, or those of no known version, are carried on with.</summary>
    KeptLive,

    /// <summary>A kept set has taken the place of the live files.</summary>
    PutBack,

    /// <summary>The user deleted this version's folder: the nearest other version's set is now its own.</summary>
    BroughtForward,

    /// <summary>The live files are in a newer format, and are to be read and not written.</summary>
    ReadOnly
}

/// <summary>What was done at a start, and what is to be said of it.</summary>
/// <param name="Kind">What was done with the live files.</param>
/// <param name="Message">For the user, until they have seen it; null if there is nothing to tell.</param>
/// <param name="NtfyServerChanged">
/// The settings put in place name another ntfy server than those they replaced, or it cannot be told: the saved token
/// is not for it.
/// </param>
/// <param name="Warnings">For the log: what could not be done. Null if there is nothing.</param>
public sealed record VersionChangeResult(
    VersionChangeKind Kind, string? Message = null, bool NtfyServerChanged = false,
    IReadOnlyList<string>? Warnings = null)
{
    /// <summary>Nothing was done, and nothing is to be said.</summary>
    public static readonly VersionChangeResult Nothing = new(VersionChangeKind.Nothing);
}

/// <summary>
/// Decides which settings, curves and models a version starts with when another version ran before it
/// (docs/specs/settings-backups.md, "At a change of version").
/// </summary>
public static class VersionChange
{
    private const string SettingsFile = "settings.json";
    private const string CheckMounts = "Check where each mount stands before moving it.";

    private const string AsTheyWere = "The live files were left as they were.";

    private const string Mixture =
        "A change of version could not be finished because a file was in use, and the settings, curves and models in "
        + "use may be a mixture of two versions. Close anything that has the GS.Mounts data folder open and restart "
        + "GS.Mounts. " + CheckMounts;

    // An antivirus or a backup holds a file for a moment: how often to try, with the folders' own pause between.
    private const int Tries = 10;

    /// <summary>
    /// Compares the version in the live settings with the running one, and files, puts back, brings forward or leaves
    /// alone. For the start of the server, before the settings are loaded. Never throws: what fails is in the warnings.
    /// </summary>
    /// <param name="folders">The sets of the data folder; there is one such object for a folder.</param>
    /// <param name="dataFolder">The folder of the live files.</param>
    /// <param name="now">The running version.</param>
    /// <param name="time">The clock, for the time zone that times are given in.</param>
    public static VersionChangeResult Apply(
        VersionFolders folders, string dataFolder, BuildVersion now, TimeProvider? time = null)
    {
        var warnings = new List<string>();
        var result = VersionChangeResult.Nothing;
        string? putAside = null;
        try
        {
            if (folders.MendLive(out putAside))
                result = Decide(folders, dataFolder, now, time ?? TimeProvider.System, warnings);
            else
            {
                warnings.Add("The live files could not be put right after an unfinished change of version; "
                             + "nothing was changed.");
                result = new(VersionChangeKind.Nothing, Mixture);
            }
        }
        catch (Exception e)
        {
            warnings.Add("What to do at a change of version could not be decided, and the live files were left as "
                         + $"they were: {e.Message}");
        }

        return result with
        {
            Message = WithPutAside(result.Message, putAside, dataFolder),
            Warnings = warnings.Count > 0 ? warnings : null
        };
    }

    private static VersionChangeResult Decide(
        VersionFolders folders, string dataFolder, BuildVersion now, TimeProvider time, List<string> warnings)
    {
        // Missing or damaged: the settings loader has its own way with that.
        if (Read(dataFolder, folders.Pause) is not { } live) return VersionChangeResult.Nothing;

        // Without a version they can be filed nowhere, and so are never replaced.
        if (!(live["appVersion"] is JsonValue line && line.TryGetValue(out string? text)
              && BuildVersion.TryParse(text, out var was)))
            return new(folders.LiveIsNewer() ? VersionChangeKind.ReadOnly : VersionChangeKind.KeptLive);

        // A folder that was never written has not been deleted.
        if (was == now)
            return !Directory.Exists(folders.FolderOf(now)) && folders.WasWritten(now)
                ? BringForward(folders, dataFolder, live, now, time, warnings)
                : VersionChangeResult.Nothing;

        // Putting a set in place deletes the live curves and models, so nothing is replaced that has not been filed.
        if (!FileWhatIsThere(folders, was))
        {
            warnings.Add($"The settings of {was} could not be kept in {folders.FolderOf(was)}, so none were put back. "
                         + AsTheyWere);
            return new(VersionChangeKind.KeptLive);
        }

        var set = folders.Usable(now, out var why);
        if (why is not null) warnings.Add($"This version's own kept settings ({now}) are passed over. {why}");

        // Of the version's own set, whether the live format is newer does not matter.
        var newer = set is null && folders.LiveIsNewer();
        if (newer) set = folders.Nearest(now);
        var otherwise = newer ? VersionChangeKind.ReadOnly : VersionChangeKind.KeptLive;
        if (set is null) return new(otherwise);

        // All that is to be said is made ready first: once the set is in place nothing may stop it being said.
        var done = new VersionChangeResult(VersionChangeKind.PutBack,
            Told(set, was, folders.FolderOf(was), dataFolder, time), NtfyServerDiffers(live, set, folders.Pause));
        return folders.PutInPlace(set)
            ? done
            : NotPut(folders, dataFolder, otherwise, $"The kept settings of {set.Version} could not be put back.",
                warnings);
    }

    // The user has deleted the running version's folder, to have the settings of the version before under this one.
    private static VersionChangeResult BringForward(
        VersionFolders folders, string dataFolder, JsonObject live, BuildVersion now, TimeProvider time,
        List<string> warnings)
    {
        if (folders.Nearest(now) is not { } from)
        {
            // The next write then begins the folder again, from the live files.
            folders.Forget(now);
            return VersionChangeResult.Nothing;
        }

        var failed = $"The kept settings of {from.Version} could not be brought forward to {now}, whose folder was "
                     + "deleted.";
        // The live files are kept in the new folder before they are replaced.
        string? why = null;
        if (folders.BeginAgain(now, from) is { } kept && folders.Usable(now, out why) is { } set)
        {
            var done = new VersionChangeResult(VersionChangeKind.BroughtForward,
                Told(from, now, kept, dataFolder, time), NtfyServerDiffers(live, set, folders.Pause));
            return folders.PutInPlace(set)
                ? done
                : NotPut(folders, dataFolder, VersionChangeKind.Nothing, failed, warnings);
        }
        warnings.Add($"{failed} {AsTheyWere}{(why is null ? "" : " " + why)}");
        return VersionChangeResult.Nothing;
    }

    private static string Told(
        KeptSet set, BuildVersion replaced, string keptIn, string dataFolder, TimeProvider time)
    {
        var saved = TimeZoneInfo.ConvertTime(set.SavedUtc, time.LocalTimeZone)
            .ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture);
        return $"The settings of GS.Mounts {set.Version}, last saved {saved}, were put back. The settings {replaced} "
               + $"had are in {Path.GetRelativePath(dataFolder, keptIn)}. {CheckMounts}";
    }

    // A write does not wait for a live file that is held, and giving up means going on with another version's settings.
    private static bool FileWhatIsThere(VersionFolders folders, BuildVersion was)
    {
        for (var attempt = 1;; attempt++)
        {
            if (folders.Write(was, "version-change", own: false)) return true;
            if (attempt == Tries) return false;
            folders.Pause();
        }
    }

    // A put that fails puts the live files back itself, unless a file held open stopped that too. That is tried once
    // more, and if it still cannot be done the user is told what the server is about to start with.
    private static VersionChangeResult NotPut(
        VersionFolders folders, string dataFolder, VersionChangeKind kind, string failed, List<string> warnings)
    {
        var whole = folders.MendLive(out var putAside);
        warnings.Add($"{failed} " + (whole
            ? AsTheyWere
            : "The live files are part replaced, and are put back at the next start that can."));
        return new(kind, WithPutAside(whole ? null : Mixture, putAside, dataFolder));
    }

    private static string? WithPutAside(string? message, string? putAside, string dataFolder)
    {
        if (putAside is null) return message;
        var where = Path.GetRelativePath(dataFolder, putAside);
        var said = $"Settings saved while a change of version was unfinished were put aside in {where}. "
                   + $"The settings from before are in use. {CheckMounts}";
        return message is null ? said : $"{message} {said}";
    }

    // The settings.json of a folder; null if it is not there or holds no object. As the loader judges it, one that has
    // a name twice in an object is damaged.
    private static JsonObject? Read(string folder, Action pause)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                return JsonNode.Parse(File.ReadAllText(Path.Combine(folder, SettingsFile)),
                    documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Tries)
            {
                pause();
            }
        }
    }

    // True also when it cannot be told.
    private static bool NtfyServerDiffers(JsonObject live, KeptSet set, Action pause)
    {
        try
        {
            return Read(set.Folder, pause) is not { } put
                   || !TryNtfyServer(live, out var before) || !TryNtfyServer(put, out var after)
                   || !string.Equals(before, after, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // The address, null when none is saved and the usual one is meant. False if what is there is no address, or is not
    // where one could be.
    private static bool TryNtfyServer(JsonObject settings, out string? server)
    {
        server = null;
        if (!SettingsJson.Find(settings, "server.phoneAlerts.ntfy.server", out var parent, out _, out var node))
            return parent is JsonObject;
        if (node is not JsonValue value || !value.TryGetValue(out server)) return false;
        server = server.TrimEnd('/');
        return true;
    }
}
