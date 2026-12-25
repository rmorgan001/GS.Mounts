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
        // Where the axes are, and when the mount measured it: as its first command arrived.
        (AxisPosition At, long Ticks) Measured()
        {
            lock (reading)
            {
                var requests = driver.BuildPoll();
                foreach (var request in requests) link.Submit(request);
                var poll = driver.ParsePoll(requests.Select(r => r.Done.Task.GetAwaiter().GetResult()).ToArray());
                var wire = simulator.WireTime(requests[0].Payload.Length);
                return (new(poll.Axis1.Degrees, poll.Axis2.Degrees),
                    requests[0].SendEndTicks + (long)(wire.TotalSeconds * clock.TimestampFrequency));
            }
        }
        AxisPosition Position() => Measured().At;

        PointingLayer? layer = null;
        PulseWorker Worker(Axis axis) => new(axis, driver, link, clock, waiter, simulator.WireTime,
            () => layer!.DesiredRate(axis));
        var workers = new[] { Worker(Axis.Axis1), Worker(Axis.Axis2) };
        using var pulses = new PulseControl(workers[0], workers[1]);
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
            // As the server's poll loop: a poll the mount did not answer in time, on a computer too busy to carry the
            // answer back, is let go and the next one asked.
            while (!stop.Token.WaitHandle.WaitOne(100))
            {
                try
                {
                    pointing.Update();
                }
                catch (Abstractions.Drivers.MountException unanswered) when (unanswered.Status == Abstractions.Link.ReplyStatus.NoReply)
                {
                }
            }
        });

        var geometry = new AxisGeometry(options.Geometry);
        // The sky as it stood when the mount measured its position, not when the answer had found its way back: on a
        // busy computer that is later by more than the test allows, at 15 arcseconds for each second.
        EquatorialCoordinates Pointing()
        {
            var (at, ticks) = Measured();
            double sidereal;
            long now;
            do
            {
                now = clock.GetTimestamp();
                sidereal = pointing.SiderealTimeHours;
            } while (clock.GetElapsedTime(now, clock.GetTimestamp()) > TimeSpan.FromMilliseconds(5));
            var since = clock.GetElapsedTime(ticks, now).TotalHours * 1.0027379;
            return geometry.ToEquatorial(geometry.MountToApp(at), Angles.Normalize24(sidereal - since));
        }
        static double RaArcseconds(EquatorialCoordinates from, EquatorialCoordinates to) =>
            Angles.Normalize12(to.RightAscensionHours - from.RightAscensionHours) * 15 * 3600;
        static double DecArcseconds(EquatorialCoordinates from, EquatorialCoordinates to) =>
            (to.DeclinationDegrees - from.DeclinationDegrees) * 3600;
        async Task Pause(double seconds) => await Task.Delay(TimeSpan.FromSeconds(seconds));
        // A tracking mount stays on the sky. An altazimuth mount does so by rates that are made anew ten times a second,
        // and on a computer too busy to make them on time it is off by more for a moment: it is then looked at again.
        // A mount that is not tracking falls behind by 15 arcseconds for each second, however often it is looked at.
        async Task ShouldStayOnTheSky(double seconds)
        {
            for (var go = 1; ; go++)
            {
                var from = Pointing();
                await Pause(seconds);
                var to = Pointing();
                var (ra, dec) = (Math.Abs(RaArcseconds(from, to)), Math.Abs(DecArcseconds(from, to)));
                if (ra < 2 && dec < 2) return;
                if (go < 10) continue;
                ra.ShouldBeLessThan(2);
                dec.ShouldBeLessThan(2);
            }
        }

        // A few degrees from home on either axis.
        var home = options.HomePosition;
        var near = new AxisPosition(home.Axis1Degrees + 3,
            home.Axis2Degrees + (mode == AlignmentMode.GermanPolar ? -3 : 3));
        var target = geometry.ToEquatorial(geometry.MountToApp(near), pointing.SiderealTimeHours);

        pointing.Tracking = true;
        // A slew corrects its aim by the time its last correction took, on the real clock. A computer too busy to keep
        // that time misses the target, which leaves a working mount, and is given another go.
        for (var go = 1; ; go++)
        {
            try
            {
                pointing.SlewToCoordinates(target);
                break;
            }
            catch (SlewException missed) when (missed.Reason == SlewFailure.Missed && go < 5)
            {
            }
        }

        var arrived = Pointing();
        Math.Abs(DecArcseconds(target, arrived)).ShouldBeLessThan(10);
        Math.Abs(RaArcseconds(target, arrived)).ShouldBeLessThan(60);
        await ShouldStayOnTheSky(3); // 45 arcseconds of sky

        // Half the sidereal rate for a second moves 7.5 arcseconds.
        var before = Pointing();
        pointing.PulseGuide(GuideDirection.North, 1000);
        pointing.PulseGuide(GuideDirection.East, 1000);
        pointing.IsPulseGuiding.ShouldBeTrue();
        await Pause(2);
        SpinWait.SpinUntil(() => !pointing.IsPulseGuiding, TimeSpan.FromSeconds(30)).ShouldBeTrue("the pulses did not end");
        // What the mount did is held to the length each pulse is recorded to have had, which is the second asked for
        // unless the computer was too busy to end it on time. An altazimuth mount's pulses are not the workers'.
        double Pulsed(Axis axis) => mode == AlignmentMode.AltAz ? 7.5 : 7.5 * workers[(int)axis].LastPulse!.ActualMilliseconds / 1000;
        // Looked at again for a while if it is not there: see ShouldStayOnTheSky. Pulses of another size never are.
        (double Dec, double Ra) moved;
        var looking = clock.GetTimestamp();
        while (true)
        {
            var after = Pointing();
            moved = (DecArcseconds(before, after), RaArcseconds(before, after));
            if (Math.Abs(moved.Dec - Pulsed(Axis.Axis2)) <= 2 && Math.Abs(moved.Ra - Pulsed(Axis.Axis1)) <= 2) break;
            if (clock.GetElapsedTime(looking, clock.GetTimestamp()) > TimeSpan.FromSeconds(30)) break;
            await Pause(0.5);
        }
        moved.Dec.ShouldBe(Pulsed(Axis.Axis2), 2);
        moved.Ra.ShouldBe(Pulsed(Axis.Axis1), 2);

        var far = geometry.ToEquatorial(geometry.MountToApp(
            near with { Axis1Degrees = near.Axis1Degrees + 20 }), pointing.SiderealTimeHours);
        var slew = pointing.SlewToCoordinatesAsync(far);
        // Looked at as it begins: a second later, on a computer that slept too long, the slew could be over.
        pointing.Slewing.ShouldBeTrue();
        await Pause(1);
        pointing.AbortSlew();
        slew.IsCompleted.ShouldBeTrue();
        pointing.Slewing.ShouldBeFalse();
        await ShouldStayOnTheSky(2);

        await pointing.Park().WaitAsync(TimeSpan.FromSeconds(60));
        pointing.AtPark.ShouldBeTrue();
        Position().Axis1Degrees.ShouldBe(options.ParkPosition.Axis1Degrees, 0.01);
        Position().Axis2Degrees.ShouldBe(options.ParkPosition.Axis2Degrees, 0.01);

        stop.Cancel();
        await polling;
        faults.ShouldBeEmpty();
    }
}
