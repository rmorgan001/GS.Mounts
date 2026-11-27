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

        public Fixture(bool parked = false, AlignmentMode mode = AlignmentMode.GermanPolar)
        {
            Geometry = ParkingTests.Geometry(mode);
            Parking = new MountParking(Geometry, () => Position, (goal, _) =>
            {
                Calls.Add("slew");
                if (Fault is not null) throw Fault;
                var target = goal.At(DateTime.UtcNow, Position, first: true)!.Value;
                if (Arrives) Position = target;
                return new SlewResult(Arrives, 0, 0, 0);
            }, () => Calls.Add("stop tracking"), parked);
            Parking.ParkedChanged += (_, value) => Changes.Add(value);
        }
    }

    [Fact]
    public void Parking_stops_tracking_slews_and_then_is_parked()
    {
        var f = new Fixture();

        f.Parking.Park(new(45, 30), CancellationToken.None);

        f.Calls.ShouldBe(["stop tracking", "slew"]);
        f.Position.ShouldBe(new AxisPosition(45, 30));
        f.Parking.AtPark.ShouldBeTrue();
        f.Changes.ShouldBe([true]);
    }

    [Fact]
    public void Parking_a_parked_mount_does_nothing()
    {
        var f = new Fixture(parked: true);

        f.Parking.Park(new(45, 30), CancellationToken.None);

        f.Calls.ShouldBeEmpty();
        f.Changes.ShouldBeEmpty();
    }

    [Fact]
    public void A_mount_that_misses_the_park_position_is_not_parked()
    {
        var f = new Fixture { Arrives = false };

        Should.Throw<SlewException>(() => f.Parking.Park(new(45, 30), CancellationToken.None))
            .Reason.ShouldBe(SlewFailure.TimedOut);

        f.Parking.AtPark.ShouldBeFalse();
    }

    [Fact]
    public void An_aborted_park_leaves_the_mount_unparked()
    {
        var f = new Fixture { Fault = new OperationCanceledException() };

        Should.Throw<OperationCanceledException>(() => f.Parking.Park(new(45, 30), CancellationToken.None));

        f.Parking.AtPark.ShouldBeFalse();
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