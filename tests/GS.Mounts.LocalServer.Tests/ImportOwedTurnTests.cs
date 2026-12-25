using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Import;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// An import onto a saved mount leaves a turn the mount owes to be made when it next connects or is unparked. A
/// connected mount keeps its hemisphere until then, and a parked one has not moved, so positions turned under either
/// are another pose (the fix reviews of 25 December 2026, high 1 and medium 1).
/// </summary>
public sealed class ImportOwedTurnTests : IDisposable
{
    private static readonly AxisPosition Own = new(20, 35);
    private static readonly AxisPosition OwnTurned = new(160, 35);
    private static readonly AxisPosition OwnHome = new(30, 40);
    private static readonly AxisPosition OwnHomeTurned = new(150, 40);

    // Where the other mount parks: in its own southern angles, and as a northern mount is driven to the same pose.
    private static readonly AxisPosition Roof = new(150, 60);
    private static readonly AxisPosition RoofFromTheNorth = new(30, 60);

    private static readonly AxisPosition Shed = new(15, 25);

    private readonly SessionHarness _h;

    public ImportOwedTurnTests() => _h = new SessionHarness(true, new KeptParkFactory(new SimulatorDriverFactory()));

    public void Dispose() => _h.Dispose();

    private static SlotSite Site(double latitude) =>
        SlotSite.Of(new CustomSite { LatitudeDeg = latitude, LongitudeDeg = 1 });

    // The mount imported onto: a German mount in the north with a park and a home position of its own.
    private void Northern() => _h.Configure(1, s => s with
    {
        Site = Site(48), HomePosition = OwnHome,
        Park = s.Park with
        {
            Positions = [new ParkPosition("Own", Own)], Name = "Own", South = false, TrackAfterUnpark = false
        }
    });

    // The mount imported from, in the south.
    private void Southern(string? chosen) => _h.Configure(2, s => s with
    {
        Site = Site(-33),
        Park = s.Park with { Positions = [new ParkPosition("Roof", Roof)], Name = chosen, South = true }
    });

    private void Fork(int slot, string driver, double site, double made, bool parked, params ParkPosition[] positions) =>
        _h.Configure(slot, s => s with
        {
            DriverId = driver, DriverSettings = new JsonObject { ["mountType"] = "Polar" }, Site = Site(site),
            Park = s.Park with
            {
                Positions = positions, Name = null, South = false, Latitude = made, AtPark = parked,
                TrackAfterUnpark = false
            }
        });

    private static AxisGeometry ForkAt(double latitude) => new(new GeometryOptions(AlignmentMode.Polar, latitude));

    private static AxisPosition ForkHome(double latitude) => DefaultPositions.Home(ForkAt(latitude));

    private static AxisPosition ForkPark(double latitude) => DefaultPositions.Park(ForkAt(latitude));

    // The import as the server makes it, from the other mount.
    private void ImportFromTheOther(params ImportGroup[] groups)
    {
        var import = new GsServerImport(
            _h.Settings, _h.Monitor, slot => _h.Slots[slot].IsRunning, "", [], _h.Services.Drivers, _h.Sites,
            slot => _h.Slots[slot].ActiveOrNull?.Layer.Slewing == true);
        import.Apply(import.PreviewMount(1, import.Mounts(1).Single()), groups);
    }

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private AxisPosition Position(string name) => Saved.Park.Positions.Single(p => p.Name == name).Position;

    private IEnumerable<string> Said => _h.Alerts!.All()
        .Where(a => a.Key == AlertCatalog.SiteHemisphere(1)).Select(a => a.Message);

    private bool SaidTurned => Said.Any(m => m.Contains("were turned", StringComparison.Ordinal));

    private void ShouldStandAt(AxisPosition where)
    {
        var at = _h.Session().ActiveOrNull!.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.01);
    }

    private async Task Park()
    {
        await _h.Session().Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(120));
        SessionHarness.Until(() => Saved.Park.AtPark, "the park to be saved");
    }

    // The unpark is saved, and what follows it done, before the command returns.
    private void Unpark()
    {
        _h.Session().Command(layer => layer.Unpark());
        SessionHarness.Until(() => !Saved.Park.AtPark, "the unpark to be saved");
    }

    [Fact]
    public async Task A_connected_mount_parks_where_it_did_after_an_import_across_the_equator()
    {
        Northern();
        Southern(chosen: null);
        _h.Session().Connect(1);

        ImportFromTheOther(ImportGroup.Site, ImportGroup.Park);

        // The site is saved, and the turn it brings is owed: the mount's own positions are as they were.
        _h.Sites.Resolve(Saved.Site)!.Value.LatitudeDegrees.ShouldBe(-33);
        (Saved.Park.South, Position("Own"), Saved.HomePosition).ShouldBe((false, Own, OwnHome));
        await Park();
        ShouldStandAt(Own);
        var mount = _h.Session().ActiveOrNull!;
        mount.Layer.Options.ParkPosition.ShouldBe(Own);
        mount.Layer.HomePosition.ShouldBe(OwnHome);

        Unpark();

        // Nothing was turned under the mount, so there is nothing to turn back, and nothing to say of it.
        (Saved.Park.South, Position("Own"), Saved.HomePosition).ShouldBe((false, Own, OwnHome));
        Position("Roof").ShouldBe(RoofFromTheNorth);
        mount.Layer.Options.ParkPosition.ShouldBe(Own);
        mount.Layer.HomePosition.ShouldBe(OwnHome);
        SaidTurned.ShouldBeFalse();

        // The next connection makes the turn, of the imported position with the mount's own, and says which way.
        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        (Saved.Park.South, Position("Own"), Saved.HomePosition).ShouldBe((true, OwnTurned, OwnHomeTurned));
        Position("Roof").ShouldBe(Roof);
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(OwnTurned);
        Said.ShouldContain(m => m.Contains("now south", StringComparison.Ordinal)
                                && m.Contains("were turned", StringComparison.Ordinal));
        Said.ShouldNotContain(m => m.Contains("now north", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Park_positions_imported_alone_after_the_site_crossed_the_equator_are_for_the_angles_in_use()
    {
        Northern();
        Southern(chosen: "Roof");
        _h.Session().Connect(1);
        // Saved under the connected mount, which keeps its hemisphere: the turn waits for the next connection.
        _h.Settings.UpdateSlot(1, s => s with { Site = Site(-33) });

        ImportFromTheOther(ImportGroup.Park);

        // The other mount's chosen position is this one's now: the same pose, by the angles in use.
        Saved.Park.Name.ShouldBe("Roof");
        await Park();
        ShouldStandAt(RoofFromTheNorth);

        Unpark();

        (Saved.Park.South, Position("Own"), Saved.HomePosition).ShouldBe((false, Own, OwnHome));
        Position("Roof").ShouldBe(RoofFromTheNorth);
        var mount = _h.Session().ActiveOrNull!;
        mount.Layer.Options.ParkPosition.ShouldBe(RoofFromTheNorth);
        mount.Layer.HomePosition.ShouldBe(OwnHome);
        SaidTurned.ShouldBeFalse();
    }

    [Fact]
    public void A_fork_parked_at_its_usual_position_is_taken_to_stand_there_after_park_positions_are_imported()
    {
        // Parked at 10 degrees north with no park position chosen; its site has moved to 60 since.
        Fork(1, "Kept", site: 60, made: 10, parked: true, new ParkPosition("Home", ForkHome(10)));
        Fork(2, "Simulator", site: 40, made: 40, parked: false, new ParkPosition("Shed", Shed));

        ImportFromTheOther(ImportGroup.Park);

        Saved.Park.AtPark.ShouldBeTrue();
        Saved.Park.Name.ShouldBeNull();
        Position("Shed").ShouldBe(Shed);
        _h.Session().Connect(1);

        _h.Session().ActiveOrNull!.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(ForkPark(10));
        Saved.Park.Latitude.ShouldBe(10);
        Position("Home").ShouldBe(ForkHome(10));

        Unpark();

        // The move of latitude it owed is made now, and leaves the imported position alone.
        SessionHarness.Until(() => Saved.Park.Latitude == 60, "the latitude to be noted");
        Position("Home").ShouldBe(ForkHome(60));
        Position("Shed").ShouldBe(Shed);
        ShouldStandAt(ForkPark(10));
    }
}
