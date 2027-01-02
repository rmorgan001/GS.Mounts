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
using GS.Mounts.WebUI.ViewModels;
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
        public GymState State { get; set; } = new() { CablesCheckedUtc = DateTime.UtcNow };
        public IReadOnlyList<GymReason> WhyNot { get; set; } = [];
        public ConcurrentQueue<string> Asked { get; } = new();
        public IReadOnlyList<GymSample> Trace { get; set; } = [];
        public IReadOnlyList<GymPastRun> Runs { get; set; } = [];
        public IReadOnlyList<GymMark> Marks { get; set; } = [];
        public IReadOnlyList<GymSpot> Spots { get; set; } = [];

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
                case nameof(IMountPanel.ReadGymTrace): return Trace;
                case nameof(IMountPanel.ReadGymRuns): return Runs;
                case nameof(IMountPanel.ReadGymSpots): return Spots;
                case nameof(IMountPanel.MarkGymSpot): return Marks;
                case nameof(IMountPanel.SaveGymRange):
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
    private GymKeeper? _keeper;
    private GymKeeper Keeper => _keeper ??= new(_watch);
    private GymPanel Panel => (GymPanel)(object)_panel;

    private TestRenderer Pages() => new(new ServiceCollection().AddLogging().AddLocalization()
        .AddSingleton<IJSRuntime>(_browser).AddSingleton(_watch).AddSingleton(Keeper).BuildServiceProvider());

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

    private static Task Tick(TestRenderer pages) =>
        pages.Press(e => e.Single(x => x["name"] == "gym-ready"), "onchange", new ChangeEventArgs { Value = true });

    // To pick from all tests.
    private static Task Own(TestRenderer pages) =>
        Choose(pages, GymWorkout.Own);

    private static Task Choose(TestRenderer pages, GymWorkout workout) =>
        pages.Press(all => all.Where(e => e["name"] == "gym-workout").ElementAt((int)workout), "onchange",
            new ChangeEventArgs { Value = "on" });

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

    // The id of the element that the open dialog holds to give it the keyboard.
    private static async Task<string> Careful(TestRenderer pages)
    {
        var dialog = await pages.Find<GymStartDialog>();
        var field = typeof(GymStartDialog).GetField("_careful", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((ElementReference)field.GetValue(dialog)!).Id;
    }

    [Fact]
    public async Task Leaving_the_page_does_not_end_the_run()
    {
        await using var pages = Pages();
        await Running(pages);

        await pages.Show(_ => { });

        Panel.Asked.ShouldBe(["start"]);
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

        Keeper.Here(true).ShouldBeFalse();
        Panel.Asked.ShouldBeEmpty("there is no run to speak for");

        await Running(pages);
        Keeper.Here(true).ShouldBeTrue();
        Panel.Asked.ShouldBe(["start", "GymHere"]);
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
    public async Task The_stop_button_says_to_watch_the_mount_from_the_start_to_the_end_of_a_run()
    {
        const string words = "class=\"gym-watch\"";
        await using var pages = Pages();
        await Show(pages);
        (await Html(pages)).ShouldNotContain(words);

        await Running(pages);
        var html = await Html(pages);
        html.ShouldContain(words);
        var said = html[html.IndexOf(words, StringComparison.Ordinal)..];
        said = said[..said.IndexOf("</button>", StringComparison.Ordinal)];
        said.ShouldContain("Stay with the mount");
        said.ShouldContain("stop the test and figure out why");

        Panel.State = Panel.State with { Phase = GymPhase.Idle, End = GymEnd.Finished };
        await Show(pages);
        (await Html(pages)).ShouldNotContain(words);
    }

    [Fact]
    public async Task The_figures_of_the_running_test_and_of_those_done_are_shown()
    {
        await using var pages = Pages();
        await Running(pages);
        Panel.State = Panel.State with
        {
            Live = new GymLive(TimeSpan.FromSeconds(83), new(123.4, 3.37, 42, 150), new(56.2, 2.9, 240, 240)),
            Results =
            [
                new(new GymChoice(GymTest.CableCheck), 1, GymOutcome.Completed, null, new Dictionary<string, double>
                {
                    ["Seconds"] = 265, ["Axis1Turned"] = 355.2, ["Axis1Fastest"] = 3.42, ["Axis1Used"] = 149, ["Axis1InReach"] = 150
                })
            ]
        };
        await Show(pages);

        var html = await Html(pages);
        var table = html[html.IndexOf("gym-figures", StringComparison.Ordinal)..];
        table = table[..table.IndexOf("</table>", StringComparison.Ordinal)];
        foreach (var figure in (string[])["1:23", "Total turned in this test, both ways", "123°", "3.4°/s", "42° of 150° in reach", "56°", "2.9°/s", "240° of 240° in reach", "all runs"]) table.ShouldContain(figure);
        // How it came out is in the list, and its figures only behind the button beside it.
        const string said = "turned 355°, top speed 3.4°/s. Main gear covered in all runs: 149° of 150° in reach";
        var read = (await pages.Read()).Elements;
        var list = read.Single(e => e.Is("gym-results")).Inner;
        list.ShouldContain("Cable check (1): <strong>Completed</strong>, 4:25");
        var help = read.Single(e => e.Is("help-tip") && e.Inner.Contains(said, StringComparison.Ordinal)).Inner;
        list.ShouldContain(help);
        list.Replace(help, "", StringComparison.Ordinal).ShouldNotContain("355°");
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
        Panel.State = Panel.State with { Phase = GymPhase.Asking, Question = GymQuestion.HomeMark };
        await Show(pages);
        (await Html(pages)).ShouldContain(new System.Resources.ResourceManager(typeof(Strings)).GetString("GymQuestionHomeMark", CultureInfo.InvariantCulture)!);
        await pages.Press(Button("gym-no"));
        Panel.Asked.ShouldContain("AnswerGym");

        Panel.State = Panel.State with { Page = Guid.NewGuid() };
        await Show(pages);

        (await pages.Read()).Elements.ShouldNotContain(e => e.Is("gym-yes"));
        (await Html(pages)).ShouldContain("Another page started this run");
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, "clears the pier", "counterweights and accessories first", "Right ascension: full sweep")]
    [InlineData(AlignmentMode.Polar, "clears the base", "the telescope and accessories first", "Declination: full sweep")]
    [InlineData(AlignmentMode.AltAz, "clears the base", "the telescope and accessories first", "Azimuth: full sweep")]
    public async Task The_words_are_those_of_the_type_of_mount(AlignmentMode mode, string tick, string takeOff, string test)
    {
        await using var pages = Pages();
        await Show(pages, mode);
        await Own(pages);

        var html = await Html(pages);

        html.ShouldContain(tick);
        html.ShouldContain(takeOff);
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
            .. Enum.GetValues<GymMapDoubt>().Where(d => d != GymMapDoubt.None).Select(d => "GymDoubt" + d),
            "GymEncoderOffAxis1", "GymEncoderOffAxis2",
            "GymPhaseResting", "GymPhaseEnding"
        ];
        keys.Where(k => texts.GetString(k, CultureInfo.InvariantCulture) is null).ShouldBeEmpty();
    }

    // ---- The chart and the results -------------------------------------------------------------------------

    private static readonly DateTime Began = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    private static GymMark Heard(int pass) =>
        new(Axis.Axis1, 91, 2, true, 2, 1, Began.AddMinutes(pass), Began.AddMinutes(pass));

    private static async Task<string> Once(TestRenderer pages, string what, bool gone = false)
    {
        var given = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var html = await Html(pages);
            if (html.Contains(what, StringComparison.Ordinal) != gone) return html;
            if (given.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException($"Waited for {what}");
            await Task.Delay(20);
        }
    }

    [Theory]
    [InlineData(GymMapDoubt.None, false)]
    [InlineData(GymMapDoubt.Synced, true)]
    public async Task Start_goes_straight_to_the_risks_which_say_what_has_moved_since_the_cables_were_checked(
        GymMapDoubt why, bool said)
    {
        Panel.State = Panel.State with { CablesMoved = why };
        await using var pages = Pages();
        await Show(pages);
        await Tick(pages);

        await pages.Press(Button("gym-start"));
        var html = await Once(pages, "gym-agree");
        html.ShouldContain("a power switch that works without this computer");

        html.ShouldContain("tip-over hazards");
        html.ShouldContain("gym-danger");
        html.ShouldNotContain("Has anything on the mount changed");
        html.Contains("moved the position by more than 1°").ShouldBe(said);
        html.Contains("The limits may then be in the wrong place").ShouldBe(said);
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_tests_and_full_speed_are_shown_only_when_picking_from_all_tests()
    {
        await using var pages = Pages();
        await Show(pages);
        async Task<bool> Shown(string name) => (await pages.Read()).Elements.Any(e => e["name"] == name);
        foreach (var workout in Enum.GetValues<GymWorkout>())
        {
            await Choose(pages, workout);
            (await Shown("gym-Axis1Sweep"), await Shown("gym-fast")).ShouldBe((workout == GymWorkout.Own, workout == GymWorkout.Own), $"{workout}");
            (await Shown("gym-stiff-place"), await Shown("gym-stiff-from")).ShouldBe((workout == GymWorkout.Stiff, false), $"{workout}");
        }
    }

    [Fact]
    public async Task Stiff_spot_lists_the_marked_places_and_shows_the_section_of_the_one_chosen()
    {
        var spot = new GymSpot(Axis.Axis2, 13.7, 2, new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc), new GymValues { Axis = Axis.Axis2, From = 4, To = 24 });
        Panel.Spots = [spot, new GymSpot(Axis.Axis1, -80, 1, spot.Utc.AddDays(-1), null)];
        await using var pages = Pages();
        await Show(pages);
        await Choose(pages, GymWorkout.Stiff);
        await Tick(pages);
        var html = await Once(pages, "Declination, +14° from home, marked 2×");
        html.ShouldContain("Right ascension, -80° from home, marked 1×");
        html.ShouldContain("(outside your range)");
        html.ShouldContain("Choose a place within your range");

        await pages.Press(e => e.Single(x => x["name"] == "gym-stiff-place"), "onchange", new ChangeEventArgs { Value = GymTabViewModel.KeyOf(spot) });

        var read = (await pages.Read()).Elements;
        (read.Single(e => e["name"] == "gym-stiff-from")["value"], read.Single(e => e["name"] == "gym-stiff-to")["value"]).ShouldBe(("4", "24"));
        (await Html(pages)).ShouldNotContain("Choose a place within your range");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stiff_spot_can_be_chosen_only_once_a_place_is_marked(bool marked)
    {
        if (marked) Panel.Spots = [new GymSpot(Axis.Axis1, 5, 1, DateTime.UnixEpoch, null)];
        await using var pages = Pages();
        await Show(pages);
        // It is known once the page has looked at the marks. The words are as dim as the button.
        if (marked) await Once(pages, "check off", gone: true);

        var read = (await pages.Read()).Elements;
        read.Where(e => e["name"] == "gym-workout").ElementAt((int)GymWorkout.Stiff).Attributes.ContainsKey("disabled").ShouldBe(!marked);
        read.Count(e => e.Name == "label" && e.Is("off")).ShouldBe(marked ? 0 : 1);
    }

    [Fact]
    public async Task A_picked_test_has_its_values_and_a_changed_one_is_kept()
    {
        await using var pages = Pages();
        await Show(pages);
        await Own(pages);
        async Task<string?> Value(string name) => (await pages.Read()).Elements.FirstOrDefault(e => e["name"] == name)?["value"]?.ToString();
        (await Value("gym-Endurance-minutes")).ShouldBeNull("it is not picked");

        await pages.Press(e => e.Single(x => x["name"] == "gym-Endurance"), "onchange", new ChangeEventArgs { Value = true });
        ((await Value("gym-Endurance-minutes")), (await Value("gym-Endurance-speed"))).ShouldBe(("10", "1"));
        await pages.Press(e => e.Single(x => x["name"] == "gym-Endurance-minutes"), "onchange", new ChangeEventArgs { Value = "25" });
        await pages.Press(e => e.Single(x => x["name"] == "gym-Endurance-speed"), "onchange", new ChangeEventArgs { Value = "0.5" });
        await pages.Press(e => e.Single(x => x["name"] == "gym-Endurance-minutes"), "onchange", new ChangeEventArgs { Value = "x" });

        ((await Value("gym-Endurance-minutes")), (await Value("gym-Endurance-speed"))).ShouldBe(("25", "0.5"));
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_the_motor_tests_measured_is_told_in_words()
    {
        var figures = new Dictionary<string, double>
        {
            ["Axis1Speed+0.5"] = 0.505, ["Axis1Missed-0.5"] = 1, ["Axis1NoRoom+4"] = 1, ["Axis2Stop+3"] = 2, ["Axis2Stop-3"] = 4,
            ["Axis2StopTime+3"] = 1, ["Axis2StopTime-3"] = 2, ["Axis2StopBefore+3"] = 2.5, ["Axis1WormTurns"] = 20, ["Axis1Mean"] = 1.01,
            ["Axis1Uneven"] = 1.2, ["Volts"] = 11.9, ["Times"] = 7, ["BarOut"] = 75
        };
        Panel.Runs = [new(Began, Began.AddMinutes(1), GymEnd.Finished,
            [new(new GymChoice(GymTest.SpeedLadder), 1, GymOutcome.Pass, null, figures)])];
        await using var pages = Pages();
        await Show(pages);
        await Once(pages, "gym-result");

        var html = await Html(pages);
        foreach (var line in (string[])["Right ascension at 0.5°/s: off by +1.0% one way, – the other", "Right ascension at 4°/s: left out",
                     "Declination from 3°/s: stopped in 3.00° and 1.5 s. Last time: 2.50°.", "20 whole turns", "1.01°/s on average, steady within 1.2%",
                     "Lowest supply voltage: 11.9 V", "Done 7 times", "bar went out 75°", "not measured", "The stopping figures include"])
            WebUtility.HtmlDecode(html).ShouldContain(line);
        pages.Failures.ShouldBeEmpty();
    }

    // From the top down: what to do, how far, whether the mount is ready, and Start.
    [Fact]
    public async Task What_is_set_up_ends_with_start_and_gives_way_to_the_run_while_one_is_on()
    {
        await using var pages = Pages();
        await Show(pages);

        var html = await Html(pages);
        string[] way = ["name=\"gym-workout\"", "gym-range", "name=\"gym-ready\"", "gym-show", "gym-start"];
        var places = way.Select(part => html.IndexOf(part, StringComparison.Ordinal)).ToList();
        places.ShouldAllBe(place => place > 0);
        places.ShouldBe(places.Order());
        html.ShouldNotContain("gym-mark");
        // Said only on Stop, during a run.
        html.ShouldNotContain("figure out why");

        Panel.State = Panel.State with { Phase = GymPhase.Moving };
        await Show(pages);

        html = await Html(pages);
        var front = (await pages.Read()).Elements.Single(e => e.Is("gym-face") && e.Is("front"));
        foreach (var part in way) front.Inner.ShouldContain(part);
        front.Attributes.ContainsKey("inert").ShouldBeTrue();
        html.ShouldContain("gym-stop");
        html.ShouldContain("gym-mark");
    }

    [Fact]
    public async Task A_run_turns_the_card_over_and_only_the_user_turns_it_back()
    {
        Panel.Trace = [new(0, 90, 90, 0, 0), new(1, 91, 90, 1, 0)];
        await using var pages = Pages();
        async Task<(bool Front, bool Back)> Reached()
        {
            var faces = (await pages.Read()).Elements.Where(e => e.Is("gym-face")).ToList();
            bool On(string side) => !faces.Single(e => e.Is(side)).Attributes.ContainsKey("inert");
            return (On("front"), On("back"));
        }
        async Task<string> Back() =>
            WebUtility.HtmlDecode((await pages.Read()).Elements.Single(e => e.Is("gym-face") && e.Is("back")).Inner);
        await Show(pages);
        (await Reached()).ShouldBe((true, false));
        // There is nothing on the back before the first run.
        (await pages.Read()).Elements.ShouldNotContain(e => e.Is("gym-to-back"));

        Panel.State = Panel.State with { Phase = GymPhase.Moving };
        await Show(pages);
        (await Reached()).ShouldBe((false, true));
        // It is read on a thread of its own, and is there a little later.
        await Once(pages, "gym-chart");
        (await Back()).ShouldContain("gym-chart");

        Panel.State = Panel.State with { Phase = GymPhase.Idle, End = GymEnd.Finished };
        await Show(pages);
        (await Reached()).ShouldBe((false, true));
        var back = await Back();
        back.ShouldContain("<h3>Finished</h3>");
        back.ShouldContain("gym-chart");

        await pages.Press(Button("gym-to-front"));
        (await Reached()).ShouldBe((true, false));
        await Show(pages);
        (await Reached()).ShouldBe((true, false));
        await pages.Press(Button("gym-to-back"));
        (await Reached()).ShouldBe((false, true));
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task Until_the_tick_is_made_it_says_why_start_is_off()
    {
        await using var pages = Pages();
        await Show(pages);
        (await Html(pages)).ShouldContain("Tick the check of the mount first.");

        await Tick(pages);

        (await Html(pages)).ShouldNotContain("Tick the check of the mount first.");
        Button("gym-start")((await pages.Read()).Elements).Attributes.ShouldNotContainKey("disabled");
    }

    [Fact]
    public async Task Among_all_tests_start_waits_for_the_tick_at_the_cable_check_and_says_so()
    {
        await using var pages = Pages();
        await Show(pages);
        await Tick(pages);
        async Task<bool> Off() => Button("gym-start")((await pages.Read()).Elements).Attributes.ContainsKey("disabled");

        await Own(pages);
        (await Off()).ShouldBeTrue();
        (await Html(pages)).ShouldContain("Tick “Cable check” first.");

        await pages.Press(e => e.Single(x => x["name"] == "gym-CableCheck"), "onchange", new ChangeEventArgs { Value = true });
        (await Off()).ShouldBeFalse();
        (await Html(pages)).ShouldNotContain("Tick “Cable check” first.");
    }

    [Fact]
    public async Task Every_choice_and_button_has_help_beside_it()
    {
        await using var pages = Pages();
        await Show(pages);

        // Five workouts, the loops, the tick, two ranges and two buttons.
        var html = await Html(pages);
        System.Text.RegularExpressions.Regex.Count(html, "class=\"help-button\"").ShouldBe(11);
        html.ShouldContain("power at any time.");
    }

    [Fact]
    public async Task Each_press_of_mark_this_spot_is_answered()
    {
        Panel.State = Panel.State with { Phase = GymPhase.Moving, Page = Guid.NewGuid() };
        await using var pages = Pages();
        await Show(pages);

        await pages.Press(Button("gym-mark"));
        (await pages.Read()).Elements.Single(e => e.Is("gym-face") && e.Is("back")).Inner.ShouldContain("gym-mark");
        (await Html(pages)).ShouldContain("Nothing has moved yet");
        Panel.Marks = [Heard(1)];
        await pages.Press(Button("gym-mark"));

        (await Html(pages)).ShouldContain("Marked: Right ascension 90°");
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_there_is_to_say_of_a_test_is_behind_the_button_beside_how_it_came_out()
    {
        Panel.Runs = [new(Began, Began.AddMinutes(1), GymEnd.NotMoving,
            [new(new GymChoice(GymTest.Axis2Sweep), 1, GymOutcome.Stopped, new GymReason("GymMarkOff"), new Dictionary<string, double>())])];
        await using var pages = Pages();
        await Show(pages);
        await Once(pages, "gym-result");

        var result = (await pages.Read()).Elements.Single(e => e.Is("gym-result"));
        WebUtility.HtmlDecode(result.Inner).ShouldContain("full sweep: Stopped</h4>");
        var help = (await pages.Read()).Elements.Single(e => e.Is("help-tip") && e.Inner.Contains("was told to move", StringComparison.Ordinal));
        result.Inner.ShouldContain(help.Inner);
        help.Inner.ShouldContain("Look at the motor power");
        // Nowhere but behind the button.
        result.Inner.Replace(help.Inner, "", StringComparison.Ordinal).ShouldNotContain("<p>");
    }

    [Fact]
    public async Task A_run_that_left_tests_out_says_how_many_and_a_stopped_one_how_far_it_came()
    {
        Panel.Runs = [new(Began, Began.AddMinutes(1), GymEnd.Finished,
            [new(new GymChoice(GymTest.Axis1Sweep), 1, GymOutcome.Skipped, null, new Dictionary<string, double>()),
             new(new GymChoice(GymTest.Axis2Sweep), 1, GymOutcome.Stopped, null, new Dictionary<string, double>
                 { [GymFigure.Seconds] = 65, [GymFigure.Move] = 7, [GymFigure.Moves] = 24 }),
             new(new GymChoice(GymTest.Axis2Sweep), 1, GymOutcome.Completed, null, new Dictionary<string, double>())])];
        await using var pages = Pages();
        await Show(pages);
        await Once(pages, "gym-result");

        var html = await Html(pages);
        html.ShouldContain("Finished, but 1 of 2 tests could not be completed");
        html.ShouldContain("Stopped at move 7 of 24");
        html.ShouldContain(", 1:05</h4>");
    }

    [Fact]
    public async Task The_time_is_beside_how_a_test_came_out_and_its_figures_are_behind_the_button()
    {
        var figures = new Dictionary<string, double> { ["Seconds"] = 60 };
        foreach (var axis in new[] { "Axis1", "Axis2" })
            foreach (var (name, value) in new[] { ("Turned", 180d), ("Fastest", 3d), ("Used", 90d), ("InReach", 150d) })
                figures[axis + name] = value;
        Panel.Runs = [new(Began, Began.AddMinutes(1), GymEnd.Finished,
            [new(new GymChoice(GymTest.Axis1Sweep), 1, GymOutcome.Completed, null, figures)])];
        await using var pages = Pages();
        await Show(pages);
        await Once(pages, "gym-result");

        var read = await pages.Read();
        var result = read.Elements.Single(e => e.Is("gym-result")).Inner;
        result.ShouldContain("Completed, 1:00</h4>");
        var help = read.Elements.Single(e => e.Is("help-tip") && e.Inner.Contains("turned 180°", StringComparison.Ordinal)).Inner;
        foreach (var said in new[] { "Right ascension: turned", "Declination: turned", "Turned adds up all the movement in this test" })
            help.ShouldContain(said);
        result.Replace(help, "", StringComparison.Ordinal).ShouldNotContain("180°");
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
