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
using GS.Mounts.Infrastructure.Support;
// The helper for held files is the settings store's; it does not depend on what it holds.
using Files = GS.Mounts.Infrastructure.Settings.JsonStore<object>;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>What a look at a model file or frame.json tells of its format.</summary>
internal enum FileLook
{
    /// <summary>It is not there.</summary>
    Missing,

    /// <summary>It could not be opened or read just now, so nothing is known of its format.</summary>
    Held,

    /// <summary>It was read: it is in the format this build writes, or damaged.</summary>
    Known,

    /// <summary>It is in an older format.</summary>
    Older,

    /// <summary>It is in a newer format.</summary>
    Newer,
}

/// <summary>A file that is left as it is.</summary>
/// <param name="Look">What was found: Held, Older when no step brought it up to date, or Newer.</param>
/// <param name="Why">What is said of it to the user.</param>
/// <param name="Cause">The error behind it, for the log, or null.</param>
/// <param name="Error">For one that is Held, what refused it.</param>
internal sealed record LeftFile(FileLook Look, string Why, string? Cause = null, Exception? Error = null);

/// <summary>A file was found to be in a newer format as it was about to be written over, and was not.</summary>
internal sealed class PointingModelNewerFileException(string message) : Exception(message);

/// <summary>
/// What was asked of a model could not be done for one of its files, and nothing was changed. The message says why, to
/// follow a colon.
/// </summary>
internal sealed class PointingModelFileException(string message) : IOException(message);

/// <summary>
/// The pointing model did not start, since files of it were left as they are;
/// <see cref="PointingModelService.StorageWarning"/> has told the user. Trying again straight away would find the same.
/// </summary>
public sealed class PointingModelFilesLeftException(string message) : IOException(message);

/// <summary>
/// What the model files and frame.json share about formats (docs/specs/settings-backups.md): a file in a newer format,
/// or one that cannot be read just now and so may be, is left exactly as it is, and an older one is brought up to date
/// by the steps there are.
/// </summary>
internal static class PointingModelFormat
{
    // The name as these files have it: they are written with the names of the properties unchanged.
    private const string Property = nameof(PointingModelInfo.SchemaVersion);

    /// <summary>Tells a file's format, or that it cannot be told just now.</summary>
    /// <param name="path">The file.</param>
    /// <param name="format">The format this build writes.</param>
    /// <param name="patient">Whether to try again for about a second while another program holds the file.</param>
    /// <param name="wait">For a test: what is done in place of the wait between two tries.</param>
    /// <param name="refused">What refused the file, when it is held.</param>
    public static FileLook Look(string path, int format, bool patient, Action? wait, out Exception? refused)
    {
        using var open = Hold(path, patient, wait, out refused);
        return open is null ? refused is null ? FileLook.Missing : FileLook.Held : Told(path, format);
    }

    /// <summary>
    /// Reads a file, bringing it up to date first if it is older. When nothing is returned and the file is not left as
    /// it is, it is not there or was read and is damaged.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="what">What the file is called to the user, at the start of a sentence.</param>
    /// <param name="format">The format this build writes.</param>
    /// <param name="steps">The steps from older formats.</param>
    /// <param name="patient">Whether to try again for about a second while another program holds the file.</param>
    /// <param name="wait">For a test: what is done in place of the wait between two tries.</param>
    /// <param name="read">Reads the content, giving null when it is not sound.</param>
    /// <param name="left">Why the file is left as it is, or null when it is not.</param>
    public static T? Open<T>(
        string path, string what, int format, IReadOnlyList<ISettingsMigration> steps, bool patient, Action? wait,
        Func<string, T?> read, out LeftFile? left)
        where T : class
    {
        left = null;
        while (true)
        {
            using (var open = Hold(path, patient, wait, out var refused))
            {
                if (open is null)
                {
                    if (refused is not null)
                        left = new LeftFile(FileLook.Held, HeldNow(what), refused.Message, refused);
                    return null;
                }

                var look = Told(path, format);
                if (look == FileLook.Newer) left = new LeftFile(look, Newer(what));
                if (look != FileLook.Older) return left is null ? read(path) : null;
            }

            try
            {
                // Returns only when the file is up to date, so the next time round reads it.
                FormatSteps.BringUpToDate(path, Property, format, steps);
            }
            catch (SettingsException e)
            {
                left = new LeftFile(
                    FileLook.Older, $"{what} could not be brought up to date and is left as it is", e.Message);
                return null;
            }
        }
    }

    /// <summary>What is said of a newer file.</summary>
    public static string Newer(string what) =>
        $"{what} was written by a newer version of GS.Mounts and is left as it is";

    /// <summary>What is said of a file that cannot be read just now.</summary>
    public static string HeldNow(string what) => $"{what} could not be read just now and is left as it is";

    /// <summary>Why a file could not be read or written, to follow a colon.</summary>
    public static string Reason(string path, Exception error)
    {
        var name = Path.GetFileName(path);
        return error switch
        {
            PointingModelFileException or PointingModelNewerFileException => error.Message,
            IOException when HeldCodes.Contains(error.HResult) => $"another program holds {name}",
            _ => $"{name} could not be read or written: {error.Message}",
        };
    }

    /// <summary>Why a file that is left as it is cannot be used, to follow a colon.</summary>
    public static string Reason(string path, LeftFile left) => left switch
    {
        { Error: { } error } => Reason(path, error),
        { Look: FileLook.Newer } => Newer(Path.GetFileName(path)),
        _ => $"{Path.GetFileName(path)} could not be brought up to date and is left as it is",
    };

    // What Windows answers when another program has a file open: a sharing or lock violation, and the three of a
    // replace that could not put the old file out of the way.
    private static readonly int[] HeldCodes =
        [.. new[] { 32, 33, 1175, 1176, 1177 }.Select(code => unchecked((int)0x80070000) | code)];

    /// <summary>The line for the log of a file left for a cause, or null when there is none to tell.</summary>
    public static string? Line(string path, LeftFile left) =>
        left.Cause is { } cause ? $"file|left|file={Path.GetFileName(path)}|error={cause}" : null;

    /// <summary>
    /// Puts a file written whole to a temporary one in its place, keeping the one before as the backup. A backup that
    /// is newer, or that cannot be read just now and may be, is not written over: the one before is then not kept.
    /// While another program holds the file it is tried again for about a second: this program's own copier reads it.
    /// The file is looked at before each try, so that one which proves to be newer when it is let go is not replaced.
    /// When it cannot be done the temporary file is removed.
    /// </summary>
    /// <param name="temporary">The file written.</param>
    /// <param name="path">Where it is to be.</param>
    /// <param name="format">The format this build writes.</param>
    /// <param name="wait">For a test: what is done in place of the wait between two tries.</param>
    /// <param name="patient">Whether to try again while the file is held; otherwise it is tried once.</param>
    /// <returns>The backup that was left, so that no new one was kept, or null.</returns>
    /// <exception cref="PointingModelNewerFileException">The file there is in a newer format.</exception>
    public static LeftFile? Swap(string temporary, string path, int format, Action? wait, bool patient = true)
    {
        try
        {
            return patient ? Files.Patiently(Swapped, wait) : Swapped();
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next write takes its place.
            }

            throw;
        }

        // Looked at afresh each time: a replace that failed may have left the file under its backup's name.
        LeftFile? Swapped()
        {
            if (!File.Exists(path))
            {
                File.Move(temporary, path);
                return null;
            }

            if (Look(path, format, patient: false, null, out var refused) == FileLook.Newer)
                throw new PointingModelNewerFileException(Newer(Path.GetFileName(path)));
            if (refused is not null) throw refused;
            var backup = path + ".bak";
            var look = Look(backup, format, patient: false, null, out refused);
            if (look is not (FileLook.Newer or FileLook.Held))
            {
                File.Replace(temporary, path, backup);
                return null;
            }

            File.Move(temporary, path, overwrite: true);
            return new LeftFile(look, "", Error: refused);
        }
    }

    // Of a file that is held open here, so that Unreadable is said of its content and never of another program.
    private static FileLook Told(string path, int format) => FormatSteps.Of(path, Property, format, out _) switch
    {
        FormatOf.Newer => FileLook.Newer,
        FormatOf.Older => FileLook.Older,
        _ => FileLook.Known,
    };

    // Opens a file and reads it through. While it is open no other program can take it for itself, or write to it.
    private static FileStream? Hold(string path, bool patient, Action? wait, out Exception? refused)
    {
        refused = null;
        if (!File.Exists(path)) return null;
        try
        {
            return patient ? Files.Patiently(Opened, wait) : Opened();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            refused = e;
            return null;
        }

        FileStream Opened()
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                stream.CopyTo(Stream.Null);
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }
}
