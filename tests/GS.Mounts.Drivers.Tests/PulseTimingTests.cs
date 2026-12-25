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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;
using Xunit.Abstractions;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The Milestone 1 pulse target on the real clock: +/-2 ms at 115200 baud while the mount is polled.
/// The median is held to the target; single pulses get room for a loaded build machine, and more of it on a shared
/// CI runner (owner, 2026-11-30).
/// </summary>
[Collection(RealClockCollection.Name)]
public sealed class PulseTimingTests(ITestOutputHelper output)
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    [Fact]
    public async Task Pulses_have_the_requested_length_while_polling()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var settings = new SimulatorSettings();
        var controller = new VirtualController(clock, settings);
        var transport = new SimulatedTransport(controller, settings, clock, waiter, seed: 1);
        var driver = new SimulatorDriver();
        using var link = new MountLink(1, transport, clock, new NoLog(), new TransportClaims());
        link.Start();
        driver.Attach(link, new SlotSettings { Slot = 1, DriverId = "Simulator" }, clock);
        driver.Initialize(CancellationToken.None);
        using var ra = new PulseWorker(Axis.Axis1, driver, link, clock, waiter, settings.WireTime, () => 0);
        using var dec = new PulseWorker(Axis.Axis2, driver, link, clock, waiter, settings.WireTime, () => 0);
        using var stop = new CancellationTokenSource();
        var polling = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var requests = driver.BuildPoll();
                foreach (var request in requests) link.Submit(request);
                await requests[^1].Done.Task;
            }
        });

        var errors = new List<double>();
        for (var i = 0; i < 30; i++)
        {
            var milliseconds = 40 + i * 3;
            ra.Pulse(0.002, milliseconds);
            dec.Pulse(0.002, milliseconds + 5);
            foreach (var worker in new[] { ra, dec })
            {
                worker.Idle.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
                var record = worker.LastPulse!;
                errors.Add(record.ActualMilliseconds - record.RequestedMilliseconds);
            }
        }
        await stop.CancelAsync();
        await polling;

        var sorted = errors.Select(Math.Abs).Order().ToArray();
        output.WriteLine($"pulse error ms: median {sorted[sorted.Length / 2]:F3}, " +
                         $"95th {sorted[(int)(sorted.Length * 0.95)]:F3}, worst {sorted[^1]:F3}; " +
                         $"express wait max {link.Statistics.Express.MaximumQueueWait.TotalMilliseconds:F3}, " +
                         $"average {link.Statistics.Express.AverageQueueWait.TotalMilliseconds:F3}");
        sorted[sorted.Length / 2].ShouldBeLessThan(2.0);
        // GitHub and most build services set CI. A shared runner's processors are not the test's alone.
        var onCi = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
        sorted[(int)(sorted.Length * 0.95)].ShouldBeLessThan(onCi ? 20.0 : 5.0);
        // What the mount actually did matches what was recorded.
        var expected = 0.002 * Enumerable.Range(0, 30).Sum(i => 40 + i * 3) / 1000.0;
        var moved = double.Parse(controller.Execute("degrees|1", clock.GetTimestamp())[1..],
            System.Globalization.CultureInfo.InvariantCulture);
        moved.ShouldBe(expected, 0.002 * 0.002 * 30);
    }
}