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
using System.Resources;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The faults the review of 23 December 2026 found in the setup wizard.</summary>
public sealed class WizardReviewTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private readonly WizardSetup _setup = new();
    private readonly WizardSites _sites = new();
    private readonly WizardMemory _drafts = new();
    private IGsServerImport? _import;
    private DateTime _now = Now;

    private SetupWizardViewModel View(IWizardDrafts? drafts = null) =>
        new(_setup, drafts ?? _drafts, _sites, 1, () => _now, _import);

    private SlotSettings Saved => _setup.Slots[1];

    private static void Stands(SetupWizardViewModel view, double latitude) => view.Answer(d => d with
    {
        ThisMountOnly = true, Settings = d.Settings with { Site = new ObservingSite(latitude, -81.4, 30) }
    });

    // A Sky-Watcher already set up, as it would be set up again.
    private void Configured(Func<SlotSettings, SlotSettings>? change = null, string mode = "GermanPolar")
    {
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher", DisplayName = "Shed",
            DriverSettings = new JsonObject { ["mountType"] = mode },
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM3" },
            Site = new ObservingSite(28.5, -81.4, 30), Limits = new LimitSettings(0, 15, 15),
            Park = new ParkSettings { Positions = [new("Shed", new(10, 20))], Name = "Shed" }
        };
        _setup.Slots[1] = change?.Invoke(slot) ?? slot;
    }

    private static void Onwards(SetupWizardViewModel view, int step)
    {
        while (view.Step < step)
        {
            if (view.Step == 3) view.Answer(d => d with { HomeConfirmed = true });
            view.Next().ShouldBeTrue($"at step {view.Step}: {string.Join("; ", view.Problems)} {view.ErrorMessage}");
        }
    }

    private static void Finishes(SetupWizardViewModel view)
    {
        Onwards(view, 5);
        view.Finish().ShouldBeTrue(view.ErrorMessage);
    }

    // ---- A draft kept by an earlier version -----------------------------------------------------------------

    // The mount's saved "Default" has a number once its settings are read, so they are no longer what the draft was
    // begun from.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_draft_kept_for_a_mount_with_a_saved_Default_is_not_offered(bool fromBefore)
    {
        var folder = Directory.CreateTempSubdirectory("gsm-draft-");
        try
        {
            Configured();
            new SettingsService(folder.FullName).UpdateSlot(1, Saved);
            var file = Path.Combine(folder.FullName, "settings.json");
            var written = File.ReadAllText(file);
            written.ShouldContain("\"name\": \"Shed\"");
            File.WriteAllText(file, written.Replace("\"name\": \"Shed\"", "\"name\": \"Default\""));
            var read = new SettingsService(folder.FullName).GetSlot(1);
            read.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
            read.Park.Name.ShouldBe("Default1");
            var before = read with
            {
                Park = read.Park with { Positions = [new("Default", new(10, 20))], Name = "Default" }
            };
            _setup.Slots[1] = read;
            var drafts = new WizardDrafts(folder.FullName, () => Now);
            drafts.Save(new WizardDraft(1, 4, Now, before with { DisplayName = "From the draft" })
            {
                HomeConfirmed = true, ThisMountOnly = true,
                Basis = WizardRules.Fingerprint(fromBefore ? before : read)
            });
            drafts.Get(1).ShouldNotBeNull("the draft itself can be read");

            var view = View(drafts);

            view.CanContinueDraft.ShouldBe(!fromBefore);
            view.ContinueDraft();
            Finishes(view);
            Saved.DisplayName.ShouldBe(fromBefore ? "Shed" : "From the draft");
            Saved.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
            Saved.Park.Name.ShouldBe("Default1");
        }
        finally
        {
            folder.Delete(true);
        }
    }

    // ---- Step 1 ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("EQ6-R")]
    [InlineData("HEQ5")]
    [InlineData("EQ8-R")]
    [InlineData("EQM-35")]
    [InlineData("Star Adventurer GTi")]
    public void A_model_that_is_only_equatorial_sets_the_alignment(string model)
    {
        var view = View();
        view.SetDriver("SkyWatcher");
        view.SetAlignment(AlignmentMode.AltAz);

        view.SetModel(model);

        WizardRules.ModeOf(view.Draft.Settings).ShouldBe(AlignmentMode.GermanPolar);
        view.Draft.ModelName.ShouldBe(model);
        view.ModelGoesEitherWay.ShouldBeFalse();
    }

    [Theory]
    [InlineData("AZ-GTi")]
    [InlineData("AZ-EQ6")]
    public void A_model_used_either_way_leaves_the_alignment_and_says_so(string model)
    {
        var view = View();
        view.SetDriver("SkyWatcher");
        view.SetAlignment(AlignmentMode.AltAz);

        view.SetModel(model);

        WizardRules.ModeOf(view.Draft.Settings).ShouldBe(AlignmentMode.AltAz);
        view.ModelGoesEitherWay.ShouldBeTrue();
        view.Draft.ModelName.ShouldBe(model);
    }

    [Fact]
    public void Custom_gearing_saved_for_the_slot_is_shown_and_can_be_cleared()
    {
        Configured(s => s with
        {
            DriverSettings = new JsonObject
            {
                ["mountType"] = "GermanPolar", ["customStepsAxis1"] = 9024000, ["customStepsAxis2"] = 9024000
            }
        });
        var view = View();
        view.CustomGearing.ShouldBe((9024000, 9024000));

        view.ClearCustomGearing();
        view.CustomGearing.ShouldBeNull();
        Finishes(view);

        Saved.DriverSettings.ContainsKey("customStepsAxis1").ShouldBeFalse();
        Saved.DriverSettings.ContainsKey("customStepsAxis2").ShouldBeFalse();
    }

    [Fact]
    public void Another_drivers_mount_does_not_take_the_old_ones_offsets()
    {
        Configured(s => s with
        {
            AutoHomeSensor = new AxisPosition(88, 92), DecBacklashSteps = 5000, RaTrackingOffset = 900,
            Pec = s.Pec with { PlayOnConnect = true }
        });
        var view = View();
        view.SetDriver("Simulator");

        Finishes(view);

        Saved.AutoHomeSensor.ShouldBeNull();
        (Saved.DecBacklashSteps, Saved.RaTrackingOffset, Saved.Pec.PlayOnConnect).ShouldBe((0, 0, false));
    }

    [Fact]
    public void The_same_mount_set_up_again_keeps_its_offsets()
    {
        Configured(s => s with
        {
            AutoHomeSensor = new AxisPosition(88, 92), DecBacklashSteps = 5000, RaTrackingOffset = 900,
            Pec = s.Pec with { PlayOnConnect = true }
        });

        Finishes(View());

        Saved.AutoHomeSensor.ShouldBe(new AxisPosition(88, 92));
        (Saved.DecBacklashSteps, Saved.RaTrackingOffset, Saved.Pec.PlayOnConnect).ShouldBe((5000, 900, true));
    }

    // ---- Home and park -----------------------------------------------------------------------------------

    [Fact]
    public void The_home_tick_is_dropped_when_the_alignment_or_driver_changes()
    {
        Configured();
        var view = View();
        view.Answer(d => d with { HomeConfirmed = true });

        view.SetAlignment(AlignmentMode.AltAz);
        view.Draft.HomeConfirmed.ShouldBeFalse();

        view.Answer(d => d with { HomeConfirmed = true });
        view.SetDriver("Simulator");
        view.Draft.HomeConfirmed.ShouldBeFalse();
    }

    [Fact]
    public void A_draft_continued_later_asks_again_whether_the_mount_is_at_home()
    {
        Configured();
        Onwards(View(), 5);
        _now = Now.AddHours(1);
        var view = View();

        view.ContinueDraft();
        view.GoTo(5);

        view.Draft.HomeConfirmed.ShouldBeFalse();
        view.Step.ShouldBe(3);
        Finishes(view);
    }

    [Fact]
    public void A_refresh_straight_after_keeps_the_tick()
    {
        Configured();
        Onwards(View(), 5);
        _now = Now.AddMinutes(2);
        var view = View();

        view.ContinueDraft();

        (view.Step, view.Draft.HomeConfirmed).ShouldBe((5, true));
    }

    [Fact]
    public void A_draft_continued_with_the_mount_parked_asks_again()
    {
        Configured();
        Onwards(View(), 5);
        _setup.Slots[1] = Saved with { Park = Saved.Park with { AtPark = true } };
        var view = View();

        view.ContinueDraft();

        (view.Step, view.Draft.HomeConfirmed).ShouldBe((3, false));
    }

    [Fact]
    public void A_mount_parked_after_the_tick_is_not_saved_as_unparked()
    {
        Configured();
        var view = View();
        Onwards(view, 5);
        _setup.Slots[1] = Saved with { Park = Saved.Park with { AtPark = true } };

        view.Finish().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("parked");
        Saved.Park.AtPark.ShouldBeTrue();
        view.Draft.HomeConfirmed.ShouldBeFalse();
    }

    [Fact]
    public void A_mount_already_parked_is_taken_to_be_home_once_that_is_ticked()
    {
        Configured(s => s with { Park = s.Park with { AtPark = true } });

        Finishes(View());

        Saved.Park.AtPark.ShouldBeFalse();
    }

    [Fact]
    public void A_forks_home_park_position_follows_a_new_site()
    {
        AxisPosition Home(double latitude) =>
            DefaultPositions.Home(new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, latitude)));
        Configured(s => s with
        {
            Site = new ObservingSite(51.5, 0, 0),
            Park = new ParkSettings { Positions = [new("Home", Home(51.5))], Name = "Home" }
        }, "Polar");
        var view = View();
        Stands(view, 20);

        Finishes(view);

        Saved.Park.Positions.Single().Position.ShouldBe(Home(20));
    }

    // The site was changed outside the wizard, and the mount has not connected since.
    [Fact]
    public void A_forks_home_park_position_follows_a_site_changed_before_the_wizard_was_opened()
    {
        AxisPosition Home(double latitude) =>
            DefaultPositions.Home(new AxisGeometry(new GeometryOptions(AlignmentMode.Polar, latitude)));
        Configured(s => s with
        {
            Site = new ObservingSite(20, 0, 0),
            Park = new ParkSettings
            {
                Positions = [new("Home", Home(51.5))], Name = "Home", South = false, Latitude = 51.5
            }
        }, "Polar");

        Finishes(View());

        Saved.Park.Positions.Single().Position.ShouldBe(Home(20));
        Saved.Park.Latitude.ShouldBe(20);
    }

    [Fact]
    public void A_German_mount_has_no_latitude_noted_by_the_wizard()
    {
        Configured();

        Finishes(View());

        (Saved.Park.South, Saved.Park.Latitude).ShouldBe((false, null));
    }

    [Fact]
    public void A_move_across_the_equator_turns_the_park_positions_and_says_so()
    {
        Configured();
        var view = View();
        Stands(view, -28.5);
        Onwards(view, 5);
        view.Notes.ShouldContain(n => n.Contains("turned"));

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        // The Sky-Watcher counts declination the other way north of the equator.
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(new AxisPosition(170, 160));
    }

    [Fact]
    public void A_move_on_the_same_side_of_the_equator_leaves_them()
    {
        Configured();
        var view = View();
        Stands(view, 50);
        Onwards(view, 5);

        view.Notes.ShouldBeEmpty();
        view.Finish().ShouldBeTrue(view.ErrorMessage);
        Saved.Park.Positions.Single().Position.ShouldBe(new AxisPosition(10, 20));
    }

    // ---- The review of the fixes, 24 December 2026: a turn already owed --------------------------------------

    private static readonly AxisPosition ShedTurned = new(170, 160);

    [Fact]
    public void A_turn_owed_when_the_wizard_opens_is_made_and_said()
    {
        // Its site was moved south elsewhere, and it has not connected since.
        Configured(s => s with
        {
            Site = new ObservingSite(-33, 151, 30), HomePosition = new AxisPosition(30, 40),
            Park = s.Park with { South = false }
        });
        var view = View();
        Onwards(view, 5);
        view.Notes.ShouldContain(n => n.Contains("turned"));

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
        Saved.HomePosition.ShouldBe(new AxisPosition(150, 140));
    }

    [Fact]
    public void Positions_already_right_for_the_site_are_left()
    {
        Configured(s => s with { Site = new ObservingSite(-33, 151, 30), Park = s.Park with { South = true } });
        var view = View();
        Onwards(view, 5);
        view.Notes.ShouldBeEmpty();

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single().Position.ShouldBe(new AxisPosition(10, 20));
    }

    [Fact]
    public void A_mount_with_no_site_is_turned_when_given_one_in_the_other_hemisphere()
    {
        Configured(s => s with { Site = null, Park = s.Park with { South = false } });
        var view = View();
        Stands(view, -33);

        Finishes(view);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
    }

    [Fact]
    public void A_linked_site_moved_across_the_equator_while_the_wizard_is_open_is_followed()
    {
        var site = _sites.Create(new SiteInput("Backyard", 28.5, -81.4, 30, 20));
        Configured(s => s with { Site = SlotSite.LinkedTo(site.Id), Park = s.Park with { South = false } });
        var view = View();
        Onwards(view, 5);
        _sites.All[0] = site with { LatitudeDeg = -28.5 };

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
    }

    [Fact]
    public void A_site_imported_across_the_equator_turns_the_home_position_too()
    {
        _import = new Filling(s => s with { Site = new ObservingSite(-33, 151, 30) }, ImportGroup.Site);
        Configured(s => s with { HomePosition = new AxisPosition(30, 40), Park = s.Park with { South = false } });
        var view = View();

        view.Import(Source);
        Finishes(view);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
        Saved.HomePosition.ShouldBe(new AxisPosition(150, 140));
    }

    [Fact]
    public void A_site_imported_for_a_mount_that_had_none_turns_positions_made_for_the_other_hemisphere()
    {
        _import = new Filling(s => s with { Site = new ObservingSite(-33, 151, 30) }, ImportGroup.Site);
        Configured(s => s with { Site = null, Park = s.Park with { South = false } });
        var view = View();

        view.Import(Source);
        view.Answer(d => d with { ThisMountOnly = true });
        Finishes(view);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
    }

    [Fact]
    public void A_draft_taken_up_again_follows_a_saved_site_moved_across_the_equator_meanwhile()
    {
        var site = _sites.Create(new SiteInput("Backyard", 28.5, -81.4, 30, 20));
        Configured(s => s with { Site = SlotSite.LinkedTo(site.Id), Park = s.Park with { South = false } });
        Onwards(View(), 4);
        _sites.All[0] = site with { LatitudeDeg = -28.5 };
        var view = View();

        view.CanContinueDraft.ShouldBeTrue();
        view.ContinueDraft();

        view.Draft.Settings.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
    }

    [Fact]
    public void What_an_import_has_already_turned_is_not_turned_again()
    {
        // As the import gives it: the mount's own turned for the site that came with the positions.
        _import = new Filling(s => s with
        {
            Site = new ObservingSite(-33, 151, 30), HomePosition = new AxisPosition(150, 140),
            Park = s.Park with
            {
                South = true, Positions = [new("Shed", ShedTurned), new("Roof", new(60, 70))]
            }
        }, ImportGroup.Site, ImportGroup.Park);
        Configured(s => s with { HomePosition = new AxisPosition(30, 40), Park = s.Park with { South = false } });
        var view = View();

        view.Import(Source);
        Finishes(view);

        Saved.Park.South.ShouldBe(true);
        Saved.Park.Positions.Select(p => (p.Name, p.Position)).ShouldBe(
            [("Shed", ShedTurned), ("Roof", new AxisPosition(60, 70))]);
        Saved.HomePosition.ShouldBe(new AxisPosition(150, 140));
    }

    // ---- The review of 25 December 2026: the kind of mount left behind -------------------------------------

    // A German mount's positions are set aside while the draft is alt-azimuth, and come back with it. The import
    // moves the site under them all the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_site_imported_across_the_equator_turns_the_positions_of_a_kind_of_mount_left_behind(bool turned)
    {
        // An import that brings park positions too notes the hemisphere of the kind shown itself.
        _import = turned
            ? new Filling(s => s with
            {
                Site = new ObservingSite(-33, 151, 30), Park = s.Park with { South = true }
            }, ImportGroup.Site, ImportGroup.Park)
            : new Filling(s => s with { Site = new ObservingSite(-33, 151, 30) }, ImportGroup.Site);
        Configured(s => s with { HomePosition = new AxisPosition(30, 40), Park = s.Park with { South = false } });
        var view = View();
        view.SetAlignment(AlignmentMode.AltAz);

        view.Import(Source);
        view.SetAlignment(AlignmentMode.GermanPolar);

        // What typing the same site in gives.
        var back = view.Draft.Settings;
        back.Park.South.ShouldBe(true);
        back.Park.Positions.Single(p => p.Name == "Shed").Position.ShouldBe(ShedTurned);
        back.HomePosition.ShouldBe(new AxisPosition(150, 140));
    }

    // ---- Limits ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(LimitAction.Nothing, LimitAction.StopTracking, 0)]
    [InlineData(LimitAction.StopTracking, LimitAction.Nothing, 0)]
    [InlineData(LimitAction.StopTracking, LimitAction.StopTracking, -90)]
    public void Running_past_a_limit_needs_the_tick(LimitAction meridian, LimitAction horizon, double altitude)
    {
        Configured();
        var view = View();
        Onwards(view, 4);
        view.LimitsNeedAccepting.ShouldBeFalse();

        view.Change(s => s with
        {
            Limits = s.Limits! with { MinimumAltitudeDegrees = altitude },
            LimitActions = s.LimitActions with { Meridian = meridian, Horizon = horizon }
        });

        view.LimitsNeedAccepting.ShouldBeTrue();
        view.CanGoNext.ShouldBeFalse();
        view.Answer(d => d with { LimitsOffAccepted = true });
        view.CanGoNext.ShouldBeTrue();
    }

    [Fact]
    public void A_watchdog_park_position_the_mount_no_longer_has_does_not_block_the_wizard()
    {
        Configured(s => s with { Watchdog = s.Watchdog with { ParkName = "Shed" } });
        var view = View();
        view.SetAlignment(AlignmentMode.AltAz);
        Onwards(view, 5);
        view.Notes.ShouldContain(n => n.Contains("watchdog"));

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        Saved.Watchdog.ParkName.ShouldBeNull();
    }

    // It is worked out for whatever mount there is, so it is never one that has gone.
    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.AltAz)]
    [InlineData(AlignmentMode.Polar)]
    public void A_watchdog_set_to_park_at_Default_keeps_it_through_the_wizard(AlignmentMode mode)
    {
        Configured(s => s with { Watchdog = s.Watchdog with { ParkName = "Default" } });
        var view = View();
        view.SetAlignment(mode);
        Onwards(view, 5);
        view.Notes.ShouldNotContain(n => n.Contains("watchdog"));

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        Saved.Watchdog.ParkName.ShouldBe("Default");
    }

    // ---- Imports -----------------------------------------------------------------------------------------

    private sealed class Filling(Func<SlotSettings, SlotSettings> change, params ImportGroup[] groups) : IGsServerImport
    {
        public (SlotSettings Settings, IReadOnlyList<ImportGroup> Groups, ImportReport Report) Fill(
            SlotSettings draft, ImportSource source) => (change(draft), groups, new ImportReport([], [], []));
        public IReadOnlyList<ImportSource> Find() => [];
        public IReadOnlyList<ImportSource> Mounts(int slot) => [];
        public IImportPreview Preview(int slot, ImportSource source) => throw new NotSupportedException();
        public IImportPreview PreviewContent(int slot, string name, string content) => throw new NotSupportedException();
        public IImportPreview PreviewMount(int slot, ImportSource source) => throw new NotSupportedException();
        public IImportPreview PreviewFile(int slot, string name, string content) => throw new NotSupportedException();
        public void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups) =>
            throw new NotSupportedException();
    }

    private static readonly ImportSource Source = new("user.config", "1.0", Now);

    [Fact]
    public void What_was_imported_survives_a_change_of_alignment_and_back()
    {
        _import = new Filling(s =>
        {
            var settings = (JsonObject)s.DriverSettings.DeepClone();
            settings["customStepsAxis1"] = 123;
            return s with
            {
                DriverSettings = settings,
                Park = s.Park with { Positions = [new("Flat", new(1, 2))], Name = "Flat" }
            };
        }, ImportGroup.Driver, ImportGroup.Park);
        Configured();
        var view = View();
        view.Import(Source);

        view.SetAlignment(AlignmentMode.AltAz);
        view.SetAlignment(AlignmentMode.GermanPolar);

        view.Draft.Settings.DriverSettings["customStepsAxis1"]!.GetValue<int>().ShouldBe(123);
        view.Draft.Settings.Park.Positions.Single().Name.ShouldBe("Flat");
    }

    // Home if there is one, otherwise the first.
    [Theory]
    [InlineData(null, "Low", "Flat")]
    [InlineData("Gone", "Home", "Home")]
    public void An_import_with_no_chosen_park_position_has_one_chosen(string? named, string second, string chosen)
    {
        _import = new Filling(s => s with
        {
            Park = s.Park with
            {
                Positions = [new("Flat", new(1, 2)), new(second, new(3, 4))], Name = named ?? s.Park.Name
            }
        }, ImportGroup.Park);
        var view = View();
        view.SetDriver("Simulator");

        view.Import(Source);

        view.Draft.Settings.Park.Name.ShouldBe(chosen);
    }

    [Fact]
    public void An_imported_place_that_is_a_saved_site_is_linked_and_shows_in_place_of_what_was_typed()
    {
        var saved = _sites.Create(new SiteInput("Backyard", 45, 7, 300, 10));
        _import = new Filling(s => s with { Site = new ObservingSite(45, 7, 300, 10) }, ImportGroup.Site);
        var view = View();
        view.TypeSite("Elsewhere", "1", "2", "3");

        view.Import(Source);

        view.Typed.Latitude.ShouldBeNull();
        view.Draft.Settings.Site.ShouldBe(SlotSite.LinkedTo(saved.Id));
    }

    // ---- The site ----------------------------------------------------------------------------------------

    [Fact]
    public void Typing_a_saved_sites_name_and_place_takes_that_site()
    {
        var saved = _sites.Create(new SiteInput("Backyard", 45, 7, 300, 20));
        var view = View();
        view.SetDriver("Simulator");
        view.Next().ShouldBeTrue();
        view.TypeSite("backyard", "45", "7", "300");

        view.Next().ShouldBeTrue(view.ErrorMessage);

        view.Draft.Settings.Site.ShouldBe(SlotSite.LinkedTo(saved.Id));
        _sites.All.Count.ShouldBe(1);
    }

    [Fact]
    public void A_new_site_typed_after_the_summary_is_saved_by_finish()
    {
        Configured();
        var view = View();
        Onwards(view, 5);
        view.GoTo(2);
        view.Answer(d => d with { ThisMountOnly = false });
        view.TypeSite("Field", "28.6", "-81.3", "20");
        view.GoTo(5);

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        _sites.All.Single().Name.ShouldBe("Field");
        Saved.Site.ShouldBe(SlotSite.LinkedTo(_sites.All.Single().Id));
    }

    [Theory]
    [InlineData("28.5", "-81.4", "1200 ft", "elevation")]
    [InlineData("north a bit", "-81.4", "", "latitude")]
    [InlineData("28.5", "west", "", "longitude")]
    public void A_box_that_cannot_be_read_says_so_and_stops_step_2(
        string latitude, string longitude, string elevation, string named)
    {
        var view = View();
        view.SetDriver("Simulator");
        view.Next().ShouldBeTrue();
        view.Answer(d => d with { ThisMountOnly = true });

        view.TypeSite("", latitude, longitude, elevation);

        view.Problems.ShouldContain(p => p.Contains(named));
        view.CanGoNext.ShouldBeFalse();
    }

    [Fact]
    public void An_elevation_with_its_unit_is_read()
    {
        var view = View();

        view.TypeSite("", "28.5", "-81.4", "1200 m");

        view.Place!.Value.ElevationMetres.ShouldBe(1200);
    }

    [Fact]
    public void A_true_minus_sign_and_an_ordinal_for_degrees_are_read()
    {
        var view = View();

        view.TypeSite("", "28\u00ba 30'", "\u221281.4", "");

        (view.Place!.Value.LatitudeDegrees, view.Place!.Value.LongitudeDegrees).ShouldBe((28.5, -81.4));
    }

    [Fact]
    public void Editing_a_mounts_own_site_keeps_its_temperature()
    {
        Configured(s => s with { Site = new ObservingSite(28.5, -81.4, 30, 3) });
        var view = View();

        view.TypeSite("", "28.6", "-81.4", "30");

        view.Draft.Settings.Site!.Custom!.TemperatureC.ShouldBe(3);
    }

    // ---- Saving ------------------------------------------------------------------------------------------

    private sealed class NoDrafts : IWizardDrafts
    {
        public WizardDraft? Get(int slot) => null;
        public void Save(WizardDraft draft) => throw new IOException("disk full");
        public void Delete(int slot) => throw new IOException("file held");
    }

    [Fact]
    public void A_draft_that_cannot_be_kept_or_deleted_does_not_fail_the_wizard()
    {
        Configured();
        var view = View(new NoDrafts());

        Finishes(view);

        view.Done.ShouldBeTrue();
        Should.NotThrow(view.Cancel);
    }

    [Fact]
    public void A_finish_that_is_not_written_to_disk_says_so()
    {
        Configured();
        _setup.SavesAreKept = false;
        var view = View();

        Finishes(view);

        view.NotKept.ShouldBeTrue();
    }

    [Fact]
    public void The_guide_does_not_give_every_mount_the_german_home_position()
    {
        var said = new ResourceManager(typeof(GS.Mounts.Localization.Strings))
            .GetString("TourWizardCoachHomeBody", CultureInfo.InvariantCulture)!;

        said.ShouldNotContain("counterweight");
    }
}
