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

/// <summary>Counters for one lane (spec section 7.7).</summary>
/// <param name="AverageQueueWait">Mean time from queuing to sending.</param>
/// <param name="MaximumQueueWait">Longest time from queuing to sending.</param>
/// <param name="AverageRoundTrip">Mean time from sending to completion.</param>
/// <param name="Percentile95RoundTrip">95th percentile round trip.</param>
/// <param name="MaximumRoundTrip">Longest round trip.</param>
/// <param name="Timeouts">Requests with no reply in time.</param>
/// <param name="Resyncs">Times the line was drained to recover.</param>
/// <param name="Retries">Requests sent again.</param>
/// <param name="LateReplies">Replies that arrived after their request had failed.</param>
public sealed record LaneStatistics(
    TimeSpan AverageQueueWait,
    TimeSpan MaximumQueueWait,
    TimeSpan AverageRoundTrip,
    TimeSpan Percentile95RoundTrip,
    TimeSpan MaximumRoundTrip,
    long Timeouts,
    long Resyncs,
    long Retries,
    long LateReplies);

/// <summary>Counters for both lanes of a link.</summary>
/// <param name="Express">Express lane.</param>
/// <param name="Normal">Normal lane.</param>
public sealed record LinkStatistics(LaneStatistics Express, LaneStatistics Normal);

/// <summary>The figures of both lanes over the last five minutes.</summary>
/// <param name="Percentile95RoundTrip">95th percentile round trip, or null with none.</param>
/// <param name="AverageRoundTrip">Mean round trip, or null with none.</param>
/// <param name="MaximumExpressWait">Longest a pulse waited in the Express lane, or null with no pulse.</param>
/// <param name="Requests">Requests sent, retries not counted.</param>
/// <param name="Timeouts">Replies not had in time.</param>
/// <param name="Resyncs">Times the line was drained to recover.</param>
/// <param name="LateReplies">Replies that came after their request had failed.</param>
/// <param name="ExpectedRoundTrip">The round trip expected of the transport before any is measured.</param>
public sealed record LinkWindow(
    TimeSpan? Percentile95RoundTrip, TimeSpan? AverageRoundTrip, TimeSpan? MaximumExpressWait, long Requests,
    long Timeouts, long Resyncs, long LateReplies, TimeSpan ExpectedRoundTrip)
{
    /// <summary>The longest a whole poll took, first command to last reply, or null with none.</summary>
    public TimeSpan? LongestPoll { get; init; }
}
