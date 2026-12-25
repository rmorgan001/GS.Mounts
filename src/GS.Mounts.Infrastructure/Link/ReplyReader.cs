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
using GS.Mounts.Abstractions.Timing;

namespace GS.Mounts.Infrastructure.Link;

/// <summary>Reads and validates one reply (spec section 7.3).</summary>
internal sealed class ReplyReader(ITransport transport, IMountClock clock, int maximumDataLength)
{
    private readonly byte[] _buffer = new byte[256];

    internal readonly record struct Reply(
        ReplyStatus Status, byte[] Data, byte[] Raw, bool Flagged = false, bool Abandoned = false);

    // How often a wait that may be given up looks for a reason to.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(5);

    /// <param name="request">What was sent.</param>
    /// <param name="abandon">Asked while the reply is awaited; true gives the wait up. Null waits to the end.</param>
    /// <param name="firstByte">How long to wait for the reply to begin.</param>
    internal Reply Read(MountRequest request, TimeSpan firstByte, Func<bool>? abandon = null)
    {
        var spec = request.Expect;
        var raw = new List<byte>();
        var data = new List<byte>();
        var started = spec.StartBytes.Length == 0;
        var isError = false;
        var graceUsed = false;
        var limit = spec.DataLength ?? maximumDataLength;
        var deadline = After(request.SendEndTicks, firstByte);

        Reply Result(ReplyStatus status, bool flagged = false) => new(status, [.. data], [.. raw], flagged);

        while (true)
        {
            var remaining = clock.GetElapsedTime(clock.GetTimestamp(), deadline);
            if (abandon is not null)
            {
                if (abandon()) return new Reply(ReplyStatus.NoReply, [], [.. raw], Abandoned: true);
                if (remaining > Look) remaining = Look;
            }
            // A thread kept from running finds its wait over before it has looked. What came meanwhile is waiting, and
            // is taken before the wait is given up. Nothing is waited for, so a silent line is given up as soon as it
            // was; and bytes that are no part of a reply do not keep a wait that is over going.
            var overdue = remaining <= TimeSpan.Zero;
            var count = !overdue ? transport.Read(_buffer, remaining)
                : transport.BytesToRead > 0 ? transport.Read(_buffer, TimeSpan.Zero) : 0;
            if (overdue && count > 0 && !_buffer.AsSpan(0, count).ContainsAnyExcept((byte)0)) count = 0;
            if (count == 0)
            {
                // A read may return early without data; only the deadline ends the wait.
                if (clock.GetTimestamp() < deadline) continue;
                if (raw.Count == 0) return Result(ReplyStatus.NoReply);
                var complete = started && spec.DataLength == data.Count && Allowed(spec, data);
                if (!complete) return Result(ReplyStatus.Partial);
                if (!graceUsed)
                {
                    graceUsed = true;
                    deadline = After(clock.GetTimestamp(), request.GapTimeout);
                    continue;
                }
                var readOnly = request.Kind is RequestKind.Query or RequestKind.Poll;
                return readOnly ? Result(ReplyStatus.Ok, flagged: true) : Result(ReplyStatus.MissingTerminator);
            }

            for (var i = 0; i < count; i++)
            {
                var value = _buffer[i];
                if (value == 0) continue;
                if (raw.Count == 0) request.FirstByteTicks = clock.GetTimestamp();
                raw.Add(value);

                if (!started)
                {
                    if (spec.StartBytes.AsSpan().Contains(value))
                    {
                        started = true;
                        isError = value == spec.ErrorPrefix;
                    }
                    else if (!spec.TolerateEcho) return Result(ReplyStatus.BadChars);
                    else if (raw.Count > maximumDataLength) return Result(ReplyStatus.Overrun);
                }
                else if (value == spec.Terminator)
                {
                    if (HasMore(i + 1, count, raw)) return Result(ReplyStatus.Overrun);
                    if (isError) return Result(ReplyStatus.DeviceError);
                    if (spec.DataLength is { } length && data.Count != length) return Result(ReplyStatus.BadLength);
                    return Result(Allowed(spec, data) ? ReplyStatus.Ok : ReplyStatus.BadChars);
                }
                else
                {
                    data.Add(value);
                    if (data.Count > (isError ? maximumDataLength : limit)) return Result(ReplyStatus.Overrun);
                }
            }
            if (raw.Count > 0) deadline = After(clock.GetTimestamp(), request.GapTimeout);
        }
    }

    private bool HasMore(int from, int count, List<byte> raw)
    {
        var more = false;
        for (var i = from; i < count; i++)
        {
            if (_buffer[i] == 0) continue;
            raw.Add(_buffer[i]);
            more = true;
        }
        return more;
    }

    private static bool Allowed(ResponseSpec spec, List<byte> data) =>
        spec.AllowedCharacters is null || data.TrueForAll(b => spec.AllowedCharacters.Contains((char)b));

    private long After(long timestamp, TimeSpan delay) =>
        timestamp + (long)(delay.TotalSeconds * clock.TimestampFrequency);
}
