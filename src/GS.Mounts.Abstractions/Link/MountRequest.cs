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

/// <summary>
/// One command and the rules for its reply (spec section 7.2). A request is submitted once: a copy made
/// with <c>with</c> shares <see cref="Done"/>, so build a new request instead.
/// </summary>
/// <param name="Seq">Per-slot sequence number, logged on send and receive.</param>
/// <param name="Lane">Queue to use.</param>
/// <param name="Payload">Bytes to send.</param>
/// <param name="Expect">Shape of a valid reply.</param>
/// <param name="Retry">Retry rule.</param>
/// <param name="FirstByteTimeout">Longest wait for the reply to begin.</param>
/// <param name="GapTimeout">Longest silence inside a reply.</param>
/// <param name="Kind">What the request does.</param>
public sealed record MountRequest(
    long Seq,
    Lane Lane,
    byte[] Payload,
    ResponseSpec Expect,
    RetryPolicy Retry,
    TimeSpan FirstByteTimeout,
    TimeSpan GapTimeout,
    RequestKind Kind)
{
    /// <summary>Clock timestamp when the request was queued.</summary>
    public long QueuedTicks;

    /// <summary>Clock timestamp when sending began.</summary>
    public long SendStartTicks;

    /// <summary>Clock timestamp when sending ended.</summary>
    public long SendEndTicks;

    /// <summary>Clock timestamp of the first reply byte.</summary>
    public long FirstByteTicks;

    /// <summary>Clock timestamp when the request completed.</summary>
    public long CompleteTicks;

    /// <summary>Completed by the link thread; waiters never run on that thread.</summary>
    public TaskCompletionSource<MountResponse> Done { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
