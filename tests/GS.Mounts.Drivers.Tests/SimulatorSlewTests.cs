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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;
using Xunit.Abstractions;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A real slew through planner, driver, link and simulator on the real clock.</summary>
public sealed class SimulatorSlewTests(ITestOutputHelper output)
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    [Fact]
    public void A_slew_ends_on_the_moving_target()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var settings = new SimulatorSettings();
        var transport = new SimulatedTransport(new VirtualController(clock, settings), settings, clock, waiter, seed: 1);
        var driver = new SimulatorDriver();
        using var link = new MountLink(1, transport, clock, new NoLog(), new TransportClaims());
        link.Start();
        driver.Attach(link, new SlotSettings { Slot = 1, DriverId = "Simulator" }, clock);
        driver.Initialize(CancellationToken.None);
        var geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5));
        double Lst(DateTime utc) => SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), 0);
        // The last position read, and when the mount measured it: as the command arrived.
        (AxisPosition At, DateTime Utc) last = default;
        AxisPosition Read()
        {
            var requests = driver.BuildPoll();
            foreach (var request in requests) link.Submit(request);
            var poll = driver.ParsePoll(requests.Select(r => r.Done.Task.GetAwaiter().GetResult()).ToArray());
            var wire = settings.WireTime(requests[0].Payload.Length);
            var measured = requests[0].SendEndTicks + (long)(wire.TotalSeconds * clock.TimestampFrequency);
            last = (new(poll.Axis1.Degrees, poll.Axis2.Degrees), clock.ToUtc(measured));
            return last.At;
        }
        var planner = new SlewPlanner(driver, Read, clock,
            (delay, token) => !token.WaitHandle.WaitOne(delay), new SlewOptions { InitialLead = TimeSpan.FromMilliseconds(200) });

        // The planner aims ahead by the time its last correction took, on the real clock, and the sky moves 15
        // arcseconds a second: a computer too busy to keep that time ends off the target. It is given another go, at
        // a target as far away again; a planner that did not follow the target would miss every time.
        var shown = false;
        for (var go = 1; go <= 5 && !shown; go++)
        {
            // About 3 degrees from where the mount is: it starts at hour angle 0, declination 0.
            var away = go % 2 == 1;
            var target = new EquatorialCoordinates(
                Angles.Normalize24(Lst(clock.GetUtcNow().UtcDateTime) - (away ? 0.2 : 0)), away ? 3 : 0);

            var result = planner.Run(SlewGoal.Equatorial(geometry, target, Lst, null, false), CancellationToken.None);

            // Against the sky as it stood at the planner's last look: the mount stands still from then on, and how
            // long this thread then waited to be told so is no part of the slew.
            var (ended, utc) = last;
            var actual = geometry.ToEquatorial(geometry.MountToApp(ended), Lst(utc));
            var raError = Angles.Normalize12(actual.RightAscensionHours - target.RightAscensionHours) * 15 * 3600;
            var decError = (actual.DeclinationDegrees - target.DeclinationDegrees) * 3600;
            output.WriteLine($"go {go}: corrections {result.Corrections}, error RA {raError:F1}\" Dec {decError:F1}\"");
            var rest = Read();
            rest.Axis1Degrees.ShouldBe(ended.Axis1Degrees, 1e-4, "the mount was still moving when the slew ended");
            rest.Axis2Degrees.ShouldBe(ended.Axis2Degrees, 1e-4, "the mount was still moving when the slew ended");
            shown = result.OnTarget && Math.Abs(decError) < 5 && Math.Abs(raError) < 30;
        }

        shown.ShouldBeTrue("no slew ended on its target");
    }
}