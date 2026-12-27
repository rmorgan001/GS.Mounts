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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>What was done with the live files at a start.</summary>
public enum VersionChangeKind
{
    /// <summary>Nothing: the same version as before, or live files that this cannot judge.</summary>
    Nothing,

    /// <summary>
    /// Another version's live files, or those of no known version, are carried on with. Their format may still be newer
    /// than this build writes: this does not say that they can be written, which only the loading of them does.
    /// </summary>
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
/// <param name="KeptApart">
/// For the user, as a warning of this start alone: that this version's own set was not put in place and is kept, where
/// and why. Null if none is, if <paramref name="Message"/> says it, or if that is not known yet.
/// </param>
/// <param name="WhyOwnNotPut">
/// Why this version's own set was not put in place, as the beginning of a sentence, if only the first write of the set
/// can tell whether it is kept: <see cref="VersionFolders.TellOfKept"/> then says so, and
/// <see cref="VersionChange.Kept"/> has the words for the user. Null otherwise.
/// </param>
public sealed record VersionChangeResult(
    VersionChangeKind Kind, string? Message = null, bool NtfyServerChanged = false,
    IReadOnlyList<string>? Warnings = null, string? KeptApart = null, string? WhyOwnNotPut = null)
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
    /// <param name="note">
    /// Is given what is to be said and whether the ntfy token is to be removed, before a set is put in place, so that
    /// a stop of the server loses neither. The token is to be removed if either this or the result says so: a note
    /// that could not be written may lack what the result has. Null keeps nothing.
    /// </param>
    public static VersionChangeResult Apply(
        VersionFolders folders, string dataFolder, BuildVersion now, TimeProvider? time = null,
        VersionChangeNote? note = null)
    {
        var start = new Start(folders, dataFolder, now, time ?? TimeProvider.System, note);
        var result = VersionChangeResult.Nothing;
        try
        {
            if (folders.MendLive(out _))
            {
                // A put that a run was stopped in may be finished, and is then still to be said.
                start.Settle();
                start.OwnIsLeft = true;
                result = Decide(start);
            }
            else
            {
                start.Warnings.Add("The live files could not be put right after an unfinished change of version; "
                                   + "nothing was changed.");
                result = new(VersionChangeKind.Nothing, Mixture);
            }
        }
        catch (Exception e)
        {
            start.Warnings.Add("What to do at a change of version could not be decided, and the live files were left "
                               + $"as they were: {e.Message}");
        }

        // Whatever the cause: the first write would otherwise bring that set up to date with another's curves.
        var (apart, whyNotPut) = start.OwnIsLeft ? KeptApart(start) : default;

        var message = result.Message is null ? start.StillAside : Joined(result.Message, start.Aside);
        // After a put it is there already.
        if (message is not null) start.Keep(n => n.Pending == message || n.Set(message));
        return result with
        {
            Message = message, Warnings = start.Warnings.Count > 0 ? start.Warnings : null,
            // Said once: the notice has it, unless something worse took its place there.
            KeptApart = start.OwnSaid is { } said && message?.Contains(said, StringComparison.Ordinal) == true
                ? null
                : apart,
            WhyOwnNotPut = whyNotPut
        };
    }

    /// <summary>
    /// What is to be said of a version's own set that was not put in place, once it is known to be kept.
    /// </summary>
    /// <param name="why">
    /// Why it was not put in place, as the beginning of a sentence; null if that was at an earlier start.
    /// </param>
    /// <param name="version">The version whose set it is.</param>
    /// <param name="keptIn">Where it is, within the data folder.</param>
    public static string Kept(string? why, BuildVersion version, string keptIn) =>
        $"{(why ?? $"At an earlier start of GS.Mounts {version} it could not be told which version wrote the settings "
                   + "then in use").TrimEnd('.')}, so the settings GS.Mounts {version} kept for itself were not "
        + $"restored. They are kept in {keptIn}, until you delete them.";

    // Has this version's own set filed at the first write, and gives what is to be said of it if it will be, or why it
    // was not put in place if only that write can tell.
    private static (string? Said, string? Why) KeptApart(Start start) =>
        // With the files a mixture, the next start tries again.
        (start.SetApart(decide: false, out var number), start.IsMixture) switch
        {
            (OwnSet.Kept, false) => (Kept(start.WhyLeft, start.Now, WhereKept(start, number)), null),
            (OwnSet.Unsure, false) => (null, start.WhyLeft),
            _ => default
        };

    // Until the first write is made the set is where it was, and with the live files in a newer format nothing is
    // written.
    private static string WhereKept(Start start, int? number)
    {
        var folder = Relative(start.Folders.FolderOf(start.Now), start.DataFolder);
        var earlier = Path.Combine(folder, "Earlier");
        return number is { } n
            ? $"{Path.Combine(earlier, n.ToString(CultureInfo.InvariantCulture))}, or, if that is not there, in "
              + $"{folder} itself"
            : $"{folder}, or in a folder of {earlier}";
    }

    // What one start works with.
    private sealed class Start(
        VersionFolders folders, string dataFolder, BuildVersion now, TimeProvider time, VersionChangeNote? note)
    {
        private bool _saidUnkept;
        private bool _settled;
        private OwnSet? _own;
        private int? _number;

        public VersionFolders Folders => folders;
        public string DataFolder => dataFolder;
        public BuildVersion Now => now;
        public TimeProvider Time => time;
        public List<string> Warnings { get; } = [];

        // What is to be said of settings that a mending put aside, at this start or an earlier one, until the user has
        // read it.
        public string? Aside => PutAside(VersionChangeNote.AsideUntold(dataFolder), dataFolder);

        // The same, after what the note has to say; null if that has it already.
        public string? StillAside => Aside is { } aside && note?.Pending is { } pending
            ? pending.Contains(aside, StringComparison.Ordinal) ? null : Joined(pending, aside)
            : Aside;

        // The live files are another version's, or it cannot be told whose, and this version's own set, if it has one,
        // is not in their place.
        public bool OwnIsLeft { get; set; }

        // Why that is so, as the beginning of a sentence.
        public string WhyLeft { get; set; } =
            "It could not be told which version of GS.Mounts wrote the settings in use";

        // What the lasting notice was to say of it, if anything.
        public string? OwnSaid { get; set; }

        // The live files may be part one version's and part another's.
        public bool IsMixture { get; set; }

        // Has this version's own set filed at the first write, if it is to be kept. That is asked once.
        public OwnSet SetApart(bool decide, out int? number)
        {
            _own ??= folders.SetApart(now, decide, out _number);
            number = _number;
            return _own.Value;
        }

        // Settles what a stopped run intended. While the live settings are there and cannot be read it is left on file,
        // for a later call or the next start.
        public void Settle() => Keep(n =>
        {
            string? hash = null;
            string? stamp = null;
            if (_settled || !(n.HasStamp
                    ? TryStamp(dataFolder, out stamp)
                    : TryHash(dataFolder, folders.Pause, out hash))) return true;
            return _settled = n.Settle(hash, stamp);
        });

        // Does something to the note, if there is one. One that cannot be written holds up nothing: it is said once.
        public void Keep(Func<VersionChangeNote, bool> change)
        {
            if (note is null || change(note) || _saidUnkept) return;
            _saidUnkept = true;
            Warnings.Add($"{VersionChangeNote.Name} could not be written, so what is to be said of a change of version "
                         + "may be lost if the server stops before it is said.");
        }
    }

    private static VersionChangeResult Decide(Start start)
    {
        var (folders, now) = (start.Folders, start.Now);

        // Missing or damaged: the settings loader has its own way with that. It may take a backup that another version
        // wrote, so whose the live files are is not known.
        if (Read(start.DataFolder, folders.Pause) is not { } live)
        {
            start.WhyLeft = "settings.json was missing or damaged at this start";
            return VersionChangeResult.Nothing;
        }
        // Held a moment ago, perhaps, and not now: the settings may be saved in this run, and could not be told again.
        start.Settle();

        // Without a version they can be filed nowhere, and so are never replaced.
        if (!(live["appVersion"] is JsonValue line && line.TryGetValue(out string? text)
              && BuildVersion.TryParse(text, out var was)))
        {
            start.WhyLeft = "The settings in use do not say which version of GS.Mounts wrote them";
            return new(folders.LiveIsNewer() ? VersionChangeKind.ReadOnly : VersionChangeKind.KeptLive);
        }

        if (was == now)
        {
            start.OwnIsLeft = false;
            return folders.IsToBeForwarded(now) ? BringForward(start, live) : VersionChangeResult.Nothing;
        }

        // The user has had another version's settings since, by running it.
        folders.EndForward(now);

        // Putting a set in place deletes the live curves and models, so nothing is replaced that has not been filed.
        var filed = folders.FileLive(was);
        if (!filed)
            start.Warnings.Add($"The settings of {was} could not be kept in {folders.FolderOf(was)}, so none were put "
                               + $"back. {AsTheyWere}");

        var own = folders.Usable(now, out var why);
        if (why is not null)
        {
            start.WhyLeft = why;
            start.Warnings.Add($"This version's own kept settings ({now}) are passed over. {why}");
        }
        if (!filed) return new(VersionChangeKind.KeptLive, own is null ? null : OwnNotPut(start, was));

        // Of the version's own set, whether the live format is newer does not matter.
        var newer = own is null && folders.LiveIsNewer();
        var set = newer ? folders.Nearest(now) : own;
        var otherwise = newer ? VersionChangeKind.ReadOnly : VersionChangeKind.KeptLive;
        if (set is null) return new(otherwise);

        return Put(start, set,
            new(VersionChangeKind.PutBack, Told(start, set, was, folders.FolderOf(was)),
                NtfyServerDiffers(live, set, folders.Pause)),
            () => new(otherwise, own is null ? null : OwnNotPut(start, was)),
            $"The kept settings of {set.Version} could not be restored.");
    }

    // Said when this version has a set of its own and goes on without it: the next start finds its own version in the
    // live files, and does not try again. The first write of this run sets that set aside, and the user is told where:
    // the newest set is then the other version's. Until that write is made the set is where it was, and with the live
    // files in a newer format nothing is written. Whether it is kept is decided here, so that what is said is so.
    private static string OwnNotPut(Start start, BuildVersion was)
    {
        var own = start.SetApart(decide: true, out var number) == OwnSet.Same
            ? "Those it kept are the same as the settings in use, the PEC curves and pointing models too, so nothing "
              + "is missing."
            : $"Its own are in {WhereKept(start, number)}. That set is kept until you delete it.";
        return start.OwnSaid = $"GS.Mounts {start.Now} could not restore the settings it kept for itself, so the "
                               + $"settings of {was} are in use. {own} The log says why. {CheckMounts}";
    }

    // The user has deleted the running version's folder, to have the settings of the version before under this one.
    private static VersionChangeResult BringForward(Start start, JsonObject live)
    {
        var (folders, now) = (start.Folders, start.Now);
        // The live files are kept in the new folder before they are replaced.
        var lacking = new List<string>();
        var (state, from, kept) = folders.GetForwardReady(now, lacking);
        if (state is ForwardState.None or ForwardState.Done) return VersionChangeResult.Nothing;

        var failed = $"The kept settings of {from?.Version.ToString() ?? "another version"} could not be brought "
                     + $"forward to {now}, whose folder was deleted.";
        var notDone = new VersionChangeResult(VersionChangeKind.Nothing,
            $"The settings of {(from is null ? "another version" : $"GS.Mounts {from.Version}")} could not be brought "
            + $"forward to GS.Mounts {now}, so the settings in use are unchanged, and it will be tried again at the "
            + "next start.");
        string? why = null;
        if (from is not null && kept is not null && folders.Usable(now, out why) is { } set)
            return Put(start, set,
                new(VersionChangeKind.BroughtForward, Told(start, from, now, kept, lacking.Count == 0
                        ? "Its PEC curves and pointing models are there too, and that set is kept until you delete it. "
                        : $"That set lacks what was in {Listed(lacking)}, which could not be reached, and is kept "
                          + "until you delete it. "),
                    NtfyServerDiffers(live, set, folders.Pause)),
                () => notDone, failed);
        start.Warnings.Add($"{failed} {AsTheyWere}{(why is null ? "" : " " + why)}");
        return notDone;

        string Listed(List<string> paths) =>
            string.Join(" and ", paths.Select(p => Relative(p, start.DataFolder)));
    }

    // Puts a set in place. What is to be said is on the disk before it, so that no stop leaves settings changed with
    // nothing said.
    // A put that fails puts the live files back itself, unless a file held open stopped that too. That is tried once
    // more, and if it still cannot be done the user is told what the server is about to start with.
    private static VersionChangeResult Put(
        Start start, KeptSet set, VersionChangeResult done, Func<VersionChangeResult> notDone, string failed)
    {
        var folders = start.Folders;
        start.Keep(n => n.Intend(Joined(done.Message, start.Aside) ?? "", done.NtfyServerChanged,
            TryHash(set.Folder, folders.Pause, out var hash) ? hash ?? "" : "",
            TryStamp(set.Folder, out var stamp) ? stamp : null));
        if (folders.PutInPlace(set))
        {
            start.Keep(n => n.Confirm());
            if (set.Version == start.Now)
            {
                start.OwnIsLeft = false;
                folders.IsInPlace(set.Version);
            }
            return done;
        }

        var whole = folders.MendLive(out _);
        start.IsMixture = !whole;
        // With the live files in between, the next start settles it.
        if (whole) start.Keep(n => n.Abandon());
        start.Warnings.Add($"{failed} " + (whole
            ? AsTheyWere
            : "The live files are part replaced, and are put back at the next start that can."));
        var result = notDone();
        return whole ? result : result with { Message = Mixture };
    }

    private static string Told(Start start, KeptSet set, BuildVersion replaced, string keptIn, string more = "")
    {
        var saved = TimeZoneInfo.ConvertTime(set.SavedUtc, start.Time.LocalTimeZone)
            .ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture);
        return $"The settings of GS.Mounts {set.Version}, last saved {saved}, were restored and are now in use. "
               + $"The settings {replaced} had are in {Relative(keptIn, start.DataFolder)}. {more}{CheckMounts}";
    }

    private static string? PutAside(IReadOnlyList<string> folders, string dataFolder) => folders.Count == 0
        ? null
        : "Settings saved while a change of version was unfinished were put aside in "
          + $"{string.Join(" and ", folders.Select(f => Relative(f, dataFolder)))}. "
          + $"The settings from before are in use. {CheckMounts}";

    private static string Relative(string path, string dataFolder) => Path.GetRelativePath(dataFolder, path);

    private static string? Joined(string? first, string? second) =>
        first is null || second is null ? first ?? second : $"{first} {second}";

    // The settings.json of a folder; null if it is not there or holds no object. As the loader judges it, one that has
    // a name twice in an object is damaged.
    private static JsonObject? Read(string folder, Action pause)
    {
        try
        {
            return Patiently(() => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, SettingsFile)),
                documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject, pause);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The SHA-256 of the settings.json of a folder, null if there is none. False if it is there and cannot be read.
    private static bool TryHash(string folder, Action pause, out string? hash)
    {
        hash = null;
        try
        {
            hash = Patiently(() => Convert.ToHexString(
                SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, SettingsFile)))), pause);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // By what the live files can be told to be those of a set, all of which keep their times when it is put in place:
    // the names, lengths and times of the settings, curves and models. A file that is held has these too, and two sets
    // with the same settings can differ in their curves. False if a folder cannot be listed.
    private static bool TryStamp(string folder, out string? stamp)
    {
        stamp = null;
        try
        {
            var settings = new FileInfo(Path.Combine(folder, SettingsFile));
            if (!settings.Exists) return true;
            var lines = VersionFolders.Trees.SelectMany(t => FolderMirror.Describe(Path.Combine(folder, t), t))
                .Prepend(FolderMirror.Describe(settings, SettingsFile));
            stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Null if the file is not there.
    private static T? Patiently<T>(Func<T?> read, Action pause) where T : class
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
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
