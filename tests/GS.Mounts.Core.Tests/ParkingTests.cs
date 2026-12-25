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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Park, unpark and home (spec section 9.2), following GSServer.</summary>
public sealed class ParkingTests
{
    private static AxisGeometry Geometry(AlignmentMode mode, double latitude = 51.5) =>
        new(new GeometryOptions(mode, latitude));

    private static void ShouldBeAt(AxisPosition actual, double x, double y)
    {
        actual.Axis1Degrees.ShouldBe(x, 1e-9);
        actual.Axis2Degrees.ShouldBe(y, 1e-9);
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 51.5, 90, 90)]
    [InlineData(AlignmentMode.GermanPolar, -33, 90, 90)]
    [InlineData(AlignmentMode.AltAz, 51.5, 0, 0)]
    public void Default_home_and_park_are_GSServers(AlignmentMode mode, double latitude, double x, double y)
    {
        var geometry = Geometry(mode, latitude);

        ShouldBeAt(DefaultPositions.Home(geometry), x, y);
        ShouldBeAt(DefaultPositions.Park(geometry), x, y);
    }

    // A fork's defaults are horizontal positions: towards the south in the north, towards the north in the south.
    [Theory]
    [InlineData(51.5, 180)]
    [InlineData(-33, 0)]
    public void Fork_defaults_face_the_equator(double latitude, double azimuth)
    {
        var geometry = Geometry(AlignmentMode.Polar, latitude);

        var home = geometry.ToHorizontal(geometry.MountToApp(DefaultPositions.Home(geometry)));
        var park = geometry.ToHorizontal(geometry.MountToApp(DefaultPositions.Park(geometry)));

        home.AltitudeDegrees.ShouldBe(5, 1e-7);
        park.AltitudeDegrees.ShouldBe(0, 1e-7);
        Math.Cos((home.AzimuthDegrees - azimuth) * Math.PI / 180).ShouldBe(1, 1e-9);
        Math.Cos((park.AzimuthDegrees - azimuth) * Math.PI / 180).ShouldBe(1, 1e-9);
    }

    // Toward the equator is on the meridian, with the tube on the near side of the pole: not half a turn round and
    // reached through the pole, which is outside a fork's travel. Near the equator it used to come out so.
    [Theory]
    [InlineData(60)]
    [InlineData(14)]
    [InlineData(10)]
    [InlineData(5)]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-10)]
    [InlineData(-60)]
    public void Fork_defaults_are_not_reached_through_the_pole(double latitude)
    {
        var geometry = Geometry(AlignmentMode.Polar, latitude);

        foreach (var position in new[] { DefaultPositions.Home(geometry), DefaultPositions.Park(geometry) })
        {
            position.Axis1Degrees.ShouldBe(0, 1e-9);
            position.Axis2Degrees.ShouldBeInRange(-90, 90);
        }
    }

    // What versions before 0.1.10 gave, kept so that a position saved then can be known: half a turn round on the first
    // axis and past the pole on the second, as far north as about 5 degrees for home and 10 for park.
    [Theory]
    [InlineData(0.0, 265.0, null)]
    [InlineData(0.5, 264.5, 269.5)]
    [InlineData(3.0, 262.0, 267.0)]
    [InlineData(5.0, 260.0, 265.0)]
    [InlineData(6.0, null, 264.0)]
    [InlineData(9.9, null, 260.1)]
    public void The_usual_fork_positions_of_earlier_versions_were_through_the_pole_near_the_equator(
        double latitude, double? home, double? park)
    {
        var geometry = Geometry(AlignmentMode.Polar, latitude);

        void ShouldBe(AxisPosition? earlier, double? axis2)
        {
            if (axis2 is null) earlier.ShouldBeNull();
            else ShouldBeAt(earlier.ShouldNotBeNull(), 180, axis2.Value);
        }
        ShouldBe(DefaultPositions.EarlierHome(geometry), home);
        ShouldBe(DefaultPositions.EarlierPark(geometry), park);
    }

    // Further north and anywhere south of the equator they were as they are now, and so were every other mount's.
    [Theory]
    [InlineData(AlignmentMode.Polar, 10.5)]
    [InlineData(AlignmentMode.Polar, 51.5)]
    [InlineData(AlignmentMode.Polar, 90)]
    [InlineData(AlignmentMode.Polar, -0.5)]
    [InlineData(AlignmentMode.Polar, -5)]
    [InlineData(AlignmentMode.Polar, -33)]
    [InlineData(AlignmentMode.GermanPolar, 3)]
    [InlineData(AlignmentMode.AltAz, 3)]
    public void Elsewhere_and_for_other_mounts_earlier_versions_gave_what_this_one_does(
        AlignmentMode mode, double latitude)
    {
        var geometry = Geometry(mode, latitude);

        DefaultPositions.EarlierHome(geometry).ShouldBeNull();
        DefaultPositions.EarlierPark(geometry).ShouldBeNull();
    }

    [Theory]
    [InlineData(90, 90, true)]
    [InlineData(90.1, 90, true)]
    [InlineData(90.08, 90.08, true)]
    [InlineData(90.12, 90, false)]
    [InlineData(90.1, 90.1, false)]
    [InlineData(450, 90, true)]     // a whole turn away is the same place
    public void At_home_means_within_GSServers_circle(double x, double y, bool atHome) =>
        DefaultPositions.IsAtHome(Geometry(AlignmentMode.GermanPolar), new(x, y), new(90, 90)).ShouldBe(atHome);

    private sealed class Fixture
    {
        public List<string> Calls { get; } = [];
        public AxisPosition Position { get; set; } = new(10, 10);
        public bool Arrives { get; set; } = true;
        public Exception? Fault { get; set; }
        public AxisGeometry Geometry { get; }
        public MountParking Parking { get; }
        public List<bool> Changes { get; } = [];

        /// <summary>The slew waits here, so a test can look at the mount while it is moving.</summary>
        public ManualResetEventSlim Arrive { get; } = new(true);

        public ManualResetEventSlim Moving { get; } = new();

        public Fixture(bool parked = false, AlignmentMode mode = AlignmentMode.GermanPolar)
        {
            Geometry = ParkingTests.Geometry(mode);
            Parking = new MountParking(Geometry, () => Position, (goal, _) =>
            {
                Calls.Add("slew");
                Moving.Set();
                Arrive.Wait(TimeSpan.FromSeconds(60)).ShouldBeTrue();
                if (Fault is not null) throw Fault;
                var target = goal.At(DateTime.UtcNow, Position, first: true)!.Value;
                if (Arrives) Position = target;
                return new SlewResult(Arrives, 0, 0, 0);
            }, () => Calls.Add("stop tracking"), parked);
            Parking.ParkedChanged += (_, value) => Changes.Add(value);
        }
    }

    [Fact]
    public async Task Parking_stops_tracking_slews_and_then_is_parked()
    {
        var f = new Fixture();

        await f.Parking.Park(new(45, 30), CancellationToken.None);

        f.Calls.ShouldBe(["stop tracking", "slew"]);
        f.Position.ShouldBe(new AxisPosition(45, 30));
        f.Parking.AtPark.ShouldBeTrue();
        f.Parking.Slewing.ShouldBeFalse();
        f.Changes.ShouldBe([true]);
    }

    [Fact] // ITelescopeV4: Park returns at once, slewing and not yet parked
    public async Task Park_returns_while_the_mount_is_still_moving()
    {
        var f = new Fixture();
        f.Arrive.Reset();

        var parking = f.Parking.Park(new(45, 30), CancellationToken.None);

        f.Parking.Slewing.ShouldBeTrue();
        f.Parking.AtPark.ShouldBeFalse();
        parking.IsCompleted.ShouldBeFalse();
        f.Moving.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        f.Parking.Slewing.ShouldBeTrue();
        f.Parking.AtPark.ShouldBeFalse();
        f.Arrive.Set();
        await parking;
    }

    [Fact] // ITelescopeV4: AtPark becomes true before Slewing becomes false
    public async Task The_mount_is_parked_before_it_stops_reporting_a_slew()
    {
        var f = new Fixture();
        var whenParked = new List<(bool AtPark, bool Slewing)>();
        f.Parking.ParkedChanged += (_, _) => whenParked.Add((f.Parking.AtPark, f.Parking.Slewing));

        await f.Parking.Park(new(45, 30), CancellationToken.None);

        whenParked.ShouldBe([(true, true)]);
        f.Parking.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Parking_a_parked_mount_returns_at_once_and_does_nothing()
    {
        var f = new Fixture(parked: true);

        var parking = f.Parking.Park(new(45, 30), CancellationToken.None);

        parking.IsCompletedSuccessfully.ShouldBeTrue();
        f.Parking.Slewing.ShouldBeFalse();
        f.Parking.AtPark.ShouldBeTrue();
        f.Calls.ShouldBeEmpty();
        f.Changes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Parking_again_while_parking_joins_the_slew_in_progress()
    {
        var f = new Fixture();
        f.Arrive.Reset();
        var first = f.Parking.Park(new(45, 30), CancellationToken.None);

        var second = f.Parking.Park(new(45, 30), CancellationToken.None);

        second.ShouldBeSameAs(first);
        f.Arrive.Set();
        await second;
        f.Calls.ShouldBe(["stop tracking", "slew"]);
    }

    [Fact]
    public async Task A_mount_that_misses_the_park_position_is_not_parked()
    {
        var f = new Fixture { Arrives = false };

        (await Should.ThrowAsync<SlewException>(() => f.Parking.Park(new(45, 30), CancellationToken.None)))
            .Reason.ShouldBe(SlewFailure.TimedOut);

        f.Parking.AtPark.ShouldBeFalse();
        f.Parking.Slewing.ShouldBeFalse();
        f.Parking.LastParkError.ShouldBeOfType<SlewException>();
    }

    [Fact]
    public async Task An_aborted_park_leaves_the_mount_unparked_and_still()
    {
        var f = new Fixture { Fault = new OperationCanceledException() };

        await Should.ThrowAsync<OperationCanceledException>(() => f.Parking.Park(new(45, 30), CancellationToken.None));

        f.Parking.AtPark.ShouldBeFalse();
        f.Parking.Slewing.ShouldBeFalse();
        f.Parking.LastParkError.ShouldBeNull(); // an abort was asked for; it is not a failure
    }

    [Fact]
    public async Task A_new_park_clears_the_earlier_failure_and_can_succeed()
    {
        var f = new Fixture { Arrives = false };
        await Should.ThrowAsync<SlewException>(() => f.Parking.Park(new(45, 30), CancellationToken.None));
        f.Arrives = true;

        await f.Parking.Park(new(45, 30), CancellationToken.None);

        f.Parking.LastParkError.ShouldBeNull();
        f.Parking.AtPark.ShouldBeTrue();
    }

    [Fact]
    public async Task A_failure_to_save_the_parked_state_does_not_leave_the_mount_slewing()
    {
        var f = new Fixture();
        f.Parking.ParkedChanged += (_, _) => throw new IOException("disk full");

        await Should.ThrowAsync<IOException>(() => f.Parking.Park(new(45, 30), CancellationToken.None));

        f.Parking.Slewing.ShouldBeFalse();
        f.Parking.AtPark.ShouldBeTrue(); // it is at the park position
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, true, true)]
    [InlineData(AlignmentMode.Polar, true, true)]
    [InlineData(AlignmentMode.AltAz, true, false)]
    [InlineData(AlignmentMode.GermanPolar, false, false)]
    public void Unparking_says_whether_tracking_should_start(AlignmentMode mode, bool wanted, bool start)
    {
        var f = new Fixture(parked: true, mode);

        f.Parking.Unpark(wanted).ShouldBe(start);

        f.Parking.AtPark.ShouldBeFalse();
        f.Changes.ShouldBe([false]);
        f.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Unparking_an_unparked_mount_changes_nothing()
    {
        var f = new Fixture();

        f.Parking.Unpark(true).ShouldBeFalse();

        f.Changes.ShouldBeEmpty();
    }

    [Fact]
    public void Finding_home_stops_tracking_and_slews_there()
    {
        var f = new Fixture();

        f.Parking.FindHome(new(90, 90), CancellationToken.None);

        f.Calls.ShouldBe(["stop tracking", "slew"]);
        f.Parking.IsAtHome(new(90, 90)).ShouldBeTrue();
        f.Parking.AtPark.ShouldBeFalse();
    }

    [Fact]
    public void Finding_home_when_already_there_does_nothing()
    {
        var f = new Fixture { Position = new(90, 90) };

        f.Parking.FindHome(new(90, 90), CancellationToken.None);

        f.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void A_missed_home_is_reported()
    {
        var f = new Fixture { Arrives = false };

        Should.Throw<SlewException>(() => f.Parking.FindHome(new(90, 90), CancellationToken.None));
    }

    [Fact]
    public void A_parked_mount_refuses_to_find_home_and_other_motion()
    {
        var f = new Fixture(parked: true);

        Should.Throw<MountParkedException>(() => f.Parking.FindHome(new(90, 90), CancellationToken.None));
        Should.Throw<MountParkedException>(() => f.Parking.RequireUnparked("PulseGuide"))
            .Message.ShouldBe("PulseGuide: the mount is parked");
        f.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Setting_the_park_position_takes_the_present_one() =>
        new Fixture().Parking.CurrentPosition().ShouldBe(new AxisPosition(10, 10));
}