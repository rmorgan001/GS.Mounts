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
namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// Where this run reads and writes (spec sections 14.1.2 and 11.2): the usual folders, or a developer's override
/// holding a copy of a user's data, in which case nothing of the usual data is touched.
/// </summary>
/// <param name="DataFolder">Settings and sites, or null when nothing may be read or written.</param>
/// <param name="LogFolder">Logs, or null when nothing may be written.</param>
/// <param name="SupportPath">The override in use, or null.</param>
/// <param name="Error">Why an override asked for cannot be used, or null.</param>
/// <param name="SimulateAll">Every configured mount is simulated and no settings file is changed.</param>
public sealed record DataLocation(
    string? DataFolder, string? LogFolder, string? SupportPath, string? Error, bool SimulateAll = false)
{
    /// <summary>
    /// The file in the usual data folder that holds a developer's choice for every start: the first line is the
    /// override's path, and a second line may ask for every mount to be simulated. The command line comes first.
    /// </summary>
    public const string OverrideFile = "datadir.override";

    /// <summary>An override was asked for, whether or not it can be used.</summary>
    public bool Overridden => SupportPath is not null || Error is not null;

    /// <summary>Works out where to read and write.</summary>
    /// <param name="line">The server's arguments.</param>
    /// <param name="normalData">The usual data folder, where the override file is looked for.</param>
    /// <param name="normalLogs">The usual log folder.</param>
    public static DataLocation Resolve(CommandLine line, string normalData, string normalLogs)
    {
        var asked = line.DataDirectory;
        var simulate = line.SimulateAll;
        var file = Path.Combine(normalData, OverrideFile);
        if (File.Exists(file))
        {
            try
            {
                var request = OverrideRequest.Read(file);
                simulate |= request.SimulateAll;
                // A file asking only for simulation gives no folder, and is not a bad override.
                if (asked is null && !(request.Path.Length == 0 && request.SimulateAll)) asked = request.Path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (asked is null) return Refused($"{file} could not be read: {e.Message}") with { SimulateAll = simulate };
            }
        }
        if (asked is null) return new DataLocation(normalData, normalLogs, null, null, simulate);
        return Folder(asked, normalData) with { SimulateAll = simulate };
    }

    private static DataLocation Folder(string asked, string normalData)
    {
        // As pasted from Explorer, perhaps in quotes.
        var path = asked.Trim().Trim('"').Trim();
        if (path.Length == 0) return Refused("No support data folder was given");
        if (!Path.IsPathFullyQualified(path)) return Refused($"The support data folder {path} is not a full path");
        try
        {
            path = Path.GetFullPath(path);
            if (!Directory.Exists(path)) return Refused($"The support data folder {path} does not exist");
            if (Within(path, normalData))
                return Refused($"The support data folder {path} is the server's own data folder");
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return Refused($"The support data folder {path} cannot be used: {e.Message}");
        }
        return new DataLocation(path, Path.Combine(path, "Logs"), path, null);
    }

    private static DataLocation Refused(string why) => new(null, null, null,
        why + ". Defaults are used and nothing is read or written.");

    /// <summary>A path is a folder or is inside it.</summary>
    internal static bool Within(string path, string folder)
    {
        static string Ended(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + "\\";
        return Ended(path).StartsWith(Ended(folder), StringComparison.OrdinalIgnoreCase);
    }
}
