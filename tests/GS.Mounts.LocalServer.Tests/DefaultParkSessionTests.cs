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
using System.Text.Json.Nodes;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Default is the built-in park position of a connected mount: setting the park with it chosen saves a new position,
/// and a park at it is saved and told of as Default.
/// </summary>
public sealed class DefaultParkSessionTests : IDisposable
{
    // Away from a German mount's Default and home, which are both at 90, 90.
    private static readonly AxisPosition Away = new(70, 60);

    private readonly SessionHarness _h = new(true, new KeptParkFactory(new SimulatorDriverFactory()));
    private readonly ServerLifetime _lifetime;

    public DefaultParkSessionTests() => _lifetime = new(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private ActiveMount Mount => _h.Slots[1].Mount;

    private AxisPosition Stands => Mount.State.ReadFreshPosition();

    private static ParkPosition Roof => new("Roof", Away);

    private static void ShouldBeAt(AxisPosition at, AxisPosition where)
    {
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.1);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.1);
    }

    private AxisPosition At(string name) => Saved.Park.Positions.Single(p => p.Name == name).Position;

    private void Configure(string? chosen, params ParkPosition[] positions) => _h.Configure(1, s => s with
    {
        DriverId = "Kept",
        DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
        Park = new ParkSettings { Positions = positions, Name = chosen, TrackAfterUnpark = false }
    });

    private static AxisPosition ChosenOf(SlotSettings slot) =>
        slot.Park.Positions.FirstOrDefault(p => p.Name == slot.Park.Name)?.Position ?? new AxisPosition(90, 90);

    // The mount is taken to Roof by a park there, which ends by itself. Then the positions and the choice are the test's.
    private void StandAway(string? chosen, params ParkPosition[] positions)
    {
        Configure("Roof", Roof);
        _h.Slots[1].Connect(1);
        Park();
        _h.Slots[1].Command(layer => layer.Unpark());
        SessionHarness.Until(() => !Saved.Park.AtPark, "the unpark to be saved");
        _h.Alerts!.All().Single(a => a.Key == "slot1.park.done").Message.ShouldBe("Parked at Roof");
        _h.Settings.UpdateSlot(1, s => s with { Park = s.Park with { Positions = positions, Name = chosen } });
        SessionHarness.Until(() => Mount.Layer.Options.ParkPosition == ChosenOf(Saved), "the mount to take up the choice");
        ShouldBeAt(Stands, Away);
    }

    private void Park()
    {
        _h.Slots[1].Command(layer => { _ = layer.Park(); });
        UntilParked();
    }

    private void UntilParked()
    {
        SessionHarness.Until(() => Saved.Park.AtPark, "the park to be saved", 120);
        SessionHarness.Until(() => Mount.Layer.AtPark && !Mount.Layer.Slewing, "the park to end");
    }

    private void ShouldSayParkedAt(string name)
    {
        // The notice follows the save.
        SessionHarness.Until(
            () => _h.Alerts!.All().Any(a => a.Key == "slot1.park.done" && a.Message == $"Parked at {name}"),
            $"\"Parked at {name}\" to be said; there is "
            + string.Join(" | ", _h.Alerts!.All().Select(a => a.Message)));
    }

    // No page is open: only the program.
    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        return telescope;
    }

    // ---- Set park ----------------------------------------------------------------------------------------------

    [Fact]
    public void Set_park_with_Default_chosen_makes_Default1_and_chooses_it()
    {
        StandAway(null, Roof);

        _h.Slots[1].Command(layer => layer.SetPark());

        Saved.Park.Positions.Select(p => p.Name).ShouldBe(["Roof", "Default1"]);
        ShouldBeAt(At("Default1"), Away);
        At("Roof").ShouldBe(Away);
        Saved.Park.Name.ShouldBe("Default1");
        _h.Monitor.Entries.ShouldContain((MonitorType.Information, 1, "Park position Default1 set"));
    }

    [Fact]
    public void The_lowest_free_number_is_used()
    {
        ParkPosition[] own = [new("Default1", new(1, 1)), new("Default3", new(3, 3))];
        StandAway(null, own);

        _h.Slots[1].Command(layer => layer.SetPark());

        Saved.Park.Positions.Take(2).ShouldBe(own);
        Saved.Park.Positions.Skip(2).ShouldHaveSingleItem().Name.ShouldBe("Default2");
        ShouldBeAt(At("Default2"), Away);
        Saved.Park.Name.ShouldBe("Default2");
    }

    [Fact]
    public void Set_park_with_another_chosen_writes_over_that_one()
    {
        StandAway("Roof", new("Roof", new(1, 2)), new("Wall", new(3, 4)));

        _h.Slots[1].Command(layer => layer.SetPark());

        Saved.Park.Positions.Select(p => p.Name).ShouldBe(["Wall", "Roof"], ignoreOrder: true);
        ShouldBeAt(At("Roof"), Away);
        At("Wall").ShouldBe(new AxisPosition(3, 4));
        Saved.Park.Name.ShouldBe("Roof");
    }

    [Fact]
    public void ASCOM_SetPark_then_Park_goes_to_the_new_position()
    {
        StandAway(null, Roof);
        var telescope = Telescope();

        telescope.SetPark();
        telescope.FindHome();
        SessionHarness.Until(() => telescope.AtHome && !telescope.Slewing, "home", 120);
        Stands.Axis2Degrees.ShouldBe(90, 0.1);
        telescope.Park();
        SessionHarness.Until(() => telescope.AtPark, "the park", 120);

        ShouldBeAt(Stands, Away);
        UntilParked();
        Saved.Park.Name.ShouldBe("Default1");
        ShouldSayParkedAt("Default1");
    }

    [Fact]
    public void ASCOM_SetPark_then_Park_at_once_stays_there()
    {
        StandAway(null, Roof);
        var telescope = Telescope();

        telescope.SetPark();
        telescope.Park();
        SessionHarness.Until(() => telescope.AtPark, "the park", 120);

        ShouldBeAt(Stands, Away);
        UntilParked();
        Saved.Park.Name.ShouldBe("Default1");
    }

    // Connecting writes a parked mount's saved angles into its counters, so a file that says it is parked somewhere
    // else has the mount believed to stand where it does not. Connected again before the park, the mount goes by what
    // the file says its park position is; this one is then at home, as a mount switched on afresh.
    [Theory]
    [InlineData("page", false)]
    [InlineData("phone", false)]
    [InlineData("ASCOM", false)]
    [InlineData("page", true)]
    [InlineData("ASCOM", true)]
    public void A_mount_whose_park_was_set_with_nothing_chosen_is_after_a_restart_where_it_was_parked(
        string road, bool connectedAgain)
    {
        void Again(Action leave, Action come)
        {
            if (!connectedAgain) return;
            leave();
            _h.Slots[1].Disconnect(1);
            _h.Slots[1].ActiveOrNull.ShouldBeNull();
            come();
            ShouldBeAt(Stands, new AxisPosition(90, 90));
        }
        StandAway(null);
        if (road == "ASCOM")
        {
            var telescope = Telescope();
            telescope.SetPark();
            Again(() => telescope.Connected = false, () => telescope.Connected = true);
            telescope.Park();
        }
        else
        {
            var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory(),
                client: road == "phone" ? MountPanel.PhoneClient : MountPanel.Client);
            panel.Connect();
            panel.SetPark();
            Again(panel.Disconnect, panel.Connect);
            panel.Park();
        }
        UntilParked();
        var stood = Stands;
        _h.Slots.Dispose();

        var settings = new SettingsService(Path.GetDirectoryName(_h.SettingsFile)!, _h.Services.Drivers);
        using var slots = new SlotManager(_h.Services with
        {
            Settings = settings, Sites = new SiteManager(Path.GetDirectoryName(_h.SettingsFile)!, settings)
        });
        slots[1].Connect(1);

        var park = settings.GetSlot(1).Park;
        (park.AtPark, park.Name).ShouldBe((true, "Default1"));
        ShouldBeAt(park.Positions.ShouldHaveSingleItem().Position, stood);
        ShouldBeAt(stood, Away);
        slots[1].Mount.Layer.AtPark.ShouldBeTrue();
        ShouldBeAt(slots[1].Mount.State.ReadFreshPosition(), stood);
        settings.LoadMessages.ShouldBeEmpty("the file was read as it is");
    }

    // ---- What a park is called -------------------------------------------------------------------------------------

    [Fact]
    public void Parked_at_Default_is_said_by_name()
    {
        Configure(null);
        _h.Slots[1].Connect(1);

        Park();

        ShouldSayParkedAt("Default");
        Saved.Park.Name.ShouldBeNull();
    }

    // As the watchdog parks at the position it is set to.
    [Fact]
    public void A_park_sent_to_Default_by_name_is_saved_as_Default()
    {
        StandAway("Roof", Roof);

        _h.Slots[1].Command(layer => { _ = layer.ParkAt(layer.UsualParkPosition, "Default"); });

        UntilParked();
        Saved.Park.Name.ShouldBeNull();
        ShouldSayParkedAt("Default");
        ShouldBeAt(Stands, new AxisPosition(90, 90));
    }
}
