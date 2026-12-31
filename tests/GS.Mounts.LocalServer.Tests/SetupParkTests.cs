using System.Globalization;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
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

    public SetupParkTests()
    {
        _setup.Fields =
        [
            new("mountType", SettingFieldType.Choice, "SkyWatcherMountType",
                Choices: Enum.GetNames<AlignmentMode>(), OnPage: true)
        ];
        _setup.Slots[1] = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", Park = Positions, HomePosition = new AxisPosition(91, 90),
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Flats" },
            Watchdog = new WatchdogSettings { ParkName = "Flats" }
        };
    }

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
        view.ParkName.ShouldBe("Default");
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

    // ---- Asking before another driver removes things --------------------------------------------------------

    [Fact]
    public void A_driver_that_would_remove_the_positions_is_asked_about_and_names_them()
    {
        var view = View();

        view.ChooseDriver("SkyWatcher");

        view.AskedDriver.ShouldBe("SkyWatcher");
        view.DriverId.ShouldBe("Simulator");
        view.ParkNames.ShouldBe(["Park Home", "Flats"]);
        view.AskedDriverDropsPositions.ShouldBeTrue();
        view.PositionsAtStake.ShouldBe(["Park Home", "Flats"]);

        view.AcceptDriver();

        view.AskedDriver.ShouldBeNull();
        view.DriverId.ShouldBe("SkyWatcher");
        view.ParkNames.ShouldBeEmpty();

        // The old one again, before saving, is no loss and puts them back.
        view.ChooseDriver("Simulator");

        view.AskedDriver.ShouldBeNull();
        view.ParkNames.ShouldBe(["Park Home", "Flats"]);
    }

    // By way of "Not configured", which takes nothing away by itself.
    [Fact]
    public void The_positions_are_asked_about_however_the_other_driver_is_reached()
    {
        var view = View();
        view.ChooseDriver("");
        view.AskedDriver.ShouldBeNull();

        view.ChooseDriver("SkyWatcher");

        view.AskedDriver.ShouldBe("SkyWatcher");
        view.AskedDriverDropsPositions.ShouldBeTrue();
    }

    [Fact]
    public void Cancel_leaves_the_driver_and_the_positions()
    {
        var view = View();
        view.ChooseDriver("SkyWatcher");

        view.CancelDriver();

        view.AskedDriver.ShouldBeNull();
        view.DriverId.ShouldBe("Simulator");
        Saved(view).Park.Positions.ShouldBe(Positions.Positions);
    }

    [Fact]
    public void A_driver_change_with_nothing_to_lose_is_not_asked_about()
    {
        _setup.Slots[1] = _setup.Slots[1] with
        {
            Park = new ParkSettings(), HomePosition = null, LimitActions = new LimitActionSettings(),
            Watchdog = new WatchdogSettings()
        };
        var view = View();

        view.ChooseDriver("SkyWatcher");

        view.AskedDriver.ShouldBeNull();
        view.DriverId.ShouldBe("SkyWatcher");
    }

    // A real mount's positions stay under another real driver, but it is no longer marked parked.
    [Fact]
    public void A_parked_mount_is_asked_about_another_driver_that_keeps_its_positions()
    {
        _setup.Slots[1] = _setup.Slots[1] with { DriverId = "SkyWatcher", Park = Positions with { AtPark = true } };
        var view = View();

        view.ChooseDriver("Celestron");

        view.AskedDriver.ShouldBe("Celestron");
        view.ParkedAtStake.ShouldBeTrue();
        view.AskedDriverDropsPositions.ShouldBeFalse();
    }

    private void SetUp(string mountType) => _setup.Slots[1] = _setup.Slots[1] with
    {
        DriverId = "SkyWatcher", DriverSettings = new() { ["mountType"] = mountType }
    };

    [Fact]
    public void Changing_the_type_of_a_set_up_mount_drops_its_positions_and_says_so_first()
    {
        SetUp("GermanPolar");
        var view = View();
        view.PositionsDropped.ShouldBeFalse();

        view.SetField("mountType", "AltAz");

        // Asked first, with nothing changed yet.
        view.AskedType.ShouldBe("AltAz");
        view.Fields["mountType"].ShouldBe("GermanPolar");
        view.PositionsAtStake.ShouldBe(["Park Home", "Flats"]);
        view.LimitsAtStake.ShouldBeTrue();
        view.ParkedAtStake.ShouldBeFalse();
        view.ParkNames.ShouldBe(["Park Home", "Flats"]);

        view.AcceptType();

        view.AskedType.ShouldBeNull();
        view.PositionsDropped.ShouldBeTrue();
        view.ParkNames.ShouldBeEmpty();
        var saved = Saved(view);
        saved.Park.Positions.ShouldBeEmpty();
        saved.HomePosition.ShouldBeNull();
        (saved.LimitActions.Meridian, saved.LimitActions.MeridianPark).ShouldBe((LimitAction.StopTracking, null));
        saved.Watchdog.ParkName.ShouldBeNull();
        ((string?)saved.DriverSettings["mountType"]).ShouldBe("AltAz");
        SettingsValidator.Check(saved).ShouldBeEmpty();
        view.PositionsDropped.ShouldBeFalse();
    }

    [Fact]
    public void Choosing_the_saved_type_again_keeps_them()
    {
        SetUp("GermanPolar");
        var view = View();
        view.SetField("mountType", "Polar");
        view.AcceptType();

        view.SetField("mountType", "GermanPolar");
        view.AskedType.ShouldBeNull();

        view.PositionsDropped.ShouldBeFalse();
        view.ParkNames.ShouldBe(["Park Home", "Flats"]);
        var saved = Saved(view);
        saved.Park.Positions.ShouldBe(Positions.Positions);
        saved.LimitActions.MeridianPark.ShouldBe("Flats");
    }

    [Fact]
    public void A_real_mount_in_the_simulators_place_says_so_too()
    {
        var view = View();

        view.DriverId = "SkyWatcher";

        view.PositionsDropped.ShouldBeTrue();
    }

    [Fact]
    public void With_no_positions_there_is_nothing_to_say()
    {
        SetUp("GermanPolar");
        _setup.Slots[1] = _setup.Slots[1] with
        {
            Park = new ParkSettings(), HomePosition = null, LimitActions = new LimitActionSettings(),
            Watchdog = new WatchdogSettings()
        };
        var view = View();

        view.SetField("mountType", "AltAz");

        view.AskedType.ShouldBeNull();
        view.Fields["mountType"].ShouldBe("AltAz");
        view.PositionsDropped.ShouldBeFalse();
    }

    [Fact]
    public void Cancel_leaves_the_type_and_the_positions()
    {
        SetUp("GermanPolar");
        var view = View();
        view.SetField("mountType", "AltAz");

        view.CancelType();

        view.AskedType.ShouldBeNull();
        view.Fields["mountType"].ShouldBe("GermanPolar");
        Saved(view).Park.Positions.ShouldBe(Positions.Positions);
    }

    [Fact]
    public void Having_said_yes_it_does_not_ask_again()
    {
        SetUp("GermanPolar");
        var view = View();
        view.SetField("mountType", "AltAz");
        view.AcceptType();

        view.SetField("mountType", "Polar");

        view.AskedType.ShouldBeNull();
        view.Fields["mountType"].ShouldBe("Polar");
    }

    [Fact]
    public void A_parked_mount_with_nothing_else_to_lose_is_still_asked()
    {
        SetUp("GermanPolar");
        _setup.Slots[1] = _setup.Slots[1] with
        {
            Park = new ParkSettings { AtPark = true }, HomePosition = null, LimitActions = new LimitActionSettings(),
            Watchdog = new WatchdogSettings()
        };
        var view = View();

        view.SetField("mountType", "AltAz");

        view.AskedType.ShouldBe("AltAz");
        view.ParkedAtStake.ShouldBeTrue();
        view.PositionsAtStake.ShouldBeEmpty();
        view.LimitsAtStake.ShouldBeFalse();
    }

    // ---- Default, which is worked out for whatever mount there is ----------------------------------------

    private void ParkAtDefault(ParkSettings park) => _setup.Slots[1] = _setup.Slots[1] with
    {
        Park = park, HomePosition = null,
        LimitActions = new LimitActionSettings
        {
            Meridian = LimitAction.Park, MeridianPark = "Default", Horizon = LimitAction.Park, HorizonPark = "Default"
        },
        Watchdog = new WatchdogSettings { ParkName = "Default" }
    };

    private static void ShouldParkAtDefault(SlotSettings saved)
    {
        (saved.LimitActions.Meridian, saved.LimitActions.MeridianPark).ShouldBe((LimitAction.Park, "Default"));
        (saved.LimitActions.Horizon, saved.LimitActions.HorizonPark).ShouldBe((LimitAction.Park, "Default"));
        saved.Watchdog.ParkName.ShouldBe("Default");
        SettingsValidator.Check(saved).ShouldBeEmpty();
    }

    [Fact]
    public void A_stored_Default_survives_a_save_with_nothing_touched()
    {
        ParkAtDefault(Positions);

        ShouldParkAtDefault(Saved(View()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Default_stays_with_a_limit_and_the_watchdog_through_a_change_of_type(bool pickedOnThePage)
    {
        SetUp("GermanPolar");
        if (!pickedOnThePage) ParkAtDefault(Positions);
        var view = View();
        if (pickedOnThePage)
        {
            (view.MeridianAction, view.MeridianPark) = (LimitAction.Park, "Default");
            (view.HorizonAction, view.HorizonPark) = (LimitAction.Park, "Default");
            view.WatchdogPark = "Default";
        }

        view.SetField("mountType", "Polar");
        // Picked on the page only, what is saved still has a limit and the watchdog at Flats, which go.
        view.LimitsAtStake.ShouldBe(pickedOnThePage);
        view.AcceptType();

        var saved = Saved(view);
        saved.Park.Positions.ShouldBeEmpty();
        ShouldParkAtDefault(saved);
    }

    [Fact]
    public void Only_Default_in_use_asks_nothing()
    {
        SetUp("GermanPolar");
        ParkAtDefault(new ParkSettings());
        var view = View();

        view.SetField("mountType", "Polar");

        view.AskedType.ShouldBeNull();
        view.PositionsDropped.ShouldBeFalse();
        ShouldParkAtDefault(Saved(view));
    }

    [Fact]
    public void Defaults_degrees_follow_the_type_and_the_site_on_the_page()
    {
        SetUp("GermanPolar");
        var sites = new WizardSites();
        var south = sites.Create(new SiteInput("South", -33, 151, 0, 10, null));
        var view = new SlotSetupViewModel(_setup, 1, sites);
        view.ParkChoices.Select(p => p.Name).ShouldBe(["Default", "Park Home", "Flats"]);
        view.ParkChoices[0].Position.ShouldBe(new AxisPosition(90, 90));

        view.SetField("mountType", "Polar");
        view.AcceptType();
        // A fork's depends on where it is, which is not known yet.
        view.ParkChoices.ShouldBe([new ParkChoice("Default", null)]);
        (view.Latitude, view.Longitude) = ("51", "0");
        view.ParkChoices[0].Position.ShouldBe(DefaultPark.Position(AlignmentMode.Polar, 51).ShouldNotBeNull());
        view.SiteChoice = south.Id.ToString(CultureInfo.InvariantCulture);
        view.ParkChoices[0].Position.ShouldBe(DefaultPark.Position(AlignmentMode.Polar, -33).ShouldNotBeNull());

        view.SetField("mountType", "AltAz");
        view.ParkChoices[0].Position.ShouldBe(new AxisPosition(0, 0));
    }

    [Fact]
    public void A_choice_of_Default_is_kept_when_the_positions_are_looked_at_again()
    {
        var view = View();
        view.MeridianPark = view.HorizonPark = view.WatchdogPark = view.ParkName = "Default";

        view.RefreshParks();

        (view.MeridianPark, view.HorizonPark, view.WatchdogPark, view.ParkName)
            .ShouldBe(("Default", "Default", "Default", "Default"));
    }

    // Axis travel is in axis angles too: a German mount's figures are not a fork's.
    [Fact]
    public void Changing_the_type_drops_the_axis_travel_made_for_the_old_one_and_says_so_first()
    {
        SetUp("GermanPolar");
        _setup.Slots[1] = _setup.Slots[1] with { AxisTravel = new AxisTravelSettings(100, -10, 190) };
        var view = View();
        view.Axis1Travel.ShouldBe("100");

        view.SetField("mountType", "Polar");
        view.TravelAtStake.ShouldBeTrue();
        view.AcceptType();

        (view.Axis1Travel, view.Axis2Lower, view.Axis2Upper).ShouldBe(("", "", ""));
        Saved(view).AxisTravel.ShouldBeNull();
    }

    [Fact]
    public void Axis_travel_alone_is_asked_about_and_comes_back_with_the_saved_type()
    {
        SetUp("GermanPolar");
        _setup.Slots[1] = _setup.Slots[1] with
        {
            Park = new ParkSettings(), HomePosition = null, LimitActions = new LimitActionSettings(),
            Watchdog = new WatchdogSettings(), AxisTravel = new AxisTravelSettings(100, -10, 190)
        };
        var view = View();

        view.SetField("mountType", "Polar");

        view.AskedType.ShouldBe("Polar");
        view.AcceptType();
        view.Axis1Travel.ShouldBeEmpty();

        view.SetField("mountType", "GermanPolar");

        (view.Axis1Travel, view.Axis2Lower, view.Axis2Upper).ShouldBe(("100", "-10", "190"));
        Saved(view).AxisTravel.ShouldBe(new AxisTravelSettings(100, -10, 190));
    }

    [Fact]
    public void Axis_travel_typed_for_the_new_type_is_kept()
    {
        SetUp("GermanPolar");
        _setup.Slots[1] = _setup.Slots[1] with { AxisTravel = new AxisTravelSettings(100, -10, 190) };
        var view = View();
        view.SetField("mountType", "Polar");
        view.AcceptType();

        (view.Axis1Travel, view.Axis2Lower, view.Axis2Upper) = ("170", "-80", "80");

        Saved(view).AxisTravel.ShouldBe(new AxisTravelSettings(170, -80, 80));
    }
}
