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
using System.Text.Json;
using GS.Mounts.Infrastructure.Settings;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>
/// What is still to be said of a change of version, and whether the saved ntfy token is still to be removed, kept in
/// <c>version-change.json</c> in the data folder so that both outlast a stop of the server
/// (docs/specs/settings-backups.md).
/// <para>
/// What a put will have to say is on the disk before it is made, as an intention, with the hash that settings.json
/// will have once it is done and a stamp of the names, lengths and times of all that is put in place. After a stop, the
/// live files show whether it was. An intention is never shown.
/// </para>
/// <para>
/// There must be one object for a data folder: each holds what it read when it was made, and would write over what
/// another wrote since. A file that is damaged is no note, and is written over. One that another program holds cannot
/// be told: until it can be read, which each call tries, nothing is written over it, nothing of it is shown, and the
/// token counts as one to be removed unless it has been since. That keeps it from a server it was not saved for, and
/// may cost a user whose token was for the right server having to enter it again.
/// </para>
/// <para>
/// What changes while the file is held, or cannot be written, goes in a second file, <c>version-change.later.json</c>:
/// it says only what is to be otherwise than in the first. It is made part of the first, and removed, by the first
/// call that can.
/// </para>
/// <para>
/// The token counts as one to be removed while an intention that says so is not settled, too: its set may be in place.
/// The mark of the intention stays with it when the token has been removed, so that once it is confirmed the token is
/// to be removed again, and a user who entered one meanwhile has to enter it once more.
/// </para>
/// <para>
/// No method throws. Each that changes the note gives true only when the change is on the disk, in the one file or the
/// other; after a false, it is held all the same if it could be made, and the next such call writes it. Safe for use
/// by several threads.
/// </para>
/// </summary>
public sealed class VersionChangeNote
{
    /// <summary>The file's name in the data folder.</summary>
    public const string Name = "version-change.json";

    private const string LaterName = "version-change.later.json";

    // An antivirus or a backup holds a file for a moment: how often to try again, and how long to wait between.
    private const int Tries = 10;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    private sealed record Intention(
        string? Message, bool RemoveNtfyToken, string? SettingsSha256, string? Stamp = null);

    private sealed record Content(string? Message = null, bool RemoveNtfyToken = false, Intention? Intended = null);

    // What is to be otherwise than in the file: each part only if it is so.
    private sealed record Later(
        bool HasMessage = false, string? Message = null, bool? RemoveNtfyToken = null, bool HasIntended = false,
        Intention? Intended = null)
    {
        public static Later All(Content content) =>
            new(true, content.Message, content.RemoveNtfyToken, true, content.Intended);

        public Content Over(Content content) => new(HasMessage ? Message : content.Message,
            RemoveNtfyToken ?? content.RemoveNtfyToken, HasIntended ? Intended : content.Intended);
    }

    private static readonly Content None = new();
    private static readonly Later NoneLater = new();

    private readonly string? _folder;
    private readonly string? _path;
    private readonly string? _laterPath;
    private readonly Action _pause;
    private readonly Lock _gate = new();
    private Content _content = None;
    // Another program holds the file, and what is in it is not known.
    private bool _held;
    // What has changed while that is so.
    private Later _later = NoneLater;
    // The last write failed, and the file does not hold the content.
    private bool _behind;

    /// <summary>The note of a data folder.</summary>
    /// <param name="dataFolder">The folder; with null nothing is held and nothing is written.</param>
    public VersionChangeNote(string? dataFolder) : this(dataFolder, () => Thread.Sleep(Between))
    {
    }

    // A test can let go of a held file in the pause.
    internal VersionChangeNote(string? dataFolder, Action pause)
    {
        _folder = dataFolder;
        _path = dataFolder is null ? null : Path.Combine(dataFolder, Name);
        _laterPath = dataFolder is null ? null : Path.Combine(dataFolder, LaterName);
        _pause = pause;
        Load(Tries);
    }

    /// <summary>Another program holds the file, so that what the note says is not known.</summary>
    public bool CannotBeRead
    {
        get
        {
            lock (_gate) return !IsRead();
        }
    }

    /// <summary>The text still to be said; null if there is none, or if the file that has it cannot be read.</summary>
    public string? Pending
    {
        get
        {
            lock (_gate) return IsRead() ? _content.Message : _later.Message;
        }
    }

    /// <summary>
    /// The saved ntfy token is still to be removed, or may have to be: the file is held, or what was intended is not
    /// settled.
    /// </summary>
    public bool RemoveNtfyToken
    {
        get
        {
            lock (_gate)
                return IsRead()
                    ? _content.RemoveNtfyToken || _content.Intended is { RemoveNtfyToken: true }
                    : _later.RemoveNtfyToken != false || _later.Intended is { RemoveNtfyToken: true };
        }
    }

    /// <summary>
    /// What was intended has a stamp, by which it is to be settled. False too if there is nothing to settle.
    /// </summary>
    public bool HasStamp
    {
        get
        {
            lock (_gate) return IsRead() && _content.Intended?.Stamp is not null;
        }
    }

    /// <summary>Makes this the text to be said, in place of any there is.</summary>
    /// <param name="message">The text.</param>
    public bool Set(string message) =>
        Change(c => c with { Message = message }, l => l with { HasMessage = true, Message = message });

    /// <summary>
    /// The text has been acknowledged, and goes. The mark for the token stays. Settings put aside that the text tells
    /// of are not told of again.
    /// </summary>
    /// <param name="read">The text that was read, if it may be another than the note's.</param>
    public bool Clear(string? read = null)
    {
        if (_folder is not null)
            foreach (var folder in AsideUntold(_folder))
                if ($"{read} {Pending}".Contains(Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase))
                    MarkTold(folder);
        return Change(c => c with { Message = null }, l => l with { HasMessage = true, Message = null });
    }

    // In a folder of settings put aside, once the user has read where it is, or if nothing saved is in it. The name must
    // never change.
    private const string ToldName = ".told";

    /// <summary>
    /// The full paths of the folders of a data folder that settings were put aside in, and that the user has not
    /// acknowledged being told of. A stop loses none: the folder itself is what is asked. Never throws.
    /// </summary>
    /// <param name="dataFolder">The data folder.</param>
    public static IReadOnlyList<string> AsideUntold(string dataFolder)
    {
        try
        {
            return
            [
                .. Directory.GetDirectories(Path.GetFullPath(dataFolder), LivePlacement.Kept + "*")
                    .Where(f => !File.Exists(Path.Combine(f, ToldName))).Order(StringComparer.OrdinalIgnoreCase)
            ];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Marks a folder of settings put aside as one that the user need not be told of, or has been. Never throws.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    internal static void MarkTold(string folder)
    {
        try
        {
            File.WriteAllBytes(Path.Combine(folder, ToldName), []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is told of once more at the next start.
        }
    }

    /// <summary>
    /// The token has been removed, or the user has saved another, and the mark for it goes. That of an intention stays
    /// with it.
    /// </summary>
    public bool TokenRemoved() =>
        Change(c => c with { RemoveNtfyToken = false }, l => l with { RemoveNtfyToken = false });

    /// <summary>
    /// Records that a set is about to be put in place, beside what the note holds, which is still shown meanwhile.
    /// </summary>
    /// <param name="message">What is to be said once it is in place.</param>
    /// <param name="removeNtfyToken">The saved token is then to be removed.</param>
    /// <param name="settingsSha256">The SHA-256, as hex digits, that the live settings.json will then have.</param>
    /// <param name="stamp">What the live files are to be told by, rather than that; null if it is not known.</param>
    public bool Intend(string message, bool removeNtfyToken, string settingsSha256, string? stamp = null)
    {
        var intended = new Intention(message, removeNtfyToken, settingsSha256, stamp);
        return Change(c => c with { Intended = intended }, l => l with { HasIntended = true, Intended = intended });
    }

    /// <summary>The set is in place: what was intended is now to be said and done.</summary>
    public bool Confirm() => Change(Confirmed, l => l.Intended is { } intended
        ? new Later(true, intended.Message, intended.RemoveNtfyToken ? true : l.RemoveNtfyToken, true)
        : null);

    /// <summary>The set was not put in place: the note is as if nothing had been intended.</summary>
    public bool Abandon() =>
        Change(c => c with { Intended = null }, l => l.Intended is null ? null : l with { Intended = null });

    /// <summary>
    /// Confirms an intention that a stopped run left if its set is in place, and otherwise abandons it.
    /// </summary>
    /// <param name="liveSettingsSha256">
    /// The hash of the live settings.json; null if there is none. While it is there and cannot be read, this is not to
    /// be called, unless there is a stamp.
    /// </param>
    /// <param name="liveStamp">The stamp of the live files, asked for only if what was intended has one.</param>
    public bool Settle(string? liveSettingsSha256, string? liveStamp = null) => Change(c =>
        c.Intended is { } intended && (intended.Stamp is { } stamp
            ? stamp == liveStamp
            : liveSettingsSha256 is not null
              && liveSettingsSha256.Equals(intended.SettingsSha256, StringComparison.OrdinalIgnoreCase))
            ? Confirmed(c)
            : c with { Intended = null }, _ => null);

    private static Content Confirmed(Content content) => content.Intended is { } intended
        ? new Content(intended.Message, content.RemoveNtfyToken || intended.RemoveNtfyToken)
        : content;

    // The second change is for while the file is held; it gives null for what cannot be done without knowing what is in
    // it.
    private bool Change(Func<Content, Content> change, Func<Later, Later?> changeLater)
    {
        if (_path is null) return true;
        lock (_gate)
        {
            if (!IsRead())
            {
                if (changeLater(_later) is not { } later) return false;
                _later = later;
                return TryWrite(_laterPath!, later, Tries);
            }
            var next = change(_content);
            if (next == _content && !_behind) return true;
            _content = next;
            return Save(Tries);
        }
    }

    // What is in the second file goes before the first, so that one is brought up to date first if it is there.
    private bool Save(int tries)
    {
        var all = Later.All(_content);
        if (File.Exists(_laterPath) && !TryWrite(_laterPath!, all, tries))
        {
            _behind = true;
            return false;
        }
        _behind = !TryWrite(_path!, _content, tries);
        return _behind ? TryWrite(_laterPath!, all, tries) : TryWrite(_laterPath!, NoneLater, tries);
    }

    // One try, as this is asked at each call, and the first reading was patient.
    private bool IsRead()
    {
        if (_held) Load(1);
        return !_held;
    }

    private void Load(int tries)
    {
        if (_path is null) return;
        for (var attempt = 1;; attempt++)
        {
            try
            {
                // What is in memory was changed last.
                var later = Read(_laterPath!, NoneLater);
                if (_later == NoneLater) _later = later;
                _content = _later.Over(Read(_path, None));
                _held = false;
                if (_later != NoneLater) Save(tries);
                _later = NoneLater;
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _held = true;
                if (attempt == tries) return;
                _pause();
            }
        }
    }

    // Throws only for a file that is there and is held. A folder in its place is no note.
    private static T Read<T>(string path, T none)
    {
        try
        {
            if (Directory.Exists(path)) return none;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), SettingsJson.Options) ?? none;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return none;
        }
    }

    // Whole or not at all, and on the disk before it has its name. With nothing to hold there is no file.
    private static void Write(string path, object content)
    {
        if (content.Equals(None) || content.Equals(NoneLater))
        {
            File.Delete(path);
            return;
        }
        var next = path + ".tmp";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(stream, content, SettingsJson.Options);
            stream.Flush(flushToDisk: true);
        }
        File.Move(next, path, overwrite: true);
    }

    private bool TryWrite(string path, object content, int tries)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                Write(path, content);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == tries) return false;
                _pause();
            }
        }
    }
}
