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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A healthy mount at work must not be coloured for working.</summary>
public sealed class HealthGuidingTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    // An acceptance test on real time, and left as one. Sixty guide pulses are sent a tenth of a second apart, as a
    // guiding program sends them, to the simulator polled as the server polls it. The link measures how long each
    // waited for its turn, and the check holds the longest against the polls it waited behind: its red limit is what
    // the test is held to. A computer so busy that a pulse does wait three polls is rightly red, and no state can be
    // waited for instead. The delay in the loop paces the pulses; nothing is read after it.
    [Fact]
    [Trait("Category", "Slow")]
    public async Task Guiding_and_stopping_do_not_turn_the_pulse_latency_check_red()
    {
        var session = _h.Slots[1];
        session.Connect(MountPanel.Client);
        var panel = new MountPanel(session, _h.Settings, new PulseHistory(), monitor: _h.Monitor);
        panel.SetTracking(true);

        for (var i = 0; i < 60; i++)
        {
            panel.PulseGuide(i % 2 == 0 ? GuideDirection.North : GuideDirection.East, 40, null);
            await Task.Delay(97);
        }
        panel.EmergencyStop();
        panel.Abort();
        // The stops are only queued. What is asked through the link after them is answered when they have been sent:
        // by then the link has counted how long each waited, if it counts that at all.
        SessionHarness.AskThrough(session.Mount);

        var health = ((MountHealthService)session.Health).Evaluate();
        var latency = health.Checks.Single(c => c.Name == HealthCheckNames.PulseLatency);

        // Not Red. Amber can truthfully show now and then, when a pulse waits behind a poll and another pulse.
        latency.Status.ShouldNotBe(HealthStatus.Error, $"{latency.Explanation}: {latency.Value}");
    }
}
