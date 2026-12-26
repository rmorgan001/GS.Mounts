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

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// What the model files and frame.json share about formats (docs/specs/settings-backups.md): a file in a newer format
/// is left exactly as it is, and an older one is brought up to date by the steps there are.
/// </summary>
internal static class PointingModelFormat
{
    // The name as these files have it: they are written with the names of the properties unchanged.
    private const string Property = nameof(PointingModelInfo.SchemaVersion);

    /// <summary>Whether a file is in a format newer than this build writes.</summary>
    public static bool IsNewer(string path, int format) =>
        FormatSteps.Of(path, Property, format, out _) == FormatOf.Newer;

    /// <summary>Whether a file is in a format this build cannot use as it is, newer or older.</summary>
    public static bool IsOther(string path, int format) =>
        FormatSteps.Of(path, Property, format, out _) is FormatOf.Newer or FormatOf.Older;

    /// <summary>
    /// Brings an older file up to date. A file that is to be left as it is, being newer or having no step that works,
    /// is told of; one that is current, damaged or missing is not.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="what">What the file is called to the user, at the start of a sentence.</param>
    /// <param name="format">The format this build writes.</param>
    /// <param name="steps">The steps from older formats.</param>
    /// <returns>Why the file is left as it is, or null when it is not.</returns>
    public static string? WhyLeft(string path, string what, int format, IReadOnlyList<ISettingsMigration> steps)
    {
        switch (FormatSteps.Of(path, Property, format, out _))
        {
            case FormatOf.Newer:
                return Newer(what);
            case FormatOf.Older:
                try
                {
                    FormatSteps.BringUpToDate(path, Property, format, steps);
                    return null;
                }
                catch (SettingsException)
                {
                    return $"{what} could not be brought up to date and is left as it is";
                }

            default:
                return null;
        }
    }

    /// <summary>What is said of a newer file.</summary>
    public static string Newer(string what) =>
        $"{what} was written by a newer version of GS.Mounts and is left as it is";

    /// <summary>
    /// Puts a file written whole to a temporary one in its place, keeping the one before as the backup. A backup in a
    /// newer format is not written over: the one before is then not kept.
    /// </summary>
    public static void Swap(string temporary, string path, int format)
    {
        if (!File.Exists(path)) File.Move(temporary, path);
        else if (IsNewer(path + ".bak", format)) File.Move(temporary, path, overwrite: true);
        else File.Replace(temporary, path, path + ".bak");
    }
}
