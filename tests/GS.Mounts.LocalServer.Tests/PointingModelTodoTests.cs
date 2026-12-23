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
    public async Task The_card_numbers_them_each_with_its_help_and_says_nothing_of_a_sound_position()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Coordinates = "J2000" });

        var from = page.IndexOf("<ol", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0, page);
        var list = page[from..page.IndexOf("</ol>", StringComparison.Ordinal)];
        (list.Split("<li").Length - 1).ShouldBe(2);
        (list.Split("class=\"help-button\"").Length - 1).ShouldBe(2);
        list.ShouldContain("Take 5 more syncs");
        page.ShouldContain("Collecting syncs");
        page.ShouldNotContain("pm-integrity");

        var doubtful = await Drawn(new PointingModelState { Enabled = true, Integrity = PointingIntegrity.Uncertain });
        doubtful.ShouldContain("Mount position not confirmed");
    }

    // The list is the model's, so its heading says which; with nothing left to do the name still shows.
    [Fact]
    public async Task The_list_is_headed_with_the_model_it_is_for()
    {
        var page = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor" });

        System.Text.RegularExpressions.Regex.IsMatch(page, "pm-todo\">\\s*<h4[^>]*>Model: Refractor</h4>").ShouldBeTrue(page);
        page.ShouldNotContain("class=\"pm-model\"");

        var done = await Drawn(new PointingModelState { Enabled = true, ModelName = "Refractor", Fitted = true, PolarTrusted = true, MeasurementTrusted = true });
        done.ShouldContain("<p class=\"pm-model\">Model: Refractor</p>");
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

    private static async Task<string> Drawn(PointingModelState state)
    {
        await using var provider = Services();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PointingModelFront>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["State"] = state, ["Slot"] = 1 }))).ToHtmlString()));
    }
}
