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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
// The helpers for held and half-written files are the settings store's; they do not depend on what it holds.
using Files = GS.Mounts.Infrastructure.Settings.JsonStore<object>;

namespace GS.Mounts.Infrastructure.Support;

/// <summary>How a file's format compares with the one this build writes.</summary>
public enum FormatOf { Missing, Unreadable, Older, Current, Newer }

/// <summary>
/// The format number of a JSON file, and the steps that bring an older file up to date. A file with no number is in
/// format 1.
/// </summary>
public static class FormatSteps
{
    /// <summary>Tells a file's format by its number alone: nothing else in it is read into or checked.</summary>
    /// <param name="path">The file.</param>
    /// <param name="property">The top-level property that holds the number.</param>
    /// <param name="current">The format this build writes.</param>
    /// <param name="found">The file's format, or 0 if it is missing or unreadable.</param>
    public static FormatOf Of(string path, string property, int current, out int found) =>
        Read(path, property, current, null, out found, out _);

    // For a test: told each time a held file is about to be tried again, in place of the wait.
    internal static FormatOf Of(string path, string property, int current, out int found, Action wait) =>
        Read(path, property, current, wait, out found, out _);

    /// <summary>
    /// Brings an older file up to date. A file already current is left alone. The file as it was is kept beside it in
    /// its whole name followed by <c>.vN.bak</c>, where N is its format: <c>x.json.v1.bak</c>. (The settings store
    /// leaves the extension out of its own, but here two files may differ in nothing else.) The kept copy is on the
    /// disk before the file is replaced, and each of the two takes its place whole, or not at all.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="property">The top-level property that holds the number.</param>
    /// <param name="current">The format this build writes.</param>
    /// <param name="steps">The steps from older formats, each to the next.</param>
    /// <exception cref="SettingsException">
    /// The file is missing, unreadable or newer, a step is missing or failed, or the kept copy or the result could not
    /// be written. The file is as it was.
    /// </exception>
    public static void BringUpToDate(
        string path, string property, int current, IReadOnlyList<ISettingsMigration> steps)
    {
        var name = Path.GetFileName(path);
        var format = Read(path, property, current, null, out var found, out var root);
        if (format == FormatOf.Current) return;
        if (format != FormatOf.Older)
        {
            var why = format switch
            {
                FormatOf.Missing => "it is not there",
                FormatOf.Newer => $"a newer version wrote it (format {found})",
                _ => "it cannot be read"
            };
            throw new SettingsException($"{name} cannot be brought up to date: {why}");
        }

        try
        {
            // Every step is run before anything on the disk is touched.
            Migration.Run(root!, found, current, steps, name);
            root![property] = current;
        }
        catch (Exception e)
        {
            // The message of a failed step already names the file and the step.
            throw new SettingsException(e.Message, e);
        }

        var kept = $"{path}.v{found}.bak";
        var keeping = kept + ".tmp";
        var temporary = path + ".tmp";
        try
        {
            // The bytes, not File.Copy: that leaves them unflushed, and takes a read-only mark with them.
            WriteBytesThrough(keeping, Files.Patiently(() => File.ReadAllBytes(path)));
            MoveOver(keeping, kept);
            Files.WriteThrough(temporary, root);
            MoveOver(temporary, path);
        }
        catch (Exception e)
        {
            // Whatever went wrong, the file has not been replaced: that is the last thing done.
            throw new SettingsException($"{name} could not be brought up to date: {e.Message}", e);
        }
        finally
        {
            Discard(keeping);
            Discard(temporary);
        }
    }

    private static void WriteBytesThrough(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Puts a file in the place of another, or where there is none, trying for about a second: Windows replaces no file
    /// that any program has open, however it shares it.
    /// </summary>
    /// <param name="from">The file, which is written whole.</param>
    /// <param name="to">The full path it is to have.</param>
    /// <param name="wait">For a test: what is done in place of the wait between two tries.</param>
    /// <exception cref="IOException">It could not be done, and neither file has changed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, as when another program has the file open.</exception>
    public static void MoveOver(string from, string to, Action? wait = null) =>
        Files.Patiently(() =>
        {
            File.Move(from, to, overwrite: true);
            return true;
        }, wait);

    private static FormatOf Read(
        string path, string property, int current, Action? wait, out int found, out JsonObject? root)
    {
        found = 0;
        root = null;
        if (!File.Exists(path)) return FormatOf.Missing;
        var number = 1;
        try
        {
            var text = Files.Patiently(() => File.ReadAllText(path), wait);
            root = JsonNode.Parse(text) as JsonObject;
            if (root is null) return FormatOf.Unreadable;
            // A name given twice at the top shows itself here, as an ArgumentException.
            if (root.TryGetPropertyValue(property, out var node)
                && !(node is JsonValue value && value.TryGetValue(out number) && number >= 1))
                return FormatOf.Unreadable;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return FormatOf.Unreadable;
        }

        found = number;
        return number < current ? FormatOf.Older : number > current ? FormatOf.Newer : FormatOf.Current;
    }

    // Gone already when the write succeeded. A failure here must not hide the one that is being reported.
    private static void Discard(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
