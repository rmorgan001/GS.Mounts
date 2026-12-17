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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>The daily check for a newer release (docs/specs/update-check.md).</summary>
public sealed record UpdateSettings
{
    /// <summary>The program asks GitHub once a day. Off: nothing is asked and nothing is shown.</summary>
    public bool CheckDaily { get; init; } = true;

    /// <summary>Betas and release candidates count as newer. Every build is a pre-release until it is promoted by hand.</summary>
    public bool IncludePreReleases { get; init; }
}
