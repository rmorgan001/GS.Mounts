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
            "GymPhaseResting", "GymPhasePaused", "GymPhaseEnding"
        ];
        keys.Where(k => texts.GetString(k, CultureInfo.InvariantCulture) is null).ShouldBeEmpty();
    }
}
