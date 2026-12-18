// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Tours;
using GS.Mounts.WebUI.ViewModels;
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
            "HintTourReadAloud", "TourOfferQuestion", "TourOfferYes", "TourOfferNo", "GuidedTours", "HintGuidedTours",
            .. TourSteps.All.SelectMany(s => new[] { $"Tour{s.Key}Title", $"Tour{s.Key}Body" })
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

    [Fact]
    public void The_script_and_style_are_served_by_the_pages()
    {
        var shell = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "App.razor"));

        shell.ShouldContain("tour.js");
        shell.ShouldContain("tour.css");
    }
}
