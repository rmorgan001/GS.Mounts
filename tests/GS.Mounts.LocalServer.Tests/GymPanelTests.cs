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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a page can ask of Gym. The rules are the service's, and are tested with it.</summary>
public sealed class GymPanelTests : IDisposable
{
    private static readonly Guid Page = Guid.NewGuid();

    private readonly SessionHarness _h = new();

    public GymPanelTests()
    {
        _h.Configure(1, s => s with { ShowGymTab = true });
        // The cables were checked at some earlier time: without that every other test is skipped.
        var area = new GymArea();
        for (var axis1 = -5; axis1 <= 5; axis1++) area.Swept(axis1, -5, 5);
        new GymFiles(_h.GymFolder, 1).Save(new GymCableRecord(DateTime.UtcNow, new(90, 90), AlignmentMode.GermanPolar,
            false, new(90, 90), area.Lines()));
    }

    public void Dispose() => _h.Dispose();

    private MountSession Session => _h.Session(1);

    private IMountPanel Panel(long client = MountPanel.Client) =>
        new MountPanel(Session, _h.Settings, new PulseHistory(), monitor: _h.Monitor, client: client);

    // Asks at home whether the marks line up, and waits there.
    private static GymRequest Want(bool agreed = true) => new(Page, [new GymChoice(GymTest.HomeMark)], 1,
        true, agreed);

    private void Asking()
    {
        Session.Connect(MountPanel.Client);
        Panel().StartGym(Want()).Select(r => $"{r}").ShouldBeEmpty();
        SessionHarness.Until(() => Panel().ReadGym().Question == GymQuestion.HomeMark, "the question");
    }

    private void Ends(GymEnd how)
    {
        SessionHarness.Until(() => Session.Gym.Finished.IsCompleted, "the run to end");
        Panel().ReadGym().End.ShouldBe(how);
    }

    private List<string> Logged() => [.. _h.Monitor.Records
        .Where(r => r is { Device: MonitorDevice.Ui, Category: MonitorCategory.Interface, Type: MonitorType.Information })
        .Select(r => r.Message)];

    private static readonly GymSpot Spot = new(Axis.Axis1, 5, 1, DateTime.UnixEpoch, null);

    [Fact]
    public void Each_gym_action_is_in_the_log_as_a_ui_action()
    {
        var panel = Panel();
        panel.SaveGymRange(new GymRange(5, 5, 5, 4));
        Asking();

        panel.MarkGymSpot();
        panel.GymHere(Page, true);
        panel.AnswerGym(true);
        Ends(GymEnd.Finished);
        panel.StartNewGymMap();
        panel.RemoveGymSpot(Spot);
        panel.GymClutchReleased();
        panel.GymLeft(Page);
        panel.StopGym();
        // Refused, and asked for all the same.
        panel.StartGym(Want(agreed: false)).ShouldNotBeEmpty();

        // And not that the page is there, which is said once a second.
        Logged().ShouldBe(["SaveGymRange|5|5|5|4", "StartGym|HomeMark Gentle|1", "MarkGymSpot", "AnswerGym|Yes",
            "StartNewGymMap", "RemoveGymSpot", "GymClutchReleased", "GymLeft", "StopGym", "StartGym|HomeMark Gentle|1"]);
    }

    [Fact]
    public void The_page_that_started_a_run_ends_it_by_leaving()
    {
        Asking();

        Panel().GymLeft(Guid.NewGuid());
        Panel().ReadGym().Question.ShouldBe(GymQuestion.HomeMark);
        Panel().GymLeft(Page);

        Ends(GymEnd.PageLeft);
    }

    [Fact]
    public void A_page_that_says_it_is_hidden_does_not_hold_up_its_run()
    {
        _h.Configure(1, s => s with { ShowGymTab = true, Gym = new GymSettings { RestSeconds = 0 } });
        Session.Connect(MountPanel.Client);
        var panel = Panel();
        panel.StartGym(Want() with { Loops = 2 }).ShouldBeEmpty();
        SessionHarness.Until(() => panel.ReadGym().Question == GymQuestion.HomeMark, "the question");

        panel.GymHere(Page, false);
        panel.AnswerGym(true);

        SessionHarness.Until(() => panel.ReadGym() is { Loop: 2, Question: GymQuestion.HomeMark }, "the question again");
        panel.AnswerGym(true);
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void A_spot_marked_while_an_axis_turns_is_on_the_map()
    {
        Session.Connect(MountPanel.Client);
        var panel = Panel();
        // Marked again and again until the run has seen an axis turn, and done once more if it was over before that.
        SessionHarness.Until(() =>
        {
            if (!Session.GymRunning) panel.StartGym(Want() with { Tests = [new GymChoice(GymTest.Axis1Sweep)] });
            panel.MarkGymSpot();
            // The map is kept as the run ends.
            if (panel.ReadGym().Move >= 3) panel.StopGym();
            return new GymFiles(_h.GymFolder, 1).Map().Marks.Count > 0;
        }, "a mark", 120);
    }

    [Fact]
    public void The_phone_cannot_start_a_run_but_its_stop_ends_one()
    {
        var phone = Panel(MountPanel.PhoneClient);
        Session.Connect(MountPanel.Client);
        Should.Throw<NotSupportedException>(() => phone.StartGym(Want()));
        Session.GymRunning.ShouldBeFalse();

        Asking();
        Should.Throw<NotSupportedException>(() => phone.AnswerGym(true));
        Should.Throw<NotSupportedException>(() => phone.SaveGymRange(GymRange.Start));
        Should.Throw<NotSupportedException>(() => phone.StartNewGymMap());
        Should.Throw<NotSupportedException>(() => phone.RemoveGymSpot(Spot));
        Panel().ReadGym().Question.ShouldBe(GymQuestion.HomeMark);

        phone.StopGym();

        Ends(GymEnd.Stopped);
    }

    [Fact]
    public void Stop_works_when_the_mount_is_not_connected()
    {
        Panel().StopGym();

        Panel().ReadGym().Phase.ShouldBe(GymPhase.Idle);
        Panel().PreviewGym(Want()).ShouldBeEmpty();
    }

    [Fact]
    public void The_tab_is_for_the_page_and_not_for_the_phone()
    {
        Panel().Read().Choices.ShouldNotBeNull().ShowGymTab.ShouldBeTrue();
        Panel(MountPanel.PhoneClient).Read().Choices.ShouldNotBeNull().ShowGymTab.ShouldBeFalse();

        _h.Configure(1, s => s with { ShowGymTab = false });
        Panel().Read().Choices.ShouldNotBeNull().ShowGymTab.ShouldBeFalse();
    }

    [Fact]
    public void A_new_gear_map_is_empty_and_is_refused_while_a_run_keeps_the_old_one()
    {
        var used = new GearMap();
        used.Turned(Axis.Axis1, 10, 20);
        var files = new GymFiles(_h.GymFolder, 1);
        files.Save(used);
        Asking();
        Should.Throw<InvalidOperationException>(() => Panel().StartNewGymMap()).Message.ShouldBe("Gym is running");
        Should.Throw<InvalidOperationException>(() => Panel().RemoveGymSpot(Spot)).Message.ShouldBe("Gym is running");
        Panel().AnswerGym(true);
        Ends(GymEnd.Finished);
        new GymFiles(_h.GymFolder, 1).Map().Times(Axis.Axis1, 15).ShouldBe(1);

        Panel().StartNewGymMap();

        new GymFiles(_h.GymFolder, 1).Map().Times(Axis.Axis1, 15).ShouldBe(0);
    }

    // ---- When the gear map may no longer line up -----------------------------------------------------------

    private GymMapDoubt Doubt => Panel().ReadGymMap().Doubt;

    // Used in an earlier session. The connection is not parked, so that alone puts it in doubt: a new map is begun on
    // it, and what comes after is then the only reason there can be.
    private void Mapped()
    {
        var map = new GearMap();
        map.Turned(Axis.Axis1, 90, 95);
        new GymFiles(_h.GymFolder, 1).Save(map);
        Session.Connect(MountPanel.Client);
        SessionHarness.Until(() => Doubt == GymMapDoubt.NotParked, "the connection to put it in doubt");
        Session.Gym.NewMap();
        Panel().StartGym(Want() with { Tests = [new GymChoice(GymTest.Axis1Sweep)], Within = new GymRange(3, 3, 0, 0) })
            .Select(r => $"{r}").ShouldBeEmpty();
        Ends(GymEnd.Finished);
        Used.ShouldBeGreaterThan(0);
        Doubt.ShouldBe(GymMapDoubt.None);
    }

    private int Used => Panel().ReadGymMap().Axis1.Times.Sum();

    [Fact]
    public void After_a_position_jump_the_map_says_it_may_not_line_up_and_keeps_what_it_has()
    {
        Mapped();
        var used = Used;

        _h.Simulator.Controller(1).LosePower();

        SessionHarness.Until(() => Doubt == GymMapDoubt.Jumped, "the jump to put it in doubt");
        Used.ShouldBe(used);
        Panel().StartNewGymMap();
        Doubt.ShouldBe(GymMapDoubt.None);
        Used.ShouldBe(0);
    }

    [Fact]
    public void A_sync_of_more_than_a_degree_puts_it_in_doubt_and_so_do_small_ones_that_add_up()
    {
        Mapped();
        void Sync(double degrees) => Session.Command(layer =>
        {
            var at = Session.Mount.State.Current.RaDec;
            layer.SyncToCoordinates(at with { DeclinationDegrees = at.DeclinationDegrees - degrees });
        });

        // Otherwise a sync to coordinates is refused.
        Session.Command(layer => layer.Tracking = true);
        Sync(0.6);
        Sync(0.6);
        SessionHarness.Until(() => Doubt == GymMapDoubt.Synced, "the syncs to put it in doubt");
        // Said where the risks are agreed to, and not asked about.
        SessionHarness.Until(() => Panel().ReadGym().CablesMoved == GymMapDoubt.Synced, "it to be said of the cables too");
        // They are told of in order, so that the first would have been told of by now as well.
        _h.Monitor.Records.Count(r => r.Message.EndsWith("line up|Synced", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void A_clutch_that_the_user_says_was_released_puts_it_in_doubt()
    {
        Mapped();

        Panel().GymClutchReleased();

        Doubt.ShouldBe(GymMapDoubt.Clutch);
    }

    [Fact]
    public void A_run_over_a_session_is_read_by_the_page_with_its_map_chart_and_results()
    {
        Mapped();

        var map = Panel().ReadGymMap();
        map.Axis1.Times.Count(t => t > 0).ShouldBe(6);
        map.Axis1.InReach.ShouldNotBeNull().Count(r => r).ShouldBeGreaterThan(6);
        Panel().ReadGymTrace().Count.ShouldBeGreaterThan(1);
        Panel().ReadGymRuns().ShouldHaveSingleItem().Tests.ShouldHaveSingleItem().Figures["Axis1Used"].ShouldBe(6);
    }

    // The driver's count, through the session: the fake's encoders stand still, whatever the motors count.
    [Theory]
    [InlineData("0F7000", true)]
    [InlineData("0E6000", false)]
    public void A_mount_says_what_its_encoders_read_if_it_has_them(string capabilities, bool has)
    {
        var fake = new FakeSkyWatcher();
        (fake.Axis1.Capabilities, fake.Axis2.Capabilities) = (capabilities, capabilities);
        using var h = new SessionHarness(new FakeSkyWatcherFactory(fake));
        h.Settings.Save(SessionHarness.Simulated(4) with { DriverId = "SkyWatcher" });
        h.Slots[4].Connect(MountPanel.Client);
        var mount = new SessionGymMount(h.Slots[4], h.Services);
        mount.ReadEncoders().ShouldBeNull("it is not held for a run");
        using var hold = mount.Hold();

        var read = mount.ReadEncoders();

        if (!has)
        {
            read.ShouldBeNull();
            return;
        }
        var degrees = 12345 * 360.0 / ((Core.Actuators.IAxisActuator)h.Slots[4].Mount.Driver).StepsPerRevolution(Axis.Axis1);
        read.ShouldNotBeNull().Encoders.Axis1Degrees.ShouldBe(degrees, 1e-9);
        read.Value.Counts.Axis1Degrees.ShouldBe(h.Slots[4].Mount.State.Current.Axis1.Degrees, 0.01);
    }
}
