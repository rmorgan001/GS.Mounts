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
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>
/// The messages on a mount's own pages: which levels of notice pop up in the corner, and how long a message at the foot
/// stays. The badge there counts the mount's own notices at every level, and the Notices page and the menu keep every
/// notice (notices spec, "On a mount's pages").
/// </summary>
public sealed record PageNoticeSettings
{
    /// <summary>Safety stops show.</summary>
    public bool Critical { get; init; } = true;

    /// <summary>Failures show.</summary>
    public bool Error { get; init; } = true;

    /// <summary>Warnings show.</summary>
    public bool Warning { get; init; }

    /// <summary>
    /// The seconds after which a message at the foot of these pages, saying something was done or why it was not, goes
    /// by itself; 0 keeps it until it is closed.
    /// </summary>
    public int CloseAfterSeconds { get; init; } = 15;

    /// <summary>Whether a notice of a level pops up. Information never does.</summary>
    /// <param name="severity">The notice's level.</param>
    public bool Shows(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Critical => Critical,
        AlertSeverity.Error => Error,
        AlertSeverity.Warning => Warning,
        _ => false,
    };
}
