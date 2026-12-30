// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.Tours;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The guided tours: the switch in the server settings, the Tour button and the tours' steps.</summary>
public sealed class GuidedTourTests : IDisposable
{
    private sealed class Profile : IAscomProfile
    {
        public string? Description(string progId) => null;

        public void Register(string progId, string description)
        {
        }

        public void Unregister(string progId)
        {
        }
    }

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    private async Task<string> Page(string address, bool on)
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { GuidedTours = on });
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port), settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(address));
    }

    private static string Header(string page) =>
        Regex.Match(page, "<header.*?</header>", RegexOptions.Singleline).Value;

    // ---- The switch ------------------------------------------------------------------------------------

    [Fact]
    public void Tours_are_on_unless_switched_off()
    {
        new ServerSettings().GuidedTours.ShouldBeTrue();
    }

    [Fact]
    public void The_tours_use_the_computers_usual_voice_until_one_is_chosen()
    {
        new ServerSettings().TourVoice.ShouldBe("");
    }

    [Fact]
    public void The_wizard_guide_is_on_until_switched_off_and_is_saved()
    {
        new ServerSettings().WizardGuide.ShouldBeTrue();
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.WizardGuide.ShouldBeTrue();

        view.WizardGuide = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.WizardGuide.ShouldBeFalse();

        view.WizardGuide = true;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.WizardGuide.ShouldBeTrue();
    }

    [Fact]
    public async Task The_server_settings_offer_the_wizard_guide_beside_the_tours()
    {
        var page = await Page("/settings", on: true);

        page.ShouldContain("name=\"WizardGuide\"");
        var tours = page.IndexOf("name=\"GuidedTours\"", StringComparison.Ordinal);
        tours.ShouldBeGreaterThan(0);
        tours.ShouldBeLessThan(page.IndexOf("name=\"WizardGuide\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_guide_has_a_card_for_each_step_the_wizard_has_and_a_part_to_ring()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "Wizard");
        var wizard = File.ReadAllText(Path.Combine(pages, "SetupWizard.razor"));
        var names = Regex.Match(wizard, @"Names = \[(.*?)\]").Groups[1].Value;

        Regex.Matches(names, "\"(\\w+)\"").Select(m => m.Groups[1].Value).ShouldBe(TourSteps.WizardSteps);
        wizard.ShouldContain("<WizardCoach Step=");
        // ".cards.wizard > section": a part the wizard's page still has.
        Regex.IsMatch(wizard, "class=\"cards [^\"]*\\bwizard\\b").ShouldBeTrue();
        TourSteps.WizardCard.ShouldBe(".cards.wizard > section");
    }

    [Fact]
    public void The_chosen_tour_voice_is_saved_and_can_be_cleared()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));

        view.TourVoice = "Microsoft Zira Desktop";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.TourVoice.ShouldBe("Microsoft Zira Desktop");

        view.TourVoice = "";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.TourVoice.ShouldBe("");
    }

    [Fact]
    public void The_settings_page_keeps_the_switch()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.GuidedTours.ShouldBeTrue();

        view.GuidedTours = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.GuidedTours.ShouldBeFalse();

        view.GuidedTours = true;
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.Server.GuidedTours.ShouldBeTrue();
    }

    [Fact]
    public async Task The_server_settings_offer_the_switch()
    {
        var page = await Page("/settings", on: true);

        page.ShouldContain("name=\"GuidedTours\"");
    }

    // ---- The button ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_Tour_button_comes_after_the_version_and_before_help()
    {
        var header = Header(await Page("/", on: true));

        var order = new[] { "brand-version", "class=\"tour-button\"", "class=\"help-button\"" }
            .Select(text => header.IndexOf(text, StringComparison.Ordinal)).ToList();

        order.ShouldAllBe(i => i >= 0);
        order.ShouldBeInOrder();
    }

    [Fact]
    public async Task Switched_off_there_is_no_Tour_button()
    {
        var header = Header(await Page("/", on: false));

        header.ShouldNotContain("tour-button");
        header.ShouldContain("class=\"help-button\"");
    }

    [Fact]
    public async Task The_quick_start_points_to_the_Tour_button_while_tours_are_on()
    {
        var on = await Page("/quickstart", on: true);
        var off = await Page("/quickstart", on: false);

        // What it says names the button to press.
        Regex.Match(on, "<p class=\"quick-start-tour\">(.*?)</p>").Groups[1].Value.ShouldContain("“Tour”");
        off.ShouldNotContain("quick-start-tour");
    }

    // ---- The steps -------------------------------------------------------------------------------------

    [Theory]
    [InlineData("/", "overview")]
    [InlineData("/mount/1", "mount")]
    [InlineData("/mount/3/", "mount")]
    [InlineData("/mount/1?tab=main", "mount")]
    [InlineData("/mount/1?tab=charts", "window")]
    [InlineData("/mount/1/setup", "window")]
    [InlineData("/sites", "window")]
    [InlineData("/settings", "window")]
    public void A_page_has_the_tour_that_is_about_it(string address, string name)
    {
        var at = new Uri("http://localhost" + address);

        var (found, steps) = TourSteps.For(at.AbsolutePath, at.Query);

        found.ShouldBe(name);
        steps.ShouldNotBeEmpty();
    }

    [Fact]
    public void The_Overview_tour_starts_with_the_window()
    {
        var (_, steps) = TourSteps.For("/", "");

        steps.Take(TourSteps.Window.Count).ShouldBe(TourSteps.Window);
        steps.Count.ShouldBe(TourSteps.Window.Count + TourSteps.Overview.Count);
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.de-DE.resx")]
    [InlineData("Strings.fr-FR.resx")]
    [InlineData("Strings.it-IT.resx")]
    [InlineData("Strings.zh-CN.resx")]
    public void Every_step_and_button_has_its_words_in_every_language(string file)
    {
        var words = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.Localization", file));
        string[] wanted =
        [
            "Tour", "HintTour", "TourNext", "TourBack", "TourSkip", "TourFinish", "TourStepOf", "TourReadAloud",
            "HintTourReadAloud", "TourOfferQuestion", "TourOfferYes", "TourOfferNo", "GuidedTours", "HintGuidedTours", "TourVoice", "HintTourVoice", "WizardGuide", "HintWizardGuide", "TourCoachGotIt", "TourCoachHide",
            .. TourSteps.WizardSteps.SelectMany(n => new[] { $"TourWizardCoach{n}Title", $"TourWizardCoach{n}Body" }),
            "TourMenuPage", "TourNoticesExample", "TourNoticesExampleMessage", .. TourSteps.Topics.Select(t => $"TourTopic{t.Name}"),
            .. TourSteps.All.SelectMany(s => new[] { $"Tour{s.Key}Title", $"Tour{s.Key}Body" }),
            .. TourSteps.All.Where(s => s.Image?.EndsWith(".svg") == true).Select(s => $"Tour{s.Key}Picture")
        ];

        wanted.Where(key => !words.Contains($"name=\"{key}\"")).ShouldBeEmpty();
    }

    [Fact]
    public void Every_step_names_a_part_that_the_pages_still_have()
    {
        var sources = string.Join("\n", Directory.EnumerateFiles(Path.Combine(Root(), "src", "GS.Mounts.WebUI"), "*.razor",
            SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText));
        var css = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));
        var missing = new List<string>();

        foreach (var step in TourSteps.All)
        {
            foreach (Match name in Regex.Matches(step.Selector, @"\.([A-Za-z][\w-]*)"))
                if (!Regex.IsMatch(sources, $@"class=""[^""]*\b{name.Groups[1].Value}\b") && !sources.Contains($"\"{name.Groups[1].Value}\""))
                    missing.Add($"{step.Key}: .{name.Groups[1].Value}");
            foreach (Match card in Regex.Matches(step.Selector, "\\[data-card=\"([^\"]+)\"\\]"))
                if (!sources.Contains($"data-card=\"{card.Groups[1].Value}\"")) missing.Add($"{step.Key}: card {card.Groups[1].Value}");
        }

        css.ShouldNotBeEmpty();
        missing.ShouldBeEmpty(string.Join(Environment.NewLine, missing));
    }

    // ---- Topics -----------------------------------------------------------------------------------------

    [Fact]
    public void The_phone_topic_goes_from_the_settings_to_a_mounts_setup_and_then_its_hand_control()
    {
        var topic = TourSteps.Topics.Single(t => t.Name == "Phone");

        topic.Steps.Select(s => TourSteps.PageOf(s, 2)).Distinct().ShouldBe(["settings", "mount/2/setup", "hc/2"]);
        // In the order things must be done. The code for a mount is not on its setup page until the server has been
        // restarted with network access on, and a step whose part is not on the page is passed over without a word:
        // so the step that says to restart comes before the steps that show the switch and the code.
        topic.Steps.Take(4).Select(s => s.Key).ShouldBe(["PhoneServer", "PhoneTrust", "PhoneAccess", "PhoneCode"]);
        topic.Steps[^1].Key.ShouldBe("PhoneAlerts");
        TourSteps.IsHandControl("hc/2").ShouldBeTrue();
        TourSteps.IsHandControl("/HC/2/").ShouldBeTrue();
        TourSteps.IsHandControl("mount/2/setup").ShouldBeFalse();
        TourSteps.IsHandControl("settings").ShouldBeFalse();
    }

    [Theory]
    [InlineData("Tray")]
    [InlineData("Logs")]
    public void A_topic_about_what_is_off_the_page_lights_no_part_and_its_pictures_are_in_the_site(string name)
    {
        var topic = TourSteps.Topics.Single(t => t.Name == name);

        topic.Steps.ShouldAllBe(s => s.Selector.Length == 0 && s.Page == null);
        foreach (var picture in topic.Steps.Select(s => s.Image).OfType<string>())
            File.Exists(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot",
                    picture.StartsWith(TourSteps.Assets, StringComparison.Ordinal) ? picture[TourSteps.Assets.Length..] : "missing"))
                .ShouldBeTrue(picture);
    }

    [Fact]
    public void Tabs_of_one_mount_are_places_of_their_own_and_the_main_tab_is_the_mount()
    {
        TourSteps.Place("/mount/1?tab=charts").ShouldBe("mount/1?tab=charts");
        TourSteps.Place("/Mount/1/?tab=Stats").ShouldBe("mount/1?tab=stats");
        TourSteps.Place("/mount/1?tab=main").ShouldBe("mount/1");
        TourSteps.Place("/mount/1").ShouldBe("mount/1");
        TourSteps.Place("/mount/1/setup").ShouldBe("mount/1/setup");
        TourSteps.PageOf(TourSteps.Topics.Single(t => t.Name == "ChartsTab").Steps[0], 2).ShouldBe("mount/2?tab=charts");
        TourSteps.PageOf(TourSteps.Topics.Single(t => t.Name == "StatsTab").Steps[0], 2).ShouldBe("mount/2?tab=stats");
    }

    [Fact]
    public void The_chart_and_stats_topics_light_what_those_tabs_draw()
    {
        var root = Root();
        var charts = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "ChartsCard.razor"));
        var stats = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "MountDashboard.razor"))
            + File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "LinkHealthCard.razor"));
        foreach (var word in new[] { "charts-card", "chart-bar", "segmented", "chart-legend", "plot-area", "class=\"turn\"" })
            charts.ShouldContain(word);
        foreach (var word in new[] { "wide statistics", "link-health" })
            stats.ShouldContain(word);
        TourSteps.Topics.Single(t => t.Name == "ChartsTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=charts");
        TourSteps.Topics.Single(t => t.Name == "StatsTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=stats");
    }

    [Fact]
    public void The_snap_topic_lights_what_the_snap_card_draws()
    {
        var card = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "SnapCard.razor"));
        foreach (var word in new[] { "snap-card", "snap-port", "<progress", "class=\"turn\"", "class=\"row button-help\"" })
            card.ShouldContain(word);
        TourSteps.Topics.Single(t => t.Name == "SnapTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=snap");
    }

    [Fact]
    public void The_model_topic_lights_what_the_model_card_draws()
    {
        var card = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "Model3DCard.razor"));
        foreach (var word in new[] { "model3d-card", "model3d-canvas", "coord-grid", "class=\"coords\"", "mount-state", "grid-state", "class=\"heading", "class=\"turn\"" })
            card.ShouldContain(word);
        TourSteps.Topics.Single(t => t.Name == "ModelTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=model");
    }

    [Fact]
    public void The_points_topic_goes_down_the_card_and_then_turns_it_over()
    {
        var topic = TourSteps.Topics.Single(t => t.Name == "PointsTab");

        topic.Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=points");
        topic.Steps.Select(s => s.Key).ShouldBe(["PointsCard", "PointsFold", "PointsButtons", "PointsTop", "PointsSelected",
            "PointsSky", "PointsNumbers", "PointsChecks", "PointsSeries", "PointsBack"]);
        TourSteps.NeedsMount(topic).ShouldBeTrue();
        // Each of the folded sections has a class of its own to be found by.
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        File.ReadAllText(Path.Combine(pages, "PointingHistory.razor")).ShouldContain("class=\"pm-history pm-series\"");
    }

    [Fact]
    public void The_polar_topic_lights_what_the_pole_star_clock_draws()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        var tab = File.ReadAllText(Path.Combine(pages, "PolarTab.razor"));
        var front = File.ReadAllText(Path.Combine(pages, "PoleClockFront.razor"));
        var flip = File.ReadAllText(Path.Combine(pages, "FlipCard.razor"));
        tab.ShouldContain("pole-clock-card");
        foreach (var word in new[] { "pole-reticle", "pole-readout", "pole-detail", "pole-site", "pole-ra-home" }) front.ShouldContain(word);
        flip.ShouldContain("class=\"turn\"");
        TourSteps.Topics.Single(t => t.Name == "PolarTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=polar");
    }

    [Fact]
    public void The_setup_topic_goes_through_every_card_of_a_mounts_setup_page_and_its_save_row()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "SlotSetup.razor"));
        var topic = TourSteps.Topics.Single(t => t.Name == "SetupPage");

        topic.Steps.ShouldAllBe(s => s.Page == "mount/{slot}/setup");
        // Each card of the page that holds settings has a step, in the order the page draws them.
        var cards = Regex.Matches(page, "<section[^>]*data-card=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();
        var lit = topic.Steps.Select(s => Regex.Match(s.Selector, "data-card=\\\"(\\w+)\\\"").Groups[1].Value).Where(c => c.Length > 0).ToList();
        lit.ShouldBe(cards);
        page.ShouldContain("setup-all");
        page.ShouldContain("row actions sticky");
        TourSteps.PageOf(topic.Steps[0], 2).ShouldBe("mount/2/setup");
    }

    [Fact]
    public void The_sites_topic_lights_the_list_and_the_parts_of_the_form()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "Sites.razor"));
        var topic = TourSteps.Topics.Single(t => t.Name == "SitesPage");

        foreach (var word in new[] { "class=\"sites\"", "sites-add", "site-gps", "site-save", "horizon-rows", "button file" }) page.ShouldContain(word);
        topic.Steps.ShouldAllBe(s => s.Page == "sites");
        // The step that says the form's parts are passed over while it is closed lights nothing.
        topic.Steps.Single(s => s.Key == "SitesForm").Selector.ShouldBe("");
    }

    [Fact]
    public void The_pec_topic_lights_what_the_pec_card_draws()
    {
        var card = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "PecCard.razor"));
        foreach (var word in new[] { "pec-card", "pec-warning", "pec-capture", "pec-curve-part", "pec-resync", "pec-playback", "pec-models-part", "class=\"turn\"", "pec-help" })
            card.ShouldContain(word);
        TourSteps.Topics.Single(t => t.Name == "PecTab").Steps.ShouldAllBe(s => s.Page == "mount/{slot}?tab=pec");
    }

    [Fact]
    public void Only_the_tab_topics_need_a_connected_mount()
    {
        TourSteps.Topics.Where(TourSteps.NeedsMount).Select(t => t.Name)
            .ShouldBe(["ChartsTab", "StatsTab", "SnapTab", "ModelTab", "PecTab", "PolarTab", "PointsTab"]);
    }

    [Fact]
    public void The_settings_topic_lights_cards_and_buttons_that_the_page_has()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        var source = string.Join("\n", new[] { "ServerSettings", "PhoneAlertsCard", "SettingsFileCard" }
            .Select(name => File.ReadAllText(Path.Combine(pages, name + ".razor"))));
        var topic = TourSteps.Topics.Single(t => t.Name == "SettingsPage");

        topic.Steps.ShouldAllBe(s => s.Page == "settings");
        foreach (var card in topic.Steps.Select(s => Regex.Match(s.Selector, "data-card=\\\"(\\w+)\\\"")).Where(m => m.Success))
            source.ShouldContain($"data-card=\"{card.Groups[1].Value}\"");
        source.ShouldContain("cards-all");
        source.ShouldContain("row actions sticky");
    }

    [Fact]
    public async Task The_hand_control_has_no_Tour_button_of_its_own()
    {
        var page = await Page("/hc/1", on: true);

        page.ShouldNotContain("class=\"tour-button\"");
    }

    [Theory]
    [InlineData("/mount/3/setup", 3)]
    [InlineData("/mount/12", 12)]
    [InlineData("/settings", 1)]
    [InlineData("/", 1)]
    [InlineData("/mount/0", 1)]
    public void A_topic_uses_the_mount_the_reader_is_on_or_the_first(string path, int slot)
    {
        TourSteps.SlotOf(path).ShouldBe(slot);
    }

    [Fact]
    public void Two_spellings_of_a_page_are_the_same_page()
    {
        TourSteps.Normal("/Mount/1/Setup/").ShouldBe(TourSteps.Normal("mount/1/setup?tab=x"));
        TourSteps.PageOf(new TourStep("a", "B"), 1).ShouldBeNull();
    }

    [Fact]
    public void Every_page_a_topic_goes_to_is_one_that_the_site_has()
    {
        var routes = string.Join("\n", Directory.EnumerateFiles(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages"), "*.razor")
            .Select(File.ReadAllText).SelectMany(t => Regex.Matches(t, "^@page \"([^\"]+)\"", RegexOptions.Multiline).Select(m => m.Groups[1].Value)));
        var missing = TourSteps.Topics.SelectMany(t => t.Steps).Where(s => s.Page is not null)
            .Select(s => "/" + s.Page!.Split('?')[0].Replace("{slot}", "{Slot:int}")).Distinct()
            .Where(page => !routes.Split('\n').Contains(page)).ToList();

        missing.ShouldBeEmpty(string.Join(", ", missing));
    }

    // ---- Meridian flips ----------------------------------------------------------------------------------

    // The menu lists every topic there is, and those alone.
    private static TourTopic MeridianFlips => TourSteps.Topics.Single(t => t.Name == "MeridianFlips");

    [Fact]
    public void The_setup_tour_shows_the_three_new_fields_after_the_limits()
    {
        var steps = TourSteps.SetupPage.SkipWhile(s => s.Key != "SetupLimits").Skip(1).Take(3).ToList();

        steps.Select(s => s.Key).ShouldBe(["SetupGotoSide", "SetupKeepSideMove", "SetupTrackingMargin"]);
        steps.Select(s => s.Selector)
            .ShouldBe(["[name=\"GotoSide\"]", "[name=\"KeepSideMove\"]", "[name=\"TrackingMargin\"]"]);
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "SlotSetup.razor"));
        foreach (var name in new[] { "GotoSide", "KeepSideMove", "TrackingMargin" })
            page.ShouldContain($"name=\"{name}\"");
    }

    [Fact]
    public void The_meridian_topic_has_its_ten_steps_in_order_and_is_in_the_menu()
    {
        MeridianFlips.Steps.Select(s => (s.Key, s.Selector, s.Page)).ShouldBe(
        [
            ("MeridianTwoWays", "", null),
            ("MeridianFlipAngles", "[data-card=\"limits\"]:has([name=\"GotoSide\"]) [name=\"HourAngleEast\"]",
                "mount/{slot}/setup"),
            ("MeridianGotoSide", "[name=\"GotoSide\"]", "mount/{slot}/setup"),
            ("MeridianMargin", "[name=\"TrackingMargin\"]", "mount/{slot}/setup"),
            ("MeridianAction", "[data-card=\"limits\"]:has([name=\"GotoSide\"]) [name=\"MeridianAction\"]",
                "mount/{slot}/setup"),
            ("MeridianDial", "[data-gauge=\"HourAngle\"]", "mount/{slot}"),
            ("MeridianHeadroom", "[data-gauge=\"Headroom\"]", "mount/{slot}"),
            ("MeridianFlipButton", ".flip-sop[data-flip=\"FlipSop\"]", "mount/{slot}"),
            ("MeridianNotice", "", "notices"),
            ("MeridianMore", "", null)
        ]);
        var picture = MeridianFlips.Steps[0].Image.ShouldNotBeNull();
        picture.ShouldBe(TourSteps.Assets + "images/pier-sides.svg");
        File.Exists(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", picture[TourSteps.Assets.Length..]))
            .ShouldBeTrue();
    }

    [Theory]
    [InlineData(nameof(AlignmentMode.GermanPolar), true)]
    [InlineData(nameof(AlignmentMode.Polar), false)]
    [InlineData(nameof(AlignmentMode.AltAz), false)]
    public async Task The_steps_of_a_German_mount_are_passed_over_on_another_kind_of_mount(
        string mountType, bool shown)
    {
        _h.Configure(1, s => s with { DriverSettings = new() { ["mountType"] = mountType } });
        _h.Session().Connect(1);
        // The step's selector: a class and an attribute, both of one part.
        var selector = MeridianFlips.Steps.Single(s => s.Key == "MeridianFlipButton").Selector;
        var part = Regex.Match(selector, @"^\.(?<class>[\w-]+)(\[(?<mark>[^\]]+)\])?$");
        part.Success.ShouldBeTrue(selector);

        var place = Regex.Matches(await Page("/mount/1", on: true), "<span class=\"action-state [^>]*>")
            .Select(m => m.Value).Single(tag => Regex.IsMatch(tag, $@"\b{part.Groups["class"].Value}\b"));

        place.Contains(part.Groups["mark"].Value, StringComparison.Ordinal).ShouldBe(shown, place);

        // The two steps on fields that every kind of mount has ask for a field of a German mount on the same card.
        var card = Regex.Match(await Page("/mount/1/setup", on: true), "<section[^>]*data-card=\"limits\".*?</section>",
            RegexOptions.Singleline).Value;
        foreach (var key in new[] { "MeridianFlipAngles", "MeridianAction" })
        {
            var fields = Regex.Matches(MeridianFlips.Steps.Single(s => s.Key == key).Selector, "name=\"\\w+\"")
                .Select(m => m.Value).ToList();
            card.ShouldContain(fields[^1]);
            fields.TrueForAll(field => card.Contains(field, StringComparison.Ordinal)).ShouldBe(shown, key);
        }
    }

    [Fact]
    public void It_needs_no_connected_mount()
    {
        MeridianFlips.Steps.ShouldAllBe(s => s.Page == null || !s.Page.Contains("?tab="));
        TourSteps.NeedsMount(MeridianFlips).ShouldBeFalse();
    }

    // Read from the scripts, which no browser runs here: the card is opened before its part is judged, both where the
    // tour is and where it has just arrived, and by what a click on the heading calls, so that the browser keeps it.
    [Fact]
    public void The_tour_opens_a_folded_card_that_holds_the_part_it_is_about_to_show()
    {
        var scripts = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot");
        var tour = File.ReadAllText(Path.Combine(scripts, "tour.js")).ReplaceLineEndings("\n");
        string Function(string name) =>
            Regex.Match(tour, $@"\n    function {name}\(.*?\n    }}\n", RegexOptions.Singleline).Value;

        Function("foldedCard").ShouldContain("[data-card][data-collapsed]");
        Function("unfold").ShouldContain("gsmCards.open(");
        foreach (var name in new[] { "show", "arrive" })
        {
            var body = Function(name);
            var opened = body.IndexOf("unfold(", StringComparison.Ordinal);
            opened.ShouldBeGreaterThan(0, name);
            opened.ShouldBeLessThan(body.IndexOf("lit(", StringComparison.Ordinal), name);
        }
        Function("show").IndexOf("unfold(", StringComparison.Ordinal)
            .ShouldBeLessThan(Function("show").IndexOf("available(", StringComparison.Ordinal));

        var opens = Regex.Match(File.ReadAllText(Path.Combine(scripts, "cards.js")),
            @"open: function \(card\) \{[^}]*\}").Value;
        opens.ShouldContain("data-collapsed");
        opens.ShouldContain("fold(card)");
    }

    [Fact]
    public async Task The_meridian_topics_sample_is_a_limit_notice()
    {
        var (script, _) = await WithButton(async button =>
        {
            await button.Pick("MeridianFlips");
            await button.Pick("Notices");
        });

        var started = script.Calls.Where(call => call.Name == "gsmTour.start")
            .Select(call => ((IEnumerable<object>)call.Args[0]!).Select(step => Value(step, "sample")).OfType<object>()
                .ShouldHaveSingleItem()).ToList();
        started.Count.ShouldBe(2);
        Value(started[0], "message").ShouldBe(LimitWords.Passed(LimitKind.HourAngleWest));
        // As critical as the server raises it.
        Value(started[0], "level").ShouldBe(AlertCatalog.Find(AlertCatalog.Fault(1, nameof(FaultKind.Limit)))!
            .Severity.ToString().ToLowerInvariant());
        // The tour of the notices keeps its own.
        Value(started[1], "message").ShouldNotBe(LimitWords.Passed(LimitKind.HourAngleWest));
    }

    private static object? Value(object of, string name) => of.GetType().GetProperty(name)!.GetValue(of);

    // ---- Hidden menu items -------------------------------------------------------------------------------

    private static readonly TourStep[] AroundLogs =
    [
        new(".workspace > nav", "ShellMenu"), new(TourSteps.MenuSelector("logs"), "ShellColours"),
        new("header .help-button", "ShellHelp")
    ];

    // Where the button sends the reader.
    private sealed class Sent : NavigationManager
    {
        public List<string> To { get; } = [];
        public Sent() => Initialize("http://localhost:5050/", "http://localhost:5050/");
        protected override void NavigateToCore(string uri, NavigationOptions options) => To.Add(uri);
    }

    // What the button asks of the browser's script.
    private sealed class Script : IJSRuntime
    {
        public List<(string Name, object?[] Args)> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        /// <summary>One value of each step of the only tour started.</summary>
        public List<string?> Started(string value) =>
        [
            .. ((IEnumerable<object>)Calls.Where(call => call.Name == "gsmTour.start").ShouldHaveSingleItem().Args[0]!)
                .Select(step => (string?)step.GetType().GetProperty(value)!.GetValue(step))
        ];
    }

    // Holds the button it draws, so that a test can call it as the browser does.
    private sealed class Holder : ComponentBase
    {
        [Parameter] public Action<TourButton>? Drawn { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<TourButton>(0);
            builder.AddComponentReferenceCapture(1, button => Drawn!((TourButton)button));
            builder.CloseComponent();
        }
    }

    // The Tour button of an open page on the Overview, used on the page's own dispatcher.
    private Task<(Script Script, Sent Sent)> WithButton(Func<TourButton, Task> use) =>
        WithButton((button, _) => use(button));

    // The same, with the page's services as well, for a test that takes them away.
    private async Task<(Script Script, Sent Sent)> WithButton(Func<TourButton, ServiceProvider, Task> use)
    {
        var (script, sent) = (new Script(), new Sent());
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(new SlotDirectory(_h.Slots, _h.Settings))
            .AddSingleton<ISettingsService>(_h.Settings)
            .AddSingleton<NavigationManager>(sent).AddSingleton<IJSRuntime>(script);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            TourButton? button = null;
            Action<TourButton> keep = drawn => button = drawn;
            await renderer.RenderComponentAsync<Holder>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(Holder.Drawn)] = keep }));
            await use(button.ShouldNotBeNull(), provider);
        });
        return (script, sent);
    }

    private void Hide(params string[] names) =>
        _h.Settings.UpdateServer(_h.Settings.Server with { HiddenMenuItems = names });

    [Fact]
    public void A_step_that_points_at_a_hidden_menu_item_is_left_out_and_the_tour_goes_on()
    {
        TourSteps.MenuSelector("logs").ShouldBe(".workspace > nav [data-menu=\"logs\"]");

        TourSteps.InMenu(AroundLogs, MenuItems.All.Where(name => name != "logs").ToHashSet())
            .ShouldBe([AroundLogs[0], AroundLogs[2]]);
        TourSteps.InMenu(AroundLogs, MenuItems.All.ToHashSet()).ShouldBe(AroundLogs);
    }

    [Fact]
    public void A_step_that_points_at_Settings_in_the_menu_is_never_left_out()
    {
        TourStep[] steps = [new(TourSteps.MenuSelector("settings"), "ShellMenu")];

        TourSteps.InMenu(steps, new HashSet<string>()).ShouldBe(steps);
    }

    [Fact]
    public void A_step_that_points_at_a_page_is_never_left_out_for_a_hidden_item()
    {
        var none = new HashSet<string>();

        foreach (var steps in new[] { TourSteps.Window, TourSteps.Overview, TourSteps.Mount }
                     .Concat(TourSteps.Topics.Select(topic => topic.Steps)))
            TourSteps.InMenu(steps, none).ShouldBe(steps);
    }

    [Fact]
    public async Task The_menu_has_a_part_for_each_name_a_step_can_point_at()
    {
        var menu = Regex.Match(await Page("/", on: true), "<nav.*?</nav>", RegexOptions.Singleline).Value;

        foreach (var name in MenuItems.All) menu.ShouldContain($"data-menu=\"{name}\"");
    }

    // Show is called here as StartTour and Pick call it, with steps of the test's own: no tour the site has points at a
    // single menu item yet.
    [Fact]
    public async Task The_button_starts_a_tour_without_the_step_that_points_at_a_hidden_item()
    {
        string[] all = [.. AroundLogs.Select(step => step.Selector)];
        (await WithButton(button => button.Show(AroundLogs, 0))).Script.Started("selector").ShouldBe(all);

        Hide("logs");

        (await WithButton(button => button.Show(AroundLogs, 0))).Script.Started("selector").ShouldBe([all[0], all[2]]);
    }

    [Fact]
    public async Task The_offers_Show_me_starts_the_tour_of_the_page()
    {
        (await WithButton(button => button.StartTour())).Script.Started("selector")
            .ShouldBe(TourSteps.For("/", "").Steps.Select(step => step.Selector));
    }

    // As a page closes its services may go before the button does: a tour asked for then is not worth a fault.
    [Fact]
    public async Task A_tour_asked_for_as_the_page_closes_does_nothing_and_is_no_fault()
    {
        var (script, _) = await WithButton(async (button, services) =>
        {
            await services.DisposeAsync();
            Should.Throw<ObjectDisposedException>(() => services.GetService(typeof(ISettingsService)));

            await button.StartTour();
            await button.Pick("LogsPage");
            await button.Show(AroundLogs, 0);
        });

        script.Calls.ShouldNotContain(call => call.Name == "gsmTour.start");
    }

    // The same rule as the menu's: a hidden mount that is connected is in the menu, and so is its step.
    [Fact]
    public async Task A_step_that_points_at_a_hidden_mount_is_shown_while_the_mount_is_connected()
    {
        TourStep[] steps = [AroundLogs[0], new(TourSteps.MenuSelector("mount1"), "ShellMenu")];
        Hide("mount1");
        (await WithButton(button => button.Show(steps, 0))).Script.Started("selector").Count.ShouldBe(1);

        _h.Session().Connect(1);

        (await WithButton(button => button.Show(steps, 0))).Script.Started("selector").Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_tour_of_a_page_that_is_hidden_runs_and_opens_the_page()
    {
        Hide("logs");

        var (script, sent) = await WithButton(async button =>
        {
            await button.Pick("LogsPage");
            await button.Go("logs");
        });

        script.Started("go").ShouldBe(TourSteps.LogsPage.Select(_ => "logs"));
        sent.To.ShouldBe(["logs"]);
    }

    [Fact]
    public void The_script_and_style_are_served_by_the_pages()
    {
        var shell = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "App.razor"));

        shell.ShouldContain("tour.js");
        shell.ShouldContain("tour.css");
    }
}
