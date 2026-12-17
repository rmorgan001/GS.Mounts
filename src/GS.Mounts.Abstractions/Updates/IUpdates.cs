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

/// <summary>The check for a newer release, as the pages use it (docs/specs/update-check.md).</summary>
public interface IUpdates
{
    /// <summary>What it has found.</summary>
    UpdateState State { get; }

    /// <summary>Asks GitHub now, whatever the day's limit, and updates <see cref="State"/>.</summary>
    Task CheckNowAsync();

    /// <summary>Hides the release now available until a newer one is published.</summary>
    void Skip();

    /// <summary>Forgets the skipped version.</summary>
    void ClearSkip();
}
