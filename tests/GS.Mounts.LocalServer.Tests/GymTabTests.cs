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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the Gym tab asks for and when, over a session on the simulator.</summary>
public sealed class GymTabTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly IMountPanel _panel;
    private readonly GymTabViewModel _view;

    public GymTabTests()
    {
        _h.Configure(1, s => s with { ShowGymTab = true, Gym = new GymSettings { Range = new GymRange(5, 5, 5, 5) } });
        _panel = new MountPanel(Session, _h.Settings, new PulseHistory(), monitor: _h.Monitor);
        Session.Connect(MountPanel.Client);
        _view = new GymTabViewModel(_panel);
    }

    private void Range(GymRange range) => _h.Settings.UpdateSlot(1, s => s with { Gym = s.Gym with { Range = range } });

    public void Dispose() => _h.Dispose();

    private MountSession Session => _h.Session(1);

    private void Tick() => Array.Fill(_view.Ticked, true);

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
    }

    private IEnumerable<GymTest> Asked => _view.Plans.Select(p => p.Choice.Test);

    private void Asking()
    {
        if (_view.State.CablesCheckedUtc is null) Checked();
        Pick(GymTest.HomeMark);
        Tick();
        _view.Press(GymAim.Workout);
        _view.NothingChanged();
        _view.Agree();
        _view.Refusals.Select(r => r.ToString()).ShouldBeEmpty();
        SessionHarness.Until(() => _panel.ReadGym().Question == GymQuestion.HomeMark, "the question");
        _view.Refresh();
    }

    private void Ends(GymEnd how)
    {
        SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end");
        _view.Refresh();
        _view.State.End.ShouldBe(how);
    }

    [Fact]
    public void Start_stays_off_until_the_five_ticks_are_made_and_they_are_cleared_after_a_run()
    {
        Checked();
        for (var i = 0; i < 5; i++)
        {
            _view.CanStart.ShouldBeFalse($"{i} ticks");
            _view.Press(GymAim.Workout);
            _view.Dialog.ShouldBe(GymDialog.None);
            _view.Ticked[i] = true;
        }
        _view.CanStart.ShouldBeTrue();

        Asking();
        _view.CanStart.ShouldBeFalse();
        _view.Answer(true);
        Ends(GymEnd.Finished);

        _view.Ticked.ShouldAllBe(t => !t);
        _view.CanStart.ShouldBeFalse();
    }

    [Fact]
    public void The_risks_are_asked_at_every_start_and_cancel_starts_nothing()
    {
        Asking();
        _view.Answer(true);
        Ends(GymEnd.Finished);
        Tick();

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
    public void After_a_connection_it_is_asked_whether_anything_changed_and_no_change_goes_on()
    {
        Checked();
        Pick(GymTest.Axis1Sweep);
        Tick();
        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.Changed);

        _view.NothingChanged();

        _view.Dialog.ShouldBe(GymDialog.Start);
        Asked.ShouldBe([GymTest.Axis1Sweep]);
        _view.Close();
        // It is asked once for a connection.
        _view.Press(GymAim.Workout);
        _view.Dialog.ShouldBe(GymDialog.Start);
    }

    [Fact]
    public void Check_again_goes_over_all_of_it_though_it_was_clear()
    {
        Checked();
        Pick(GymTest.Axis1Sweep);
        Tick();
        _view.Press(GymAim.Workout);

        _view.CheckAgain();

        Asked.ShouldBe([GymTest.CableCheck, GymTest.Axis1Sweep]);
        _view.Plans[0].Moves.ShouldNotBeEmpty();
        // And so does the button for it, when the question was answered long ago.
        _view.Close();
        _panel.GymCablesUnchanged();
        _view.Press(GymAim.Cables);
        Asked.ShouldBe([GymTest.CableCheck]);
        _view.Plans[0].Moves.ShouldNotBeEmpty();
    }

    [Fact]
    public void Another_range_is_saved_once_its_cables_are_checked()
    {
        // A narrow one, which takes a few hops.
        Range(new GymRange(5, 5, 0, 0));
        Checked();
        _panel.GymCablesUnchanged();
        _view.Refresh();
        _view.RangeChanged.ShouldBeFalse();
        _view.Wanted[0] = 6;
        _view.RangeChanged.ShouldBeTrue();
        Tick();
        _view.Press(GymAim.Range);
        _view.Agree();
        _view.Refusals.ShouldBeEmpty();
        _h.Settings.GetSlot(1).Gym.Range.Axis1Minus.ShouldBe(5, "not before it is checked");

        SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the check to end", 120);

        _view.Refresh();
        _view.State.End.ShouldBe(GymEnd.Finished);
        _h.Settings.GetSlot(1).Gym.Range.ShouldBe(new GymRange(6, 5, 0, 0));
        (_view.Wanted[0], _view.RangeChanged).ShouldBe((6, false));
    }

    [Fact]
    public void The_gentle_workout_stays_within_30_degrees_of_a_wide_range()
    {
        Range(new GymRange(60, 60, 60, 60));
        Tick();

        _view.Press(GymAim.Workout);

        _view.Dialog.ShouldBe(GymDialog.Start);
        Asked.ShouldBe([GymTest.CableCheck, GymTest.Axis1Sweep, GymTest.Axis2Sweep]);
        _view.Plans.SelectMany(p => p.Moves).ShouldAllBe(m => Math.Abs(m.To.Axis1Degrees - 90) <= 30.001
                                                            && Math.Abs(m.To.Axis2Degrees - 90) <= 30.001);
        _view.Plans.SelectMany(p => p.Moves).ShouldAllBe(m => m.Way == GymWay.Gentle);
    }

    [Fact]
    public void Loops_count_the_cable_check_once()
    {
        Pick(GymTest.Axis1Sweep);
        _view.Loops = 3;
        Tick();

        _view.Press(GymAim.Workout);

        _view.Takes.ShouldBe(_view.Plans[0].Expected + 3 * _view.Plans[1].Expected);
        var (axis1, axis2) = _view.Turns;
        axis1.ShouldBeGreaterThan(0);
        axis2.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_mount_outside_the_range_is_offered_the_way_to_where_a_run_starts()
    {
        Range(new GymRange(5, 1, 5, 5));
        Checked();
        Pick(GymTest.Axis1Sweep);
        Tick();
        Session.Command(layer => layer.MoveAxisTo(Axis.Axis1, 92));
        SessionHarness.Until(() => !Session.Mount.Layer.Slewing && Session.Mount.State.Read().Slew == SlewState.None
                                     && _panel.WhyNotGym(new GymRequest(_view.Page, [], 1, new(true, true, true, true, true), true)).All(r => r.Key != "GymMoving"), "the move to end");
        _view.Press(GymAim.Workout);
        _view.NothingChanged();
        _view.Refusals.ShouldHaveSingleItem().Key.ShouldBe("GymOutsideRange");
        (_view.Dialog, _view.CanGoToOrigin).ShouldBe((GymDialog.None, true));

        _view.Press(GymAim.Origin);
        _view.Dialog.ShouldBe(GymDialog.Start, "the risks are asked for this too");
        _view.Agree();
        _view.Refusals.ShouldBeEmpty();

        Ends(GymEnd.Finished);
        Session.Mount.State.Read().Axis1.Degrees.ShouldBe(90, 0.1);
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
    public void The_page_going_away_ends_its_run()
    {
        Asking();

        _view.Gone();

        Ends(GymEnd.PageLeft);
    }

    [Fact]
    public void Another_page_going_away_does_not()
    {
        Asking();
        var other = new GymTabViewModel(_panel);
        other.Refresh();
        (other.Running, other.Mine).ShouldBe((true, false));

        other.Gone();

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
        _view.NothingChanged();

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
