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
using System.Net;
using System.Resources;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.Pages.Wizard;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class WizardPageTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly WizardSetup _setup = new();
    private readonly WizardSites _sites = new();
    private readonly WizardMemory _drafts = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: _setup, sites: _sites, drafts: _drafts);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    // The wizard's page at a step, from a draft that reached it.
    private Task<string> Step(int step, Func<SlotSettings, SlotSettings>? change = null)
    {
        var draft = WizardRules.Start(1, _setup.Slots[1], DateTime.UtcNow);
        var settings = draft.Settings with { DriverId = "Simulator", Site = new ObservingSite(28.5, -81.4, 30) };
        _drafts.Save(draft with
        {
            Step = step, ThisMountOnly = true, HomeConfirmed = step > 3,
            Settings = change?.Invoke(settings) ?? settings
        });
        return Page($"/mount/1/wizard?step={step}");
    }

    // A step by itself, whose boxes and lists can be used.
    private static async Task<TestRenderer> Drawn<T>(SetupWizardViewModel view) where T : IComponent
    {
        var page = new TestRenderer(new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider());
        await page.Show(builder =>
        {
            builder.OpenComponent<T>(0);
            builder.AddAttribute(1, "View", view);
            builder.CloseComponent();
        });
        return page;
    }

    private SetupWizardViewModel View() => new(_setup, _drafts, _sites, 1, () => DateTime.UtcNow);

    // What the list at a place among the page's lists offers, and what is chosen in it.
    private static async Task<(IReadOnlyList<string> Offered, string? Chosen)> List(TestRenderer page, int at)
    {
        var all = (await page.Read()).Elements;
        var count = Regex.Count(all.Where(e => e.Name == "select").ElementAt(at).Inner, "<option");
        // The options follow their list in the order they are met.
        var options = all.SkipWhile(e => e != all.Where(l => l.Name == "select").ElementAt(at)).Skip(1).Take(count)
            .ToList();
        return ([.. options.Select(o => o.Inner)],
            options.SingleOrDefault(o => o.Attributes.ContainsKey("selected"))?.Inner);
    }

    private static Task Choose(TestRenderer page, int at, string value) => page.Press(
        all => all.Where(e => e.Name == "select").ElementAt(at), "onchange", new ChangeEventArgs { Value = value });

    private static Func<SlotSettings, SlotSettings> Mode(string mode) =>
        s => s with { DriverSettings = new() { ["mountType"] = mode } };

    [Fact]
    public async Task The_overview_button_opens_the_choice_of_mount() =>
        (await Page("/")).ShouldContain("href=\"wizard\"");

    [Fact]
    public async Task The_wizard_first_asks_which_mount_to_set_up()
    {
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "Simulator", DisplayName = "EQ6-R" };

        var page = await Page("/wizard");

        page.ShouldContain("Which mount do you want to set up?");
        page.ShouldContain("Mount 1: EQ6-R");
        page.ShouldContain("Set up: Simulator");
        page.ShouldContain("Not set up");
        // One already set up is warned about first; a free one goes straight to the steps.
        page.ShouldContain("href=\"wizard?mount=1\"");
        page.ShouldContain("href=\"mount/2/wizard\"");
        page.ShouldNotContain("about to start its setup over");
    }

    [Fact]
    public async Task A_mount_already_set_up_is_warned_about_before_starting_over()
    {
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "Simulator" };

        var page = await Page("/wizard?mount=1");

        page.ShouldContain("Mount 1 is already set up. You are about to start its setup over.");
        page.ShouldContain("nothing changes until you press Finish");
        page.ShouldMatch("href=\"mount/1/wizard\"[^>]*>Start over<");
        page.ShouldMatch("href=\"wizard\"[^>]*>Choose another mount<");
    }

    [Fact]
    public async Task A_connected_mount_cannot_be_started_over_from_the_choice()
    {
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "Simulator" };
        _setup.Connected.Add(1);

        var page = await Page("/wizard?mount=1");

        page.ShouldContain("Disconnect this mount");
        page.ShouldNotContain("Start over");
        page.ShouldContain("Choose another mount");
    }

    [Fact]
    public async Task Step_1_names_the_mount_and_offers_another_instead_of_a_list()
    {
        var page = await Page("/mount/1/wizard");

        NamedByTheStep(page).ShouldBe("GS Mount 1");
        page.ShouldMatch("href=\"wizard\"[^>]*>Choose another mount<");
        page.ShouldNotContain(">Slot<");
    }

    // The step's own words for its mount: the menu names every mount on every page.
    private static string NamedByTheStep(string page) =>
        Regex.Match(page, "<p class=\"wizard-mount\"><strong>(.*?)</strong>").Groups[1].Value;

    [Fact]
    public async Task Slot_setup_has_no_wizard_button() =>
        (await Page("/mount/1/setup")).ShouldNotContain("/wizard");

    [Fact]
    public async Task The_wizard_shows_step_1_of_5()
    {
        var page = await Page("/mount/1/wizard");

        page.ShouldContain("Step 1 of 5");
        NamedByTheStep(page).ShouldBe("GS Mount 1");
    }

    [Fact]
    public async Task A_connected_slot_is_asked_to_disconnect()
    {
        _setup.Connected.Add(1);

        var page = await Page("/mount/1/wizard");

        page.ShouldContain("Disconnect this mount");
        page.ShouldNotContain("Step 1 of 5");
    }

    [Fact]
    public async Task A_port_of_another_slot_is_said_at_step_1()
    {
        var taken = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM3" };
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "SkyWatcher", Transport = taken };
        _setup.Slots[2] = new SlotSettings { Slot = 2, DriverId = "SkyWatcher", Transport = taken };

        (await Page("/mount/1/wizard")).ShouldContain("COM3 is also used by");
    }

    [Fact]
    public async Task The_site_is_read_back_in_words() =>
        (await Step(2)).ShouldContain("28.50° N, 81.40° W, 30 m");

    [Theory]
    [InlineData("GermanPolar", "counterweights down")]
    [InlineData("Polar", "toward the equator")]
    [InlineData("AltAz", "pointing north")]
    public async Task The_home_picture_follows_the_alignment(string mode, string said) =>
        (await Step(3, Mode(mode))).ShouldContain(said);

    [Fact]
    public async Task Existing_park_positions_are_offered_and_the_saved_one_chosen()
    {
        var page = await Step(3, s => s with
        {
            Park = new ParkSettings { Positions = [new("Shed", new(1, 2)), new("West", new(3, 4))], Name = "West" }
        });

        page.ShouldContain(">Shed</option>");
        page.ShouldMatch("value=\"West\" selected");
    }

    [Fact]
    public async Task Default_can_be_chosen_in_place_of_home_for_a_new_mount()
    {
        var view = View();
        using var page = await Drawn<StepHome>(view);
        var (offered, chosen) = await List(page, 0);
        offered[0].ShouldBe("Default (90° / 90°)");
        chosen.ShouldBe("Park at home");

        await Choose(page, 0, "Default");

        page.Failures.ShouldBeEmpty();
        view.Draft.Settings.Park.Name.ShouldBeNull();
        (await List(page, 0)).Chosen.ShouldBe(offered[0]);
    }

    [Fact]
    public async Task A_limit_set_to_park_starts_at_home_and_can_be_given_Default()
    {
        var view = View();
        using var page = await Drawn<StepLimits>(view);

        await Choose(page, 0, "Park");
        view.Draft.Settings.LimitActions.MeridianPark.ShouldBe("Home");
        (await List(page, 1)).Chosen.ShouldBe("Home");
        // An import may bring other positions and no Home: the list still says what is set.
        view.Change(s => s with { Park = s.Park with { Positions = [new("Flat", default)] } });
        using (var again = await Drawn<StepLimits>(view)) (await List(again, 1)).Chosen.ShouldBe("Home");
        await Choose(page, 1, "Default");

        page.Failures.ShouldBeEmpty();
        view.Draft.Settings.LimitActions.MeridianPark.ShouldBe("Default");
        (await List(page, 1)).Chosen.ShouldBe("Default (90° / 90°)");
    }

    [Fact]
    public async Task The_summary_says_whether_the_mount_parks_at_home_or_at_Default()
    {
        (await Step(5)).ShouldMatch(@"<dt>Park position</dt>\s*<dd>Park at home</dd>");

        (await Step(5, s => s with { Park = s.Park with { Name = null } }))
            .ShouldMatch(@"<dt>Park position</dt>\s*<dd>Default</dd>");
    }

    [Theory]
    [InlineData("GermanPolar", true)]
    [InlineData("Polar", false)]
    public async Task Hour_angle_limits_show_only_for_german_equatorial(string mode, bool shown) =>
        (await Step(4, Mode(mode))).Contains("Flip angle", StringComparison.OrdinalIgnoreCase).ShouldBe(shown);

    [Fact]
    public async Task The_limits_step_draws_no_3d_model()
    {
        var page = await Step(4);

        page.ShouldNotContain("model3d-canvas");
    }

    [Fact]
    public async Task The_summary_names_things_as_the_steps_do()
    {
        var page = await Step(5);

        page.ShouldContain("German equatorial");
        // None was chosen, and the first step says so: the drawing in 3D is not the mount's name.
        page.ShouldContain("Another model");
        page.ShouldNotContain("EQ6-R");
        page.ShouldNotContain("GermanPolar", Case.Sensitive);
        page.ShouldNotContain("Eq6rPro", Case.Sensitive);
    }

    [Fact]
    public async Task The_summary_lists_the_values_with_a_link_to_each_step()
    {
        var page = await Step(5);

        page.ShouldContain("Step 5 of 5");
        for (var step = 1; step <= 4; step++) page.ShouldContain($"href=\"mount/1/wizard?step={step}\"");
        page.ShouldContain("0.002089");
        page.ShouldContain("Finish");
    }

    [Fact]
    public async Task The_wizards_narrower_limits_keep_the_GoTo_side_chosen()
    {
        _setup.Slots[1] = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator",
            Limits = new LimitSettings(0, 15, 15)
            {
                GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
            }
        };
        var view = View();
        view.Answer(d => d with { ObstacleNearby = true });
        using var page = await Drawn<StepLimits>(view);

        await page.Fire((await page.Read()).Elements
            .Single(e => e.Name == "button" && e.Inner.Trim() == "Use narrower limits"));

        page.Failures.ShouldBeEmpty();
        view.Draft.Settings.Limits.ShouldBe(new LimitSettings(15, 5, 5)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
        });
    }

    // The wizard's own words, whatever they are.
    private static string Words(string key, params object[] holes) => string.Format(
        CultureInfo.CurrentCulture, new ResourceManager(typeof(Strings)).GetString(key).ShouldNotBeNull(key), holes);

    // A mount set up before, with a GoTo side, a small move and a margin of its own.
    private void SetUpWith(GotoSide side) => _setup.Slots[1] = new SlotSettings
    {
        Slot = 1, DriverId = "Simulator", Site = new ObservingSite(28.5, -81.4, 30),
        Limits = new LimitSettings(0, 15, 15) { GotoSideNearMeridian = side, KeepSideMaxMoveDegrees = 2.5 },
        LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
    };

    // The question's two buttons, Yes and then No, and what is said under them.
    private static async Task<(TestRenderer.Element Yes, TestRenderer.Element No, string? Said)> Flips(
        TestRenderer page)
    {
        var all = (await page.Read()).Elements;
        var buttons = all.Where(e => e.Name == "button" && e["aria-pressed"] is not null).ToList();
        buttons.Select(b => b.Inner.Trim())
            .ShouldBe([Words("WizardMeridianFlipsYes"), Words("WizardMeridianFlipsNo")]);
        return (buttons[0], buttons[1], all.SingleOrDefault(e => e.Is("setting-note"))?.Inner.Trim());
    }

    [Theory]
    [InlineData("GermanPolar", true)]
    [InlineData("Polar", false)]
    [InlineData("AltAz", false)]
    public async Task Only_a_German_mount_is_asked_whether_a_program_flips_it(string mode, bool asked) =>
        (await Step(4, Mode(mode))).Contains(Words("WizardMeridianFlips")).ShouldBe(asked);

    [Fact]
    public async Task Yes_chooses_normal_side_keep_for_small_moves_and_no_keeps_the_current_side()
    {
        SetUpWith(GotoSide.Normal);
        var view = View();
        var (limits, actions) = (view.Draft.Settings.Limits!, view.Draft.Settings.LimitActions);
        using var page = await Drawn<StepLimits>(view);

        await page.Fire((await Flips(page)).Yes);

        view.Draft.Settings.Limits.ShouldBe(limits with { GotoSideNearMeridian = GotoSide.NormalKeepSmall });
        var after = await Flips(page);
        (after.Yes["aria-pressed"], after.No["aria-pressed"]).ShouldBe(("true", "false"));

        await page.Fire(after.No);

        view.Draft.Settings.Limits.ShouldBe(limits with { GotoSideNearMeridian = GotoSide.KeepCurrent });
        after = await Flips(page);
        (after.Yes["aria-pressed"], after.No["aria-pressed"]).ShouldBe(("false", "true"));
        view.Draft.Settings.LimitActions.ShouldBe(actions);
        page.Failures.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(GotoSide.Normal)]
    [InlineData(GotoSide.Shortest)]
    public async Task An_unanswered_question_marks_neither_answer_and_keeps_an_option_chosen_on_the_Setup_page(
        GotoSide side)
    {
        SetUpWith(side);
        var (limits, actions) = (_setup.Slots[1].Limits, _setup.Slots[1].LimitActions);
        var view = View();
        while (view.Step < SetupWizardViewModel.Steps)
        {
            if (view.Step == 3) view.Answer(d => d with { HomeConfirmed = true });
            if (view.Step == 4)
            {
                using var page = await Drawn<StepLimits>(view);
                var (yes, no, said) = await Flips(page);
                (yes["aria-pressed"], no["aria-pressed"]).ShouldBe(("false", "false"));
                said.ShouldBe(Words("WizardMeridianFlipsOtherAbout", Words($"GotoSide{side}")));
            }
            view.Next().ShouldBeTrue($"at step {view.Step}: {string.Join("; ", view.Problems)} {view.ErrorMessage}");
        }

        view.Finish().ShouldBeTrue(view.ErrorMessage);

        _setup.Slots[1].Limits.ShouldBe(limits);
        _setup.Slots[1].LimitActions.ShouldBe(actions);
    }

    [Fact]
    public async Task The_marked_answer_is_explained_with_the_mounts_own_small_move_and_said_to_do_nothing_at_0()
    {
        SetUpWith(GotoSide.NormalKeepSmall);
        var view = View();
        using var page = await Drawn<StepLimits>(view);

        var (_, no, said) = await Flips(page);
        said.ShouldBe(Words("WizardMeridianFlipsYesAbout", 2.5));
        said!.ShouldContain($"{2.5}°");

        await page.Fire(no);
        (await Flips(page)).Said.ShouldBe(Words("WizardMeridianFlipsNoAbout"));

        // One flip angle of 0 leaves a choice of side; two leave none.
        foreach (var (west, none) in new[] { (15, false), (0, true) })
        {
            view.Change(s => s with
            {
                Limits = s.Limits! with { HourAngleLimitEastDegrees = 0, HourAngleLimitWestDegrees = west }
            });
            using var again = await Drawn<StepLimits>(view);
            (await again.Read()).Html.Contains(Words("GotoSideAppliesNowhere")).ShouldBe(none);
        }
    }

    [Fact]
    public async Task The_summary_shows_the_GoTo_side_of_a_German_mount_only()
    {
        Func<SlotSettings, SlotSettings> shortest = s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.Shortest }
        };
        var named = $"<dt>{Words("GotoSide")}</dt>";

        (await Step(5, shortest)).ShouldMatch(
            $@"{Regex.Escape(named)}\s*<dd>{Regex.Escape(Words("GotoSideShortest"))}</dd>");
        (await Step(5, s => Mode("Polar")(shortest(s)))).ShouldNotContain(named);
    }

    [Fact]
    public async Task A_limit_that_does_nothing_is_not_called_Stop()
    {
        Func<SlotSettings, SlotSettings> carryOn =
            s => s with { LimitActions = s.LimitActions with { Meridian = LimitAction.Nothing } };

        (await Step(4, carryOn)).ShouldContain("value=\"Nothing\" selected");
        (await Step(5, carryOn)).ShouldContain("Carry on");
    }

    [Fact]
    public void The_wizard_leaves_other_progress_bars_alone()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;

        File.ReadAllLines(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"))
            .ShouldNotContain(line => line.StartsWith("progress"));
    }
}
