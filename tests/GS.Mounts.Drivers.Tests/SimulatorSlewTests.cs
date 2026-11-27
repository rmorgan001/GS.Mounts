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
        AxisPosition Read()
        {
            var requests = driver.BuildPoll();
            foreach (var request in requests) link.Submit(request);
            var poll = driver.ParsePoll(requests.Select(r => r.Done.Task.GetAwaiter().GetResult()).ToArray());
            return new(poll.Axis1.Degrees, poll.Axis2.Degrees);
        }
        // About 3 degrees from the starting position (hour angle 0, declination 0).
        var target = new EquatorialCoordinates(
            Angles.Normalize24(Lst(clock.GetUtcNow().UtcDateTime) - 0.2), 3);
        var planner = new SlewPlanner(driver, Read, clock,
            (delay, token) => !token.WaitHandle.WaitOne(delay), new SlewOptions { InitialLead = TimeSpan.FromMilliseconds(200) });

        var result = planner.Run(SlewGoal.Equatorial(geometry, target, Lst, null, false), CancellationToken.None);

        var actual = geometry.ToEquatorial(geometry.MountToApp(Read()), Lst(clock.GetUtcNow().UtcDateTime));
        var raError = Angles.Normalize12(actual.RightAscensionHours - target.RightAscensionHours) * 15 * 3600;
        var decError = (actual.DeclinationDegrees - target.DeclinationDegrees) * 3600;
        output.WriteLine($"corrections {result.Corrections}, error RA {raError:F1}\" Dec {decError:F1}\"");
        result.OnTarget.ShouldBeTrue();
        Math.Abs(decError).ShouldBeLessThan(5);
        Math.Abs(raError).ShouldBeLessThan(30); // the sky moves 15 arcseconds a second
    }
}