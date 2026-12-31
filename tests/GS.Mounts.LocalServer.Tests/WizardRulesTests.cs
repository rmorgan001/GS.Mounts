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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class WizardRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private static SlotSettings Saved(string driver = "SkyWatcher", string mode = "GermanPolar") => new()
    {
        Slot = 2, DriverId = driver, DisplayName = "Shed mount",
        DriverSettings = new() { ["mountType"] = mode },
        Site = new ObservingSite(28.5, -81.4, 30),
        Park = new ParkSettings { Positions = [new("Shed", new(10, 20))], Name = "Shed", AtPark = true },
        LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Shed" },
        AxisTravel = new(100, -80, 80)
    };

    [Fact]
    public void A_new_slot_starts_with_the_wizard_defaults()
    {
        var draft = WizardRules.Start(2, new SlotSettings { Slot = 2 }, Now);

        draft.Settings.DisplayName.ShouldBe("GS Mount 2");
        draft.Settings.Limits.ShouldBe(new LimitSettings(0, 15, 15));
        draft.Settings.LimitActions.On.ShouldBeTrue();
        draft.Settings.SyncLimitDegrees.ShouldBe(30);
        (draft.Slot, draft.Step, draft.SavedUtc).ShouldBe((2, 1, Now));
    }

    // A slot whose driver was taken away keeps its other settings, and these three are not on the wizard's pages.
    [Theory]
    [InlineData(null)]
    [InlineData("SkyWatcher")]
    public void The_wizard_keeps_the_GoTo_side_the_move_and_the_margin_a_slot_has(string? driver)
    {
        var limits = new LimitSettings(0, 15, 15)
        {
            GotoSideNearMeridian = GotoSide.Normal, KeepSideMaxMoveDegrees = 3
        };
        var actions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 };
        var saved = new SlotSettings { Slot = 2, DriverId = driver, Limits = limits, LimitActions = actions };
        var draft = WizardRules.Start(2, saved, Now);

        var done = WizardRules.ApplyTo(
            draft with { Settings = draft.Settings with { DriverId = "SkyWatcher" } }, saved, 28.5);

        done.Limits.ShouldBe(limits);
        done.LimitActions.ShouldBe(actions);
    }

    // Its positions are made for the site chosen, so the next connection must not turn them again.
    [Theory]
    [InlineData(28.5, false)]
    [InlineData(-33, true)]
    public void Finish_notes_which_hemisphere_the_positions_are_for(double latitude, bool south)
    {
        var saved = Saved();

        WizardRules.ApplyTo(WizardRules.Start(2, saved, Now), saved, latitude).Park.South.ShouldBe(south);
    }

    [Fact]
    public void Finish_sets_half_sidereal_guide_rates_and_is_not_parked()
    {
        var saved = Saved();

        var done = WizardRules.ApplyTo(WizardRules.Start(2, saved, Now), saved, 28.5);

        // In full: rounded, the Setup page showed it as 49.9991 %.
        const double half = 15.0410671787 / 3600 / 2;
        done.GuideRates.ShouldBe(new GuideRateSettings(half, half));
        done.Park.AtPark.ShouldBeFalse();
    }

    // No step asks for the guide rates, so a mount's own are not the wizard's to change.
    [Fact]
    public void Finish_keeps_the_guide_rates_a_mount_has()
    {
        var saved = Saved() with { GuideRates = new GuideRateSettings(0.0038, 0.0033) };

        var done = WizardRules.ApplyTo(WizardRules.Start(2, saved, Now), saved, 28.5);

        done.GuideRates.ShouldBe(saved.GuideRates);
    }

    // Several models share a drawing, and none is an answer too: what was chosen is what the first step shows again.
    [Theory]
    [InlineData("GermanPolar", "AZ-EQ6")]
    [InlineData("AltAz", "AZ-GTi")]
    [InlineData("GermanPolar", "Star Adventurer GTi")]
    [InlineData("GermanPolar", "EQ6-R")]
    [InlineData("GermanPolar", null)]
    public void The_model_chosen_in_the_wizard_is_read_back(string mode, string? name)
    {
        var saved = Saved(mode: mode);

        var done = WizardRules.ApplyTo(WizardRules.Start(2, saved, Now) with { ModelName = name }, saved, 28.5);

        WizardRules.Start(2, done, Now).ModelName.ShouldBe(name);
    }

    // Set up with the wizard, then changed on the Setup page to an alignment the model does not have.
    [Fact]
    public void A_model_is_not_read_back_for_an_alignment_it_does_not_have()
    {
        var saved = Saved(mode: "AltAz") with { MountModel = "Star Adventurer GTi" };

        WizardRules.Start(2, saved, Now).ModelName.ShouldBeNull();
    }

    // A mount set up before the model's name was saved: the first step is filled from its drawing.
    [Theory]
    [InlineData("GermanPolar", Model3DMount.Eq6rPro, "EQ6-R")]
    [InlineData("GermanPolar", Model3DMount.Heq5Pro, "HEQ5")]
    [InlineData("AltAz", Model3DMount.Eq6rPro, null)]
    public void A_saved_mount_s_model_is_read_back(string mode, Model3DMount drawn, string? name)
    {
        var saved = Saved(mode: mode);
        saved = saved with { Model3D = saved.Model3D with { Mount = drawn } };

        WizardRules.Start(2, saved, Now).ModelName.ShouldBe(name);
    }

    [Fact]
    public void Settings_changed_elsewhere_after_an_import_are_kept_and_the_imported_ones_saved()
    {
        var saved = Saved();
        var draft = WizardRules.Start(2, saved, Now);
        var rates = new GuideRateSettings(0.0038, 0.0033);
        draft = draft with
        {
            Imported = [ImportGroup.Guiding, ImportGroup.Park, ImportGroup.Limits],
            Settings = draft.Settings with
            {
                GuideRates = rates, MinPulseRaMs = 45, MinPulseDecMs = 35, DecBacklashSteps = 12,
                AutoHomeSensor = new(91, 89), NoSyncPastMeridian = true
            }
        };
        var latest = saved with { Optics = saved.Optics with { FocalLengthMm = 2000 }, AllowRawCommands = true };

        var done = WizardRules.ApplyTo(draft, latest, 28.5);

        done.Optics.FocalLengthMm.ShouldBe(2000);
        done.AllowRawCommands.ShouldBeTrue();
        done.GuideRates.ShouldBe(rates);
        (done.MinPulseRaMs, done.MinPulseDecMs, done.DecBacklashSteps).ShouldBe((45, 35, 12));
        done.AutoHomeSensor.ShouldBe(new AxisPosition(91, 89));
        done.NoSyncPastMeridian.ShouldBeTrue();
    }

    [Fact]
    public void A_home_sensor_angle_does_not_follow_to_another_kind_of_mount()
    {
        var saved = Saved() with { AutoHomeSensor = new(91, 89) };

        var other = WizardRules.Retype(saved, saved, "SkyWatcher", AlignmentMode.AltAz);

        other.AutoHomeSensor.ShouldBeNull();
        WizardRules.Retype(other, saved, "SkyWatcher", AlignmentMode.GermanPolar).AutoHomeSensor
            .ShouldBe(new AxisPosition(91, 89));
    }

    [Fact]
    public void Settings_the_wizard_does_not_show_are_kept()
    {
        var saved = Saved();
        var draft = WizardRules.Start(2, saved, Now);
        var latest = saved with { Optics = saved.Optics with { FocalLengthMm = 800 } };

        WizardRules.ApplyTo(draft, latest, 28.5).Optics.FocalLengthMm.ShouldBe(800);
    }

    [Fact]
    public void A_new_alignment_drops_the_old_park_positions()
    {
        var saved = Saved();
        var draft = WizardRules.Start(2, saved, Now);
        draft = draft with { Settings = WizardRules.Retype(draft.Settings, saved, "SkyWatcher", AlignmentMode.Polar) };

        var done = WizardRules.ApplyTo(draft, saved, 28.5);

        done.Park.Positions.Select(p => p.Name).ShouldBe(["Home"]);
        done.Park.Name.ShouldBe("Home");
        done.AxisTravel.ShouldBeNull();
        done.LimitActions.MeridianPark.ShouldBeNull();
        done.LimitActions.Meridian.ShouldBe(LimitAction.StopTracking);
    }

    [Fact]
    public void The_same_alignment_keeps_park_positions()
    {
        var saved = Saved();

        var done = WizardRules.ApplyTo(WizardRules.Start(2, saved, Now), saved, 28.5);

        done.Park.Positions.Select(p => p.Name).ShouldBe(["Shed"]);
        done.Park.Name.ShouldBe("Shed");
    }

    [Theory]
    [InlineData(81.4, -5, -81.4)]
    [InlineData(-81.4, -5, null)]
    [InlineData(0.1, 1, null)]
    public void A_west_longitude_typed_as_east_is_suggested(double typed, int offset, double? suggested) =>
        WizardRules.SuggestedLongitude(typed, TimeSpan.FromHours(offset)).ShouldBe(suggested);

    [Theory]
    [InlineData("Simulator")]
    [InlineData("SkyWatcher")]
    public void The_result_passes_validation(string driver)
    {
        var empty = new SlotSettings { Slot = 2 };
        var draft = WizardRules.Start(2, empty, Now);
        draft = draft with
        {
            Settings = draft.Settings with
            {
                DriverId = driver,
                Site = new ObservingSite(28.5, -81.4, 30),
                Transport = driver == "Simulator"
                    ? null
                    : new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM3" }
            }
        };

        SettingsValidator.Check(WizardRules.ApplyTo(draft, empty, 28.5)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("displayName", 1)]
    [InlineData("transport.baud", 1)]
    [InlineData("site", 2)]
    [InlineData("park.positions[0]", 3)]
    [InlineData("limits.minimumAltitudeDegrees", 4)]
    public void A_problem_is_shown_on_the_step_that_owns_it(string field, int step) =>
        WizardRules.StepOf(field).ShouldBe(step);

    // What the wizard shows must be what it saves: the runtime reads "no limits" as no horizon limit at all.
    [Fact]
    public void A_configured_slot_with_no_limits_gets_the_ones_shown()
    {
        var draft = WizardRules.Start(2, new SlotSettings { Slot = 2, DriverId = "SkyWatcher" }, Now);

        draft.Settings.Limits.ShouldBe(new LimitSettings(0, 15, 15));
        draft.Settings.SyncLimitDegrees.ShouldBe(30);
    }

    private static SlotSettings Parks(string? chosen, params string[] names) => Saved() with
    {
        Park = new ParkSettings { Positions = [.. names.Select(n => new ParkPosition(n, default))], Name = chosen }
    };

    // In a draft no name is Default, the built-in one, as it is in the settings.
    [Fact]
    public void A_set_up_mount_parked_at_Default_by_choice_keeps_Default()
    {
        var saved = Parks(null, "Shed", "Home");

        var draft = WizardRules.Start(2, saved, Now);
        var done = WizardRules.ApplyTo(draft, saved, 28.5);

        draft.Settings.Park.Name.ShouldBeNull();
        done.Park.Name.ShouldBeNull();
        done.Park.Positions.Select(p => p.Name).ShouldBe(["Shed", "Home"]);
    }

    // Such a mount parks at Default, and the wizard does not move that unasked.
    [Theory]
    [InlineData]
    [InlineData("Shed", "Home")]
    public void A_set_up_mount_whose_chosen_name_names_nothing_goes_on_parking_at_Default(params string[] names)
    {
        var saved = Parks("Gone", names);

        var draft = WizardRules.Start(2, saved, Now);

        draft.Settings.Park.Name.ShouldBeNull();
        WizardRules.ApplyTo(draft, saved, 28.5).Park.Name.ShouldBeNull();
    }

    [Fact]
    public void A_new_mount_gets_Home_and_parks_there()
    {
        var empty = new SlotSettings { Slot = 2 };

        var draft = WizardRules.Start(2, empty, Now);
        var done = WizardRules.ApplyTo(draft, empty, 28.5);

        draft.Settings.Park.Name.ShouldBe("Home");
        done.Park.Positions.Select(p => p.Name).ShouldBe(["Home"]);
        done.Park.Name.ShouldBe("Home");
    }

    [Fact]
    public void Default_chosen_on_a_new_mount_is_kept()
    {
        var empty = new SlotSettings { Slot = 2 };
        var draft = WizardRules.Start(2, empty, Now);
        draft = draft with
        {
            Settings = draft.Settings with { Park = draft.Settings.Park with { Name = null } }
        };

        var done = WizardRules.ApplyTo(draft, empty, 28.5);

        done.Park.Name.ShouldBeNull();
        done.Park.Positions.Select(p => p.Name).ShouldBe(["Home"]);
    }

    // Default is worked out for the new kind of mount, so nothing that parks there has lost its position.
    [Fact]
    public void A_limit_and_the_watchdog_at_Default_survive_a_new_alignment()
    {
        var saved = Parks(null, "Shed") with
        {
            LimitActions = new LimitActionSettings
            {
                Meridian = LimitAction.Park, MeridianPark = "Default",
                Horizon = LimitAction.Park, HorizonPark = "Default"
            },
            Watchdog = new WatchdogSettings { ParkName = "Default" }
        };
        var draft = WizardRules.Start(2, saved, Now);
        draft = draft with { Settings = WizardRules.Retype(draft.Settings, saved, "SkyWatcher", AlignmentMode.Polar) };

        var done = WizardRules.ApplyTo(draft, saved, 28.5);

        (done.LimitActions.Meridian, done.LimitActions.MeridianPark).ShouldBe((LimitAction.Park, "Default"));
        (done.LimitActions.Horizon, done.LimitActions.HorizonPark).ShouldBe((LimitAction.Park, "Default"));
        done.Watchdog.ParkName.ShouldBe("Default");
        done.Park.Name.ShouldBeNull();
        done.Park.Positions.Select(p => p.Name).ShouldBe(["Home"]);
    }
}
