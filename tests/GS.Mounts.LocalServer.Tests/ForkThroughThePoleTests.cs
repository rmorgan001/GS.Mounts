using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Versions before 0.1.10 worked a fork's usual home and park out through the pole between the equator and about 10
/// degrees north: half a turn round on the first axis and past the pole on the second, outside a fork's travel. A slot
/// set up then still holds those angles. One that is known for certain as the old usual position becomes the usual one
/// of now, at a connection or where the positions follow a latitude; a parked fork is taken to stand where it was
/// parked until it is unparked, and a position somebody chose is never changed.
/// </summary>
public sealed class ForkThroughThePoleTests : IDisposable
{
    private static readonly AxisPosition Roof = new(20, 35);

    private readonly SessionHarness _h;
    private readonly KeptParkFactory _kept;

    public ForkThroughThePoleTests()
    {
        _kept = new KeptParkFactory(new SimulatorDriverFactory());
        _h = new SessionHarness(true, _kept);
    }

    public void Dispose() => _h.Dispose();

    private static AxisGeometry Fork(double latitude) => new(new GeometryOptions(AlignmentMode.Polar, latitude));

    private static AxisPosition Home(double latitude) => DefaultPositions.Home(Fork(latitude));

    private static AxisPosition Park(double latitude) => DefaultPositions.Park(Fork(latitude));

    // As the versions before 0.1.10 gave them north of the equator, written out and not asked of the code under test.
    private static AxisPosition OldHome(double latitude) => new(180, 265 - latitude);

    private static AxisPosition OldPark(double latitude) => new(180, 270 - latitude);

    // A fork whose positions were made for a latitude, with one of its own besides.
    private static SlotSettings Slot(
        double latitude, AxisPosition home, string? chosen = "Home", string type = "Polar", bool parked = false) =>
        new()
        {
            Slot = 1, DriverId = "Simulator", DriverSettings = new JsonObject { ["mountType"] = type },
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Home", home), new ParkPosition("Roof", Roof)], Name = chosen,
                South = latitude < 0, Latitude = type == "Polar" ? latitude : null, TrackAfterUnpark = false,
                AtPark = parked
            }
        };

    private static AxisPosition At(SlotSettings slot, string name) =>
        slot.Park.Positions.Single(p => p.Name == name).Position;

    private static void ShouldBeAt(AxisPosition at, AxisPosition where)
    {
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.01);
    }

    // ---- The rule ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(3)]
    [InlineData(5)]
    public void A_park_position_at_the_old_usual_home_becomes_the_usual_home(double latitude)
    {
        var slot = Slot(latitude, OldHome(latitude));

        HemisphereTurn.Owed(slot, latitude).ShouldBeTrue();
        var followed = HemisphereTurn.Follow(slot, latitude, mirrored: false);

        At(followed, "Home").ShouldBe(Home(latitude));
        At(followed, "Home").Axis1Degrees.ShouldBe(0, 1e-9);
        At(followed, "Home").Axis2Degrees.ShouldBe(latitude - 85, 1e-9);
        At(followed, "Roof").ShouldBe(Roof);
        (followed.Park.South, followed.Park.Latitude, followed.Park.Name).ShouldBe((false, latitude, "Home"));
        HemisphereTurn.Owed(followed, latitude).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(5)]
    [InlineData(9.9)]
    public void One_at_the_old_usual_park_becomes_the_usual_park(double latitude)
    {
        var followed = HemisphereTurn.Follow(Slot(latitude, OldPark(latitude)), latitude, mirrored: false);

        At(followed, "Home").ShouldBe(Park(latitude));
        At(followed, "Home").Axis2Degrees.ShouldBe(latitude - 90, 1e-9);
        At(followed, "Roof").ShouldBe(Roof);
    }

    // The file's numbers are what was worked out then, but a position set from where the mount stood is a hair off.
    [Fact]
    public void It_is_known_to_a_hundredth_of_a_degree()
    {
        var near = new AxisPosition(OldHome(3).Axis1Degrees - 0.009, OldHome(3).Axis2Degrees + 0.009);

        At(HemisphereTurn.Follow(Slot(3, near), 3, mirrored: false), "Home").ShouldBe(Home(3));
    }

    // A file from before the side of the equator and a fork's latitude were noted: its positions were made for where
    // the slot stands.
    [Fact]
    public void With_nothing_noted_the_old_usual_home_is_known_by_the_latitude_the_slot_stands_at()
    {
        var slot = Slot(3, OldHome(3));
        slot = slot with { Park = slot.Park with { South = null, Latitude = null } };

        var followed = HemisphereTurn.Follow(slot, 3, mirrored: false);

        At(followed, "Home").ShouldBe(Home(3));
        (followed.Park.South, followed.Park.Latitude).ShouldBe((false, 3));
    }

    [Fact]
    public void What_is_found_is_named_with_what_it_becomes()
    {
        var found = HemisphereTurn.ThroughThePole(Slot(3, OldHome(3)), 3);

        found.Select(f => (f.Was.Name, f.Was.Position, f.Now)).ShouldBe([("Home", OldHome(3), Home(3))]);
    }

    // Near the old position is not at it: these are positions somebody chose, and so is any other in the band.
    [Theory]
    [InlineData(180, 262.02)]
    [InlineData(179.98, 262)]
    [InlineData(180, 82)]
    [InlineData(0, 262)]
    [InlineData(170, 255)]
    [InlineData(-10, 100)]
    public void A_chosen_position_in_the_band_is_left_alone(double axis1, double axis2)
    {
        var slot = Slot(3, new AxisPosition(axis1, axis2));

        HemisphereTurn.Owed(slot, 3).ShouldBeFalse();
        HemisphereTurn.Follow(slot, 3, mirrored: false).ShouldBeSameAs(slot);
        HemisphereTurn.OffThePole(slot, 3).ShouldBeSameAs(slot);
        HemisphereTurn.ThroughThePole(slot, 3).ShouldBeEmpty();
        // Nor when the positions follow another latitude: it is not at home, so it stays.
        At(HemisphereTurn.Follow(slot, 4, mirrored: false), "Home").ShouldBe(new AxisPosition(axis1, axis2));
    }

    // The old usual home of another latitude is not the old usual home of this one.
    [Fact]
    public void The_old_usual_home_of_another_latitude_is_left_alone()
    {
        var slot = Slot(3, OldHome(4));

        HemisphereTurn.Follow(slot, 3, mirrored: false).ShouldBeSameAs(slot);
    }

    // A mount with a home of its own has no usual home, so a position at the old usual one was never made by the
    // program: it is somebody's.
    [Fact]
    public void With_a_home_of_the_mounts_own_a_position_at_the_old_usual_home_is_left_alone()
    {
        var slot = Slot(3, OldHome(3)) with { HomePosition = new AxisPosition(1, 2) };

        HemisphereTurn.Follow(slot, 3, mirrored: false).ShouldBeSameAs(slot);
    }

    [Theory]
    [InlineData("GermanPolar")]
    [InlineData("AltAz")]
    public void Another_kind_of_mount_in_the_band_is_left_alone(string type)
    {
        foreach (var position in new[] { OldHome(3), OldPark(3) })
        {
            var slot = Slot(3, position, type: type);

            HemisphereTurn.Owed(slot, 3).ShouldBeFalse();
            HemisphereTurn.Follow(slot, 3, mirrored: false).ShouldBeSameAs(slot);
            HemisphereTurn.OffThePole(slot, 3).ShouldBeSameAs(slot);
        }
    }

    // North of the band, and anywhere south of the equator, the usual positions never came out through the pole: one
    // that looks so there was put there by somebody. Home came right from about 5 degrees north and park from about 10.
    [Theory]
    [InlineData(6, true)]
    [InlineData(10.5, true)]
    [InlineData(10.5, false)]
    [InlineData(51.5, true)]
    [InlineData(51.5, false)]
    [InlineData(-0.5, true)]
    [InlineData(-3, true)]
    [InlineData(-3, false)]
    [InlineData(-33, false)]
    public void A_fork_outside_the_band_is_left_alone(double latitude, bool home)
    {
        // The same place in the sky through the pole, as the old positions were in the band.
        var usual = home ? Home(latitude) : Park(latitude);
        var through = new AxisPosition(latitude < 0 ? -180 : 180, 180 - usual.Axis2Degrees);
        var slot = Slot(latitude, through);

        HemisphereTurn.Owed(slot, latitude).ShouldBeFalse();
        HemisphereTurn.Follow(slot, latitude, mirrored: false).ShouldBeSameAs(slot);
        HemisphereTurn.OffThePole(slot, latitude).ShouldBeSameAs(slot);
    }

    // ---- A later change of latitude ----------------------------------------------------------------------------

    // The old usual home is still the usual home: it goes to the usual home of the new latitude, as it would have.
    [Theory]
    [InlineData(3, 4)]
    [InlineData(3, 0.5)]
    [InlineData(3, 40)]
    [InlineData(3, -3)]
    [InlineData(3, -40)]
    [InlineData(0, -0.5)]
    public void The_old_usual_home_goes_with_a_change_of_latitude(double from, double to)
    {
        var followed = HemisphereTurn.Follow(Slot(from, OldHome(from)), to, mirrored: false);

        At(followed, "Home").ShouldBe(Home(to));
        (followed.Park.South, followed.Park.Latitude).ShouldBe((to < 0, to));
        HemisphereTurn.Owed(followed, to).ShouldBeFalse();
        // The wizard moves a draft so.
        At(HemisphereTurn.Move(Slot(from, OldHome(from)), from, to, mirrored: false), "Home").ShouldBe(Home(to));
    }

    // The old usual park is a position like any other once it is put right: it stays on its own side of the equator
    // and is turned across it.
    [Fact]
    public void The_old_usual_park_is_put_right_before_the_positions_follow_a_latitude()
    {
        At(HemisphereTurn.Follow(Slot(3, OldPark(3)), 40, mirrored: false), "Home").ShouldBe(Park(3));
        ShouldBeAt(At(HemisphereTurn.Follow(Slot(3, OldPark(3)), -3, mirrored: false), "Home"), Park(-3));
    }

    // And the usual home as it is worked out now is known in the band, into it, out of it and across the equator.
    [Theory]
    [InlineData(3, 4)]
    [InlineData(3, 40)]
    [InlineData(3, -3)]
    [InlineData(40, 3)]
    [InlineData(-3, 3)]
    [InlineData(-40, 0.5)]
    [InlineData(9, 2)]
    public void The_usual_home_of_now_goes_with_a_change_of_latitude_in_the_band_too(double from, double to)
    {
        var followed = HemisphereTurn.Follow(Slot(from, Home(from)), to, mirrored: false);

        At(followed, "Home").ShouldBe(Home(to));
        At(followed, "Home").Axis2Degrees.ShouldBeInRange(-90, 90);
        HemisphereTurn.Owed(followed, to).ShouldBeFalse();
    }

    // Positions that come with an import are made for where the slot stands: one of them that is the old usual home
    // is put right as they are taken back to what the slot's own are noted as made for.
    [Fact]
    public void Positions_taken_onto_a_slot_that_owes_a_move_are_put_right_as_they_are_taken_back()
    {
        var slot = Slot(40, Home(40));

        var (kept, taken) = HemisphereTurn.Taking(slot, [new ParkPosition("Home", OldHome(3))], 3, mirrored: false);

        kept.ShouldBeSameAs(slot);
        taken.Single().Position.ShouldBe(Home(40));
    }

    // A saved slot's mount may be parked where its old position says, so an import leaves the slot's own as they are.
    [Fact]
    public void Taking_positions_onto_a_saved_slot_leaves_its_own_old_position_for_the_connection()
    {
        var slot = Slot(3, OldHome(3), parked: true);

        var (kept, _) = HemisphereTurn.Taking(slot, [new ParkPosition("Shed", Roof)], 3, mirrored: false);

        kept.ShouldBeSameAs(slot);
    }

    // ---- Connecting ----------------------------------------------------------------------------------------

    private void Configure(string driver, double site, AxisPosition home, string? chosen, bool parked) =>
        _h.Configure(1, s => Slot(site, home, chosen, parked: parked) with
        {
            DriverId = driver, Site = SlotSite.Of(new CustomSite { LatitudeDeg = site, LongitudeDeg = 1 }),
            ControlMode = s.ControlMode, Limits = s.Limits, PollIntervalActiveMs = s.PollIntervalActiveMs,
            PollIntervalIdleMs = s.PollIntervalIdleMs
        });

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private IEnumerable<string> Said => _h.Alerts!.All()
        .Where(a => a.Key == AlertCatalog.SiteHemisphere(1)).Select(a => a.Message);

    // What the session log was told of a position put right.
    private IEnumerable<string> Logged => _h.Monitor.Entries
        .Where(e => e.Slot == 1 && e.Message.Contains("through the pole", StringComparison.Ordinal))
        .Select(e => e.Message);

    private void ShouldStandAt(AxisPosition where) =>
        ShouldBeAt(_h.Session().ActiveOrNull!.State.ReadFreshPosition(), where);

    private void Unpark()
    {
        _h.Session().Command(layer => layer.Unpark());
        SessionHarness.Until(() => !Saved.Park.AtPark, "the unpark to be saved");
    }

    [Fact]
    public void Connecting_puts_the_old_usual_home_right_and_the_log_is_told_once()
    {
        Configure("Simulator", site: 3, OldHome(3), "Home", parked: false);

        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(Home(3));
        At(Saved, "Roof").ShouldBe(Roof);
        Saved.Park.Name.ShouldBe("Home");
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(Home(3));
        Logged.Count().ShouldBe(1);
        Logged.Single().ShouldContain("Home");
        Logged.Single().ShouldContain("(180, 262)");
        Logged.Single().ShouldContain("(0, -82)");

        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(Home(3));
        Logged.Count().ShouldBe(1);
    }

    // The simulator is switched on afresh at home, whatever was saved of its being parked: nothing stands at the old
    // angles, so they are put right at once.
    [Fact]
    public void A_mount_that_starts_at_home_has_it_put_right_though_it_was_saved_as_parked_there()
    {
        Configure("Simulator", site: 3, OldHome(3), "Home", parked: true);

        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(Home(3));
        Saved.Park.AtPark.ShouldBeFalse();
        ShouldStandAt(Home(3));
    }

    // The mount has not moved: it stands at the angles it was parked at, and the server must not take it to be
    // anywhere else. Its position is put right when it is unparked, and it is still where it was then.
    [Fact]
    public void A_fork_parked_at_the_old_usual_home_stands_there_and_the_position_is_put_right_when_unparked()
    {
        Configure("Kept", site: 3, OldHome(3), "Home", parked: true);

        _h.Session().Connect(1);

        var mount = _h.Session().ActiveOrNull!;
        mount.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(OldHome(3));
        At(Saved, "Home").ShouldBe(OldHome(3));
        Saved.Park.AtPark.ShouldBeTrue();
        Said.ShouldContain(m => m.Contains("through the pole", StringComparison.Ordinal)
                                && m.Contains("when the mount is unparked", StringComparison.Ordinal));

        Unpark();

        SessionHarness.Until(() => At(Saved, "Home") == Home(3), "the position to be put right");
        SessionHarness.Until(() => mount.Layer.Options.ParkPosition == Home(3), "the mount to take up the usual home");
        ShouldStandAt(OldHome(3));
        Saved.Park.Name.ShouldBe("Home");
        Logged.ShouldContain(m => m.Contains("Home", StringComparison.Ordinal)
                                  && !m.Contains("when the mount is unparked", StringComparison.Ordinal));
    }

    [Fact]
    public void Left_parked_there_it_is_still_there_at_the_next_connection()
    {
        Configure("Kept", site: 3, OldHome(3), "Home", parked: true);
        _h.Session().Connect(1);
        _h.Session().Disconnect(1);

        _h.Session().Connect(1);

        ShouldStandAt(OldHome(3));
        At(Saved, "Home").ShouldBe(OldHome(3));
        Saved.Park.AtPark.ShouldBeTrue();
    }

    // Parked somewhere else, nothing stands at the old angles.
    [Fact]
    public void A_fork_parked_at_another_position_has_the_old_usual_home_put_right_at_once()
    {
        Configure("Kept", site: 3, OldHome(3), "Roof", parked: true);

        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(Home(3));
        Saved.Park.AtPark.ShouldBeTrue();
        ShouldStandAt(Roof);
        Said.ShouldBeEmpty();
    }

    // The site moved as well: the fork still stands where it was parked, and at the unpark the position goes to the
    // usual home of the new latitude.
    [Fact]
    public void A_fork_parked_at_the_old_usual_home_whose_site_has_moved_goes_to_the_home_of_the_new_latitude()
    {
        _h.Configure(1, s => Slot(3, OldHome(3), "Home", parked: true) with
        {
            DriverId = "Kept", Site = SlotSite.Of(new CustomSite { LatitudeDeg = 40, LongitudeDeg = 1 }),
            ControlMode = s.ControlMode, Limits = s.Limits, PollIntervalActiveMs = s.PollIntervalActiveMs,
            PollIntervalIdleMs = s.PollIntervalIdleMs
        });

        _h.Session().Connect(1);
        ShouldStandAt(OldHome(3));
        At(Saved, "Home").ShouldBe(OldHome(3));
        Saved.Park.Latitude.ShouldBe(3);
        Unpark();

        SessionHarness.Until(() => Saved.Park.Latitude == 40, "the latitude to be noted");
        At(Saved, "Home").ShouldBe(Home(40));
        // The log is told where it went, which is the usual home of the new latitude.
        SessionHarness.Until(
            () => Logged.Any(m => m.Contains("(0, -45)", StringComparison.Ordinal)), "the log to be told");
    }

    [Fact]
    public void A_chosen_position_in_the_band_is_as_it_was_after_a_connection()
    {
        var chosen = new AxisPosition(170, 255);
        Configure("Simulator", site: 3, chosen, "Home", parked: false);

        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(chosen);
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(chosen);
        Logged.ShouldBeEmpty();
    }
}
