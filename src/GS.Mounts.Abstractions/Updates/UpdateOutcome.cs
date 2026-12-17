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

/// <summary>How the last check ended, for a page to say in its own words.</summary>
public enum UpdateOutcome
{
    /// <summary>Not checked yet, or the check is off.</summary>
    None,

    /// <summary>The running version is the newest that counts.</summary>
    UpToDate,

    /// <summary>A newer release is available; the detail is its version.</summary>
    Available,

    /// <summary>A newer release exists and was skipped; the detail is its version.</summary>
    Skipped,

    /// <summary>The check failed; the detail is why (a status code, "timeout" or a message).</summary>
    Failed
}
