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
namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>The pointing model's folder as a whole: one folder per mount, and what was deleted kept apart.</summary>
public static class PointingModelFolders
{
    /// <summary>Where what was deleted is kept, inside the model folder.</summary>
    public const string DeletedName = "deleted";

    /// <summary>
    /// Delete all points (spec section 11.4): moves every mount's folder, with everything in it, into deleted\ under the time it was
    /// deleted at, so that nothing is destroyed. Folders with nothing in them are left, and so is what was deleted before.
    /// </summary>
    /// <param name="root">The model folder, which holds a folder for each mount.</param>
    /// <param name="now">The time to name the deletion by, in the zone it is to be read in.</param>
    /// <returns>How many mounts' folders were moved.</returns>
    /// <exception cref="IOException">A folder could not be moved; the ones before it have been.</exception>
    public static int DeleteAll(string root, DateTimeOffset now)
    {
        if (!Directory.Exists(root)) return 0;
        var mounts = Directory.GetDirectories(root)
            .Where(d => !string.Equals(Path.GetFileName(d), DeletedName, StringComparison.OrdinalIgnoreCase))
            .Where(d => Directory.EnumerateFileSystemEntries(d).Any())
            .ToList();
        if (mounts.Count == 0) return 0;
        var stamp = now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var target = Path.Combine(root, DeletedName, stamp);
        // Two deletions in one second keep both.
        for (var n = 2; Directory.Exists(target); n++) target = Path.Combine(root, DeletedName, $"{stamp}-{n}");
        Directory.CreateDirectory(target);
        foreach (var mount in mounts) Directory.Move(mount, Path.Combine(target, Path.GetFileName(mount)));
        return mounts.Count;
    }
}
