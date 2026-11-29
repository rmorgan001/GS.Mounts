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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>Where an entry comes from, as in the GSServer Monitor.</summary>
public enum MonitorDevice
{
    /// <summary>The server itself.</summary>
    Server,
    /// <summary>A telescope: ASCOM and API calls and mount traffic.</summary>
    Telescope,
    /// <summary>A focuser, as GSServer's list has it. Nothing here is one.</summary>
    Focuser,
    /// <summary>The user interface.</summary>
    Ui
}

/// <summary>The part of the program an entry belongs to.</summary>
public enum MonitorCategory
{
    /// <summary>Anything else.</summary>
    Other,
    /// <summary>Drivers.</summary>
    Driver,
    /// <summary>The COM and API interfaces.</summary>
    Interface,
    /// <summary>Server processes.</summary>
    Server,
    /// <summary>Commands to and replies from a mount.</summary>
    Mount,
    /// <summary>Notes, as GSServer's list has them. Nothing here writes any.</summary>
    Notes,
    /// <summary>Alignment.</summary>
    Alignment
}

/// <summary>What an entry is, which decides the logs it reaches.</summary>
public enum MonitorType
{
    /// <summary>Written to the session log.</summary>
    Information,
    /// <summary>Detailed traffic, collected only while the monitor runs.</summary>
    Data,
    /// <summary>Written to the session log and raises an alert.</summary>
    Warning,
    /// <summary>Written to the error and session logs and raises an alert.</summary>
    Error,
    /// <summary>Troubleshooting detail, collected only while the monitor runs.</summary>
    Debug
}

/// <summary>One monitor entry.</summary>
/// <param name="Utc">When it happened.</param>
/// <param name="Timestamp">The same moment as a clock timestamp, for ordering.</param>
/// <param name="Index">
/// The entry's ID number, its key: it goes up by one for each entry written or shown, and is the same in every log
/// and in the live view.
/// </param>
/// <param name="Slot">Slot number, or 0 for the server.</param>
/// <param name="Device">Source.</param>
/// <param name="Category">Part of the program.</param>
/// <param name="Type">Kind.</param>
/// <param name="Thread">Managed thread that logged it.</param>
/// <param name="Method">Method or event that logged it.</param>
/// <param name="Message">Text.</param>
public sealed record MonitorEntry(
    DateTime Utc,
    long Timestamp,
    long Index,
    int Slot,
    MonitorDevice Device,
    MonitorCategory Category,
    MonitorType Type,
    int Thread,
    string Method,
    string Message);

/// <summary>One guide pulse, for the pulse chart.</summary>
/// <param name="Slot">Slot number.</param>
/// <param name="Axis">Axis pulsed.</param>
/// <param name="Utc">When it began.</param>
/// <param name="RequestedMilliseconds">Length asked for.</param>
/// <param name="ActualMilliseconds">Length achieved.</param>
/// <param name="RateDegreesPerSecond">Signed guide rate.</param>
/// <param name="Rejected">The pulse did not run as requested.</param>
public sealed record PulseEntry(
    int Slot, Axis Axis, DateTime Utc, int RequestedMilliseconds, double ActualMilliseconds,
    double RateDegreesPerSecond, bool Rejected);
