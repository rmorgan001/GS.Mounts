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

/// <summary>The result of one request.</summary>
/// <param name="Seq">Sequence number of the request.</param>
/// <param name="Status">Outcome.</param>
/// <param name="Data">Reply data without framing.</param>
/// <param name="Message">Detail for a failure.</param>
public sealed record MountResponse(long Seq, ReplyStatus Status, byte[] Data, string? Message = null)
{
    /// <summary>The data was accepted although the frame was imperfect (a read without its terminator).</summary>
    public bool Flagged { get; init; }

    /// <summary>True when a valid frame arrived.</summary>
    public bool IsOk => Status == ReplyStatus.Ok;
}
