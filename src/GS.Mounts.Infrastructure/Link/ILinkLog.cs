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
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>What happened on a link.</summary>
public enum LinkEvent
{
    /// <summary>A request was written.</summary>
    Sent,
    /// <summary>A request completed.</summary>
    Completed,
    /// <summary>Bytes arrived after their request had failed.</summary>
    LateReply,
    /// <summary>Unread bytes were thrown away to recover.</summary>
    Drained,
    /// <summary>A lane's queue became deep or its wait long.</summary>
    LaneSlow,
    /// <summary>A slow lane returned to normal.</summary>
    LaneRecovered,
    /// <summary>The line could not be got back and the mount is given up; the bytes hold the reason as text.</summary>
    ReopenFailed,
    /// <summary>One try at reopening the line failed and another follows; the bytes hold the reason as text.</summary>
    ReopenAttempt,
    /// <summary>A state listener threw; the bytes hold the reason as text.</summary>
    ListenerFailed,
    /// <summary>One round of stopping a mount over a failing line; the bytes say how it went.</summary>
    SafeStop,
    /// <summary>The line is given up on but the mount has not confirmed that it is at rest.</summary>
    StopUnconfirmed,
    /// <summary>How fast each read has been answered; the bytes hold the figures as text.</summary>
    Summary
}

/// <summary>One hot-path log record.</summary>
/// <param name="Slot">Slot number.</param>
/// <param name="Event">What happened.</param>
/// <param name="Seq">Request the record belongs to; 0 if none.</param>
/// <param name="Kind">Kind of that request.</param>
/// <param name="Status">Outcome, for a completion.</param>
/// <param name="Timestamp">Clock timestamp of the event.</param>
/// <param name="Elapsed">Round trip for a completion; delay for a late reply.</param>
/// <param name="Bytes">Bytes sent, received or discarded.</param>
/// <param name="Request">What a completed request sent, which the log writes beside its reply.</param>
public readonly record struct LinkLogEntry(
    int Slot,
    LinkEvent Event,
    long Seq,
    RequestKind Kind,
    ReplyStatus Status,
    long Timestamp,
    TimeSpan Elapsed,
    byte[] Bytes,
    byte[]? Request = null);

/// <summary>Receives hot-path records. Implementations must return at once and never block.</summary>
public interface ILinkLog
{
    /// <summary>Queues a record.</summary>
    void Add(in LinkLogEntry entry);
}
