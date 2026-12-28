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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Copy forward on the Points card: the button, its rules, and what the card says while a copy waits (spec section 11.5).</summary>
public sealed class PointingModelCopyTests
{
    private static readonly DateTimeOffset Old = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);

    private static string When => Old.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private static FrameState Series(int number, bool current, bool canCopy) =>
        new(number, current, Old, 12, 20, []) { Id = Guid.NewGuid(), CanCopy = canCopy };

    private static PointingModelState State(PointingCopyState? copying = null) => new()
    {
        Enabled = true, ModelName = "Refractor", Coordinates = "Topocentric", Copying = copying, Included = copying?.Have ?? 0,
        Frames = [Series(1, false, true), Series(2, false, false), Series(3, true, false)],
    };

    // Pressed in the table, far below the note at the top of the card: the row itself says the copy began.
    [Theory]
    [InlineData(false, "Copy started: waiting for 3 new syncs at least 15° apart (1 so far). Then the 12 syncs of series 2 are added.")]
    [InlineData(true, "Copy waiting: the new syncs do not agree with series 2, so its syncs are left out. If one new sync was poor, set it aside. If the mount or adjusters have moved, cancel the copy.")]
    public async Task The_row_marked_now_says_a_copy_is_waiting(bool disagrees, string words)
    {
        var source = Series(2, false, true);
        var state = State(new PointingCopyState(Old, 12, 1, 3, disagrees) { Source = source.Id })
            with { Frames = [Series(1, false, true), source, Series(3, true, false)] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        var table = page[page.IndexOf("class=\"hist-frames\"", StringComparison.Ordinal)..];
        table = table[..table.IndexOf("</table>", StringComparison.Ordinal)];
        var rows = Regex.Matches(table, "<tr[^>]*>[\\s\\S]*?</tr>").Select(m => m.Value).ToList();
        rows.Count.ShouldBe(5, table);
        // Straight under the row marked now.
        rows[3].ShouldContain("3 · now");
        rows[4].ShouldContain("class=\"pm-copy-row\"");
        rows[4].ShouldContain(words);
        GetSource(Path.Combine("..", "wwwroot", "app.css")).ShouldContain(".hist-frames tr.pm-copy-row td { color: var(--yellow);");
    }

    // One word a row for where the series stands.
    [Fact]
    public async Task The_status_column_says_where_each_series_stands()
    {
        var state = State() with
        {
            Frames =
            [
                Series(1, false, true) with { Score = 66, Syncs = 12 },
                Series(2, false, true) with { Score = 0, Syncs = 9 },
                Series(3, false, true) with { Syncs = 4 },
                Series(4, true, false),
            ],
        };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        page.ShouldContain("<th>Status</th>");
        Statuses(page).ShouldBe(["Ready", "Do not use", "Needs syncs", "Empty"]);
        var help = Regex.Match(page, "<h4>Sync series\\s*<span class=\"page-help\">[\\s\\S]*?<p>([\\s\\S]*?)</p>").Groups[1].Value;
        help.ShouldContain("Status: Ready");
    }

    [Theory]
    [InlineData(false, "Waiting 1 of 3")]
    [InlineData(true, "Disagrees")]
    public async Task The_status_column_follows_a_copy(bool disagrees, string now)
    {
        var source = Series(2, false, true) with { Score = 66, Syncs = 12 };
        var state = State(new PointingCopyState(Old, 12, 1, 3, disagrees) { Source = source.Id })
            with { Frames = [source, Series(3, true, false) with { Syncs = 1 }] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        Statuses(page).ShouldBe(["Being copied", now]);
    }

    private static List<string> Statuses(string page) =>
        [.. Regex.Matches(page, "<td class=\"hist-status[^\"]*\">([^<]*)</td>").Select(m => m.Groups[1].Value.Trim())];

    [Fact]
    public async Task No_row_says_so_when_nothing_is_being_copied()
    {
        var page = await Drawn<PointingModelFront>(new() { ["State"] = State(), ["Slot"] = 1 });

        page.ShouldNotContain("pm-copy-row");
    }

    [Fact]
    public async Task The_history_offers_a_compact_copy_to_new_button()
    {
        var page = await Drawn<PointingModelFront>(new() { ["State"] = State(), ["Slot"] = 1 });

        var table = page[page.IndexOf("class=\"hist-frames\"", StringComparison.Ordinal)..];
        table = table[..table.IndexOf("</table>", StringComparison.Ordinal)];
        Regex.Matches(table, "class=\"pm-copy-forward\"").Count.ShouldBe(1);
        Regex.IsMatch(table, "<button[^>]*class=\"pm-copy-forward\"[^>]*>\\s*Copy to New\\s*</button>").ShouldBeTrue(table);
        GetSource(Path.Combine("..", "wwwroot", "app.css")).ShouldContain(".hist-frames button.pm-copy-forward { padding: .1rem .5rem; min-height: 0; font-size: .85rem; white-space: nowrap; }");
    }

    [Fact]
    public async Task The_sync_series_table_shows_each_series_score_and_one_help_heads_it()
    {
        var state = State() with { Frames = [Series(1, false, true) with { Score = 87 }, Series(2, false, false) with { Score = 0 }, Series(3, true, false)] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        var table = page[page.IndexOf("class=\"hist-frames\"", StringComparison.Ordinal)..];
        table = table[..table.IndexOf("</table>", StringComparison.Ordinal)];
        // Nothing to press in the column headings: the one help, by the table's title, says what the columns and buttons do.
        table.ShouldContain("<th>Score</th>");
        table.ShouldNotContain("help-tip");
        var help = Regex.Match(page, "<h4>Sync series\\s*<span class=\"page-help\">[\\s\\S]*?<p>([\\s\\S]*?)</p>").Groups[1].Value;
        help.ShouldContain("Each series rated on its own, 1 to 100");
        help.ShouldContain("Copy to New starts a new series");
        help.ShouldContain("The trash can deletes that series");
        Regex.Matches(table, "<td class=\"hist-score\">([^<]*)</td>").Select(m => m.Groups[1].Value).ShouldBe(["87", "0", "—"]);
    }

    [Fact]
    public async Task The_current_series_has_a_trash_can_while_it_can_be_undone_and_asks_first()
    {
        const string label = "Delete series 3 and go back to series 2";
        var state = State() with { Frames = [Series(1, false, true), Series(2, false, false), Series(3, true, false) with { UndoTo = 2, UndoSyncs = 1 }] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        Regex.IsMatch(page, $"<button[^>]*class=\"pm-undo-series\"[^>]*aria-label=\"{label}\"|<button[^>]*aria-label=\"{label}\"[^>]*class=\"pm-undo-series\"").ShouldBeTrue(page);
        // The question is drawn when the can is pressed; what it says, and which of the two is asked, is checked here.
        GetSource("PointingHistory.razor").ShouldContain("(back > 0 ? \"ConfirmPmUndoSeries\" : \"ConfirmPmUndoSeriesBefore\") + (frame.UndoSyncs > 0 ? \"Syncs\" : \"\")");
        var words = GetSource(Path.Combine("..", "..", "GS.Mounts.Localization", "Strings.resx"));
        words.ShouldContain("The {2} sync(s) taken since move into series {1}. Only do this if the mount and tube assembly have not been moved and the polar axis has not been adjusted.");
        (await Drawn<PointingModelFront>(new() { ["State"] = State(), ["Slot"] = 1 })).ShouldNotContain("pm-undo-series");
        GetSource("PointingHistory.razor").ShouldContain("Confirmed=\"() => UndoSeries.InvokeAsync()\"");
        // An icon with no size of its own is drawn as nothing in a button: both cans are sized by one rule.
        GetSource(Path.Combine("..", "wwwroot", "app.css"))
            .ShouldContain(".hist-frames :is(.pm-delete-series, .pm-undo-series) .icon { width: 14px; height: 14px;");
    }

    // A card's perspective makes a dialog inside it centre on the card: on a card longer than the window, out of sight.
    [Fact]
    public void A_dialog_opened_on_a_flip_card_is_centred_on_the_window()
    {
        GetSource(Path.Combine("..", "wwwroot", "app.css"))
            .ShouldContain(".flip-card .flip:has(.confirm-backdrop:not(.closed)) { perspective: none; }");
    }

    // The help and the steps name what is on the card now, by the names each language's card uses.
    [Theory]
    [InlineData("En", "", "start folded")]
    [InlineData("De", ".de-DE", "zunächst zugeklappt")]
    [InlineData("Fr", ".fr-FR", "repliées au départ")]
    [InlineData("It", ".it-IT", "chiuse all’inizio")]
    [InlineData("Zh", ".zh-CN", "默认折叠")]
    public void The_help_and_getting_started_say_how_the_card_is_laid_out_and_how_to_take_a_series_back(string language, string culture, string folded)
    {
        var words = System.Xml.Linq.XDocument.Parse(GetSource(Path.Combine("..", "..", "GS.Mounts.Localization", $"Strings{culture}.resx")));
        string Word(string name) => words.Root!.Elements("data").Single(d => (string?)d.Attribute("name") == name).Element("value")!.Value;
        var help = GetSource(Path.Combine("..", "Help", $"Help{language}.razor"));
        var pointing = help[help.IndexOf("<section id=\"pointing\">", StringComparison.Ordinal)..];
        pointing = pointing[..pointing.IndexOf("</section>", StringComparison.Ordinal)];

        pointing.ShouldContain(folded);
        foreach (var name in new[] { "PmPoleAdjusted", "PmNewSetup", "PmStartTitle", "PmScoreColumn", "PmHistCurrent", "ExpandAll" })
            pointing.ShouldContain(Word(name), Case.Sensitive, name);
        Word("PmStart1").ShouldContain(folded);
        Word("PmStart6").ShouldContain(Word("PmHistTitle"));
        Word("PmStart6").ShouldContain(Word("PmHistCurrent"));
    }

    // The series marked now always shows where the trash can is, and why it cannot be pressed when it cannot.
    [Fact]
    public async Task The_current_series_shows_a_trash_can_even_with_nothing_to_go_back_to()
    {
        async Task<string> Table(params FrameState[] frames)
        {
            var page = await Drawn<PointingModelFront>(new() { ["State"] = State() with { Frames = frames }, ["Slot"] = 1 });
            var table = page[page.IndexOf("class=\"hist-frames\"", StringComparison.Ordinal)..];
            table = table[..table.IndexOf("</table>", StringComparison.Ordinal)];
            return table[table.LastIndexOf("<tr", StringComparison.Ordinal)..];
        }

        var empty = await Table(Series(1, false, true), Series(2, true, false) with { Syncs = 0 });
        Regex.IsMatch(empty, "<button[^>]*class=\"pm-delete-series\"[^>]*disabled").ShouldBeTrue(empty);
        empty.ShouldContain("Nothing to delete: series 2 has no syncs.");

        var synced = await Table(Series(1, false, true), Series(2, true, false) with { Syncs = 1 });
        synced.ShouldContain("class=\"pm-delete-series\"");
        synced.ShouldNotContain("disabled");
        synced.ShouldContain("Delete the syncs of series 2");

        (await Table(Series(1, false, true), Series(2, true, false) with { Syncs = 9, Score = 60 })).ShouldNotContain("pm-delete-series");
    }

    [Fact]
    public async Task The_dialog_gives_the_rules_and_what_to_do_to_use_the_new_series()
    {
        var rules = await Drawn<PointingCopyRules>([]);

        string[] said =
        [
            "Only if, since that series:", "the tripod and polar adjusters have not moved", "the tube assembly has not been changed or re-seated",
            "Switching the mount off is fine.", "To use the new series:", "Sync at least 3 times, well apart across the sky (at least 15°).",
            "Keep syncing to raise the rating.", "The old series is kept.", "Every model of this mount starts a new series.",
        ];
        var at = said.Select(s => rules.IndexOf(s, StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(i => i >= 0, rules);
        at.ShouldBe(at.Order());
        GetSource("PointingHistory.razor").ShouldContain("<PointingCopyRules");
    }

    [Fact]
    public async Task A_series_from_before_a_reset_is_warned_about_in_the_dialog()
    {
        const string warning = "This series is from before a reset of the model or a change of tube assembly.";

        (await Drawn<PointingCopyRules>(new() { ["Earlier"] = true })).ShouldContain(warning);
        (await Drawn<PointingCopyRules>([])).ShouldNotContain(warning);
        GetSource("PointingHistory.razor").ShouldContain("<PointingCopyRules Earlier=\"frame.BeforeReset\" />");
    }

    // The button to give a copy up is on the row of the series being copied, where Copy to New was pressed.
    [Fact]
    public async Task While_a_copy_waits_the_series_being_copied_has_the_button_to_give_it_up()
    {
        var source = Series(2, false, true);
        var state = State(new PointingCopyState(Old, 15, 1, 3, false) { Source = source.Id })
            with { Frames = [Series(1, false, true), source, Series(3, true, false)] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        var table = page[page.IndexOf("class=\"hist-frames\"", StringComparison.Ordinal)..];
        var rows = table[..table.IndexOf("</table>", StringComparison.Ordinal)].Split("<tr", StringSplitOptions.RemoveEmptyEntries)[^4..];
        rows[1].ShouldContain("pm-cancel-copy");
        rows[1].ShouldNotContain("pm-copy-forward");
        rows[0].ShouldContain("pm-copy-forward");
        Regex.Matches(page, "class=\"pm-cancel-copy\"").Count.ShouldBe(1);
        // Said once, by the row under the one marked now: the card has no other line that tells of something, such as
        // one above the table's sections.
        Regex.Matches(page, "<(\\w+)[^>]*role=\"(?:status|alert)\"")
            .ShouldHaveSingleItem().Groups[1].Value.ShouldBe("td");
        Regex.Matches(page, "1 so far").Count.ShouldBe(1);
        PointingCardView.Todo(state).Select(t => t.Key).ShouldBe(["PmCoordinatesTopocentric", "PmNeedsCopySyncs"]);
        page.ShouldContain("Sync 2 more times, at least 15° apart, to bring the old series forward");
        GetSource(Path.Combine("..", "wwwroot", "app.css")).ShouldContain(".hist-frames button.pm-cancel-copy { padding: .1rem .5rem;");
        (await Drawn<PointingModelFront>(new() { ["State"] = State(), ["Slot"] = 1 })).ShouldNotContain("pm-cancel-copy");
    }

    [Fact]
    public async Task Syncs_that_do_not_agree_are_said_with_what_to_do_about_them()
    {
        var source = Series(2, false, true);
        var state = State(new PointingCopyState(Old, 15, 3, 3, true) { Source = source.Id })
            with { Frames = [Series(1, false, true), source, Series(3, true, false)] };

        var page = await Drawn<PointingModelFront>(new() { ["State"] = state, ["Slot"] = 1 });

        page.ShouldContain("the new syncs do not agree with series 2, so its syncs are left out.");
        PointingCardView.Todo(state).Select(t => t.Key).ShouldBe(["PmCoordinatesTopocentric", "PmNeedsCopyAgree"]);
    }

    [Theory]
    [InlineData("En", "Copy to New")]
    [InlineData("De", "In neue kopieren")]
    [InlineData("Fr", "Copier dans une nouvelle")]
    [InlineData("It", "Copia in nuova")]
    [InlineData("Zh", "复制到新系列")]
    public void The_help_page_of_each_language_says_how_to_add_to_an_earlier_series(string language, string button)
    {
        var page = GetSource(Path.Combine("..", "Help", $"Help{language}.razor"));
        var from = page.IndexOf("<section id=\"pointing\">", StringComparison.Ordinal);
        page[from..page.IndexOf("</section>", from, StringComparison.Ordinal)].ShouldContain($"<strong>{button}</strong>");
    }

    private static string GetSource(string file)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder!.FullName, "src", "GS.Mounts.WebUI", "Pages", file));
    }

    private static async Task<string> Drawn<T>(Dictionary<string, object?> with) where T : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(with))).ToHtmlString()));
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }
}
