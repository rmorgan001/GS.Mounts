using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Park and home positions are axis angles, made for the mount they were saved on: a real mount put in the
/// simulator's place on the Setup page does not keep them.
/// </summary>
public sealed class SetupParkTests
{
    private readonly WizardSetup _setup = new();

    private static readonly ParkSettings Positions = new()
    {
        Positions = [new ParkPosition("Park Home", new(90, 90)), new ParkPosition("Flats", new(10, 20))],
        Name = "Park Home"
    };

    public SetupParkTests() => _setup.Slots[1] = new SlotSettings
    {
        Slot = 1, DriverId = "Simulator", Park = Positions, HomePosition = new AxisPosition(91, 90),
        LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Flats" },
        Watchdog = new WatchdogSettings { ParkName = "Flats" }
    };

    private SlotSetupViewModel View() => new(_setup, 1, new WizardSites());

    private SlotSettings Saved(SlotSetupViewModel view)
    {
        view.Save().ShouldBeTrue(view.ErrorMessage);
        return _setup.Slots[1];
    }

    [Fact]
    public void A_real_mount_does_not_take_over_the_simulators_positions()
    {
        var view = View();

        view.DriverId = "SkyWatcher";

        view.ParkNames.ShouldBeEmpty();
        view.ParkName.ShouldBeEmpty();
        var saved = Saved(view);
        saved.Park.Positions.ShouldBeEmpty();
        saved.Park.Name.ShouldBeNull();
        saved.HomePosition.ShouldBeNull();
        (saved.LimitActions.Meridian, saved.LimitActions.MeridianPark).ShouldBe((LimitAction.StopTracking, null));
        saved.Watchdog.ParkName.ShouldBeNull();
        SettingsValidator.Check(saved).ShouldBeEmpty();
    }

    [Fact]
    public void Back_to_the_simulator_they_return()
    {
        var view = View();
        view.DriverId = "SkyWatcher";

        view.DriverId = "Simulator";

        view.ParkNames.ShouldBe(["Park Home", "Flats"]);
        var saved = Saved(view);
        saved.Park.Positions.ShouldBe(Positions.Positions);
        saved.Park.Name.ShouldBe("Park Home");
        saved.HomePosition.ShouldBe(new AxisPosition(91, 90));
        saved.LimitActions.MeridianPark.ShouldBe("Flats");
        saved.Watchdog.ParkName.ShouldBe("Flats");
    }

    [Fact]
    public void Positions_saved_meanwhile_do_not_put_them_back_on_the_page()
    {
        var view = View();
        view.DriverId = "SkyWatcher";

        view.RefreshParks();

        view.ParkNames.ShouldBeEmpty();
        Saved(view).Park.Positions.ShouldBeEmpty();
    }

    [Fact]
    public void A_real_mount_already_set_up_keeps_its_positions()
    {
        _setup.Slots[1] = _setup.Slots[1] with { DriverId = "SkyWatcher" };
        var view = View();

        var saved = Saved(view);

        saved.Park.Positions.ShouldBe(Positions.Positions);
        saved.HomePosition.ShouldBe(new AxisPosition(91, 90));
    }
}
