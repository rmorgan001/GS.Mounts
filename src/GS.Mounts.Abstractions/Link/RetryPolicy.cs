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

/// <summary>How many times the link may send a request again after a failure (spec section 7.5).</summary>
/// <param name="MaxRetries">Retries after the first attempt.</param>
public sealed record RetryPolicy(int MaxRetries)
{
    /// <summary>Send once. Used by polls and motion commands.</summary>
    public static RetryPolicy None { get; } = new(0);
}
