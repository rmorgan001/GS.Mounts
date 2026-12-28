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
using GS.Mounts.Localization;
using GS.Mounts.PointingModel.Models;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the Points card asks for before its figures can be trusted: a numbered list, each entry with its help.</summary>
public sealed class PointingModelTodoTests
{
    private static string[] Keys(PointingModelState state) => [.. PointingCardView.Todo(state).Select(t => t.Key)];

    [Fact]
    public void With_no_fit_the_list_is_the_coordinates_to_send_and_the_syncs_to_take()
    {
        var todo = PointingCardView.Todo(new PointingModelState { Coordinates = "Topocentric", Included = 1 });

        todo.Select(t => t.Key).ShouldBe(["PmCoordinatesTopocentric", "PmNeedsSyncs"]);
        todo[1].Args.ShouldBe([4]);
    }

    [Fact]
    public void Then_what_each_trust_still_needs_and_nothing_once_it_is_reached()
    {
        Keys(new() { Fitted = true, PolarMissing = ["Span", "Measurements"] }).ShouldBe(["PmNeedsSpan", "PmNeedsMeasurements"]);
        Keys(new() { Fitted = true }).ShouldBe(["PmNeedsSpread"]);
        Keys(new() { Fitted = true, PolarTrusted = true, MeasurementMissing = ["PierSides"] }).ShouldBe(["PmMtNeedsPierSides"]);
        Keys(new() { Fitted = true, PolarTrusted = true, MeasurementTrusted = true }).ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_condition_has_words_and_help()
    {
        await using var provider = Services();
        var text = provider.GetRequiredService<IStringLocalizer<Strings>>();
        var keys = Enum.GetNames<PolarCondition>().SelectMany(c => new[] { "PmNeeds" + c, "PmHelpNeeds" + c })
            .Concat(Enum.GetNames<MeasurementCondition>().SelectMany(c => new[] { "PmMtNeeds" + c, "PmHelpNeeds" + c }))
            .Concat(["PmNeedsSyncs", "PmHelpNeedsSyncs", "PmNeedsSpread", "PmHelpNeedsCoordinates", "PmTodo", "PmTodoPolar", "PmTodoMeasurement"]);

        keys.Where(k => text[k].ResourceNotFound).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_card_numbers_them_each_with_its_help_and_says_nothing_of_a_sound_position_or_a_status_word()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Coordinates = "J2000" });

        var from = page.IndexOf("<ol", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0, page);
        var list = page[from..page.IndexOf("</ol>", StringComparison.Ordinal)];
        (list.Split("<li").Length - 1).ShouldBe(2);
        (list.Split("class=\"help-button\"").Length - 1).ShouldBe(2);
        list.ShouldContain("Take 5 more syncs");
        page.ShouldNotContain("Collecting syncs");
        page.ShouldNotContain("pm-status");
        page.ShouldNotContain("aria-label=\"Help: Status");
        page.ShouldNotContain("pm-integrity");

        var doubtful = await Drawn(new PointingModelState { Enabled = true, Integrity = PointingIntegrity.Uncertain });
        doubtful.ShouldContain("Mount position not confirmed");
    }

    // The list is the model's, so its heading says which; with nothing left to do the name still shows.
    [Fact]
    public async Task The_list_is_headed_with_the_model_it_is_for()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor" });

        System.Text.RegularExpressions.Regex.IsMatch(page, Heading).ShouldBeTrue(page);

        var done = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Fitted = true, PolarTrusted = true, MeasurementTrusted = true });
        System.Text.RegularExpressions.Regex.IsMatch(done, Heading).ShouldBeTrue(done);
    }

    private const string Heading =
        "pm-result\">\\s*<details class=\"pm-history pm-selected\"[^>]*>\\s*<summary[^>]*><h3[^>]*>Model selected: Refractor</h3>";

    // Closed or open, the heading says whether there is something to do, and how much.
    [Fact]
    public async Task The_selected_models_heading_marks_what_is_to_be_done()
    {
        var state = new PointingModelState { Enabled = true, ModelName = "Refractor", Coordinates = "Topocentric" };
        var count = PointingCardView.Todo(state).Count;
        count.ShouldBeGreaterThan(1);

        var page = await Drawn(state);

        System.Text.RegularExpressions.Regex.IsMatch(page,
            $"<h3[^>]*>Model selected: Refractor</h3>\\s*<span class=\"pm-model-mark[^\"]*\">[^<]*</span>\\s*<span class=\"pm-todo-mark\">{count} to do</span></summary>").ShouldBeTrue(page);
        // What is to be done is inside the section, not left out when it is folded.
        page.IndexOf("class=\"pm-todo\"", StringComparison.Ordinal)
            .ShouldBeLessThan(page.IndexOf("</details>", page.IndexOf("pm-selected", StringComparison.Ordinal), StringComparison.Ordinal));

        var done = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Fitted = true, PolarTrusted = true, MeasurementTrusted = true });
        done.ShouldNotContain("pm-todo-mark");
    }

    // Folded, the heading still says in a word whether the model can be used.
    [Theory]
    [InlineData(66, "Rated", true, false, "Ready")]
    [InlineData(0, "TooFewSyncs", false, false, "Needs syncs")]
    [InlineData(0, "Unchecked", false, false, "Needs syncs")]
    [InlineData(0, "Poor", true, false, "Do not use")]
    [InlineData(66, "Rated", true, true, "Check it")]
    public async Task The_selected_models_heading_says_in_a_word_how_it_stands(int score, string reason, bool fitted, bool suspect, string word)
    {
        var id = Guid.NewGuid();
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, ModelName = "Refractor", ModelId = id, Fitted = fitted, Suspect = suspect,
            Models = [new PointingModelEntry(id, "Refractor", "", "") { Score = new ModelScoreState(score, reason, 30, 1) }],
        });

        var summary = System.Text.RegularExpressions.Regex.Match(page, "<details class=\"pm-history pm-selected\"[^>]*>\\s*<summary[^>]*>([\\s\\S]*?)</summary>").Groups[1].Value;
        System.Text.RegularExpressions.Regex.Match(summary, "<span class=\"pm-model-mark[^\"]*\">([^<]*)</span>").Groups[1].Value.ShouldBe(word, summary);
    }

    // Under the model's name: how it stands, in bullets, and then what to do, numbered.
    [Fact]
    public async Task The_status_is_a_list_under_the_model_before_what_is_to_be_done()
    {
        var began = DateTimeOffset.UtcNow;
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, ModelName = "Refractor", SeriesReason = "powerLoss", SeriesUtc = began, EarlierSyncs = 30,
        });

        var from = page.IndexOf("class=\"pm-state\"", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(page.IndexOf("Model selected: Refractor", StringComparison.Ordinal), page);
        var list = page[from..page.IndexOf("</ul>", from, StringComparison.Ordinal)];
        string[] lines = ["Polar error not yet determined", "0 syncs used, 0 waiting",
            $"Sync series since {began.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)}: the mount was switched off. Earlier syncs kept: 30."];
        var at = lines.Select(line => list.IndexOf(line, StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(i => i > 0, list);
        at.ShouldBe(at.Order());
        page.IndexOf("<ol", StringComparison.Ordinal).ShouldBeGreaterThan(from);
        // Said in that list and nowhere else: nothing above the model says how it stands as well.
        foreach (var line in lines)
            page.LastIndexOf(line, StringComparison.Ordinal)
                .ShouldBe(page.IndexOf(line, StringComparison.Ordinal), line);
    }

    // A fit has a standing to name; only a model still collecting has none.
    [Fact]
    public async Task A_fitted_models_standing_heads_the_list_with_its_help()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Fitted = true, PolarTrusted = true });

        var from = page.IndexOf("class=\"pm-state\"", StringComparison.Ordinal);
        var list = page[from..page.IndexOf("</ul>", from, StringComparison.Ordinal)];
        list.ShouldContain("Polar Trusted");
        list.ShouldContain("aria-label=\"Help: Status");
    }

    // Every button on the card, whenever it shows, has its own help beside it.
    [Fact]
    public async Task Each_button_on_the_card_has_its_own_help()
    {
        var active = Guid.NewGuid();
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, ModelId = active, ModelName = "Refractor",
            Models = [new(active, "Refractor", "", ""), Scored("Newtonian", 80)],
            CanUndoSetup = true, OfferSwitch = true, MountDiffers = ["Driver"], MovePrompt = true,
            Outliers = [new(Guid.NewGuid(), "Gross", 1, 20, 90, true), new(Guid.NewGuid(), "User", 2, 30, 90, false)],
            Sky = [new(Guid.NewGuid(), "Included", 1, 20, null, null)],
        });

        // Expand all and collapse all are the two icons, which say what they do when pointed at, as on the Setup page.
        var buttons = System.Text.RegularExpressions.Regex.Matches(page, "<button(?![^>]*class=\"(expand|collapse)-all\")[^>]*>|<a class=\"button[^>]*>").Count;
        var helped = System.Text.RegularExpressions.Regex.Matches(page,
            "(<button(?![^>]*class=\"(?:expand|collapse)-all\")[^>]*>(?:(?!</button>)[\\s\\S])*</button>|<a class=\"button[^>]*>[^<]*</a>)\\s*<details class=\"help-tip\">").Count;
        // Undo, the other model, keep, use with this mount, the two answers, pole adjusted, new series, getting started,
        // include and exclude in the list, the two beside the sky plot, and Use beside the other model in the ranking.
        buttons.ShouldBe(14, page);
        helped.ShouldBe(buttons, page);
    }

    private static PointingModelEntry Scored(string name, int score) =>
        new(Guid.NewGuid(), name, "", "") { Score = new ModelScoreState(score, "Rated", 20, 1) };

    [Fact]
    public async Task Top_models_lists_those_ready_to_be_used_with_a_way_to_pick_one()
    {
        var active = Guid.NewGuid();
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, ModelId = active, ModelName = "Just begun",
            Models = [new(active, "Just begun", "", ""), Scored("Fair one", 55), Scored("Good one", 90)],
        });

        var from = page.IndexOf("class=\"pm-history pm-top\"", StringComparison.Ordinal);
        var top = page[from..page.IndexOf("</table>", from, StringComparison.Ordinal)];
        top.ShouldNotContain("Just begun");
        top.IndexOf("Good one", StringComparison.Ordinal).ShouldBeLessThan(top.IndexOf("Fair one", StringComparison.Ordinal));
        System.Text.RegularExpressions.Regex.Matches(top, "class=\"[^\"]*pm-use-model").Count.ShouldBe(2);
        // The help's wrapper stretches what it holds: in this table the button keeps its own width.
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        File.ReadAllText(Path.Combine(folder!.FullName, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"))
            .ShouldContain(".pm-scores .setting-help > :first-child { flex: none; }");
        page.ShouldNotContain("No model is ready yet.");
        // It heads the card.
        from.ShouldBeLessThan(page.IndexOf("class=\"pm-result\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_card_says_the_polar_figure_is_held_back_while_the_model_is_suspect()
    {
        PointingTermState Term(string name, double value) => new(name, value, 30, true);
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, Fitted = true, Included = 12, ModelName = "Refractor", Suspect = true, SuspectReason = "Residual",
            Terms = [Term("IH", 0), Term("ID", 0), Term("CH", 0), Term("NP", 0), Term("MA", 372), Term("ME", -186)],
        });

        page.ShouldContain("Polar error not shown while the model is suspect or its position is not confirmed.");
        page.ShouldNotContain("Polar error not yet determined");
        page.ShouldNotContain("Polar axis 6");
    }

    [Fact]
    public async Task The_cards_save_and_cancel_have_help_when_it_is_given()
    {
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var page = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<FlipCard>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Title"] = "Points", ["SaveHelp"] = "Keeps them", ["Front"] = (RenderFragment)(_ => { }), ["Back"] = (RenderFragment)(_ => { }),
            }))).ToHtmlString());

        System.Text.RegularExpressions.Regex.Matches(page, "(class=\"go\"[^>]*>[^<]*|title=\"Drop[^>]*>[^<]*)</button>\\s*<details class=\"help-tip\">")
            .Count.ShouldBe(2, page);
        Source("Pages", "PointsTab.razor").ShouldContain("SaveHelp=");
    }

    // The window kept beside the card while syncing also says how to tell that it is going well.
    [Fact]
    public async Task The_getting_started_window_ends_with_is_it_working_marked_out()
    {
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var page = System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PointsStart>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Slot"] = 1 }))).ToHtmlString()));

        var from = page.IndexOf("<section class=\"pm-working-start\"", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(page.IndexOf("</ol>", StringComparison.Ordinal), page);
        var section = page[from..page.IndexOf("</section>", from, StringComparison.Ordinal)];
        section.ShouldContain("Is it working?");
        section.ShouldContain("In this version the model only measures. It is going well when:");
        System.Text.RegularExpressions.Regex.Matches(section, "<li").Count.ShouldBe(9);
        section.ShouldContain("It is not working if it stays Suspect");
        // And after that, how the score is worked out.
        section.ShouldContain("Each model is scored from 1 to 100");
        Source("wwwroot", "app.css").ShouldContain(".pm-working-start, .pm-working-start h3 { color: var(--yellow); }");
    }

    // The model's section folds like the others, so it has no box of its own; the status is headed like the to-do list.
    [Fact]
    public async Task The_status_is_headed_and_neither_the_section_nor_the_to_do_list_is_boxed()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor" });

        System.Text.RegularExpressions.Regex.IsMatch(page, "<p class=\"pm-heading\">Status</p>\\s*<ul class=\"pm-state\">").ShouldBeTrue(page);
        System.Text.RegularExpressions.Regex.IsMatch(page, "<div class=\"pm-todo\">\\s*<p class=\"pm-heading\">").ShouldBeTrue(page);
        var css = Source("wwwroot", "app.css");
        // Named with its card and its element: the dashboard's rule for every section would otherwise win.
        css.ShouldContain(".pointing-card section.pm-result { margin: 0; padding: 0; border: 0; background: none; box-shadow: none; }");
        css.ShouldContain(".pm-todo { color: var(--yellow); }");
        // The card's words are in the normal colour: nothing greyed that is there to be read.
        css.ShouldContain(".pointing-card :is(h4, .pm-polar.none, .pm-assumption, .pm-nomove, .pm-saved, .hist-help, .hist-range) { color: var(--moon); opacity: 1; }");
        css.ShouldContain(".pm-result :is(h4, p, li, span) { font-family: var(--font); font-size: 1rem;");
    }

    // Each button's help is about that button: Pole adjusted has its own.
    [Fact]
    public async Task The_new_sync_series_help_does_not_explain_pole_adjusted()
    {
        await using var provider = Services();
        var help = provider.GetRequiredService<IStringLocalizer<Strings>>()["PmHelpButtons"].Value;

        help.ShouldStartWith("New sync series: if the mount has been physically moved");
        help.ShouldNotContain("Pole adjusted");
        help.ShouldContain("It starts a new series for every model of this mount");
    }

    // The folded sections look and behave as the Setup page's cards do: its heading, its marks, its two icons.
    [Fact]
    public async Task The_sections_have_the_setup_pages_headings_and_expand_and_collapse_icons()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Fitted = true });

        page.ShouldContain("<summary><h3>The numbers</h3></summary>");
        page.ShouldContain("<summary><h3>Checks</h3></summary>");
        var pair = page.IndexOf("class=\"cards-all setup-all pm-fold-all\"", StringComparison.Ordinal);
        pair.ShouldBeGreaterThan(0, page);
        // At the top, over everything it folds, as on the back of the card and on the Setup page.
        pair.ShouldBeLessThan(page.IndexOf("class=\"pm-actions\"", StringComparison.Ordinal));
        var buttons = page[pair..page.IndexOf("class=\"pm-actions\"", StringComparison.Ordinal)];
        buttons.ShouldContain("aria-label=\"Expand all\"");
        buttons.ShouldContain("aria-label=\"Collapse all\"");
        buttons.ShouldNotContain("help-tip");

        Source("Pages", "PointingHistory.razor").ShouldContain("<summary><h3>@Text[\"PmHistTitle\"]</h3></summary>");
        Source("Pages", "PointingModelList.razor").ShouldContain("<PointingFoldAll />");
        var css = Source("wwwroot", "app.css");
        css.ShouldContain(".pointing-card summary > h3::after { content: \" \\25B8\"; opacity: .6; }");
        css.ShouldContain(".pointing-card details[open] > summary > h3::after { content: \" \\25BE\"; }");
    }

    // One way for every help on the card: under its ?, one width, and nothing between it and the face that could cut it off.
    [Fact]
    public void Every_help_on_the_points_card_opens_the_same_way_and_is_not_cut_off()
    {
        var css = Source("wwwroot", "app.css");
        css.ShouldContain(".pointing-card .face details.help-tip > p { top: auto; bottom: auto; left: 0; right: auto; width: min(34rem, 100%);");
        css.ShouldContain(".flip-card.polar-flip.pointing-card .face.front { overflow: visible; }");
        css.ShouldContain(".pointing-card .hist-scroll { overflow-x: auto; }");
        // Save and Cancel are at the foot of the back, so theirs open upwards.
        css.ShouldContain(".pointing-card .face .face-buttons details.help-tip > p { top: auto; bottom: 100%; left: auto; right: 0; }");
        // Both of the history's wide tables scroll in a box of their own, not the card.
        System.Text.RegularExpressions.Regex.Matches(Source("Pages", "PointingHistory.razor"), "<div class=\"hist-scroll\">\\s*<table class=\"hist-(frames|compare)\">").Count.ShouldBe(2);
    }

    // The gear that turns a card over turns it back, as Cancel does: Save and Cancel can be a long way down.
    [Fact]
    public async Task The_cards_gear_turns_it_back_and_drops_the_changes()
    {
        var (opened, dropped) = (0, 0);
        await using var provider = Services();
        using var pages = new TestRenderer(provider);
        RenderFragment nothing = _ => { };
        async Task<IReadOnlyList<TestRenderer.Element>> Draw(bool canFlip)
        {
            await pages.Show(builder =>
            {
                builder.OpenComponent<FlipCard>(0);
                builder.AddComponentParameter(1, nameof(FlipCard.Title), "Pointing model");
                builder.AddComponentParameter(2, nameof(FlipCard.Front), nothing);
                builder.AddComponentParameter(3, nameof(FlipCard.Back), nothing);
                builder.AddComponentParameter(4, nameof(FlipCard.CanFlip), canFlip);
                builder.AddComponentParameter(
                    5, nameof(FlipCard.Opened), EventCallback.Factory.Create(this, () => opened++));
                builder.AddComponentParameter(6, nameof(FlipCard.Cancel), (Action)(() => dropped++));
                builder.CloseComponent();
            });
            return (await pages.Read()).Elements;
        }
        static TestRenderer.Element Gear(IReadOnlyList<TestRenderer.Element> page) => page.Single(e => e.Is("turn"));
        static bool Turned(IReadOnlyList<TestRenderer.Element> page) =>
            page.Single(e => e.Is("flip-card")).Is("turned");

        await pages.Fire(Gear(await Draw(canFlip: true)));
        // What the card is doing no longer lets it be turned over: it can still be turned back.
        var back = await Draw(canFlip: false);
        (opened, dropped, Turned(back)).ShouldBe((1, 0, true));

        // And the gear can be pressed: not disabled, and in nothing shut off, as the face turned away from is.
        Gear(back)["disabled"].ShouldBeNull();
        var shut = back.Where(e => e["inert"] is not null).ToList();
        shut.ShouldHaveSingleItem().Is("front").ShouldBeTrue();
        shut[0].Inner.ShouldNotContain("class=\"turn\"");

        await pages.Fire(Gear(back));
        var front = await Draw(canFlip: false);
        (opened, dropped, Turned(front)).ShouldBe((1, 1, false));
        Gear(front)["disabled"].ShouldNotBeNull("on its front, a card that may not be turned cannot be");
    }

    [Fact]
    public async Task With_no_earlier_syncs_nothing_is_said_of_the_series_and_a_reason_without_words_is_left_out()
    {
        (await Drawn(new PointingModelState { Enabled = true, SeriesReason = "powerLoss", SeriesUtc = DateTimeOffset.UtcNow }))
            .ShouldNotContain("Sync series since");

        var page = await Drawn(new PointingModelState { Enabled = true, SeriesReason = "first", SeriesUtc = DateTimeOffset.UtcNow, EarlierSyncs = 3 });
        System.Text.RegularExpressions.Regex.IsMatch(page, "Sync series since [^:<]*\\d[^<]*\\. Earlier syncs kept: 3\\.").ShouldBeTrue(page);
    }

    [Fact]
    public async Task Each_older_series_in_the_history_table_has_a_trash_can()
    {
        var older = new FrameState(1, false, DateTimeOffset.UtcNow.AddDays(-1), 0, null, []) { Id = Guid.NewGuid(), Syncs = 3 };
        var now = new FrameState(2, true, DateTimeOffset.UtcNow, 0, null, []) { Id = Guid.NewGuid() };
        var page = await Drawn(new PointingModelState
        {
            Enabled = true, ModelName = "Refractor", SeriesReason = "first", SeriesUtc = DateTimeOffset.UtcNow, EarlierSyncs = 3,
            Frames = [older, now],
        });

        System.Text.RegularExpressions.Regex.Match(page, "<li class=\"pm-series\">((?!</li>)[\\s\\S])*</li>").Value.ShouldNotContain("<button");
        var table = System.Text.RegularExpressions.Regex.Match(page, "<table class=\"hist-frames\">[\\s\\S]*?</table>").Value;
        var rows = System.Text.RegularExpressions.Regex.Matches(table, "<tr[^>]*>[\\s\\S]*?</tr>").Select(m => m.Value).ToList();
        rows.Count.ShouldBe(3, table);
        System.Text.RegularExpressions.Regex.IsMatch(rows[1],
            "<button[^>]*class=\"pm-delete-series\"[^>]*aria-label=\"Delete series 1\"[^>]*>\\s*<svg[^>]*>\\s*<path").ShouldBeTrue(rows[1]);
        // The one marked now has its can too, greyed while there is nothing in it.
        System.Text.RegularExpressions.Regex.IsMatch(rows[2], "<button[^>]*class=\"pm-delete-series\"[^>]*disabled").ShouldBeTrue(rows[2]);

        // It asks first, saying which series, of which model, and how many syncs.
        var history = Source("Pages", "PointingHistory.razor");
        history.ShouldContain("Text[\"ConfirmPmDeleteSeries\", frame.Number, ModelName,");
        history.ShouldContain("Confirmed=\"() => DeleteSeries.InvokeAsync(frame.Id)\"");
        Source("Pages", "PointsTab.razor").ShouldContain("Try(() => Panel.PointingDeleteSeries(id))");
    }

    [Fact]
    public async Task Every_way_a_series_begins_has_words()
    {
        await using var provider = Services();
        var text = provider.GetRequiredService<IStringLocalizer<Strings>>();
        string[] reasons = ["switchOn", "geometry", "powerLoss", "hardwareChanged", "reset", "modelChanged", "newSetup", "poleAdjusted",
            "telescopeChanged", "moved", "moveUnanswered", "uncertain"];

        reasons.Where(r => text["PmSince" + r].ResourceNotFound).ShouldBeEmpty();
    }

    [Fact]
    public async Task That_pointing_is_not_corrected_stands_beside_the_cards_name()
    {
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        RenderFragment nothing = _ => { };
        var card = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<FlipCard>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Title"] = "Pointing model", ["TitleNote"] = "Measuring only", ["Front"] = nothing, ["Back"] = nothing,
            }))).ToHtmlString());

        System.Text.RegularExpressions.Regex.IsMatch(card, "<h3[^>]*><span id=\"[^\"]+\">Pointing model</span>\\s*<span class=\"card-note\">Measuring only</span>\\s*</h3>")
            .ShouldBeTrue(card);
        Source("Pages", "PointsTab.razor").ShouldContain("TitleNote=\"@Text[\"PmStage1\"]\"");
        Source("Pages", "PointingModelFront.razor").ShouldNotContain("PmStage1");
        System.Text.RegularExpressions.Regex.IsMatch(Source("wwwroot", "app.css"), "\\.card-note \\{[^}]*color: var\\(--red\\)").ShouldBeTrue();
    }

    private static string Source(string folder, string file)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", folder, file));
    }

    private static ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        return services.BuildServiceProvider();
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    // 12 of the pointing review: a failure to work out refraction was only in the log.
    [Fact]
    public async Task Syncs_used_without_their_refraction_are_said()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, RefractionMissing = 2 });

        page.ShouldContain("Refraction could not be worked out for 2 syncs");
        (await Drawn(new PointingModelState { Enabled = true })).ShouldNotContain("Refraction could not");
    }

    // 8: the phone under the pole-star clock says which way, as the card does.
    [Fact]
    public async Task The_phones_line_says_which_way_to_move_the_polar_axis()
    {
        static PointingTermState Term(string name, double value) => new(name, value, 30, true);
        var state = new PointingModelState
        {
            Enabled = true, Fitted = true, PolarMissing = ["Span"],
            Terms = [Term("IH", 0), Term("ID", 0), Term("CH", 0), Term("NP", 0), Term("MA", 600), Term("ME", 300)],
        };
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var line = System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PointingPhoneLine>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["State"] = state }))).ToHtmlString()));

        PointingCardView.Turn(state).ShouldNotBeNull();
        line.ShouldContain("class=\"hc-pointing-turn\"");
        line.ShouldContain("move the polar axis west and down");
        line.ShouldNotContain("<button");
    }

    private static async Task<string> Drawn(PointingModelState state)
    {
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PointingModelFront>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["State"] = state, ["Slot"] = 1 }))).ToHtmlString()));
    }
}
