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
/// will have once it is done. After a stop, the live settings.json shows whether it was. An intention is never shown.
/// </para>
/// <para>
/// There must be one object for a data folder: each holds what it read when it was made, and would write over what
/// another wrote since. A file that is damaged is no note, and is written over. One that another program holds cannot
/// be told: until it can be read, which each call tries, nothing is written over it, no text is shown, and the token
/// counts as one to be removed. That keeps it from a server it was not saved for, and may cost a user whose token was
/// for the right server having to enter it again.
/// </para>
/// <para>
/// The token counts as one to be removed while an intention that says so is not settled, too: its set may be in place.
/// The mark of the intention stays with it when the token has been removed, so that once it is confirmed the token is
/// to be removed again, and a user who entered one meanwhile has to enter it once more.
/// </para>
/// <para>
/// No method throws. Each that changes the note gives true only when the file holds what this object does; after a
/// false, the change is held all the same unless the file could not be read, and the next such call writes it. Safe
/// for use by several threads.
/// </para>
/// </summary>
public sealed class VersionChangeNote
{
    /// <summary>The file's name in the data folder.</summary>
    public const string Name = "version-change.json";

    // An antivirus or a backup holds a file for a moment: how often to try again, and how long to wait between.
    private const int Tries = 10;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);

    private sealed record Intention(string? Message, bool RemoveNtfyToken, string? SettingsSha256);

    private sealed record Content(string? Message = null, bool RemoveNtfyToken = false, Intention? Intended = null);

    private readonly string? _path;
    private readonly Action _pause;
    private readonly Lock _gate = new();
    private Content _content = new();
    // Another program holds the file, and what is in it is not known.
    private bool _held;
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
        _path = dataFolder is null ? null : Path.Combine(dataFolder, Name);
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

    /// <summary>The text still to be said; null if there is none, or if the file cannot be read.</summary>
    public string? Pending
    {
        get
        {
            lock (_gate) return IsRead() ? _content.Message : null;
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
            lock (_gate) return !IsRead() || _content.RemoveNtfyToken || _content.Intended is { RemoveNtfyToken: true };
        }
    }

    /// <summary>Makes this the text to be said, in place of any there is.</summary>
    /// <param name="message">The text.</param>
    public bool Set(string message) => Change(c => c with { Message = message });

    /// <summary>The text has been acknowledged, and goes. The mark for the token stays.</summary>
    public bool Clear() => Change(c => c with { Message = null });

    /// <summary>
    /// The token has been removed, or the user has saved another, and the mark for it goes. That of an intention stays
    /// with it.
    /// </summary>
    public bool TokenRemoved() => Change(c => c with { RemoveNtfyToken = false });

    /// <summary>
    /// Records that a set is about to be put in place, beside what the note holds, which is still shown meanwhile.
    /// </summary>
    /// <param name="message">What is to be said once it is in place.</param>
    /// <param name="removeNtfyToken">The saved token is then to be removed.</param>
    /// <param name="settingsSha256">The SHA-256, as hex digits, that the live settings.json will then have.</param>
    public bool Intend(string message, bool removeNtfyToken, string settingsSha256) =>
        Change(c => c with { Intended = new Intention(message, removeNtfyToken, settingsSha256) });

    /// <summary>The set is in place: what was intended is now to be said and done.</summary>
    public bool Confirm() => Change(Confirmed);

    /// <summary>The set was not put in place: the note is as if nothing had been intended.</summary>
    public bool Abandon() => Change(c => c with { Intended = null });

    /// <summary>
    /// Confirms an intention that a stopped run left if its set is in place, and otherwise abandons it.
    /// </summary>
    /// <param name="liveSettingsSha256">
    /// The hash of the live settings.json; null if there is none. While it is there and cannot be read, this is not to
    /// be called.
    /// </param>
    public bool Settle(string? liveSettingsSha256) => Change(c =>
        liveSettingsSha256 is not null
        && liveSettingsSha256.Equals(c.Intended?.SettingsSha256, StringComparison.OrdinalIgnoreCase)
            ? Confirmed(c)
            : c with { Intended = null });

    private static Content Confirmed(Content content) => content.Intended is { } intended
        ? new Content(intended.Message, content.RemoveNtfyToken || intended.RemoveNtfyToken)
        : content;

    private bool Change(Func<Content, Content> change)
    {
        if (_path is null) return true;
        lock (_gate)
        {
            if (!IsRead()) return false;
            var next = change(_content);
            if (next == _content && !_behind) return true;
            _content = next;
            _behind = !TryWrite(_path, next);
            return !_behind;
        }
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
                _content = Read(_path);
                _held = false;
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
    private static Content Read(string path)
    {
        try
        {
            if (Directory.Exists(path)) return new Content();
            return JsonSerializer.Deserialize<Content>(File.ReadAllText(path), SettingsJson.Options) ?? new Content();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return new Content();
        }
    }

    // Whole or not at all, and on the disk before it has its name. With nothing to hold there is no file.
    private static void Write(string path, Content content)
    {
        if (content == new Content())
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

    private bool TryWrite(string path, Content content)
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
                if (attempt == Tries) return false;
                _pause();
            }
        }
    }
}
