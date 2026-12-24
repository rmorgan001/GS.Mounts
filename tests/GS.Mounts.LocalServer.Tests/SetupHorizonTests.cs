using GS.Mounts.Abstractions.Settings;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount set up on the Setup page starts with the wizard's horizon limit.</summary>
public sealed class SetupHorizonTests
{
    private readonly WizardSetup _setup = new();

    private SlotSetupViewModel View(int slot) => new(_setup, slot, new WizardSites());

    private LimitSettings? Saved(int slot, SlotSetupViewModel view)
    {
        view.Save().ShouldBeTrue(view.ErrorMessage);
        return _setup.Slots[slot].Limits;
    }

    private void Simulated(LimitSettings? limits = null) =>
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "Simulator", Limits = limits };

    [Fact]
    public void A_new_mount_has_the_horizon_as_its_limit()
    {
        var view = View(2);
        view.MinimumAltitude.ShouldBe("0");

        view.DriverId = "SkyWatcher";

        Saved(2, view).ShouldBe(new LimitSettings(0, 15, 15));
    }

    [Fact]
    public void A_limit_taken_off_a_new_mount_stays_off()
    {
        var view = View(2);

        view.MinimumAltitude = "";

        Saved(2, view)!.MinimumAltitudeDegrees.ShouldBe(-90);
    }

    [Fact]
    public void A_slot_saved_with_no_mount_is_given_nothing()
    {
        var view = View(2);
        view.DriverId = "";

        Saved(2, view).ShouldBeNull();
    }

    [Fact]
    public void A_real_mount_in_the_simulators_place_gets_the_limit_and_shows_it()
    {
        Simulated();
        var view = View(1);
        view.MinimumAltitude.ShouldBeEmpty();

        view.DriverId = "SkyWatcher";

        view.MinimumAltitude.ShouldBe("0");
        Saved(1, view).ShouldBe(new LimitSettings(0, 15, 15));
    }

    [Fact]
    public void Back_to_the_simulator_nothing_is_added()
    {
        Simulated();
        var view = View(1);
        view.DriverId = "SkyWatcher";

        view.DriverId = "Simulator";

        view.MinimumAltitude.ShouldBeEmpty();
        Saved(1, view).ShouldBeNull();
    }

    [Fact]
    public void The_simulators_own_limit_goes_with_the_slot()
    {
        Simulated(new LimitSettings(10, 15, 15));
        var view = View(1);

        view.DriverId = "SkyWatcher";

        Saved(1, view).ShouldBe(new LimitSettings(10, 15, 15));
    }

    // Set up before this, and working: a save does not add a limit to it.
    [Fact]
    public void A_mount_already_set_up_without_a_limit_is_left_without()
    {
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "SkyWatcher" };
        var view = View(1);
        view.MinimumAltitude.ShouldBeEmpty();

        Saved(1, view).ShouldBeNull();
    }

    // Limits saved with no horizon, as changing only an hour angle on Setup leaves them.
    [Fact]
    public void A_real_mount_in_the_simulators_place_is_offered_the_horizon_though_other_limits_are_saved()
    {
        Simulated(new LimitSettings(-90, 20, 15));
        var view = View(1);
        view.MinimumAltitude.ShouldBeEmpty();

        view.DriverId = "SkyWatcher";

        view.MinimumAltitude.ShouldBe("0");
        Saved(1, view).ShouldBe(new LimitSettings(0, 20, 15));
    }

    [Fact]
    public void Offered_so_it_can_be_taken_off_and_goes_when_the_simulator_is_chosen_again()
    {
        Simulated(new LimitSettings(-90, 20, 15));
        var view = View(1);
        view.DriverId = "SkyWatcher";
        view.DriverId = "Simulator";
        view.MinimumAltitude.ShouldBeEmpty();

        view.DriverId = "SkyWatcher";
        view.MinimumAltitude = "";

        Saved(1, view).ShouldBe(new LimitSettings(-90, 20, 15));
    }
}
