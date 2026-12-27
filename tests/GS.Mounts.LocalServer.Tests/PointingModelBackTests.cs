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
using System.Reflection;
using GS.Mounts.Abstractions.Settings;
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

/// <summary>The back of the Points card: the model's half and the settings' half, each with its Save, and the models' buttons on one line.</summary>
public sealed class PointingModelBackTests
{
    private static readonly Guid Refractor = Guid.NewGuid(), Reflector = Guid.NewGuid();
    private readonly List<string> _calls = [];
    private readonly IMountPanel _panel;

    public PointingModelBackTests()
    {
        _panel = DispatchProxy.Create<IMountPanel, Recorded>();
        ((Recorded)(object)_panel).Calls = _calls;
    }

    private static PointingModelState State(Guid active, params DeletedModelState[] deleted) => new()
    {
        Enabled = true, ModelId = active, ModelName = active == Refractor ? "Refractor" : "Reflector", DeletedModels = deleted,
        Models =
        [
            new(Refractor, "Refractor", "80 mm", "the small one") { DefaultSiteId = 2 },
            new(Reflector, "Reflector", "8 inch", ""),
        ],
        Sites = [new(2, "Home"), new(3, "Field")],
    };

    [Fact]
    public void The_boxes_take_the_model_in_use_and_keep_what_is_typed_until_another_is_used()
    {
        var details = new PointingDetails();

        details.Follow(State(Refractor));
        (details.Name, details.Telescope, details.Note, details.Site).ShouldBe(("Refractor", "80 mm", "the small one", (int?)2));
        details.Name = "Typed";
        details.Follow(State(Refractor));
        details.Name.ShouldBe("Typed");

        details.Follow(State(Reflector));
        (details.Name, details.Telescope, details.Site).ShouldBe(("Reflector", "8 inch", (int?)null));
    }

    [Fact]
    public void Save_writes_what_was_changed_and_nothing_otherwise()
    {
        var details = new PointingDetails();
        details.Follow(State(Refractor));

        details.Save(_panel, State(Refractor));
        _calls.ShouldBeEmpty();

        (details.Name, details.PermanentPier) = ("Big", true);
        details.Save(_panel, State(Refractor));
        _calls.ShouldBe([$"PointingChangeModel {Refractor} Big 80 mm the small one True"]);

        _calls.Clear();
        details.Follow(State(Reflector));
        details.Site = 3;
        details.Save(_panel, State(Reflector));
        _calls.ShouldBe([$"PointingSetModelSite {Reflector} 3"]);
    }

    [Fact]
    public void Cancel_drops_what_was_typed()
    {
        var details = new PointingDetails();
        details.Follow(State(Refractor));
        details.Name = "Typed";

        details.Forget();
        details.Follow(State(Refractor));

        details.Name.ShouldBe("Refractor");
    }

    [Fact]
    public void What_is_typed_counts_as_not_saved_until_it_matches_the_model()
    {
        var details = new PointingDetails();
        details.Changed(State(Refractor)).ShouldBeFalse();
        details.Follow(State(Refractor));
        details.Changed(State(Refractor)).ShouldBeFalse();

        details.Note = "typed";
        details.Changed(State(Refractor)).ShouldBeTrue();
        details.Note = "the small one";
        details.Site = null;
        details.Changed(State(Refractor)).ShouldBeTrue();
    }

    [Fact]
    public async Task The_model_has_a_save_of_its_own_which_says_when_it_is_done()
    {
        var details = new PointingDetails();
        var page = await Drawn(State(Refractor), details);

        page.IndexOf(">Save model<", StringComparison.Ordinal).ShouldBeGreaterThan(page.IndexOf("name=\"pmModelPier\"", StringComparison.Ordinal));
        page.IndexOf(">Save model<", StringComparison.Ordinal).ShouldBeLessThan(page.IndexOf("pm-model-row", StringComparison.Ordinal));
        page.ShouldNotContain("Model saved");

        details.Acknowledged = true;
        (await Drawn(State(Refractor), details)).ShouldContain("Model saved");
        details.Name = "Typed again";
        (await Drawn(State(Refractor), details)).ShouldNotContain("Model saved");

        details.Forget();
        details.Acknowledged.ShouldBeFalse();
    }

    [Fact]
    public async Task A_change_in_use_and_not_yet_in_the_file_is_not_said_to_be_saved()
    {
        var details = new PointingDetails();
        await Drawn(State(Refractor), details);
        details.Acknowledged = true;

        (await Drawn(State(Refractor) with { ModelUnsaved = true }, details)).ShouldNotContain("Model saved");
    }

    [Theory]
    [InlineData("Delete")]
    [InlineData("Undo")]
    [InlineData("New")]
    [InlineData("Copy")]
    [InlineData("Reset")]
    [InlineData("Choose")]
    [InlineData("Export")]
    public async Task What_is_refused_is_said_under_the_buttons(string action)
    {
        const string why = "The pointing model Refractor was refused: another program holds Refractor.json";
        ((Recorded)(object)_panel).Refusal = why;

        var (page, script) = await Pressed(action, why);

        page.ShouldContain($"<p class=\"error\" role=\"alert\">{why}</p>");
        script.ShouldBeEmpty();
    }

    // The browser says of a download that is refused only that it failed: the server is asked first, and the file is
    // fetched once it has said yes.
    [Fact]
    public async Task An_export_is_asked_for_first_and_then_fetched()
    {
        var (page, script) = await Pressed("Export");

        page.ShouldNotContain("role=\"alert\"");
        _calls.ShouldBe([$"PointingExportModel {Refractor}"]);
        script.ShouldBe([$"gsmWindow.download export/pointingmodel/1/{Refractor}"]);
        Source("PointingModelList.razor").ShouldContain("download @onclick=\"Export\" @onclick:preventDefault");
        Source("../wwwroot/theme.js").ShouldContain("download: function (address)");
    }

    // The page after what a button does, once its question is answered with yes, and what was asked of the browser.
    private async Task<(string Page, List<string> Script)> Pressed(string action, string? notBefore = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        var script = new NoScript();
        services.AddSingleton<IJSRuntime>(script);
        var made = new Made();
        services.AddSingleton<IComponentActivator>(made);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["State"] = State(Refractor, new DeletedModelState(Guid.NewGuid(), "Old", DateTimeOffset.UtcNow, 4)),
            ["Details"] = new PointingDetails(), ["Panel"] = _panel, ["Slot"] = 1,
        });

        var page = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<PointingModelList>(parameters);
            if (notBefore is not null) root.ToHtmlString().ShouldNotContain(notBefore);
            await (Task)typeof(PointingModelList).GetMethod(action, BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(made.List,
                    action == "Choose" ? [new ChangeEventArgs { Value = Reflector.ToString() }] : null)!;
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(made.List, null);
            return root.ToHtmlString();
        });
        return (page, script.Calls);
    }

    [Fact]
    public async Task While_the_model_is_saved_nothing_can_be_typed_and_the_button_cannot_be_pressed_again()
    {
        var disabled = new System.Text.RegularExpressions.Regex(
            "<(?:input|button)(?=[^>]*(?:name=\"pmModel(?:Name|Telescope|Note|Pier)\"|class=\"go\"))[^>]*\\sdisabled[^>]*>");

        disabled.Matches(await Drawn(State(Refractor))).ShouldBeEmpty();
        var page = await Drawn(State(Refractor), saving: true);

        disabled.Matches(page).Count.ShouldBe(5, page);
        page.ShouldMatch("<select[^>]*name=\"pmModelSite\"[^>]*\\sdisabled");
    }

    // What is typed is what was there when the button was pressed; what comes after it is kept.
    [Fact]
    public async Task What_is_typed_while_the_model_is_saved_is_kept_and_a_second_press_saves_nothing_twice()
    {
        var details = new PointingDetails();
        details.Follow(State(Refractor));
        details.Note = "first";
        using var asked = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        ((Recorded)(object)_panel).Asked = () =>
        {
            asked.Set();
            free.Wait(TimeSpan.FromMinutes(2));
        };

        var saving = details.SaveAsync(_panel, State(Refractor));
        asked.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        details.Saving.ShouldBeTrue();
        await details.SaveAsync(_panel, State(Refractor));
        details.Note = "second";
        free.Set();
        await saving;

        _calls.ShouldBe([$"PointingChangeModel {Refractor} Refractor 80 mm first False"]);
        (details.Saving, details.Note, details.Acknowledged).ShouldBe((false, "second", false));
        details.Follow(State(Refractor));
        details.Note.ShouldBe("second");
        await details.SaveAsync(_panel, State(Refractor));
        details.Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public async Task A_save_that_is_refused_keeps_what_is_typed_and_can_be_pressed_again()
    {
        var details = new PointingDetails();
        details.Follow(State(Refractor));
        details.Note = "typed";
        ((Recorded)(object)_panel).Refusal = "refused";

        await Should.ThrowAsync<InvalidOperationException>(() => details.SaveAsync(_panel, State(Refractor)));

        (details.Saving, details.Note, details.Acknowledged).ShouldBe((false, "typed", false));
    }

    // Keeps the list of models that was made for a page, to press its buttons.
    private sealed class Made : IComponentActivator
    {
        public PointingModelList? List { get; private set; }

        public IComponent CreateInstance(Type componentType)
        {
            var made = (IComponent)Activator.CreateInstance(componentType)!;
            List = made as PointingModelList ?? List;
            return made;
        }
    }

    [Fact]
    public void The_cards_own_save_is_for_the_settings_and_will_not_drop_what_is_typed_for_the_model()
    {
        var tab = Source("PointsTab.razor");

        tab.ShouldContain("SaveLabel=\"@Text[\"PmSaveSettings\"]\"");
        tab.ShouldContain("_details.Changed(");
        tab.ShouldContain("PmModelNotSaved");
        Source("FlipCard.razor").ShouldContain("SaveLabel ?? Text[\"Save\"]");
        Source("PointingModelBack.razor").ShouldContain("PmSettingsHeading");
    }

    // Each half folds away under its heading, open to begin with; the models' help stays outside, so that it is there when folded
    // and pressing in it does not fold anything.
    [Fact]
    public async Task Every_box_and_drop_down_has_its_own_help()
    {
        var page = await Drawn(State(Refractor, new DeletedModelState(Guid.NewGuid(), "Old", DateTimeOffset.UtcNow, 4)));

        var controls = System.Text.RegularExpressions.Regex.Matches(page, "<(input|select)\\b(?![^>]*type=\"file\")").Count;
        var helped = System.Text.RegularExpressions.Regex.Matches(page, "<div class=\"setting-help\">((?!</details>)[\\s\\S])*</details>")
            .Sum(block => System.Text.RegularExpressions.Regex.Matches(block.Value, "<(input|select)\\b(?![^>]*type=\"file\")").Count);

        // Model, name, telescope, site, note, permanent pier, the deleted one and the one to compare with.
        controls.ShouldBe(8, page);
        helped.ShouldBe(controls, page);
    }

    // A tick box without the class is laid out as the number boxes are: the box in the middle, its words far off.
    [Fact]
    public void Every_tick_box_on_the_points_card_stands_beside_its_words()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var all = string.Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages"), "Pointing*.razor")
            .Select(File.ReadAllText));

        var boxes = System.Text.RegularExpressions.Regex.Matches(all, "<input type=\"checkbox\"").Count;
        var beside = System.Text.RegularExpressions.Regex.Matches(all, "<label class=\"check\">\\s*<input type=\"checkbox\"").Count;

        boxes.ShouldBeGreaterThanOrEqualTo(3);
        beside.ShouldBe(boxes);
    }

    [Fact]
    public async Task Each_half_folds_away_under_its_heading()
    {
        var page = await Drawn(State(Refractor));
        page.ShouldContain("pm-section");
        System.Text.RegularExpressions.Regex.IsMatch(page, "<details>\\s*<summary[^>]*>\\s*<h3[^>]*>Models</h3>").ShouldBeTrue(page);
        page.IndexOf("class=\"page-help\"", StringComparison.Ordinal).ShouldBeLessThan(page.IndexOf("<details>", StringComparison.Ordinal));

        var settings = Source("PointingModelBack.razor");
        System.Text.RegularExpressions.Regex.IsMatch(settings, "<details>\\s*<summary><h3>@Text\\[\"PmSettingsHeading\"\\]</h3></summary>").ShouldBeTrue();
    }

    // Nothing on the tab is unfolded until it is asked for. The checks still open by themselves on a warning.
    [Theory]
    [InlineData("PointingModelFront.razor")]
    [InlineData("PointingTopModels.razor")]
    [InlineData("PointingHistory.razor")]
    [InlineData("PointingModelBack.razor")]
    [InlineData("PointingModelList.razor")]
    public void Every_section_starts_folded(string file) =>
        System.Text.RegularExpressions.Regex.Matches(Source(file), "<details(?: class=\"[^\"]*\")? open>").Select(m => m.Value).ShouldBeEmpty();

    private static string Source(string page)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", page));
    }

    private async Task<string> Drawn(PointingModelState state, PointingDetails? details = null, bool saving = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        details ??= new PointingDetails();
        if (saving) details.Saving = true;
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<PointingModelList>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["State"] = state, ["Details"] = details, ["Panel"] = _panel, ["Slot"] = 1,
            }))).ToHtmlString());
    }

    // The row is all that lies between its opening and the refusal, chooser or comparison that follows it.
    private static string Row(string page)
    {
        var from = page.IndexOf("pm-model-row", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0);
        var to = page.IndexOf("pm-after-buttons", from, StringComparison.Ordinal);
        to.ShouldBeGreaterThan(from);
        return page[from..to];
    }

    [Fact]
    public async Task The_model_buttons_are_in_one_row_each_with_its_own_help()
    {
        var page = await Drawn(State(Refractor));

        var row = Row(page);
        string[] labels = ["New model", "Copy", "Reset model", "Delete model", "Export", "Import", "Undo delete"];
        var at = labels.Select(label => row.IndexOf(">" + label, StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(i => i > 0);
        at.ShouldBe(at.Order());
        (row.Split("class=\"help-button\"").Length - 1).ShouldBe(labels.Length);
    }

    [Fact]
    public async Task Undo_delete_waits_for_something_to_bring_back_and_says_which()
    {
        var none = Row(await Drawn(State(Refractor)));
        System.Text.RegularExpressions.Regex.IsMatch(none, "<button[^>]*disabled[^>]*>Undo delete<").ShouldBeTrue(none);

        var page = await Drawn(State(Refractor,
            new DeletedModelState(Guid.NewGuid(), "Old scope", DateTimeOffset.UtcNow, 7),
            new DeletedModelState(Guid.NewGuid(), "Older scope", DateTimeOffset.UtcNow.AddDays(-2), 3)));

        System.Text.RegularExpressions.Regex.IsMatch(Row(page), "<button[^>]*disabled[^>]*>Undo delete<").ShouldBeFalse();
        page.ShouldContain("name=\"pmDeleted\"");
        page.ShouldContain("Old scope");
        page.ShouldContain("Older scope");
    }

    // New, Copy, Reset, Delete and Undo ask first; Export and Import do not.
    [Fact]
    public void Every_button_that_changes_the_models_asks_first()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var markup = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "PointingModelList.razor"));

        foreach (var question in new[] { "ConfirmPmModelNew", "ConfirmPmModelCopy", "ConfirmPmModelReset", "ConfirmPmModelDelete", "ConfirmPmModelUndo" })
            markup.ShouldContain(question);
        (markup.Split("<ConfirmButton").Length - 1).ShouldBe(5);
        // The one plain button is the model's Save.
        (markup.Split("<button").Length - 1).ShouldBe(1);
    }

    [Fact]
    public void Reset_to_defaults_puts_every_setting_back_and_leaves_the_model_in_use_alone()
    {
        var active = Guid.NewGuid();
        var changed = new PointingModelSettings { ActiveModel = active, UncertaintyArcsec = 45, AddRefraction = false, MeasurementCount = 30 };

        PointingModelBack.Defaults(changed).ShouldBe(new PointingModelSettings { ActiveModel = active });
    }

    [Fact]
    public void The_settings_end_in_a_reset_that_asks_first_and_has_its_help()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var markup = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "PointingModelBack.razor"));

        var reset = markup[markup.IndexOf("pm-settings-reset", StringComparison.Ordinal)..];
        reset.ShouldContain("<FieldHelp");
        reset.ShouldContain("<ConfirmButton");
        reset.ShouldContain("ConfirmPmDefaults");
        markup.IndexOf("pm-settings-reset", StringComparison.Ordinal)
            .ShouldBeGreaterThan(markup.IndexOf("name=\"pmMtPred\"", StringComparison.Ordinal));
    }

    private sealed class NoScript : IJSRuntime
    {
        public List<string> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add($"{identifier} {string.Join(' ', args ?? [])}");
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    public class Recorded : DispatchProxy
    {
        public List<string> Calls { get; set; } = [];

        /// <summary>Called as each thing is asked, before it is done.</summary>
        public Action? Asked { get; set; }

        /// <summary>What everything asked is refused with, or null.</summary>
        public string? Refusal { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add($"{method!.Name} {string.Join(' ', args ?? [])}");
            Asked?.Invoke();
            if (Refusal is { } refusal) throw new InvalidOperationException(refusal);
            return method.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}
