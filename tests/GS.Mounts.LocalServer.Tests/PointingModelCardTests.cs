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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The pointing model card (docs/specs/pointing-model.md, section 12.1): what it says and when it is there.</summary>
public sealed class PointingModelCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Theory]
    [InlineData(51.50, -0.12, false)]
    [InlineData(51.55, -0.12, false)]
    [InlineData(52.50, -0.12, true)]
    [InlineData(51.50, 1.40, true)]
    public void A_mount_set_somewhere_else_than_the_models_default_site_is_told_apart(double latitude, double longitude, bool elsewhere)
    {
        var home = new GS.Mounts.Core.Domain.Site(1, "Home", 51.50, -0.12, 0, DateTime.UnixEpoch, DateTime.UnixEpoch);

        MountPanel.OtherSite(home, new(latitude, longitude, 0)).ShouldBe(elsewhere ? "Home" : null);
        MountPanel.OtherSite(null, new(latitude, longitude, 0)).ShouldBeNull();
        MountPanel.OtherSite(home, null).ShouldBeNull();
    }

    private void Switch(bool on) => _h.Settings.UpdateServer(_h.Settings.Server with { PointingModel = on });

    private MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory());

    private static PointingTermState Term(string name, double value, double? error, bool determined) => new(name, value, error, determined);

    private static PointingModelState Model(params PointingTermState[] terms) => new() { Enabled = true, Fitted = true, Included = 8, Terms = terms };

    [Theory]
    [InlineData(true, "PmCrossCheckAgrees")]
    [InlineData(false, "PmCrossCheckDisagrees")]
    [InlineData(null, null)]
    public void The_cross_check_says_whether_the_drift_run_agrees_and_nothing_without_one(bool? agrees, string? key) =>
        PointingCardView.CrossCheckKey(Model() with { DriftAgrees = agrees }).ShouldBe(key);

    [Fact]
    public void The_Overview_tour_shows_the_pointing_model_column() =>
        GS.Mounts.WebUI.Tours.TourSteps.Overview.ShouldContain(s => s.Selector == "table.overview td.overview-pointing");

    // ---- What the card says ------------------------------------------------------------------------------

    [Theory]
    [InlineData(37.0, "37\u2033")]
    [InlineData(60.0, "1.0\u2032")]
    [InlineData(372.0, "6.2\u2032")]
    [InlineData(-372.0, "6.2\u2032")]
    [InlineData(0.4, "0\u2033")]
    public void An_error_is_in_arcseconds_until_it_reaches_a_minute(double arcseconds, string expected) =>
        PointingCardView.Angle(arcseconds).ShouldBe(expected);

    [Fact]
    public void A_signed_value_shows_its_sign()
    {
        PointingCardView.Signed(-120).ShouldBe("\u22122.0\u2032");
        PointingCardView.Signed(30).ShouldBe("+30\u2033");
        PointingCardView.Signed(0).ShouldBe("0\u2033");
    }

    [Theory]
    [InlineData(372, -186, "PmTurnWest", "PmTurnUp")]
    [InlineData(-372, 186, "PmTurnEast", "PmTurnDown")]
    [InlineData(20, 186, null, "PmTurnDown")]
    [InlineData(20, -20, null, null)]
    public void The_way_to_move_is_against_the_error_and_only_where_the_error_is_more_than_its_uncertainty(double ma, double me, string? azimuth, string? altitude)
    {
        PointingCardView.Turn(Polar(ma, me)).ShouldBe((azimuth, altitude));
    }

    [Fact]
    public void No_way_to_move_is_given_when_the_figures_cannot_be_acted_on()
    {
        PointingCardView.Turn(Model()).ShouldBeNull();
        PointingCardView.Turn(Polar(372, -186) with { Suspect = true }).ShouldBeNull();
        PointingCardView.Turn(Polar(372, -186) with { Integrity = PointingIntegrity.Uncertain }).ShouldBeNull();
    }

    [Fact]
    public void No_polar_figure_is_given_for_syncs_in_the_wrong_coordinates()
    {
        var suspect = Polar(372, -186) with { Suspect = true, SuspectReason = "Coordinates" };

        PointingCardView.Polar(suspect).ShouldBeNull();
        // The reason has a line of its own, about precession, so no second line says the figure is held back.
        PointingCardView.PolarWithheld(suspect).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Predictions", PointingIntegrity.Valid)]
    [InlineData("Residual", PointingIntegrity.Valid)]
    [InlineData("Integrity", PointingIntegrity.Uncertain)]
    [InlineData("", PointingIntegrity.Uncertain)]
    public void No_polar_figure_is_given_while_the_model_is_suspect_or_its_position_unconfirmed(string reason, PointingIntegrity integrity)
    {
        var doubtful = Polar(372, -186) with { Suspect = reason.Length > 0, SuspectReason = reason, Integrity = integrity };

        PointingCardView.Polar(doubtful).ShouldBeNull();
        PointingCardView.Turn(doubtful).ShouldBeNull();
        PointingCardView.PolarWithheld(doubtful).ShouldBeTrue();
        // With no figure to hold back, nothing says one is held back.
        PointingCardView.PolarWithheld(Model() with { Suspect = true, SuspectReason = "Residual" }).ShouldBeFalse();
    }

    [Fact]
    public void The_polar_figures_uncertainty_is_twice_the_standard_error_and_allows_for_what_does_not_average_out()
    {
        // Standard errors of 30": with the 15" that more syncs do not remove, twice the two together.
        PointingCardView.Polar(Polar(372, -186)).ShouldNotBeNull().Error.ShouldBe(2 * Math.Sqrt(30 * 30 + 15 * 15), 1e-9);
        PointingCardView.Polar(Polar(372, -186) with { SystematicFloorArcsec = 0 }).ShouldNotBeNull().Error.ShouldBe(60, 1e-9);
        PointingCardView.Polar(Polar(372, -186) with { SystematicFloorArcsec = 40 }).ShouldNotBeNull().Error.ShouldBe(100, 1e-9);
        // So a figure inside that range is not one to turn a screw for.
        PointingCardView.Turn(Polar(65, 186)).ShouldBe((null, "PmTurnDown"));
    }

    private static PointingModelState Polar(double ma, double me) => Model(
        Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 300, false), Term("NP", 0, 300, false),
        Term("MA", ma, 30, true), Term("ME", me, 30, true));

    [Fact]
    public void A_term_is_determined_an_estimate_or_not_fitted()
    {
        PointingCardView.TermKey(Term("MA", 1, 0.5, true)).ShouldBe("PmTermDetermined");
        PointingCardView.TermKey(Term("CH", 1, 400, false)).ShouldBe("PmTermEstimate");
        PointingCardView.TermKey(Term("NP", 0, null, false)).ShouldBe("PmTermNotFitted");
    }

    [Fact]
    public void The_polar_headline_needs_both_ma_and_me_determined_and_takes_the_larger_error()
    {
        var both = Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 300, false), Term("NP", 0, 300, false),
            Term("MA", 372, 20, true), Term("ME", -186, 30, true));
        var one = Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 300, false), Term("NP", 0, 300, false),
            Term("MA", 372, 20, true), Term("ME", -186, 300, false));

        PointingCardView.Polar(both).ShouldNotBeNull().East.ShouldBe(372);
        PointingCardView.Polar(both).ShouldNotBeNull().High.ShouldBe(-186);
        PointingCardView.Polar(one).ShouldBeNull();
        PointingCardView.Polar(Model()).ShouldBeNull();
    }

    [Fact]
    public void Ch_and_np_from_earlier_setups_are_labelled_carried_until_this_one_determines_them()
    {
        var state = Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 110, 8, false), Term("NP", 80, 8, true),
            Term("MA", 0, 1, true), Term("ME", 0, 1, true)) with { CarriedTerms = ["CH", "NP"], CarriedSetups = 2 };

        PointingCardView.TermKey(state.Terms[2], state).ShouldBe("PmTermCarried");
        PointingCardView.TermKey(state.Terms[3], state).ShouldBe("PmTermDetermined");
        PointingCardView.TermKey(state.Terms[0], state).ShouldBe("PmTermDetermined");
    }

    [Fact]
    public void A_carried_cone_is_not_an_assumption_of_a_small_one()
    {
        var state = Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 8, false), Term("NP", 0, 300, false),
            Term("MA", 0, 1, true), Term("ME", 0, 1, true));

        PointingCardView.AssumesSmallCone(state).ShouldBeTrue();
        PointingCardView.AssumesSmallCone(state with { CarriedTerms = ["CH"] }).ShouldBeFalse();
    }

    [Fact]
    public void The_headline_says_it_assumes_a_small_cone_unless_one_is_determined()
    {
        PointingCardView.AssumesSmallCone(Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 300, false), Term("NP", 0, 300, false),
            Term("MA", 0, 1, true), Term("ME", 0, 1, true))).ShouldBeTrue();
        PointingCardView.AssumesSmallCone(Model(
            Term("IH", 0, 1, true), Term("ID", 0, 1, true), Term("CH", 0, 2, true), Term("NP", 0, 300, false),
            Term("MA", 0, 1, true), Term("ME", 0, 1, true))).ShouldBeFalse();
    }

    [Fact]
    public void The_card_says_how_many_more_syncs_the_first_fit_needs()
    {
        PointingCardView.SyncsNeeded(new PointingModelState { Included = 2 }).ShouldBe(3);
        PointingCardView.SyncsNeeded(new PointingModelState { Included = 9 }).ShouldBe(0);
    }

    // ---- What the server gives it -----------------------------------------------------------------------

    // Deleting a site leaves its number on the models that named it: the card must not go on showing it.
    [Fact]
    public async Task A_deleted_site_is_no_longer_a_models_default_site()
    {
        Switch(true);
        _h.Slots[1].Connect(1);
        var service = _h.Slots[1].Mount.PointingModel!;
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var site = _h.Sites.Create(new("Dark field", 40, -3, 600));
        var panel = new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites).Panel(1);
        panel.PointingNewModel("Refractor", "80 mm");
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var model = panel.ReadPointingModel().Models.Single(m => m.Name == "Refractor").Id;
        panel.PointingSetModelSite(model, site.Id);
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        panel.ReadPointingModel().Models.Single(m => m.Id == model).DefaultSiteId.ShouldBe(site.Id);

        _h.Sites.Delete(site.Id);

        panel.ReadPointingModel().Models.Single(m => m.Id == model).DefaultSiteId.ShouldBeNull();
    }

    [Fact]
    public void With_the_switch_off_the_panel_gives_no_model()
    {
        _h.Slots[1].Connect(1);

        Panel().ReadPointingModel().Enabled.ShouldBeFalse();
        Panel().ReadPolarError().ShouldBeNull("with the model off there is no polar error to draw");
    }

    [Fact]
    public void With_the_switch_on_a_connected_mount_shows_a_continuous_empty_model()
    {
        Switch(true);
        _h.Slots[1].Connect(1);

        var model = Panel().ReadPointingModel();

        model.Enabled.ShouldBeTrue();
        model.Fitted.ShouldBeFalse();
        model.Integrity.ShouldBe(PointingIntegrity.Valid);
        model.Included.ShouldBe(0);
        model.Terms.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_setup_from_the_card_starts_a_new_frame()
    {
        Switch(true);
        _h.Slots[1].Connect(1);
        var service = _h.Slots[1].Mount.PointingModel!;
        var first = service.Result!.FrameId;

        Panel().NewPointingSetup();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        service.Result!.FrameId.ShouldNotBe(first);
    }

    [Fact]
    public void A_mount_that_is_not_connected_gives_no_model()
    {
        Switch(true);

        Panel().ReadPointingModel().Enabled.ShouldBeFalse();
        Should.NotThrow(() => Panel().NewPointingSetup());
    }

    private static PointingModelEntry Scored(string name, int score, string reason = "Rated", double? rms = 35) =>
        new(Guid.NewGuid(), name, "", "") { Score = new ModelScoreState(score, reason, rms, 1) };

    [Fact]
    public void Only_models_ready_to_be_used_are_ranked_best_first_and_by_name_where_they_score_the_same()
    {
        var state = new PointingModelState
        {
            Models = [Scored("B", 0, "Unchecked"), Scored("E", 82), Scored("C", 82), Scored("A", 0, "Suspect"), Scored("D", 95)],
        };

        PointingCardView.Ranked(state).Select(m => m.Name).ShouldBe(["D", "C", "E"]);
    }

    [Fact]
    public void The_score_of_the_model_in_use_is_that_of_its_entry()
    {
        var mine = Scored("Mine", 64);
        var state = new PointingModelState { ModelId = mine.Id, Models = [Scored("Other", 90), mine] };

        state.Score.ShouldNotBeNull().Score.ShouldBe(64);
        new PointingModelState().Score.ShouldBeNull();
    }

    [Fact]
    public async Task The_points_tab_says_the_models_score_and_lists_every_models_score()
    {
        Switch(true);

        var page = await PolarPage();

        page.ShouldContain("class=\"pm-score\"");
        page.ShouldContain("Score 0 of 100, do not use: there is no fit yet.");
        page.ShouldContain("class=\"pm-history pm-top\"");
        page.ShouldContain("Top models");
        page.ShouldContain("No model is ready yet.");
        page.ShouldNotContain("class=\"pm-scores\"", Case.Sensitive, "a model that is not ready is not ranked");
    }

    [Fact]
    public async Task Getting_started_says_how_a_model_is_scored()
    {
        Switch(true);
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/points-start"));
        var help = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/help"));

        foreach (var text in new[] { page, help })
        {
            text.ShouldContain("1 to 100");
            text.ShouldContain("0 means do not use");
            text.ShouldContain("3′ is 40");
        }
    }

    // ---- The page ---------------------------------------------------------------------------------------

    // The pointing model has a tab of its own; the Polar tab is asked for by name.
    private async Task<string> PolarPage(string tab = "points")
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1?tab=" + tab));
    }

    [Theory]
    [InlineData(false, false, false, false, "collecting")]
    [InlineData(true, false, false, false, "fitted")]
    [InlineData(true, true, false, false, "polartrusted")]
    [InlineData(true, true, true, false, "measurementtrusted")]
    [InlineData(true, true, true, true, "suspect")]
    public void The_status_badge_has_one_style_name_for_the_card_and_the_phone(bool fitted, bool polar, bool measurement, bool suspect, string expected) =>
        PointingCardView.StatusClass(new PointingModelState { Fitted = fitted, PolarTrusted = polar, MeasurementTrusted = measurement, Suspect = suspect }).ShouldBe(expected);

    [Fact]
    public void The_phones_pole_star_clock_has_the_pointing_line_under_it_and_only_when_the_model_is_on()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var page = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));
        var polar = page[page.IndexOf("<section class=\"hc-polar\"", StringComparison.Ordinal)..];
        polar = polar[..polar.IndexOf("</section>", StringComparison.Ordinal)];

        polar.IndexOf("<PointingPhoneLine", StringComparison.Ordinal).ShouldBeGreaterThan(polar.IndexOf("hc-polar-in-use", StringComparison.Ordinal));
        polar.ShouldContain("ReadPointingModel()");
        var line = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "PointingPhoneLine.razor"));
        line.ShouldContain("State.Enabled");
        line.ShouldNotContain("@onclick");
        line.ShouldNotContain("<button");
    }

    [Fact]
    public void The_back_of_the_points_card_has_a_help_button_of_its_own()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var models = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "PointingModelList.razor"));
        models.ShouldContain("<PageHelp About=\"@(Text[\"PmModels\"])\" Note=\"@Text[\"PmHelpBack\"]\" />");

        foreach (var language in new[] { "", ".de-DE", ".fr-FR", ".it-IT", ".zh-CN" })
            File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.Localization", $"Strings{language}.resx"))
                .ShouldContain("name=\"PmHelpBack\"", Case.Sensitive, language);
    }

    [Fact]
    public async Task The_polar_tab_has_no_pointing_model_card_while_the_switch_is_off()
    {
        var page = await PolarPage("polar");
        // The model's own tab, asked for by its address, as a page kept from when the switch was on would ask.
        var asked = await PolarPage();

        page.ShouldContain("drift-card");
        page.ShouldNotContain("pointing-card");
        page.ShouldNotContain("tab=points");
        asked.ShouldNotContain("pointing-card");
        // The Main tab is shown instead.
        asked.ShouldContain("pulse-rate");
    }

    [Fact]
    public async Task The_polar_tab_shows_the_card_while_the_switch_is_on_with_its_notice_and_a_button_that_explains_itself()
    {
        Switch(true);

        var page = await PolarPage();

        page.ShouldContain("pointing-card");
        page.ShouldContain("Pointing model");
        page.ShouldNotContain("Collecting");
        page.ShouldContain("Measuring only");
        page.ShouldContain("Polar error not yet determined");
        System.Text.RegularExpressions.Regex.IsMatch(page, "<button[^>]*title=\"[^\"]+\"[^>]*>\\s*New sync series").ShouldBeTrue();
        page.ShouldNotContain("_view.");
    }

    [Fact]
    public async Task After_syncs_the_card_lists_the_six_terms_with_how_sure_each_is()
    {
        Switch(true);
        _h.Configure(1);
        var telescope = new GS.Mounts.LocalServer.Com.Telescope1(new GS.Mounts.LocalServer.Com.ComContext(
            new GS.Mounts.LocalServer.Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        telescope.Tracking = true;
        for (var i = 0; i < 7; i++)
        {
            // Away from the pole, where a sync is not fitted, and each over a degree from the last, or it would replace it.
            telescope.SlewToCoordinates((telescope.SiderealTime + 22 + i * 0.15) % 24, 40);
            // A little off where the mount says it is: a degree or more would be set aside as a gross error.
            telescope.SyncToCoordinates(
                (telescope.RightAscension + 0.004) % 24, telescope.Declination + (i % 2 == 0 ? 0.05 : -0.05));
        }
        var service = _h.Slots[1].Mount.PointingModel!;
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        var model = Panel().ReadPointingModel();
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1?tab=points"));

        model.Included.ShouldBe(7);
        Panel().ReadPolarError().ShouldBeNull("seven syncs from one patch of sky do not determine MA and ME");
        model.Terms.Select(t => t.Name).ShouldBe(["IH", "ID", "CH", "NP", "MA", "ME"]);
        page.ShouldContain("pm-terms");
        page.ShouldContain("7 syncs used");
        page.ShouldContain("sky-plot");
        // Top to bottom: what to press, the models, where you stand, the sky, then the detail, closed until asked for.
        // Getting started stands in the row with the other buttons.
        var places = new[] { "class=\"pm-actions\"", "class=\"pm-new-setup\"", "href=\"mount/1/points-start\"", "class=\"pm-history pm-top\"", "class=\"pm-result\"", "sky-plot", "class=\"pm-numbers\"", "class=\"pm-checks\"" }
            .Select(x => page.IndexOf(x, StringComparison.Ordinal)).ToArray();
        places.ShouldAllBe(i => i >= 0);
        places.ShouldBe([.. places.Order()]);
        page.ShouldNotContain("<details class=\"pm-numbers\" open");
        page.ShouldContain("Aim for at least 12 syncs");
        // The steps open in a window of their own, to keep beside the card while syncing.
        page.ShouldContain("href=\"mount/1/points-start\"");
        var steps = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/points-start"));
        steps.ShouldContain("data-popout-size");
        steps.ShouldContain("press New sync series");
        // A help button for the status, the terms, the sky plot and the two buttons that start a new setup.
        foreach (var about in new[] { "Status", "Term", "Sky plot", "New sync series" })
            page.ShouldContain($"aria-label=\"Help: {about}\"");
        // A new setup sets the earlier syncs aside for good, so it asks first.
        page.ShouldContain("class=\"pm-new-setup\"");
        page.ShouldContain("class=\"pm-pole-adjusted\"");
        // How to tell it is going well is in the Getting started window, not on the card.
        page.ShouldNotContain("Is it working?");
        steps.ShouldContain("Is it working?");
        steps.ShouldContain("Turn a polar adjuster");
        // Both buttons stand beside the plot before any dot is picked, waiting for one.
        page.ShouldContain("sky-actions");
        System.Text.RegularExpressions.Regex.Matches(page, "<button[^>]*class=\"sky-(include|exclude)\"[^>]*disabled").Count.ShouldBe(2);
        model.Sky.Count.ShouldBe(7);
        page.ShouldContain("prediction-check");
        page.ShouldContain("before-after");
        page.ShouldContain("pm-history");
        page.ShouldContain("pm-leftover");
        page.ShouldContain("sky-next");
        model.NextSync.ShouldNotBeNull();
        model.Frames.Single().Current.ShouldBeTrue();
        model.PreFitRmsArcsec.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(model.PostFitRmsArcsec!.Value - 0.5);
        model.PredictionLimitArcsec.ShouldBe(60);
        foreach (var name in new[] { "IH", "ID", "CH", "NP", "MA", "ME" }) page.ShouldContain($">{name}</th>");
        // The mount is connected through this object: a collected one would disconnect it.
        GC.KeepAlive(telescope);
    }

    [Fact]
    public async Task The_card_says_what_would_raise_a_score_and_when_it_is_not_yet_to_be_relied_on()
    {
        Switch(true);
        _h.Configure(1);
        var telescope = new GS.Mounts.LocalServer.Com.Telescope1(new GS.Mounts.LocalServer.Com.ComContext(
            new GS.Mounts.LocalServer.Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        telescope.Tracking = true;
        for (var i = 0; i < 9; i++)
        {
            var (hours, degrees) = ((telescope.SiderealTime + 22 + i * 0.5) % 24, 20 + i * 5);
            telescope.SlewToCoordinates(hours, degrees);
            telescope.SyncToCoordinates(hours, degrees);
        }

        var service = _h.Slots[1].Mount.PointingModel!;
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var sound = await Page();
        service.PositionJumped(new GS.Mounts.Core.Domain.AxisPosition(10, 10));
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var doubted = await Page();

        sound.ShouldContain("Syncs in more places would raise it.");
        sound.ShouldContain("class=\"pm-scores\"");
        sound.ShouldNotContain("position to be confirmed");
        doubted.ShouldContain("Do not rely on it until 2 syncs confirm");
        doubted.ShouldContain("class=\"pm-scores\"", Case.Sensitive, "a model waiting to be confirmed stays in the running");
        doubted.ShouldContain("position to be confirmed");
        GC.KeepAlive(telescope);

        async Task<string> Page()
        {
            var port = TestPort.Next();
            await using var host = await WebUiHost.StartAsync(
                port, new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
                new CircuitTracker(_h.Clock), setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
            using var client = new HttpClient { BaseAddress = host.Address };
            return System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1?tab=points"));
        }
    }

    [Fact]
    public async Task A_series_started_from_another_model_offers_the_way_back_without_a_number()
    {
        Switch(true);
        _h.Configure(1);
        var telescope = new GS.Mounts.LocalServer.Com.Telescope1(new GS.Mounts.LocalServer.Com.ComContext(
            new GS.Mounts.LocalServer.Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        telescope.Tracking = true;
        telescope.SyncToCoordinates((telescope.RightAscension + 0.001) % 24, telescope.Declination - 1);
        var service = _h.Slots[1].Mount.PointingModel!;
        _ = service.CreateModel("Other", "");
        service.NewSetup();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        var page = await PolarPage();

        page.ShouldContain("Delete series 1 and go back to the series before");
        GC.KeepAlive(telescope);
    }

    // ---- Polar Trusted -----------------------------------------------------------------------------------

    [Fact]
    public async Task The_pole_adjusted_button_and_the_drift_helper_both_start_a_new_frame()
    {
        Switch(true);
        _h.Slots[1].Connect(1);
        var service = _h.Slots[1].Mount.PointingModel!;
        var first = service.Result!.FrameId;

        Panel().PointingPoleAdjusted();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));
        var second = service.Result!.FrameId;
        _h.Slots[1].PoleAdjusted();
        await service.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        second.ShouldNotBe(first);
        service.Result!.FrameId.ShouldNotBe(second);
    }

    [Fact]
    public async Task A_drift_reading_reaches_the_pointing_model_and_is_ignored_when_there_is_none()
    {
        var reading = new GS.Mounts.LocalServer.Sessions.DriftReading(GS.Mounts.Abstractions.Ui.DriftStage.Azimuth, 0.1, 10, 0.3, 0.05, 0);
        _h.Slots[1].Connect(1);
        Should.NotThrow(() => _h.Slots[1].DriftMeasured(reading)); // the switch is off: no service
        Should.NotThrow(() => _h.Slots[1].PoleAdjusted());

        Switch(true); // followed mid-session
        _h.Slots[1].DriftMeasured(reading);
        await _h.Slots[1].Mount.PointingModel!.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        // No fit yet, so the comparison cannot be made, but the run is held for when there is.
        _h.Slots[1].Mount.PointingModel!.Result!.Polar.Missing.ShouldContain(GS.Mounts.PointingModel.Models.PolarCondition.Drift);
    }

    [Fact]
    public void The_badge_says_polar_trusted_only_once_it_is_reached()
    {
        PointingCardView.StatusKey(new PointingModelState { Enabled = true, Fitted = true }).ShouldBe("PmStatusFitted");
        PointingCardView.StatusKey(new PointingModelState { Enabled = true, Fitted = true, PolarTrusted = true }).ShouldBe("PmStatusPolarTrusted");
        PointingCardView.StatusKey(new PointingModelState { Enabled = true }).ShouldBe("PmStatusCollecting");
    }

    [Fact]
    public void Every_outlier_reason_and_button_has_text_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        string[] reasons = ["Gross", "Outlier", "User", "Kept"];
        string[] others = ["PmPattern", "PmPatternDetail", "PmPatternWest", "PmPatternNorth", "PmPatternHourAngle", "PmPatternDeclination", "PmNextSpan", "PmNextEquator", "PmNextDeclination", "PmNextGap", "PmNextNone", "PmLoTitle", "PmLoHourAngle", "PmLoDeclination", "PmLoWest", "PmLoNorth", "PmLoTrend", "PmLoNone", "PmLoHelp", "PmHistTitle", "PmHistTerms", "PmHistChart", "PmHistNoSteps", "PmHistNote", "PmHistFrames", "PmHistFrame", "PmHistFrameRow", "PmHistCount",
            "PmHistRms", "PmHistCurrent", "PmHistCompare", "PmHistOneFrame", "PmHistFromFrame", "PmHistToFrame", "PmHistDifference", "PmHistSigmas", "PmHistChanged",
            "PmHistChangeHelp", "PmBaTitle", "PmBaHeadline", "PmBaPreFit", "PmBaPostFit", "PmBaPrediction", "PmBaHelp", "PmPredTitle", "PmPredChart", "PmPredLast", "PmPredRms", "PmPredNone", "PmPredHelp", "PmSkyTitle", "PmSkyHelp", "PmSkyUsed", "PmSkyWaiting", "PmSkyAxisHa", "PmOutliers", "PmOutlierWhere", "PmInclude", "PmExclude", "HintPmInclude", "HintPmExclude"];
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in reasons.Select(PointingCardView.OutlierKey).Concat(others))
                text.ShouldContain($"name=\"{name}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }
    }

    [Fact]
    public void Every_setting_on_the_back_of_the_card_has_a_label_and_a_tip_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        string[] labels =
        [
            "PmSetRecord", "PmSetSigma", "PmSetFloor", "PmSetPrior", "PmSetGross", "PmSetOutlier", "PmSetPolarHeading", "PmSetPolarCount", "PmSetPolarSpan",
            "PmSetPolarPred", "PmSetMtHeading", "PmSetMtCount", "PmSetMtSide", "PmSetMtSpan", "PmSetMtDec", "PmSetMtResidual", "PmSetMtPred",
        ];
        var page = File.ReadAllText(Path.Combine(folder, "src", "GS.Mounts.WebUI", "Pages", "PointingModelBack.razor"));
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in labels.Concat(labels.Where(l => !l.EndsWith("Heading")).Select(l => "Tip" + l)))
                text.ShouldContain($"name=\"{name}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }

        foreach (var name in labels.Where(l => !l.EndsWith("Heading"))) page.ShouldContain($"Text[\"{name}\"]");
    }

    [Fact]
    public void Every_move_prompt_text_is_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        string[] names = ["PmMovePrompt", "PmMoveMoved", "PmMoveTelescope", "HintPmMoveMoved", "HintPmMoveTelescope", "PmMoveUnavailable"];
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in names) text.ShouldContain($"name=\"{name}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }
    }

    [Fact]
    public void Suspect_outranks_every_other_badge()
    {
        PointingCardView.StatusKey(new PointingModelState { Enabled = true, Fitted = true, PolarTrusted = true, MeasurementTrusted = true, Suspect = true })
            .ShouldBe("PmStatusSuspect");
    }

    [Fact]
    public void Every_suspect_reason_and_the_word_have_text_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            text.ShouldContain("name=\"PmStatusSuspect\"", Case.Sensitive, Path.GetFileName(file));
            foreach (var reason in Enum.GetNames<GS.Mounts.PointingModel.Models.SuspectReason>().Where(r => r != "None"))
                text.ShouldContain($"name=\"{PointingCardView.SuspectKey(reason)}\"", Case.Sensitive, $"{Path.GetFileName(file)} {reason}");
        }
    }

    [Fact]
    public void Measurement_trusted_outranks_polar_trusted_on_the_badge()
    {
        PointingCardView.StatusKey(new PointingModelState { Enabled = true, Fitted = true, PolarTrusted = true, MeasurementTrusted = true })
            .ShouldBe("PmStatusMeasurementTrusted");
    }

    [Fact]
    public void What_measurement_trusted_needs_is_said_only_once_the_polar_terms_are_trusted()
    {
        string[] missing = ["PierSides"];

        PointingCardView.ShowsMeasurementMissing(new PointingModelState { PolarTrusted = true, MeasurementMissing = missing }).ShouldBeTrue();
        PointingCardView.ShowsMeasurementMissing(new PointingModelState { PolarTrusted = false, MeasurementMissing = missing }).ShouldBeFalse();
        PointingCardView.ShowsMeasurementMissing(new PointingModelState { PolarTrusted = true, MeasurementTrusted = true, MeasurementMissing = missing }).ShouldBeFalse();
    }

    [Fact]
    public void Every_measurement_trusted_condition_has_words_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in Enum.GetNames<GS.Mounts.PointingModel.Models.MeasurementCondition>())
                text.ShouldContain($"name=\"{PointingCardView.MeasurementMissingKey(name)}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }
    }

    [Fact]
    public void What_is_missing_is_said_once_there_is_a_model_and_until_it_is_reached()
    {
        string[] missing = ["Drift"];

        PointingCardView.ShowsMissing(new PointingModelState { Fitted = true, PolarMissing = missing }).ShouldBeTrue();
        PointingCardView.ShowsMissing(new PointingModelState { Fitted = false, PolarMissing = missing }).ShouldBeFalse();
        PointingCardView.ShowsMissing(new PointingModelState { Fitted = true, PolarTrusted = true }).ShouldBeFalse();
    }

    [Fact]
    public void Every_condition_has_words_in_every_language()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "src", "GS.Mounts.Localization"), "Strings*.resx"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in Enum.GetNames<GS.Mounts.PointingModel.Models.PolarCondition>())
                text.ShouldContain($"name=\"{PointingCardView.MissingKey(name)}\"", Case.Sensitive, $"{Path.GetFileName(file)} {name}");
        }
    }

    [Fact]
    public async Task After_a_burst_of_syncs_the_card_says_a_drift_alignment_is_what_polar_trusted_still_needs()
    {
        Switch(true);
        _h.Configure(1);
        var telescope = new GS.Mounts.LocalServer.Com.Telescope1(new GS.Mounts.LocalServer.Com.ComContext(
            new GS.Mounts.LocalServer.Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        telescope.Tracking = true;
        for (var i = 0; i < 12; i++)
            telescope.SyncToCoordinates(
                (telescope.RightAscension + 0.004) % 24,
                Math.Clamp(telescope.Declination + (i % 2 == 0 ? 0.05 : -0.05), -89.9, 89.9));
        await _h.Slots[1].Mount.PointingModel!.Drain().WaitAsync(TimeSpan.FromSeconds(60));

        var model = Panel().ReadPointingModel();

        model.PolarTrusted.ShouldBeFalse();
        model.PolarMissing.ShouldContain("Drift");
        GC.KeepAlive(telescope);
    }
}
