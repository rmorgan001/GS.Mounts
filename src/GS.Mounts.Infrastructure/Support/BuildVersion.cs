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

namespace GS.Mounts.Infrastructure.Support;

/// <summary>A version of this program, as the settings kept for each version are named and compared.</summary>
/// <param name="Major">The first number.</param>
/// <param name="Minor">The second number.</param>
/// <param name="Patch">The third number.</param>
/// <param name="Development">A Debug build: newer than the release of the same numbers, older than the next.</param>
public readonly record struct BuildVersion(int Major, int Minor, int Patch, bool Development = false)
    : IComparable<BuildVersion>
{
    private const string FolderPrefix = "GSMounts-";
    private const string DevelopmentSuffix = "-dev";

    /// <summary>The name of the folder that holds this version's settings.</summary>
    public string FolderName => FolderPrefix + ToString();

    /// <summary>Reads three numbers joined by dots, with "-dev" after them for a Debug build.</summary>
    /// <param name="text">The text; anything more or less than a version is refused.</param>
    /// <param name="version">The version read, or 0.0.0 if there is none.</param>
    public static bool TryParse(string? text, out BuildVersion version)
    {
        version = default;
        if (text is null)
            return false;
        var development = text.EndsWith(DevelopmentSuffix, StringComparison.Ordinal);
        var parts = (development ? text[..^DevelopmentSuffix.Length] : text).Split('.');
        if (parts.Length != 3 || !TryNumber(parts[0], out var major) || !TryNumber(parts[1], out var minor)
            || !TryNumber(parts[2], out var patch))
            return false;
        version = new BuildVersion(major, minor, patch, development);
        return true;
    }

    /// <summary>Reads the version a folder is named for.</summary>
    /// <param name="name">The folder's name, without its path. The case of "GSMounts-" does not matter.</param>
    /// <param name="version">The version read, or 0.0.0 if there is none.</param>
    public static bool TryFromFolderName(string? name, out BuildVersion version)
    {
        version = default;
        return name is not null && name.StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase)
            && TryParse(name[FolderPrefix.Length..], out version);
    }

    /// <summary>The version of a built program.</summary>
    /// <param name="assembly">The assembly's version; null counts as 0.0.0.</param>
    /// <param name="debugBuild">True for a Debug build.</param>
    public static BuildVersion Of(Version? assembly, bool debugBuild) =>
        new(assembly?.Major ?? 0, assembly?.Minor ?? 0, Math.Max(assembly?.Build ?? 0, 0), debugBuild);

    /// <summary>The version as text, as <see cref="TryParse"/> reads it.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Major}.{Minor}.{Patch}{(Development ? DevelopmentSuffix : "")}");

    /// <summary>Orders by the three numbers, then a release before its development build.</summary>
    /// <param name="other">The version to compare with.</param>
    public int CompareTo(BuildVersion other) =>
        (Major, Minor, Patch, Development).CompareTo((other.Major, other.Minor, other.Patch, other.Development));

    /// <summary>True if the left version is older.</summary>
    public static bool operator <(BuildVersion left, BuildVersion right) => left.CompareTo(right) < 0;

    /// <summary>True if the left version is newer.</summary>
    public static bool operator >(BuildVersion left, BuildVersion right) => left.CompareTo(right) > 0;

    /// <summary>True if the left version is older or the same.</summary>
    public static bool operator <=(BuildVersion left, BuildVersion right) => left.CompareTo(right) <= 0;

    /// <summary>True if the left version is newer or the same.</summary>
    public static bool operator >=(BuildVersion left, BuildVersion right) => left.CompareTo(right) >= 0;

    private static bool TryNumber(string text, out int number) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number)
        && (text.Length == 1 || text[0] != '0'); // no leading zero: one version has one folder name
}
