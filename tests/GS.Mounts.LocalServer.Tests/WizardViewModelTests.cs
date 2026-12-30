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
using System.Globalization;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class WizardViewModelTests
{
    private readonly WizardSetup _setup = new();
    private readonly WizardSites _sites = new();
    private readonly WizardMemory _drafts = new();

    private SetupWizardViewModel View(int slot = 1) =>
        new(_setup, _drafts, _sites, slot, () => new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc));

    private static void Simulator(SetupWizardViewModel view) => view.Change(s => s with { DriverId = "Simulator" });

    private static void Site(SetupWizardViewModel view) => view.Answer(d => d with
    {
        ThisMountOnly = true, Settings = d.Settings with { Site = new ObservingSite(28.5, -81.4, 30) }
    });

    private SetupWizardViewModel AtSummary()
    {
        var view = View();
        Simulator(view);
        view.Next().ShouldBeTrue();
        Site(view);
        view.Next().ShouldBeTrue();
        view.Answer(d => d with { HomeConfirmed = true });
        view.Next().ShouldBeTrue();
        view.Next().ShouldBeTrue();
        view.Step.ShouldBe(5);
        return view;
    }

    [Fact]
    public void Next_is_locked_until_the_step_is_valid()
    {
        var view = View();
        view.CanGoNext.ShouldBeFalse();
        view.Change(s => s with { DriverId = "SkyWatcher" });
        view.CanGoNext.ShouldBeFalse("a port is needed");
        view.Change(s => s with { Transport = new() { Kind = TransportKind.Serial, FallbackPort = "COM3" } });
        view.Next().ShouldBeTrue();

        view.CanGoNext.ShouldBeFalse();
        view.Answer(d => d with
        {
            ThisMountOnly = true, Settings = d.Settings with { Site = new ObservingSite(0, 0, 0) }
        });
        view.CanGoNext.ShouldBeFalse("0, 0 is not set");
        Site(view);
        view.Next().ShouldBeTrue();

        view.CanGoNext.ShouldBeFalse();
        view.Answer(d => d with { HomeConfirmed = true });
        view.Next().ShouldBeTrue();

        view.Change(s => s with { LimitActions = s.LimitActions with { On = false } });
        view.CanGoNext.ShouldBeFalse();
        view.Answer(d => d with { LimitsOffAccepted = true });
        view.CanGoNext.ShouldBeTrue();
    }

    [Fact]
    public void A_port_of_another_slot_is_a_warning_of_step_1_that_does_not_block()
    {
        var taken = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM3" };
        _setup.Slots[2] = new SlotSettings { Slot = 2, DriverId = "SkyWatcher", Transport = taken };
        var view = View();

        view.Change(s => s with { DriverId = "SkyWatcher", Transport = taken });

        view.CanGoNext.ShouldBeTrue();
        view.Problems.ShouldBeEmpty();
        view.Warnings.ShouldBe(["COM3 is also used by GS Mount 2, so only one of them can connect at a time"]);
    }

    [Fact]
    public void Next_saves_the_draft()
    {
        var view = View();
        Simulator(view);

        view.Next();

        _drafts.Get(1)!.Step.ShouldBe(2);
        View().CanContinueDraft.ShouldBeTrue();
    }

    [Fact]
    public void A_continued_draft_opens_where_it_was_left()
    {
        var view = View();
        Simulator(view);
        view.Next();

        var again = View();
        again.ContinueDraft();

        again.Step.ShouldBe(2);
        again.Draft.Settings.DriverId.ShouldBe("Simulator");
    }

    [Fact]
    public void Going_to_a_step_never_passes_the_furthest_reached()
    {
        var view = View();
        Simulator(view);
        view.Next();

        view.GoTo(5);

        view.Step.ShouldBe(2);
        view.Back();
        view.Step.ShouldBe(1);
    }

    [Fact]
    public void Nothing_is_saved_before_Finish()
    {
        AtSummary();

        _setup.Saves.ShouldBe(0);
    }

    [Fact]
    public void Finish_saves_the_slot_once_and_drops_the_draft()
    {
        var view = AtSummary();

        view.Finish().ShouldBeTrue();

        _setup.Saves.ShouldBe(1);
        _setup.Slots[1].DriverId.ShouldBe("Simulator");
        _drafts.Kept.ShouldBeEmpty();
    }

    [Fact]
    public void Cancel_saves_nothing()
    {
        var view = AtSummary();

        view.Cancel();

        (_setup.Saves, _drafts.Kept.Count).ShouldBe((0, 0));
    }

    [Fact]
    public void Finish_is_refused_while_the_slot_is_connected()
    {
        var view = AtSummary();
        _setup.Connected.Add(1);

        view.Finish().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull();
        (_setup.Saves, _drafts.Kept.Count).ShouldBe((0, 1));
    }

    [Fact]
    public void A_refused_save_keeps_the_draft()
    {
        var view = AtSummary();
        _setup.Refusal = "Driver Simulator is not installed";

        view.Finish().ShouldBeFalse();

        view.ErrorMessage.ShouldBe("Driver Simulator is not installed");
        _drafts.Kept.Count.ShouldBe(1);
    }

    private SetupWizardViewModel At(int step, string mode = "GermanPolar")
    {
        var view = View();
        view.SetDriver("Simulator");
        view.SetAlignment(Enum.Parse<AlignmentMode>(mode));
        if (step > 1) view.Next().ShouldBeTrue();
        if (step > 2)
        {
            Site(view);
            view.Next().ShouldBeTrue();
        }
        if (step > 3)
        {
            view.Answer(d => d with { HomeConfirmed = true });
            view.Next().ShouldBeTrue();
        }
        return view;
    }

    [Fact]
    public void A_typed_site_is_created_once_and_linked()
    {
        var view = At(2);
        view.TypeSite("Backyard", "28.5", "-81.4", "30");

        view.Next().ShouldBeTrue();
        view.Back();
        view.Next().ShouldBeTrue();

        _sites.All.ShouldHaveSingleItem().Name.ShouldBe("Backyard");
        view.Draft.Settings.Site.ShouldBe(SlotSite.LinkedTo(1));
    }

    [Fact]
    public void For_this_mount_only_keeps_a_custom_site()
    {
        var view = At(2);
        view.TypeSite("", "28.5", "-81.4", "");
        view.CanGoNext.ShouldBeFalse("a saved site needs a name");

        view.Answer(d => d with { ThisMountOnly = true });
        view.Next().ShouldBeTrue();

        _sites.All.ShouldBeEmpty();
        view.Draft.Settings.Site!.Mode.ShouldBe(SiteMode.Custom);
    }

    [Theory]
    [InlineData("de-DE", "28,5", "-81,4")]
    [InlineData("en-US", "28 30 0 N", "81 24 0 W")]
    public void Coordinates_are_read_with_a_comma_or_in_degrees_and_minutes(
        string culture, string latitude, string longitude)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var view = At(2);

            view.TypeSite("Backyard", latitude, longitude, "30");

            var site = view.Draft.Settings.Site!.Custom!;
            site.LatitudeDeg.ShouldBe(28.5, 1e-9);
            site.LongitudeDeg.ShouldBe(-81.4, 1e-9);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("GermanPolar", true)]
    [InlineData("Polar", true)]
    [InlineData("AltAz", false)]
    public void Tracking_after_unpark_starts_on_for_equatorial_mounts(string mode, bool on) =>
        At(1, mode).Draft.Settings.Park.TrackAfterUnpark.ShouldBe(on);

    [Fact]
    public void Going_back_to_the_saved_alignment_brings_back_its_park_positions()
    {
        _setup.Slots[1] = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", DriverSettings = new() { ["mountType"] = "GermanPolar" },
            Park = new ParkSettings { Positions = [new("Shed", new(10, 20))], Name = "Shed" }
        };
        var view = View();

        view.SetAlignment(AlignmentMode.Polar);
        view.Draft.Settings.Park.Positions.ShouldBeEmpty();
        view.SetAlignment(AlignmentMode.GermanPolar);

        view.Draft.Settings.Park.Name.ShouldBe("Shed");
    }

    [Fact]
    public void Each_default_reaches_the_saved_slot()
    {
        var view = At(4);
        view.Next().ShouldBeTrue();

        view.Finish().ShouldBeTrue();

        var saved = _setup.Slots[1];
        saved.Limits.ShouldBe(new LimitSettings(0, 15, 15));
        (saved.LimitActions.On, saved.LimitActions.TrackingLimitDegrees, saved.LimitActions.HorizonLimitsSlews)
            .ShouldBe((true, 0, true));
        (saved.LimitActions.Meridian, saved.LimitActions.Horizon)
            .ShouldBe((LimitAction.StopTracking, LimitAction.StopTracking));
        saved.SyncLimitDegrees.ShouldBe(30);
        saved.AxisTravel.ShouldBeNull();
        saved.Park.Name.ShouldBe("Home");
        view.Done.ShouldBeTrue();
    }

    [Fact]
    public void Parking_at_a_limit_can_name_the_home_position()
    {
        var view = At(4);
        view.ParkNames.ShouldBe(["Home"]);
        view.Change(s => s with
        {
            LimitActions = s.LimitActions with { Meridian = LimitAction.Park, MeridianPark = "Home" }
        });
        view.Next().ShouldBeTrue();

        view.Finish().ShouldBeTrue();

        _setup.Slots[1].LimitActions.MeridianPark.ShouldBe("Home");
    }

    [Theory]
    [InlineData("GermanPolar", 90, 90)]
    [InlineData("AltAz", 0, 0)]
    public void The_wizard_lists_Default_first(string mode, double axis1, double axis2)
    {
        var view = At(3, mode);

        view.ParkChoices.Select(p => p.Name).ShouldBe(["Default", "Home"]);
        view.ParkChoices[0].Position.ShouldBe(new AxisPosition(axis1, axis2));
        view.ParkNames.ShouldBe(["Home"]);
    }

    [Fact]
    public void A_fork_shows_its_own_axis_travel_and_writes_it_only_when_changed()
    {
        var view = At(4, "Polar");

        view.Travel.ShouldBe(new AxisTravelSettings(115, -90, 90));
        view.Draft.Settings.AxisTravel.ShouldBeNull();

        view.Change(s => s with { AxisTravel = view.Travel with { Axis1Degrees = 100 } });
        view.Travel.Axis1Degrees.ShouldBe(100);
    }

    [Fact]
    public void An_import_fills_the_draft_and_the_connection_boxes()
    {
        var import = new WizardImport();
        var view = new SetupWizardViewModel(new WizardSetup(), new WizardMemory(), new WizardSites(), 1,
            () => DateTime.UtcNow, import);
        view.SetDriver("SkyWatcher");

        view.ImportSources.ShouldHaveSingleItem();
        view.Import(view.ImportSources[0]);

        view.Draft.Imported.ShouldBe([ImportGroup.Connection]);
        view.Connection.NetworkAddress.ShouldBe("10.0.0.7");
        // What was left out is kept with the draft, to be shown.
        view.Draft.ImportProblems.ShouldBe(["a value not imported", "a note"]);
    }

    [Fact]
    public void A_draft_is_not_offered_once_the_slot_has_changed()
    {
        var first = View();
        Simulator(first);
        first.Next().ShouldBeTrue();
        _setup.Slots[1] = _setup.Slots[1] with { Park = _setup.Slots[1].Park with { AtPark = true } };
        View().CanContinueDraft.ShouldBeTrue("parking is not a change of settings");

        _setup.Slots[1] = _setup.Slots[1] with { SyncLimitDegrees = 25 };

        View().CanContinueDraft.ShouldBeFalse();
    }

    [Fact]
    public void Finish_is_refused_if_the_slot_changed_meanwhile()
    {
        var view = AtSummary();
        _setup.Slots[1] = _setup.Slots[1] with { SyncLimitDegrees = 25 };

        view.Finish().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull();
        _setup.Slots[1].DriverId.ShouldBeNull();
    }

    [Fact]
    public void A_box_put_back_keeps_the_port_the_draft_has()
    {
        _setup.Ports.Add(new SerialPortChoice("COM5", null));
        _setup.Ports.Add(new SerialPortChoice("COM7", null));
        _setup.Slots[1] = new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher",
            Transport = new() { Kind = TransportKind.Serial, FallbackPort = "COM5" }
        };
        var view = View();
        view.Connection.SerialPort = "COM7";
        view.ApplyConnection();

        view.Connection.Baud = "9600";
        view.ApplyConnection();
        view.Connection.Baud = "115200";
        view.ApplyConnection();

        var transport = view.Draft.Settings.Transport.ShouldNotBeNull();
        transport.FallbackPort.ShouldBe("COM7");
        transport.Baud.ShouldBe(115200);
    }
}
