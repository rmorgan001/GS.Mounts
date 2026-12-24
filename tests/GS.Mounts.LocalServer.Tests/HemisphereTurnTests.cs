using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Park and home positions follow a site moved across the equator, however the site was changed: they are turned when
/// the mount next connects.
/// </summary>
public sealed class HemisphereTurnTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly string _folder =
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gsm-turn-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static SlotSettings Slot(bool? madeSouth) => new()
    {
        Slot = 1,
        DriverId = "SkyWatcher",
        Park = new ParkSettings
        {
            Positions = [new ParkPosition("Roof", new AxisPosition(20, 35))],
            Name = "Roof",
            South = madeSouth
        }
    };

    private static AxisPosition Roof(SlotSettings slot) => slot.Park.Positions.Single().Position;

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void Where_the_hemisphere_has_not_changed_nothing_moves(bool? madeSouth)
    {
        var followed = HemisphereTurn.Follow(Slot(madeSouth), 48, mirrored: true);

        Roof(followed).ShouldBe(new AxisPosition(20, 35));
        followed.Park.South.ShouldBe(false);
    }

    // The second axis of a mirrored mount (Sky-Watcher) counts the other way north of the equator only.
    [Theory]
    [InlineData(false, 35)]
    [InlineData(true, 145)]
    public void Across_the_equator_the_positions_are_turned_once(bool mirrored, double axis2)
    {
        var followed = HemisphereTurn.Follow(Slot(false), -48, mirrored);

        Roof(followed).Axis1Degrees.ShouldBe(160, 0.001);
        Roof(followed).Axis2Degrees.ShouldBe(axis2, 0.001);
        followed.Park.South.ShouldBe(true);
        Roof(HemisphereTurn.Follow(followed, -48, mirrored)).ShouldBe(Roof(followed));
    }

    [Fact]
    public void Connecting_at_a_site_across_the_equator_turns_them_and_says_so()
    {
        _h.Configure(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = -48, LongitudeDeg = 1 }),
            Park = s.Park with
            {
                Positions = [new ParkPosition("Roof", new AxisPosition(20, 35))], Name = "Roof", South = false
            }
        });

        _h.Session().Connect(1);

        var saved = _h.Settings.GetSlot(1);
        saved.Park.South.ShouldBe(true);
        Roof(saved).ShouldNotBe(new AxisPosition(20, 35));
        _h.Alerts!.All().ShouldContain(a => a.Key == AlertCatalog.SiteHemisphere(1)
                                            && a.Message.Contains("turned", StringComparison.Ordinal));
    }

    [Fact]
    public void Connecting_notes_the_hemisphere_of_positions_that_have_none()
    {
        _h.Configure(1);

        _h.Session().Connect(1);

        _h.Settings.GetSlot(1).Park.South.ShouldNotBeNull();
    }

    // A file written by an earlier version: noted as the server starts, before a site can be changed.
    [Fact]
    public void The_server_notes_the_hemisphere_of_each_configured_mount_as_it_starts()
    {
        var location = new DataLocation(_folder, Path.Combine(_folder, "logs"), null, null);
        var first = ServerData.Open(location, [new Drivers.Simulator.SimulatorDriverFactory()]);
        first.Settings.UpdateSlot(2, s => s with
        {
            DriverId = "Simulator", Site = SlotSite.Of(new CustomSite { LatitudeDeg = -33, LongitudeDeg = 151 })
        });

        var again = ServerData.Open(location, [new Drivers.Simulator.SimulatorDriverFactory()]);

        again.Settings.GetSlot(2).Park.South.ShouldBe(true);
    }
}
