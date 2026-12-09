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
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The whole chain on the real clock: pointing layer, pulse workers, driver, link, wire and controller, with
/// Update called from another thread as the poll loop will.
/// </summary>
public sealed class PointingLayerRealClockTests
{
    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    [Trait("Category", "Slow")]
    public async Task Slews_tracks_guides_aborts_and_parks(AlignmentMode mode)
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", Site = new ObservingSite(51.5, 0, 0),
            Limits = new LimitSettings(-90, 20, 20)
        };
        var simulator = new SimulatorSettings { MountType = mode, LatitudeDegrees = 51.5 };
        var transport = new SimulatedTransport(
            new VirtualController(clock, simulator), simulator, clock, waiter, seed: 1);
        var driver = new SimulatorDriver();
        using var link = new MountLink(1, transport, clock, new NoLinkLog(), new TransportClaims(),
            new MountLinkOptions { EmergencyStop = () => driver.EmergencyStopAll() });
        link.Start();
        driver.Attach(link, slot with
        {
            DriverSettings = new() { ["mountType"] = mode.ToString() }
        }, clock);
        driver.Initialize(CancellationToken.None);

        var reading = new Lock();
        AxisPosition Position()
        {
            lock (reading)
            {
                var requests = driver.BuildPoll();
                foreach (var request in requests) link.Submit(request);
                var poll = driver.ParsePoll(requests.Select(r => r.Done.Task.GetAwaiter().GetResult()).ToArray());
                return new(poll.Axis1.Degrees, poll.Axis2.Degrees);
            }
        }

        PointingLayer? layer = null;
        PulseWorker Worker(Axis axis) => new(axis, driver, link, clock, waiter, simulator.WireTime,
            () => layer!.DesiredRate(axis));
        using var pulses = new PulseControl(Worker(Axis.Axis1), Worker(Axis.Axis2));
        var options = PointingOptionsFactory.From(slot, mode, simulator.Capabilities) with
        {
            Slew = new SlewOptions { InitialLead = TimeSpan.FromMilliseconds(200) }
        };
        using var pointing = layer = new PointingLayer(options, driver, Position, clock,
            (delay, token) => !token.WaitHandle.WaitOne(delay), pulses, new ShiftingTransform(), driver);
        var faults = new List<string>();
        pointing.Faulted += (_, message) => faults.Add(message);
        pulses.Faulted += (_, message) => pointing.ReportFault(message);
        pointing.Start();

        using var stop = new CancellationTokenSource();
        var polling = Task.Run(() =>
        {
            while (!stop.Token.WaitHandle.WaitOne(100)) pointing.Update();
        });

        var geometry = new AxisGeometry(options.Geometry);
        EquatorialCoordinates Pointing() =>
            geometry.ToEquatorial(geometry.MountToApp(Position()), pointing.SiderealTimeHours);
        static double RaArcseconds(EquatorialCoordinates from, EquatorialCoordinates to) =>
            Angles.Normalize12(to.RightAscensionHours - from.RightAscensionHours) * 15 * 3600;
        static double DecArcseconds(EquatorialCoordinates from, EquatorialCoordinates to) =>
            (to.DeclinationDegrees - from.DeclinationDegrees) * 3600;
        async Task Pause(double seconds) => await Task.Delay(TimeSpan.FromSeconds(seconds));

        // A few degrees from home on either axis.
        var home = options.HomePosition;
        var near = new AxisPosition(home.Axis1Degrees + 3,
            home.Axis2Degrees + (mode == AlignmentMode.GermanPolar ? -3 : 3));
        var target = geometry.ToEquatorial(geometry.MountToApp(near), pointing.SiderealTimeHours);

        pointing.Tracking = true;
        pointing.SlewToCoordinates(target);

        var arrived = Pointing();
        Math.Abs(DecArcseconds(target, arrived)).ShouldBeLessThan(10);
        Math.Abs(RaArcseconds(target, arrived)).ShouldBeLessThan(60);
        await Pause(3); // 45 arcseconds of sky
        Math.Abs(RaArcseconds(arrived, Pointing())).ShouldBeLessThan(2);
        Math.Abs(DecArcseconds(arrived, Pointing())).ShouldBeLessThan(2);

        // Half the sidereal rate for a second moves 7.5 arcseconds.
        var before = Pointing();
        pointing.PulseGuide(GuideDirection.North, 1000);
        pointing.PulseGuide(GuideDirection.East, 1000);
        pointing.IsPulseGuiding.ShouldBeTrue();
        await Pause(4);
        pointing.IsPulseGuiding.ShouldBeFalse();
        DecArcseconds(before, Pointing()).ShouldBe(7.5, 2);
        RaArcseconds(before, Pointing()).ShouldBe(7.5, 2);

        var far = geometry.ToEquatorial(geometry.MountToApp(
            near with { Axis1Degrees = near.Axis1Degrees + 20 }), pointing.SiderealTimeHours);
        var slew = pointing.SlewToCoordinatesAsync(far);
        await Pause(1);
        pointing.Slewing.ShouldBeTrue();
        pointing.AbortSlew();
        slew.IsCompleted.ShouldBeTrue();
        pointing.Slewing.ShouldBeFalse();
        var aborted = Pointing();
        await Pause(2);
        Math.Abs(RaArcseconds(aborted, Pointing())).ShouldBeLessThan(2);

        await pointing.Park().WaitAsync(TimeSpan.FromSeconds(30));
        pointing.AtPark.ShouldBeTrue();
        Position().Axis1Degrees.ShouldBe(options.ParkPosition.Axis1Degrees, 0.01);
        Position().Axis2Degrees.ShouldBe(options.ParkPosition.Axis2Degrees, 0.01);

        stop.Cancel();
        await polling;
        faults.ShouldBeEmpty();
    }
}
