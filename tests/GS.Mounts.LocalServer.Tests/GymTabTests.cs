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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the Gym tab asks for and when, over a session on the simulator.</summary>
public sealed class GymTabTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly IMountPanel _panel;
    private readonly GymTabViewModel _view;
    private readonly ConnectionWatch _browser = new();
    private readonly GymKeeper _keeper;

    public GymTabTests()
    {
        _h.Configure(1, s => s with { ShowGymTab = true, Gym = new GymSettings { Range = new GymRange(5, 5, 5, 5) } });
        _panel = new MountPanel(Session, _h.Settings, new PulseHistory(), monitor: _h.Monitor);
        Session.Connect(MountPanel.Client);
        _keeper = new GymKeeper(_browser);
        _view = new GymTabViewModel(_panel, _keeper);
    }

    private void Range(GymRange range) => _h.Settings.UpdateSlot(1, s => s with { Gym = s.Gym with { Range = range } });

    public void Dispose() => _h.Dispose();

    private MountSession Session => _h.Session(1);

    private void Tick() => _view.Ready = true;

    // The cables were checked in an earlier session, as far as 5 degrees each way. What was kept is read once, so this
    // comes before anything that reads it.
    private void Checked()
    {
        var area = new GymArea();
        for (var axis1 = -5; axis1 <= 5; axis1++) area.Swept(axis1, -5, 5);
        new GymFiles(_h.GymFolder, 1).Save(new GymCableRecord(DateTime.UtcNow, new(90, 90), AlignmentMode.GermanPolar,
            false, new(90, 90), area.Lines()));
    }

    private void Pick(params GymTest[] tests)
    {
        _view.Workout = GymWorkout.Own;
        _view.Picked.UnionWith(tests);
        _view.Picked.Add(GymTest.CableCheck);
    }

    private IEnumerable<GymTest> Asked => _view.Plans.Select(p => p.Choice.Test);

    private void Asking()
    {
        // So that the check of the cables before it is over in a moment.
        Range(new GymRange(1, 0, 0, 0));
        Pick(GymTest.HomeMark);
        Tick();
        _view.Press(GymAim.Workout);
        _view.Agree();
        _view.Refusals.Select(r => r.ToString()).ShouldBeEmpty();
        SessionHarness.Until(() => _panel.ReadGym().Question == GymQuestion.HomeMark, "the question", 120);
        _view.Refresh();
    }

    private void Ends(GymEnd how, int seconds = 30)
    {
        SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end", seconds);
        _view.Refresh();
        _view.State.End.ShouldBe(how);
    }

    [Fact]
    public void A_workout_with_a_steady_move_warns_that_it_does_not_end_by_itself()
    {
        GymPlan Of(double? rate) => new(new GymChoice(GymTest.SlowCrawl),
            [new GymMove(new(90, 90), GymWay.Gentle), new GymMove(new(95, 90), GymWay.Steady, Rate: rate)], TimeSpan.Zero, null);
        GymReason[] said = [new("GymWarnNoHorizon")];

        GymTabViewModel.With(said, [Of(null), Of(0.25)]).Select(w => w.Key).ShouldBe(["GymWarnNoHorizon", "GymWarnSteady"]);
        GymTabViewModel.With(said, [Of(null)]).ShouldBe(said);
    }

    [Fact]
    public void Each_workout_has_its_tests()
    {
        _view.Workout = GymWorkout.Stiff;
        _view.Chosen.ShouldBe([GymTest.CableCheck, GymTest.SlowCrawl, GymTest.OneSection]);
        _view.Workout = GymWorkout.Motors;
        _view.Chosen.ShouldBe([GymTest.CableCheck, GymTest.SpeedLadder, GymTest.Reversals, GymTest.StartsAndStops,
            GymTest.StoppingDistance, GymTest.HeavyLoad]);
        GymTabViewModel.Tests.ShouldBe(Enumerable.Range(1, 15).Select(n => (GymTest)n));
    }

    [Fact]
    public void Every_test_and_group_and_workout_has_its_texts()
    {
        var texts = new System.Resources.ResourceManager(typeof(GS.Mounts.Localization.Strings));
        string[] keys = [.. GymTabViewModel.Groups.Select(g => g.Name),
            .. Enum.GetValues<GymWorkout>().SelectMany(w => (string[])["GymWorkout" + w, $"GymWorkout{w}Note"]),
            .. GymTabViewModel.Tests.Where(t => t > GymTest.FillGaps).SelectMany(t => (string[])["GymTest" + t, "HintGymTest" + t])];
        foreach (var key in keys) texts.GetString(key, System.Globalization.CultureInfo.InvariantCulture).ShouldNotBeNullOrEmpty(key);
    }

    [Fact]
    public void Values_reach_the_plan_and_one_that_does_not_fit_refuses_the_start()
    {
        Range(new GymRange(20, 20, 20, 20));
        Pick(GymTest.SlowCrawl);
        _view.Set(GymTest.SlowCrawl, new GymValues { Axis = Axis.Axis2, From = 2, To = 400, Speed = 1 });
        _view.ValuesOf(GymTest.SlowCrawl).To.ShouldBe(180);
        Tick();

        _view.Press(GymAim.Workout);

        _view.Dialog.ShouldBe(GymDialog.None);
        var refused = _view.Refusals.ShouldHaveSingleItem();
        (refused.Key, refused.Figures[0], refused.Figures[1]).ShouldBe(("GymValueSection", -15, 15));

        _view.Set(GymTest.SlowCrawl, _view.ValuesOf(GymTest.SlowCrawl) with { To = 15 });
        _view.Press(GymAim.Workout);

        _view.Refusals.ShouldBeEmpty();
        _view.Dialog.ShouldBe(GymDialog.Start);
        _view.Warnings.ShouldContain(w => w.Key == "GymWarnSteady");
        _view.Plans[1].Moves.Where(m => m.Rate == 1).Select(m => m.To.Axis2Degrees - 90).ShouldBe([15, 2], 0.01);
    }

    /// <summary>The panel, with places as if they were marked.</summary>
    private class Marked : System.Reflection.DispatchProxy
    {
        public IMountPanel Panel { get; set; } = null!;
        public IReadOnlyList<GymSpot> Spots { get; set; } = [];

        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? with)
        {
            if (method!.Name == nameof(IMountPanel.ReadGymSpots)) return Spots;
            if (method.Name != nameof(IMountPanel.RemoveGymSpot)) return method.Invoke(Panel, with);
            Spots = [.. Spots.Where(s => s != (GymSpot)with![0]!)];
            return null;
        }
    }

    private (GymTabViewModel View, Marked Panel) ViewOf(params GymSpot[] spots)
    {
        var panel = System.Reflection.DispatchProxy.Create<IMountPanel, Marked>();
        var marked = (Marked)(object)panel;
        (marked.Panel, marked.Spots) = (_panel, spots);
        var view = new GymTabViewModel(panel, _keeper) { Workout = GymWorkout.Stiff, Ready = true };
        view.Look();
        return (view, marked);
    }

    private static GymSpot SpotAt(Axis axis, int from, int to) =>
        new(axis, (from + to) / 2.0, 1, DateTime.UnixEpoch, new GymValues { Axis = axis, From = from, To = to });

    [Fact]
    public void The_section_of_a_stiff_spot_is_that_of_both_its_tests()
    {
        Range(new GymRange(30, 30, 30, 30));
        var (view, _) = ViewOf(SpotAt(Axis.Axis1, 5, 10));
        view.ChooseStiff(GymTabViewModel.KeyOf(view.Spots[0]));

        view.Press(GymAim.Workout);

        view.Refusals.ShouldBeEmpty();
        view.Plans.Count.ShouldBe(3);
        foreach (var plan in view.Plans.Skip(1))
        {
            (plan.Choice.Values!.Axis, plan.Choice.Values.From, plan.Choice.Values.To).ShouldBe((Axis.Axis1, 5, 10));
            plan.Moves.ShouldAllBe(m => Math.Abs(m.To.Axis2Degrees - 90) < 0.01);
        }
    }

    [Fact]
    public void A_stiff_spot_is_worked_only_where_the_user_chose()
    {
        // Both were marked by one press.
        var (near, far) = (SpotAt(Axis.Axis1, 2, 4), SpotAt(Axis.Axis2, 2, 4) with { Section = null });
        var (view, panel) = ViewOf(near, far);
        (view.StiffMissing, view.CanStart).ShouldBe((true, false), "a mark is not chosen by itself");
        view.ChooseStiff(GymTabViewModel.KeyOf(far));
        (view.StiffSpot, view.StiffMissing).ShouldBe((far, true), "it is out of reach");

        view.ChooseStiff(GymTabViewModel.KeyOf(near));
        (view.StiffMissing, view.CanStart, view.Stiff).ShouldBe((false, true, near.Section));

        // Its section follows the range. One changed by hand is the user's own, and stays.
        panel.Spots = [near with { Section = near.Section! with { To = 3 } }, far];
        view.Look();
        view.Stiff.To.ShouldBe(3);
        view.Stiff = view.Stiff with { From = 1 };
        view.Look();
        (view.StiffPlace, view.Stiff.From, view.CanStart).ShouldBe((GymTabViewModel.OwnPlace, 1, true));
    }

    [Fact]
    public void A_mark_that_is_removed_is_no_longer_chosen_and_without_any_there_is_no_stiff_spot()
    {
        var (view, _) = ViewOf(SpotAt(Axis.Axis1, 2, 4), SpotAt(Axis.Axis2, 2, 4));
        view.ChooseStiff(GymTabViewModel.KeyOf(view.Spots[0]));

        view.RemoveStiff();
        view.Spots.ShouldHaveSingleItem().Axis.ShouldBe(Axis.Axis2);
        (view.Workout, view.StiffPlace, view.CanStart).ShouldBe((GymWorkout.Stiff, "", false));

        view.ChooseStiff(GymTabViewModel.KeyOf(view.Spots[0]));
        view.RemoveStiff();
        (view.Workout, view.CanStart).ShouldBe((GymWorkout.Gentle, true));

        // Gone in another window, say.
        view.Workout = GymWorkout.Stiff;
        view.ChooseStiff(GymTabViewModel.OwnPlace);
        view.CanStart.ShouldBeFalse();
    }

    [Fact]
    public void Start_stays_off_until_the_one_tick_is_made_and_it_is_cleared_after_a_run()
    {
        Checked();
        _view.CanStart.ShouldBeFalse();
        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.None);

        Asking();
        _view.CanStart.ShouldBeFalse();
        _view.Answer(true);
        Ends(GymEnd.Finished);

        (_view.Ready, _view.CanStart).ShouldBe((false, false));
    }

    [Theory]
    [InlineData(GymWorkout.Gentle)]
    [InlineData(GymWorkout.Full)]
    [InlineData(GymWorkout.Own)]
    public void Every_start_begins_with_the_whole_cable_check_though_it_was_done_before(GymWorkout workout)
    {
        Checked();
        Pick(GymTest.HomeMark);
        _view.Workout = workout;
        Tick();

        _view.Press(GymAim.Workout);

        _view.Dialog.ShouldBe(GymDialog.Start, "the risks are all that is asked");
        Asked.First().ShouldBe(GymTest.CableCheck);
        Asked.Count(t => t == GymTest.CableCheck).ShouldBe(1);
        var check = _view.Plans[0].Moves;
        check.Min(m => m.To.Axis1Degrees).ShouldBe(85, 0.01);
        check.Max(m => m.To.Axis1Degrees).ShouldBe(95, 0.01);
    }

    [Fact]
    public void Among_the_users_own_tests_the_cable_check_is_ticked_again_for_every_start()
    {
        _view.Workout = GymWorkout.Own;
        _view.Picked.Add(GymTest.HomeMark);
        Tick();
        (_view.CablesNotTicked, _view.CanStart).ShouldBe((true, false));
        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.None);

        Asking();
        _view.Answer(true);
        Ends(GymEnd.Finished);
        Tick();

        _view.Picked.ShouldBe([GymTest.HomeMark], "the others stay picked");
        _view.CanStart.ShouldBeFalse();
        // The ready-made ones have it in them.
        _view.Workout = GymWorkout.Gentle;
        _view.CanStart.ShouldBeTrue();
    }

    [Theory]
    [InlineData(Axis.Axis1, 400, 180)]
    [InlineData(Axis.Axis1, 90, 45)]
    [InlineData(Axis.Axis2, -3, 0)]
    [InlineData(Axis.Axis2, 91, 45)]
    public void The_total_that_is_typed_for_an_axis_is_saved_as_half_each_way(Axis axis, int typed, int each)
    {
        _view.Refresh();

        _view.Turn(axis, typed);

        _view.Error.ShouldBeNull();
        _h.Settings.GetSlot(1).Gym.Range.ShouldBe(
            axis == Axis.Axis1 ? new GymRange(each, each, 5, 5) : new GymRange(5, 5, each, each));
        _view.Total(axis).ShouldBe(2 * each);
        _view.Total(axis == Axis.Axis1 ? Axis.Axis2 : Axis.Axis1).ShouldBe(10);
    }

    [Fact]
    public void The_risks_are_asked_at_every_start_and_cancel_starts_nothing()
    {
        Asking();
        _view.Answer(true);
        Ends(GymEnd.Finished);
        Tick();
        Pick(GymTest.HomeMark);

        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.Start);
        Session.GymRunning.ShouldBeFalse();
        _view.Close();
        // Pressed just as it was closed.
        _view.Agree();

        _view.Dialog.ShouldBe(GymDialog.None);
        Session.GymRunning.ShouldBeFalse();
    }

    [Fact]
    public void Without_a_cable_check_every_workout_begins_with_one()
    {
        Pick(GymTest.Axis1Sweep);
        Tick();

        _view.Press(GymAim.Workout);

        _view.Dialog.ShouldBe(GymDialog.Start, "there is no date to ask about");
        Asked.ShouldBe([GymTest.CableCheck, GymTest.Axis1Sweep]);
        _view.Plans.ShouldAllBe(p => p.CannotRun == null && p.Moves.Count > 0);
        _view.Agree();
        _view.Refusals.ShouldBeEmpty();
        SessionHarness.Until(() => _panel.ReadGym().Move > 0, "the check to move");
        _view.Stop();
        Ends(GymEnd.Stopped);
    }

    [Fact]
    public void The_gentle_workout_stays_within_45_and_90_degrees_of_a_wide_range()
    {
        Range(new GymRange(120, 120, 120, 120));
        Tick();

        _view.Press(GymAim.Workout);

        _view.Dialog.ShouldBe(GymDialog.Start);
        Asked.ShouldBe([GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep]);
        _view.Plans.SelectMany(p => p.Moves).ShouldAllBe(m => Math.Abs(m.To.Axis1Degrees - 90) <= 45.001
                                                            && Math.Abs(m.To.Axis2Degrees - 90) <= 90.001);
        _view.Plans.SelectMany(p => p.Moves).ShouldContain(m => Math.Abs(m.To.Axis2Degrees - 90) > 80);
        _view.Takes.ShouldBeLessThan(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void Loops_count_the_cable_check_once()
    {
        Pick(GymTest.Axis1Sweep);
        _view.Loops = 3;
        Tick();

        _view.Press(GymAim.Workout);

        _view.Takes.ShouldBe(_view.Plans[0].Expected + 3 * _view.Plans[1].Expected);
    }

    [Fact]
    public void A_mount_that_is_not_at_home_is_offered_the_way_there_and_the_workout_follows_by_itself()
    {
        // A check of the cables that is soon over, and time for it on a slow computer.
        Range(new GymRange(2, 0, 0, 0));
        Pick(GymTest.Axis1Sweep);
        Tick();
        Session.Command(layer => layer.MoveAxisTo(Axis.Axis1, 92));
        SessionHarness.Until(() => !Session.Mount.Layer.Slewing && Session.Mount.State.Read().Slew == SlewState.None
                                     && _panel.WhyNotGym(new GymRequest(_view.Page, [], 1, true, true)).All(r => r.Key != "GymMoving"), "the move to end");
        _view.Press(GymAim.Workout);
        _view.Refusals.ShouldHaveSingleItem().Key.ShouldBe("GymNotHome");
        (_view.Dialog, _view.CanGoToOrigin).ShouldBe((GymDialog.None, true));

        _view.Press(GymAim.Origin);
        _view.Dialog.ShouldBe(GymDialog.Start, "the risks are asked once, for both");
        (_view.HomeFirst, _view.Plans.Count).ShouldBe((true, 2));
        _view.Agree();
        _view.Refusals.ShouldBeEmpty();

        _view.Refresh();
        Ends(GymEnd.Finished, 180);
        Session.Mount.State.Read().Axis1.Degrees.ShouldBe(90, 0.1);
        _view.State.Results.Select(r => (r.Choice.Test, r.Outcome)).ShouldBe(
            [(GymTest.CableCheck, GymOutcome.Completed), (GymTest.Axis1Sweep, GymOutcome.Completed)]);
        // As after any other run.
        (_view.Ready, _view.Turned).ShouldBe((false, true));
    }

    [Fact]
    public void A_test_that_cannot_run_has_its_reason()
    {
        Range(new GymRange(0, 0, 5, 5));

        _view.Look();

        _view.Cannot.Keys.ShouldContain(GymTest.Axis1Sweep);
        _view.Cannot.Keys.ShouldNotContain(GymTest.Axis2Sweep);
    }

    [Fact]
    public void A_run_goes_on_when_the_tab_is_left_and_is_the_users_own_when_they_come_back()
    {
        Asking();

        _view.Gone();

        _keeper.Here(true).ShouldBeTrue("the browser still speaks for the run");
        var back = new GymTabViewModel(_panel, _keeper);
        back.Refresh();
        (back.Running, back.Mine, back.Turned).ShouldBe((true, true, true));
        // Not ended by the leaving: it does what is answered.
        back.Answer(true);
        Ends(GymEnd.Finished);
        _keeper.Here(true).ShouldBeFalse();
    }

    [Fact]
    public async Task The_browser_going_away_ends_a_run_whose_tab_was_left()
    {
        Asking();
        _view.Gone();

        await _browser.OnConnectionDownAsync(null!, CancellationToken.None);

        Ends(GymEnd.PageLeft);
    }

    [Fact]
    public async Task A_run_started_as_the_browser_goes_ends()
    {
        Checked();
        Pick(GymTest.HomeMark);
        Tick();
        _view.Press(GymAim.Workout);
        await _browser.OnConnectionDownAsync(null!, CancellationToken.None);

        _view.Agree();

        Ends(GymEnd.PageLeft);
    }

    [Fact]
    public void Another_page_going_away_does_not()
    {
        Asking();
        var keeper = new GymKeeper(new ConnectionWatch());
        var other = new GymTabViewModel(_panel, keeper);
        other.Refresh();
        (other.Running, other.Mine).ShouldBe((true, false));

        other.Gone();
        keeper.Dispose();

        _panel.ReadGym().Question.ShouldBe(GymQuestion.HomeMark);
        other.Escape();
        Ends(GymEnd.Stopped);
    }

    [Fact]
    public void A_page_that_has_gone_starts_nothing()
    {
        Checked();
        Pick(GymTest.HomeMark);
        Tick();
        _view.Press(GymAim.Workout);

        _view.Gone();
        _view.Agree();

        Session.GymRunning.ShouldBeFalse();
    }

    [Fact]
    public void Escape_closes_a_question_and_stops_nothing_when_there_is_no_run()
    {
        Tick();
        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.Start);
        var stops = Session.Stops;

        _view.Escape();

        _view.Dialog.ShouldBe(GymDialog.None);
        Session.Stops.ShouldBe(stops);
    }
}
