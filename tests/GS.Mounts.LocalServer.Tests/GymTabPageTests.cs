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
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Localization;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Gym tab as it is drawn and pressed, over a panel that only writes down what it is asked.</summary>
public sealed class GymTabPageTests
{
    /// <summary>A panel that answers for Gym as it is told to, and writes down what was asked of it.</summary>
    public class GymPanel : DispatchProxy
    {
        public GymState State { get; set; } = new() { CablesAnswered = true, CablesCheckedUtc = DateTime.UtcNow };
        public IReadOnlyList<GymReason> WhyNot { get; set; } = [];
        public ConcurrentQueue<string> Asked { get; } = new();
        public GymMapView Map { get; set; } = GymMapView.Empty;
        public IReadOnlyList<GymSample> Trace { get; set; } = [];
        public IReadOnlyList<GymPastRun> Runs { get; set; } = [];
        public IReadOnlyList<GymMark> Marks { get; set; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? with)
        {
            switch (method!.Name)
            {
                case nameof(IMountPanel.ReadGym): return State;
                case nameof(IMountPanel.WhyNotGym): return WhyNot;
                case nameof(IMountPanel.PreviewGym):
                    return ((GymRequest)with![0]!).Tests
                        .Select(t => new GymPlan(t, [new GymMove(new(90, 90), t.Way)], TimeSpan.FromMinutes(1), null)).ToList();
                case nameof(IMountPanel.StartGym):
                    Asked.Enqueue("start");
                    State = State with { Phase = GymPhase.Moving, Page = ((GymRequest)with![0]!).Page };
                    return Array.Empty<GymReason>();
                case nameof(IMountPanel.ReadGymMap): return Map;
                case nameof(IMountPanel.ReadGymTrace): return Trace;
                case nameof(IMountPanel.ReadGymRuns): return Runs;
                case nameof(IMountPanel.MarkGymSpot): return Marks;
                case nameof(IMountPanel.StartNewGymMap):
                case nameof(IMountPanel.GymClutchReleased):
                case nameof(IMountPanel.NoteView):
                case nameof(IMountPanel.StopGym):
                case nameof(IMountPanel.GymLeft):
                case nameof(IMountPanel.AnswerGym):
                case nameof(IMountPanel.GymHere):
                    Asked.Enqueue(method.Name);
                    return null;
                default: throw new NotSupportedException(method.Name);
            }
        }
    }

    // The browser: what was called in it, in order. The element that was given the keyboard is in its turn.
    private sealed class Browser : IJSRuntime
    {
        public ConcurrentQueue<string> Calls { get; } = new();
        public ConcurrentQueue<string> Focused { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Enqueue(identifier);
            if (args?.FirstOrDefault() is ElementReference element) Focused.Enqueue(element.Id);
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }

    private readonly Browser _browser = new();
    private readonly ConnectionWatch _watch = new();
    private readonly IMountPanel _panel = DispatchProxy.Create<IMountPanel, GymPanel>();
    private GymPanel Panel => (GymPanel)(object)_panel;

    private TestRenderer Pages() => new(new ServiceCollection().AddLogging().AddLocalization()
        .AddSingleton<IJSRuntime>(_browser).AddSingleton(_watch).BuildServiceProvider());

    private Task Show(TestRenderer pages, AlignmentMode mode = AlignmentMode.GermanPolar) => pages.Show(builder =>
    {
        builder.OpenComponent<GymTab>(0);
        builder.AddComponentParameter(1, "Slot", 1);
        builder.AddComponentParameter(2, "Panel", _panel);
        builder.AddComponentParameter(3, "State", new MountPanelState(
            1, "", true, true, 1, default, null, false, null, null, mode, null, []));
        builder.CloseComponent();
    });

    private static Func<IReadOnlyList<TestRenderer.Element>, TestRenderer.Element> Button(string name) =>
        elements => elements.Single(e => e.Name == "button" && e.Is(name));

    private static async Task<string> Html(TestRenderer pages) => WebUtility.HtmlDecode((await pages.Read()).Html);

    private static async Task Tick(TestRenderer pages)
    {
        for (var i = 0; i < 5; i++)
        {
            var name = $"gym-tick-{i}";
            await pages.Press(e => e.Single(x => x["name"] == name), "onchange", new ChangeEventArgs { Value = true });
        }
    }

    public static TheoryData<GymPhase> Phases => [.. Enum.GetValues<GymPhase>()];

    [Theory, MemberData(nameof(Phases))]
    public async Task Stop_is_enabled_in_every_phase(GymPhase phase)
    {
        await using var pages = Pages();
        Panel.State = Panel.State with { Phase = phase, Page = Guid.NewGuid() };
        await Show(pages);
        Button("gym-stop")((await pages.Read()).Elements).Attributes.ShouldNotContainKey("disabled");

        await pages.Press(Button("gym-stop"));

        Panel.Asked.ShouldContain("StopGym");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_dialog_opens_with_cancel_focused_and_is_asked_every_time()
    {
        await using var pages = Pages();
        await Show(pages);
        Button("gym-start")((await pages.Read()).Elements).Attributes.ShouldContainKey("disabled");
        for (var i = 1; i <= 2; i++)
        {
            await Tick(pages);
            await pages.Press(Button("gym-start"));
            (await Html(pages)).ShouldContain("tip-over hazards");
            _browser.Focused.Count.ShouldBe(i);
            // The element with the keyboard is the one that is written after the agreement: Cancel.
            (await Careful(pages)).ShouldBe(_browser.Focused.Last());
            Panel.Asked.Count(a => a == "start").ShouldBe(i - 1);

            await pages.Press(Button("gym-agree"));
            Panel.Asked.Count(a => a == "start").ShouldBe(i);
            Panel.State = Panel.State with { Phase = GymPhase.Idle, End = GymEnd.Finished, Page = null };
            await Show(pages);
            (await Html(pages)).ShouldNotContain("tip-over hazards");
        }
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_question_about_changes_gives_the_keyboard_to_check_again()
    {
        await using var pages = Pages();
        Panel.State = Panel.State with { CablesAnswered = false };
        await Show(pages);
        await Tick(pages);

        await pages.Press(Button("gym-start"));

        (await Html(pages)).ShouldContain("Has anything on the mount changed since");
        Button("gym-again")((await pages.Read()).Elements).Inner.ShouldContain("Check again");
        (await Careful(pages)).ShouldBe(_browser.Focused.ShouldHaveSingleItem());
    }

    // The id of the element that the open dialog holds to give it the keyboard.
    private static async Task<string> Careful(TestRenderer pages)
    {
        var dialog = await pages.Find<GymStartDialog>();
        var field = typeof(GymStartDialog).GetField("_careful", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((ElementReference)field.GetValue(dialog)!).Id;
    }

    [Fact]
    public async Task Taking_the_page_away_ends_the_run()
    {
        await using var pages = Pages();
        await Running(pages);

        await pages.Show(_ => { });

        Panel.Asked.ShouldContain("GymLeft");
        _browser.Calls.ShouldContain("gsmGym.close");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task Losing_the_browser_ends_it()
    {
        await using var pages = Pages();
        await Running(pages);

        await _watch.OnConnectionDownAsync(null!, CancellationToken.None);

        Panel.Asked.ShouldContain("GymLeft");
    }

    private async Task Running(TestRenderer pages)
    {
        await Show(pages);
        await Tick(pages);
        await pages.Press(Button("gym-start"));
        await pages.Press(Button("gym-agree"));
        Panel.Asked.ShouldBe(["start"]);
    }

    [Fact]
    public async Task The_page_says_that_it_is_there_only_when_the_browser_does()
    {
        await using var pages = Pages();
        await Show(pages);
        _browser.Calls.ShouldContain("gsmGym.open");
        for (var i = 0; i < 3; i++) await Show(pages);
        Panel.Asked.ShouldBeEmpty("the server draws the page with or without a browser");

        (await pages.Find<GymTab>()).Here(true);

        Panel.Asked.ShouldBe(["GymHere"]);
    }

    [Fact]
    public async Task Escape_stops_a_run()
    {
        await using var pages = Pages();
        await Running(pages);
        var tab = await pages.Find<GymTab>();

        await pages.Dispatcher.InvokeAsync(tab.Escape);

        Panel.Asked.ShouldBe(["start", "StopGym"]);
    }

    [Fact]
    public async Task A_lost_link_during_a_move_says_to_turn_the_power_off()
    {
        await using var pages = Pages();
        await Running(pages);
        (await Html(pages)).ShouldNotContain("Turn off its power now");

        Panel.State = Panel.State with { Phase = GymPhase.Idle, End = GymEnd.LinkLost };
        await Show(pages);

        (await Html(pages)).ShouldContain("Turn off its power now");
        Button("gym-stop")((await pages.Read()).Elements).Attributes.ShouldNotContainKey("disabled");
    }

    [Fact]
    public async Task Only_the_page_that_started_a_run_answers_for_it()
    {
        await using var pages = Pages();
        await Running(pages);
        Panel.State = Panel.State with { Phase = GymPhase.Asking, Question = GymQuestion.StillClear };
        await Show(pages);
        (await Html(pages)).ShouldContain("Are the cables and the telescope still clear?");
        await pages.Press(Button("gym-no"));
        Panel.Asked.ShouldContain("AnswerGym");

        Panel.State = Panel.State with { Page = Guid.NewGuid() };
        await Show(pages);

        (await pages.Read()).Elements.ShouldNotContain(e => e.Is("gym-yes"));
        (await Html(pages)).ShouldContain("Another page started this run");
    }

    [Fact]
    public async Task A_run_that_waits_for_an_answer_does_not_say_it_waits_for_the_page()
    {
        await using var pages = Pages();
        await Running(pages);
        Panel.State = Panel.State with { Phase = GymPhase.Paused };
        await Show(pages);
        (await Html(pages)).ShouldContain("Paused until this page is in sight again");

        Panel.State = Panel.State with { Question = GymQuestion.GoOn };
        await Show(pages);

        (await Html(pages)).ShouldContain("Go on?");
        (await Html(pages)).ShouldNotContain("Paused until");
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, "clears the pier", "Right ascension: full sweep")]
    [InlineData(AlignmentMode.Polar, "clears the base", "Declination: full sweep")]
    [InlineData(AlignmentMode.AltAz, "clears the base", "Azimuth: full sweep")]
    public async Task The_words_are_those_of_the_type_of_mount(AlignmentMode mode, string tick, string test)
    {
        await using var pages = Pages();
        await Show(pages, mode);

        var html = await Html(pages);

        html.ShouldContain(tick);
        html.ShouldContain(test);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task A_refusal_shows_the_figure_and_the_reason_in_every_language(string language)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            await using var pages = Pages();
            await Show(pages);
            await Tick(pages);
            Panel.WhyNot = [new GymReason("GymNoRoomHorizon", 62.5)];

            await pages.Press(Button("gym-start"));

            var html = await Html(pages);
            html.ShouldContain(string.Format(CultureInfo.CurrentCulture,
                new System.Resources.ResourceManager(typeof(Strings)).GetString("GymNoRoomHorizon", CultureInfo.CurrentUICulture)!, 62.5));
            html.ShouldContain(62.5.ToString(CultureInfo.CurrentCulture));
            html.ShouldNotContain("gym-dialog");
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }

    [Fact]
    public void Everything_that_can_be_said_has_its_text()
    {
        var texts = new System.Resources.ResourceManager(typeof(Strings));
        string[] keys =
        [
            .. Enum.GetValues<GymEnd>().Where(e => e != GymEnd.None).Select(e => "GymEnd" + e),
            .. Enum.GetValues<GymOutcome>().Select(o => "GymOutcome" + o),
            .. Enum.GetValues<GymQuestion>().Where(q => q != GymQuestion.None).Select(q => "GymQuestion" + q),
            .. Enum.GetValues<GymSide>().Select(s => "GymSide" + s),
            .. Enum.GetValues<GymMapDoubt>().Where(d => d != GymMapDoubt.None).Select(d => "GymDoubt" + d),
            "GymEncoderOffAxis1", "GymEncoderOffAxis2",
            "GymPhaseResting", "GymPhasePaused", "GymPhaseEnding"
        ];
        keys.Where(k => texts.GetString(k, CultureInfo.InvariantCulture) is null).ShouldBeEmpty();
    }

    // ---- The gear map and the results ----------------------------------------------------------------------

    private static readonly DateTime Began = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    private static GymMark Heard(int pass) =>
        new(Axis.Axis1, 91, 2, true, 2, 1, Began.AddMinutes(pass), Began.AddMinutes(pass));

    private static GymMapView Used(GymMapDoubt doubt = GymMapDoubt.None, params GymMark[] marks)
    {
        var times = new int[360];
        Array.Fill(times, 2, 85, 5);
        bool[] reach = [.. Enumerable.Range(0, 360).Select(d => d is >= 80 and < 100)];
        return new(new(times, reach), new(new int[360], reach), marks, doubt);
    }

    private static async Task<string> Once(TestRenderer pages, string what)
    {
        var given = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var html = await Html(pages);
            if (html.Contains(what, StringComparison.Ordinal)) return html;
            if (given.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException($"Waited for {what}");
            await Task.Delay(20);
        }
    }

    // Under a red light every colour is the same red.
    [Fact]
    public async Task The_ring_tells_its_parts_apart_without_colour()
    {
        Panel.Map = Used(GymMapDoubt.None, Heard(1), Heard(2));
        await using var pages = Pages();
        await Show(pages);

        // Not for a mark: the signs of the key are there before the map is.
        var html = await Once(pages, "used 2 times");

        // Each has a shape or a stroke of its own in the style sheet, and its words on the ring.
        html.ShouldContain("85° to 90°: used 2 times");
        html.ShouldContain("80° to 85°: in reach, not used yet");
        html.ShouldContain("100° to 360°: not in reach");
        html.ShouldContain("5° of 20° in reach used (25%)");
        html.ShouldContain("1% of the whole gear");
        html.ShouldContain("the same place each time: look at the gear here");
        var css = await File.ReadAllTextAsync(Path.Combine(Repository.Root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));
        string Rule(string name) => css.Split(name + " {", 2)[1].Split('}', 2)[0];
        Rule(".gym-part-used").ShouldNotContain("fill: none");
        Rule(".gym-part-unused").ShouldContain("fill: none");
        Rule(".gym-part-unused").ShouldNotContain("dasharray");
        Rule(".gym-part-out").ShouldContain("dasharray");
        Rule(".gym-line2").ShouldContain("dasharray");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_map_in_doubt_says_why_and_is_cleared_only_after_a_yes()
    {
        Panel.Map = Used(GymMapDoubt.Synced);
        await using var pages = Pages();
        await Show(pages);
        (await Once(pages, "gym-doubt")).ShouldContain("moved the position by more than 1°");

        await pages.Press(Button("gym-new-map"));
        Panel.Asked.ShouldNotContain("StartNewGymMap");
        await pages.Press(Button("gym-clear-no"));
        Panel.Asked.ShouldNotContain("StartNewGymMap");
        await pages.Press(Button("gym-new-map"));
        await pages.Press(Button("gym-clear-yes"));

        Panel.Asked.ShouldContain("StartNewGymMap");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_press_of_mark_this_spot_is_answered()
    {
        Panel.State = Panel.State with { Phase = GymPhase.Moving, Page = Guid.NewGuid() };
        await using var pages = Pages();
        await Show(pages);

        await pages.Press(Button("gym-mark"));
        (await Html(pages)).ShouldContain("Nothing has moved yet");
        Panel.Marks = [Heard(1)];
        await pages.Press(Button("gym-mark"));

        (await Html(pages)).ShouldContain("Marked: Right ascension 90°");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_results_of_any_kept_run_can_be_seen_and_saved()
    {
        GymPastRun Run(int minute, double seconds) => new(Began.AddMinutes(minute), Began.AddMinutes(minute + 1), GymEnd.Finished,
            [new(new GymChoice(GymTest.Axis1Sweep), 1, GymOutcome.Completed, null, new Dictionary<string, double> { ["Seconds"] = seconds })]);
        Panel.Runs = [Run(10, 75), Run(0, 61)];
        await using var pages = Pages();
        await Show(pages);
        (await Once(pages, "gym-past")).ShouldContain("1:15");
        (await Html(pages)).ShouldContain("These figures come from the mount's own motor counts.");

        await pages.Press(e => e.Single(x => x["name"] == "gym-run"), "onchange",
            new ChangeEventArgs { Value = Began.Ticks.ToString(CultureInfo.InvariantCulture) });

        (await Html(pages)).ShouldContain("1:01");
        var link = (await pages.Read()).Elements.Single(e => e.Name == "a" && e.Is("export"));
        var saved = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(link["href"]!.Split("base64,")[1]));
        saved.ShouldContain("Axis1Sweep,Gentle,Completed,,,61,");
        link["download"]!.ShouldStartWith("GS.Mounts-Gym-Mount1-2027");
        pages.Failures.ShouldBeEmpty();
    }
}
