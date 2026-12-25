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

/// <summary>Tuning of one link (spec sections 7 and 8).</summary>
public sealed record MountLinkOptions
{
    /// <summary>Consecutive failures that mark the link degraded.</summary>
    public int DegradedAfter { get; init; } = 3;

    /// <summary>Consecutive failures that stop the mount and reopen the transport.</summary>
    public int FaultAfter { get; init; } = 10;

    /// <summary>How many times a recovery tries to stop the mount over a reopened transport before it gives the mount up.</summary>
    public int ReopenAttempts { get; init; } = 3;

    /// <summary>Wait before the second attempt; each later one waits twice as long as the one before.</summary>
    public TimeSpan ReopenDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Recoveries within <see cref="RecoveryWindow"/> after which the link has failed for good: a line that keeps
    /// failing again after each reopen is not coming back, so the slot is disconnected rather than reopened for ever.
    /// </summary>
    public int MaximumRecoveries { get; init; } = 5;

    /// <summary>The period over which <see cref="MaximumRecoveries"/> is counted.</summary>
    public TimeSpan RecoveryWindow { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Longest silence the drain after a failure waits for.</summary>
    public TimeSpan MaximumQuiet { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Silence that must follow the first reply taken after a failure before it is believed to be the only one.
    /// </summary>
    public TimeSpan SecondReplyWait { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Longest the drain reads from a line that never goes quiet.</summary>
    public TimeSpan MaximumDrain { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Round trip assumed for a normal request before any has been measured.</summary>
    public TimeSpan InitialRoundTrip { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>How long after its due time an express reservation is ignored.</summary>
    public TimeSpan ReservationExpiry { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Longest reply, in data bytes, when a request gives no exact length.</summary>
    public int MaximumDataLength { get; init; } = 256;

    /// <summary>
    /// The least a read is waited for once the mount's own speed is known: twice its slowest recent answers, but no
    /// less than this and no more than the request asks. Null waits as long as each request asks.
    /// </summary>
    public TimeSpan? ReplyWaitFloor { get; init; }

    /// <summary>How often the log is told how fast each read is answered; null never.</summary>
    public TimeSpan? SummaryInterval { get; init; }

    /// <summary>
    /// More for the summary line, such as the guide pulse timings, starting with a bar; null or empty adds nothing.
    /// Called on the link thread, so it must not block.
    /// </summary>
    public Func<string?>? SummaryExtra { get; init; }

    /// <summary>Submits the driver's emergency stop when the link faults. Called on the link thread.</summary>
    public Action? EmergencyStop { get; init; }

    /// <summary>
    /// How a recovery makes sure of the mount. Without it, a stop the mount accepts is taken to have stopped it.
    /// </summary>
    public IStopSafety? Safety { get; init; }

    /// <summary>The wait before each round of stops on the line that failed; one round for each.</summary>
    public IReadOnlyList<TimeSpan> SafeStopDelays { get; init; } =
    [
        TimeSpan.Zero, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500)
    ];

    /// <summary>
    /// The longest a link being closed waits for a recovery under way, so that a mount being stopped over a line being
    /// reopened is not abandoned half way.
    /// </summary>
    public TimeSpan LongestRecovery { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The wait between rounds once the line is given up with the mount not confirmed at rest.</summary>
    public TimeSpan UnconfirmedStopInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a reply to a read may be overdue before a waiting stop stops waiting for it.
    /// </summary>
    public TimeSpan PreemptAfter { get; init; } = TimeSpan.FromMilliseconds(50);
}
