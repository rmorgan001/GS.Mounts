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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>The server's clock.</summary>
/// <param name="Utc">The time the server stamps on its logs and uses for the sky.</param>
/// <param name="Offset">How far that is from the Windows clock.</param>
public sealed record ClockStatus(DateTime Utc, TimeSpan Offset);

/// <summary>What the server settings page reads and saves.</summary>
public interface IServerSetup
{
    /// <summary>The saved settings.</summary>
    ServerSettings Get();

    /// <summary>Saves them. A refusal is thrown, with a message fit to show.</summary>
    void Save(ServerSettings settings);

    /// <summary>The port the server is listening on, which a saved port replaces at the next start.</summary>
    int ListeningPort { get; }

    /// <summary>The clock now.</summary>
    ClockStatus Clock();
}
