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
namespace GS.Mounts.Abstractions.Link;

/// <summary>The two first-in, first-out queues of a link (spec section 7.1).</summary>
public enum Lane
{
    /// <summary>Guide pulses and stops; always served first.</summary>
    Express,
    /// <summary>Everything else.</summary>
    Normal
}

/// <summary>What a request does, which decides how a failure is handled.</summary>
public enum RequestKind
{
    /// <summary>Position poll; never retried.</summary>
    Poll,
    /// <summary>Reads a value.</summary>
    Query,
    /// <summary>Sets a value.</summary>
    Set,
    /// <summary>Starts or changes motion; never retried blindly.</summary>
    Motion,
    /// <summary>Part of a guide pulse.</summary>
    Pulse,
    /// <summary>Stops motion.</summary>
    Stop,
    /// <summary>Raw command from the mount API.</summary>
    Raw
}

/// <summary>Outcome of reading a reply (spec section 7.3).</summary>
public enum ReplyStatus
{
    /// <summary>A valid frame.</summary>
    Ok,
    /// <summary>The mount answered with a protocol error.</summary>
    DeviceError,
    /// <summary>Nothing arrived.</summary>
    NoReply,
    /// <summary>The frame was complete apart from its terminator.</summary>
    MissingTerminator,
    /// <summary>Some bytes arrived, then silence.</summary>
    Partial,
    /// <summary>More bytes than a frame allows.</summary>
    Overrun,
    /// <summary>The data had the wrong length.</summary>
    BadLength,
    /// <summary>The data held characters that are not allowed.</summary>
    BadChars
}
