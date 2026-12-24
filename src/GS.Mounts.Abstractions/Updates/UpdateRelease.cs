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
/// <param name="Version">The version the tag gives, as NuGet writes it: <c>0.1.4</c> for the tag <c>v0.1.04</c>.</param>
/// <param name="IsPreRelease">GitHub marks it a pre-release, or its version has a pre-release label.</param>
/// <param name="PublishedAt">When it was published.</param>
/// <param name="HtmlUrl">Its page on GitHub.</param>
/// <param name="Name">Its title.</param>
/// <param name="Notes">Its notes, as received: text, never shown as HTML.</param>
/// <param name="InstallerName">The first asset that ends in <c>.exe</c>: named, never downloaded.</param>
public sealed record UpdateRelease(
    string Tag, string Version, bool IsPreRelease, DateTimeOffset? PublishedAt, string HtmlUrl, string Name, string Notes,
    string? InstallerName)
{
    /// <summary>The repository on GitHub whose releases these are: owner and name.</summary>
    public const string Repository = "rmorgan001/GS.Mounts";

    /// <summary>The release's page, when it is a page of <see cref="Repository"/> on GitHub; otherwise null, and
    /// whatever else the network sent is not made a link.</summary>
    public string? Page() =>
        Uri.TryCreate(HtmlUrl, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps
        && page.Host is "github.com" or "www.github.com"
        // The path as it will be followed, with any ".." already taken out of it.
        && page.AbsolutePath.StartsWith($"/{Repository}/", StringComparison.OrdinalIgnoreCase)
            ? page.AbsoluteUri
            : null;
}
