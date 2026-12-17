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
namespace GS.Mounts.Abstractions.Updates;

/// <summary>A release on GitHub, as the check keeps it.</summary>
/// <param name="Tag">The release's tag, as published.</param>
/// <param name="Version">The tag without a leading <c>v</c>, a SemVer 2.0 version.</param>
/// <param name="IsPreRelease">GitHub marks it a pre-release.</param>
/// <param name="PublishedAt">When it was published.</param>
/// <param name="HtmlUrl">Its page on GitHub.</param>
/// <param name="Name">Its title.</param>
/// <param name="Notes">Its notes, as received: text, never shown as HTML.</param>
/// <param name="InstallerName">The first asset that ends in <c>.exe</c>: named, never downloaded.</param>
public sealed record UpdateRelease(
    string Tag, string Version, bool IsPreRelease, DateTimeOffset? PublishedAt, string HtmlUrl, string Name, string Notes,
    string? InstallerName);
