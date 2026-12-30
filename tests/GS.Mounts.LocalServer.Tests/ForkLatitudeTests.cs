using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A fork's home is where it looks level toward the equator, so it depends on the latitude itself and not only on the
/// side of the equator. The latitude its positions were made for is noted, and a park position at home stays at home
/// when the site moves, on either side of the equator; a parked fork is taken to stand where it was parked.
/// </summary>
public sealed class ForkLatitudeTests : IDisposable
{
    private static readonly AxisPosition Roof = new(20, 35);

    private readonly SessionHarness _h;
    private readonly KeptParkFactory _kept;

    public ForkLatitudeTests()
    {
        _kept = new KeptParkFactory(new SimulatorDriverFactory());
        _h = new SessionHarness(true, _kept);
    }

    public void Dispose() => _h.Dispose();

    private static AxisGeometry Fork(double latitude) => new(new GeometryOptions(AlignmentMode.Polar, latitude));

    private static AxisPosition Home(double latitude) => DefaultPositions.Home(Fork(latitude));

    private static AxisPosition Park(double latitude) => DefaultPositions.Park(Fork(latitude));

    // A fork with a park position at the home of 10 degrees north, and another of its own.
    private static SlotSettings Made(SlotSettings slot, double? at, string? chosen = "Home", string type = "Polar") =>
        slot with
        {
            DriverSettings = new JsonObject { ["mountType"] = type },
            Park = new ParkSettings
            {
                Positions = [new ParkPosition("Home", Home(10)), new ParkPosition("Roof", Roof)], Name = chosen,
                South = false, Latitude = at, TrackAfterUnpark = false
            }
        };

    private static SlotSettings Slot(double? at, string type = "Polar") =>
        Made(new SlotSettings { Slot = 1, DriverId = "Simulator" }, at, type: type);

    private static AxisPosition At(SlotSettings slot, string name) =>
        slot.Park.Positions.Single(p => p.Name == name).Position;

    private static void ShouldBeAt(AxisPosition at, AxisPosition where)
    {
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.01);
    }

    // ---- The rule ------------------------------------------------------------------------------------------

    [Fact]
    public void The_two_homes_are_far_apart()
    {
        Math.Abs(Home(10).Axis2Degrees - Home(60).Axis2Degrees).ShouldBeGreaterThan(40);
    }

    [Fact]
    public void Across_the_equator_a_park_position_at_home_stays_at_home_whatever_the_latitudes()
    {
        var followed = HemisphereTurn.Follow(Slot(10), -60, mirrored: false);

        At(followed, "Home").ShouldBe(Home(-60));
        At(followed, "Roof").ShouldNotBe(Roof);
        (followed.Park.South, followed.Park.Latitude).ShouldBe((true, -60));
        HemisphereTurn.Owed(followed, -60).ShouldBeFalse();
    }

    [Fact]
    public void On_the_same_side_it_stays_at_home_too_and_nothing_else_moves()
    {
        var followed = HemisphereTurn.Follow(Slot(10), 60, mirrored: false);

        At(followed, "Home").ShouldBe(Home(60));
        At(followed, "Roof").ShouldBe(Roof);
        (followed.Park.South, followed.Park.Latitude).ShouldBe((false, 60));
    }

    [Fact]
    public void With_no_latitude_noted_nothing_is_guessed_on_the_same_side_and_it_is_noted()
    {
        var followed = HemisphereTurn.Follow(Slot(null), 60, mirrored: false);

        At(followed, "Home").ShouldBe(Home(10));
        followed.Park.Latitude.ShouldBe(60);
    }

    [Fact]
    public void A_home_position_of_the_mounts_own_is_not_the_usual_home()
    {
        var followed = HemisphereTurn.Follow(Slot(10) with { HomePosition = new AxisPosition(1, 2) }, 60, false);

        At(followed, "Home").ShouldBe(Home(10));
        followed.HomePosition.ShouldBe(new AxisPosition(1, 2));
    }

    [Fact]
    public void A_German_mount_is_as_it_was_and_has_no_latitude_noted()
    {
        var german = Slot(null, "GermanPolar");

        HemisphereTurn.Follow(german, 60, mirrored: false).ShouldBeSameAs(german);
        HemisphereTurn.Follow(german, -60, mirrored: false).Park.Latitude.ShouldBeNull();
    }

    // ---- Connecting ----------------------------------------------------------------------------------------

    private void Configure(string driver, double site, double? made, string? chosen, bool parked) =>
        _h.Configure(1, s =>
        {
            var slot = Made(s, made, chosen) with
            {
                DriverId = driver, Site = SlotSite.Of(new CustomSite { LatitudeDeg = site, LongitudeDeg = 1 })
            };
            return slot with { Park = slot.Park with { AtPark = parked } };
        });

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private IEnumerable<string> Said => _h.Alerts!.All()
        .Where(a => a.Key == AlertCatalog.SiteHemisphere(1)).Select(a => a.Message);

    private void ShouldStandAt(AxisPosition where) =>
        ShouldBeAt(_h.Session().ActiveOrNull!.State.ReadFreshPosition(), where);

    private void Unpark()
    {
        _h.Session().Command(layer => layer.Unpark());
        SessionHarness.Until(() => !Saved.Park.AtPark, "the unpark to be saved");
    }

    [Fact]
    public void Connecting_at_another_latitude_moves_the_home_park_position_and_says_nothing_of_a_turn()
    {
        Configure("Simulator", site: 60, made: 10, "Roof", parked: false);

        _h.Session().Connect(1);

        At(Saved, "Home").ShouldBe(Home(60));
        At(Saved, "Roof").ShouldBe(Roof);
        Saved.Park.Latitude.ShouldBe(60);
        Said.ShouldBeEmpty();
    }

    [Fact]
    public void A_fork_parked_at_its_usual_position_stands_where_the_old_latitude_put_it()
    {
        Configure("Kept", site: 60, made: 10, chosen: null, parked: true);

        _h.Session().Connect(1);

        _h.Session().ActiveOrNull!.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(Park(10));
        Saved.Park.Latitude.ShouldBe(10);
        Said.ShouldContain(m => m.Contains("when the mount is unparked", StringComparison.Ordinal));

        Unpark();

        SessionHarness.Until(() => Saved.Park.Latitude == 60, "the latitude to be noted");
        var mount = _h.Session().ActiveOrNull!;
        SessionHarness.Until(() => mount.Layer.Options.ParkPosition == Park(60), "the mount to take up the park of here");
        ShouldStandAt(Park(10));
        At(Saved, "Home").ShouldBe(Home(60));
    }

    [Fact]
    public void Left_parked_it_is_still_there_at_the_next_connection()
    {
        Configure("Kept", site: 60, made: 10, chosen: null, parked: true);
        _h.Session().Connect(1);
        _h.Session().Disconnect(1);

        _h.Session().Connect(1);

        ShouldStandAt(Park(10));
        Saved.Park.Latitude.ShouldBe(10);
    }

    // A program sends the place of a saved site at another latitude, and the slot is linked to it while the mount is
    // parked. Nothing has moved.
    [Theory]
    [InlineData("Home")]
    [InlineData(null)]
    public void A_fork_parked_at_home_whose_pushed_site_is_linked_stands_where_it_was_parked(string? chosen)
    {
        Configure("Kept", site: 10, made: 10, chosen, parked: true);
        ISiteManager sites = _h.Sites;
        var hill = sites.Create(new SiteInput("Hill", 60, 1, 0));
        var time = new FakeTimeProvider();
        using var slots = new SlotManager(_h.Services with { SiteTime = time });
        var session = slots[1];
        session.Connect(1);
        var parked = chosen is null ? Park(10) : Home(10);
        ShouldBeAt(session.Mount.State.ReadFreshPosition(), parked);

        session.SitePushes.Change(
            1, _h.Settings, s => sites.OwnCopy(s.Site)!, own => own with { LatitudeDeg = 60 }).ShouldBeTrue();
        time.Advance(TimeSpan.FromSeconds(5));
        Saved.Site.ShouldBe(SlotSite.LinkedTo(hill.Id));
        session.Disconnect(1);
        session.Connect(1);

        session.Mount.Layer.AtPark.ShouldBeTrue();
        ShouldBeAt(session.Mount.State.ReadFreshPosition(), parked);
    }

    // The watchdog and a limit park at Default by name whatever is chosen. It is saved as Default, with the latitude it
    // was worked out for, and not as the position that was chosen.
    [Fact]
    public void A_fork_sent_to_Default_by_name_stands_there_when_the_site_has_moved()
    {
        Configure("Kept", site: 10, made: 10, "Roof", parked: false);
        _h.Session().Connect(1);

        _h.Session().Command(layer => { _ = layer.ParkAt(Park(10), "Default"); });

        SessionHarness.Until(() => Saved.Park.AtPark, "the park to be saved", 120);
        (Saved.Park.Name, Saved.Park.Latitude).ShouldBe((null, 10));
        _h.Session().Disconnect(1);
        _h.Settings.UpdateSlot(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 60, LongitudeDeg = 1 })
        });

        _h.Session().Connect(1);

        _h.Session().ActiveOrNull!.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(Park(10));
    }

    // A latitude that waited for the mount to be at rest is taken up by the save of the park position's name, just
    // before the park begins. Default is then the new latitude's, and not the one worked out before.
    [Fact]
    public void A_fork_sent_to_Default_by_name_as_its_site_moves_parks_at_the_Default_of_the_new_latitude()
    {
        var layer = Connected(new LimitActionSettings());
        layer.ParkingAtNamed += (_, _) => MoveSite(60);

        _h.Session().Command(it => { _ = it.ParkAt(it.UsualParkPosition, "Default", usual: true); });

        ShouldBeParkedAtTheDefaultOf(60, layer);
    }

    [Fact]
    public void A_fork_that_a_limit_parks_at_Default_as_its_site_moves_parks_at_the_Default_of_the_new_latitude()
    {
        var layer = Connected(new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Default" });
        layer.ParkingAtLimit += (_, _) => MoveSite(60);
        // A degree past a fork's axis travel.
        layer.ReSyncToPark(new AxisPosition(116, 35));

        layer.Tracking = true;

        ShouldBeParkedAtTheDefaultOf(60, layer);
    }

    // At 10 degrees north, with Roof chosen. What a test adds to the layer's events comes after the server's own.
    private PointingLayer Connected(LimitActionSettings actions)
    {
        Configure("Kept", site: 10, made: 10, "Roof", parked: false);
        _h.Settings.UpdateSlot(1, s => s with
        {
            DriverSettings = new JsonObject { ["mountType"] = "Polar", ["maximumRate"] = 20, ["acceleration"] = 20 },
            LimitActions = actions
        });
        _h.Session().Connect(1);
        return _h.Session().Mount.Layer;
    }

    private void MoveSite(double latitude) => _h.Settings.UpdateSlot(1, s => s with
    {
        Site = SlotSite.Of(new CustomSite { LatitudeDeg = latitude, LongitudeDeg = 1 })
    });

    private void ShouldBeParkedAtTheDefaultOf(double latitude, PointingLayer layer)
    {
        // Saved or told of before the park ends.
        SessionHarness.Until(() => layer.AtPark, "the mount to park", 120);
        ShouldStandAt(Park(latitude));
        (Saved.Park.AtPark, Saved.Park.Name, Saved.Park.Latitude).ShouldBe((true, null, latitude));
        _h.Alerts!.All().ShouldNotContain(a => a.Key == AlertCatalog.ParkNotSaved(1) && !a.Resolved);
    }

    [Fact]
    public void A_fork_parked_at_home_across_the_equator_stands_there_and_its_position_goes_home_when_unparked()
    {
        Configure("Kept", site: -60, made: 10, "Home", parked: true);

        _h.Session().Connect(1);
        ShouldStandAt(Home(10));
        Unpark();

        SessionHarness.Until(() => Saved.Park.South == true, "the turn to be saved");
        At(Saved, "Home").ShouldBe(Home(-60));
        Saved.Park.Latitude.ShouldBe(-60);
    }

    [Fact]
    public void A_site_moved_under_a_connected_fork_takes_the_home_park_position_with_it()
    {
        Configure("Simulator", site: 10, made: 10, "Roof", parked: false);
        _h.Session().Connect(1);

        _h.Settings.UpdateSlot(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 60, LongitudeDeg = 1 })
        });

        SessionHarness.Until(() => Saved.Park.Latitude == 60, "the latitude to be noted");
        At(Saved, "Home").ShouldBe(Home(60));
    }

    // The latitude noted may be behind the one in use: a site moved while the mount was slewing is not followed then.
    [Fact]
    public async Task Parking_at_the_usual_position_notes_the_latitude_it_was_parked_at()
    {
        Configure("Kept", site: 60, made: 60, chosen: null, parked: false);
        _h.Session().Connect(1);
        _h.Settings.UpdateSlot(1, s => s with { Park = s.Park with { Latitude = 10 } });

        await _h.Session().Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(120));

        SessionHarness.Until(() => Saved.Park.AtPark, "the park to be saved");
        Saved.Park.Latitude.ShouldBe(60);
        ShouldStandAt(Park(60));
    }

    [Fact]
    public async Task A_fork_whose_site_is_changed_while_it_parks_is_found_again_where_it_parked()
    {
        Configure("Kept", site: 10, made: 10, chosen: null, parked: false);
        _h.Session().Connect(1);
        // Told as the park begins, by the thread that begins it: the mount is slewing, and cannot arrive before this
        // has returned.
        var slewing = false;
        _h.Session().Mount.Layer.Noted += (_, note) =>
        {
            if (note.Method != "SlewMount") return;
            slewing = _h.Session().Mount.Layer.Slewing;
            _h.Settings.UpdateSlot(1, s => s with
            {
                Site = SlotSite.Of(new CustomSite { LatitudeDeg = 60, LongitudeDeg = 1 })
            });
        };

        await _h.Session().Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(120));

        slewing.ShouldBeTrue();
        Saved.Park.AtPark.ShouldBeTrue();
        ShouldStandAt(Park(10));

        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        _h.Session().Mount.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(Park(10));
    }

    // ---- A file from before the latitude was noted ---------------------------------------------------------------

    [Theory]
    [InlineData("Polar", 33.0)]
    [InlineData("GermanPolar", null)]
    public void The_server_notes_a_forks_latitude_as_it_starts(string type, double? noted)
    {
        var folder = Path.GetDirectoryName(_h.SettingsFile)!;
        var location = new DataLocation(folder, Path.Combine(folder, "logs"), null, null);
        _h.Settings.UpdateSlot(2, s => s with
        {
            DriverId = "Simulator", DriverSettings = new JsonObject { ["mountType"] = type },
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 33, LongitudeDeg = 151 }),
            Park = s.Park with { South = false }
        });

        var again = ServerData.Open(location, [new SimulatorDriverFactory(), _kept]);

        again.Settings.GetSlot(2).Park.Latitude.ShouldBe(noted);
    }

    // The mark is what the health check shows of a slot that loading changed. What the server notes of a slot by
    // itself as it starts is not a save by anyone who has seen it.
    [Fact]
    public void Noting_the_latitude_as_the_server_starts_leaves_a_slot_marked_as_changed_by_loading()
    {
        var folder = Path.GetDirectoryName(_h.SettingsFile)!;
        var location = new DataLocation(folder, Path.Combine(folder, "logs"), null, null);
        _h.Settings.UpdateSlot(2, s => s with
        {
            DriverId = "Simulator", DriverSettings = new JsonObject { ["mountType"] = "Polar" },
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 33, LongitudeDeg = 151 }),
            Park = s.Park with
            {
                Positions = [new ParkPosition("Roof", Roof)], Name = "Roof", South = false, AtPark = true
            }
        });
        // Edited by hand: the position the fork is parked at can no longer be used.
        File.WriteAllText(_h.SettingsFile,
            File.ReadAllText(_h.SettingsFile).Replace("\"axis1Degrees\": 20", "\"axis1Degrees\": 400"));
        File.ReadAllText(_h.SettingsFile).ShouldContain("400");

        var again = ServerData.Open(location, [new SimulatorDriverFactory(), _kept]);

        var slot = again.Settings.GetSlot(2);
        (slot.Park.AtPark, slot.Park.Latitude).ShouldBe((false, 33));
        again.Settings.ResetSlots.ShouldContain(2);
    }

    [Fact]
    public void A_fork_that_owes_a_turn_has_no_latitude_noted_for_it()
    {
        var noted = HemisphereTurn.Noted(Slot(null), -33);

        noted.Park.Latitude.ShouldBeNull();
        HemisphereTurn.Noted(Slot(null), 33).Park.Latitude.ShouldBe(33);
    }
}
