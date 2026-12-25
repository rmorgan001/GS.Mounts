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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The capture hook of the pointing model (spec sections 3.1 and 4): what a sync reports about the counters and the measurement.</summary>
public sealed class SyncCaptureTests
{
    private const double Deg = Math.PI / 180;
    private const double Arcsec = Deg / 3600;

    private static readonly SimulatedPointingErrors Errors = new()
    {
        IndexHourAngleArcseconds = 120,
        IndexDeclinationArcseconds = -90,
        ConeArcseconds = 110,
        NonPerpendicularArcseconds = 80,
        PolarAzimuthArcseconds = 130,
        PolarElevationArcseconds = -100,
    };

    // Puts the counters where the simulated mount reads when its telescope really points at (hours, degrees).
    private static void PointAt(LayerHarness h, double hourAngleHours, double declination, bool flipped)
    {
        var (hRead, dRead) = SimulatedPointing.Reading(Errors, h.Options.Geometry.LatitudeDegrees * Deg,
            hourAngleHours * 15 * Deg, declination * Deg, flipped);
        var skyHours = (flipped ? hRead - Math.PI : hRead) / Deg / 15;
        var skyDec = (flipped ? Math.PI - dRead : dRead) / Deg;
        var mount = h.Geometry.PrimaryFromHourAngle(skyHours, skyDec);
        if (h.Geometry.IsThroughPole(h.Geometry.MountToApp(mount)) != flipped) mount = h.Geometry.Alternate(mount);
        h.Driver.SetAxisPosition(Axis.Axis1, (long)Math.Round(mount.Axis1Degrees / 360 * h.Driver.StepsPerRevolution(Axis.Axis1)));
        h.Driver.SetAxisPosition(Axis.Axis2, (long)Math.Round(mount.Axis2Degrees / 360 * h.Driver.StepsPerRevolution(Axis.Axis2)));
    }

    public static TheoryData<double, double, bool> Targets => new()
    {
        { -3.0, 20, false }, { 1.5, -10, false }, { 4.0, 55, false }, { -0.5, 35, false },
        { -2.0, 15, true }, { 2.5, -5, true }, { 0.5, 40, true }, { 4.5, 25, true },
    };

    [Theory]
    [MemberData(nameof(Targets))]
    public void A_sync_reports_the_measurement_the_simulated_geometry_gives(double hours, double declination, bool flipped)
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        PointAt(h, hours, declination, flipped);
        SyncCapture? seen = null;
        h.Layer.SyncCaptured += (_, capture) => seen = capture;

        h.Layer.SyncToCoordinates(h.At(hours, declination));

        var expected = SimulatedPointing.Measure(Errors, h.Options.Geometry.LatitudeDegrees * Deg, hours * 15 * Deg, declination * Deg, flipped);
        seen.ShouldNotBeNull();
        seen.Flipped.ShouldBe(flipped);
        Math.Atan2(Math.Sin(seen.TargetHourAngle - expected.HourAngle), Math.Cos(seen.TargetHourAngle - expected.HourAngle)).ShouldBe(0, Arcsec);
        seen.TargetDeclination.ShouldBe(expected.Declination, Arcsec);
        seen.DeltaHourAngle.ShouldBe(expected.DeltaHourAngle, Arcsec);
        seen.DeltaDeclination.ShouldBe(expected.DeltaDeclination, Arcsec);
    }

    [Fact]
    public void A_capture_carries_the_client_and_topocentric_target_the_sidereal_time_and_the_time()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        PointAt(h, 1, 30, flipped: false);
        SyncCapture? seen = null;
        h.Layer.SyncCaptured += (_, capture) => seen = capture;
        var target = h.At(1, 30);
        // As the sync arrives: it goes on to wait for the axes to come to rest.
        var arrived = h.Lst();

        h.Layer.SyncToCoordinates(target);

        seen.ShouldNotBeNull();
        seen.Client.ShouldBe(target);
        seen.Topocentric.RightAscensionHours.ShouldBe(target.RightAscensionHours, 1e-9);
        seen.SiderealHours.ShouldBe(arrived, 1e-6);
        seen.Utc.ShouldBe(h.Clock.Time.GetUtcNow(), TimeSpan.FromSeconds(10));
        var stillThere = h.Geometry.MountToApp(h.Position());
        seen.Raw.Axis1Degrees.ShouldBe(stillThere.Axis1Degrees, 0.1);
        seen.Raw.Axis2Degrees.ShouldBe(stillThere.Axis2Degrees, 0.1);
    }

    [Fact]
    public void A_sync_that_is_refused_makes_no_capture_and_writes_no_counter()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = false; // a sync to coordinates needs tracking on
        var captures = 0;
        var writes = 0;
        h.Layer.SyncCaptured += (_, _) => captures++;
        h.Layer.CounterWritten += (_, _) => writes++;

        Should.Throw<SyncRefusedException>(() => h.Layer.SyncToCoordinates(h.At(1, 30)));

        captures.ShouldBe(0);
        writes.ShouldBe(0);
    }

    [Fact]
    public void A_sync_to_coordinates_reports_both_counter_writes_with_the_counts_before_and_after()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        PointAt(h, 1, 30, flipped: false);
        var writes = new List<CounterWrite>();
        h.Layer.CounterWritten += (_, write) => writes.Add(write);
        var before = h.Position();

        h.Layer.SyncToCoordinates(h.At(1, 30));

        var after = h.Position();
        writes.Select(w => w.Axis).ShouldBe([Axis.Axis1, Axis.Axis2]);
        Degrees(h, writes[0], w => w.StepsBefore).ShouldBe(before.Axis1Degrees, 1e-3);
        Degrees(h, writes[0], w => w.StepsAfter).ShouldBe(after.Axis1Degrees, 1e-3);
        Degrees(h, writes[1], w => w.StepsBefore).ShouldBe(before.Axis2Degrees, 1e-3);
        Degrees(h, writes[1], w => w.StepsAfter).ShouldBe(after.Axis2Degrees, 1e-3);
    }

    private static double Degrees(LayerHarness h, CounterWrite write, Func<CounterWrite, long> steps) =>
        steps(write) * 360.0 / h.Driver.StepsPerRevolution(write.Axis);

    [Fact]
    public void A_sync_to_horizontal_coordinates_reports_counter_writes_and_no_capture()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = false;
        var captures = 0;
        var writes = new List<CounterWrite>();
        h.Layer.SyncCaptured += (_, _) => captures++;
        h.Layer.CounterWritten += (_, write) => writes.Add(write);

        var here = h.Horizontal();

        h.Layer.SyncToAltAz(here with { AzimuthDegrees = here.AzimuthDegrees + 1 });

        captures.ShouldBe(0);
        writes.Count.ShouldBe(2);
    }

    [Fact]
    public void A_resync_to_home_reports_the_writes_it_makes()
    {
        using var h = new LayerHarness();
        PointAt(h, 2, 30, flipped: false);
        var writes = new List<CounterWrite>();
        h.Layer.CounterWritten += (_, write) => writes.Add(write);
        var before = h.Position();

        h.Layer.ReSyncToHome();

        writes.Count.ShouldBe(2);
        Degrees(h, writes[0], w => w.StepsBefore).ShouldBe(before.Axis1Degrees, 1e-3);
        Degrees(h, writes[0], w => w.StepsAfter).ShouldBe(h.Position().Axis1Degrees, 1e-3);
    }

    [Fact]
    public void Connecting_a_mount_that_has_just_been_switched_on_reports_the_write_of_the_home_position()
    {
        using var h = new LayerHarness(start: false);
        var writes = new List<CounterWrite>();
        h.Layer.CounterWritten += (_, write) => writes.Add(write);

        h.Layer.Start();

        writes.Count.ShouldBe(2);
    }

    [Fact]
    public void A_counter_write_that_fails_is_reported()
    {
        using var h = new LayerHarness();
        var failed = new List<Axis>();
        h.Layer.CounterWriteFailed += (_, axis) => failed.Add(axis);
        h.Link.Alter = command => command.StartsWith("setdegrees|2", StringComparison.Ordinal) ? "nosuchcommand" : command;

        Should.Throw<Exception>(() => h.Layer.ReSyncToHome());

        failed.ShouldBe([Axis.Axis2]);
    }

    [Fact]
    public void With_nobody_listening_no_extra_read_is_made()
    {
        static int Commands(bool watch)
        {
            using var h = new LayerHarness();
            if (watch) h.Layer.CounterWritten += (_, _) => { };
            var sent = h.Link.Sent.Count;
            h.Layer.ReSyncToHome();
            return h.Link.Sent.Count - sent;
        }

        Commands(watch: true).ShouldBeGreaterThan(Commands(watch: false));
    }

    // The review of 2026-12-25: the event's add and remove were written by hand with nothing to keep two threads apart,
    // and the PEC engine adds its handler from its timer thread while the session adds its own from the thread that
    // connects. Of two handlers added at the same instant one was lost.
    [Fact]
    public void Handlers_added_and_removed_by_several_threads_at_once_are_all_kept_and_then_all_let_go()
    {
        using var h = new LayerHarness();
        const int threads = 8, each = 500;
        var (writes, calls) = (0, 0);
        h.Layer.CounterWritten += (_, _) => writes++;
        var handlers = new EventHandler<CounterWrite>[threads][];
        for (var t = 0; t < threads; t++)
        {
            handlers[t] = new EventHandler<CounterWrite>[each];
            for (var i = 0; i < each; i++) handlers[t][i] = (_, _) => Interlocked.Increment(ref calls);
        }

        // Every thread is let go at the same moment.
        void Together(Action<EventHandler<CounterWrite>> change)
        {
            using var start = new Barrier(threads);
            var running = Enumerable.Range(0, threads).Select(t => new Thread(() =>
            {
                start.SignalAndWait();
                foreach (var handler in handlers[t]) change(handler);
            })).ToList();
            running.ForEach(thread => thread.Start());
            running.ForEach(thread => thread.Join());
        }

        Together(handler => h.Layer.CounterWritten += handler);
        h.Layer.ReSyncToHome();

        writes.ShouldBeGreaterThan(0);
        calls.ShouldBe(writes * threads * each, "a handler was lost as it was added");

        Together(handler => h.Layer.CounterWritten -= handler);
        (writes, calls) = (0, 0);
        h.Layer.ReSyncToHome();

        writes.ShouldBeGreaterThan(0);
        calls.ShouldBe(0, "a handler was left behind as it was taken away");
    }
}
