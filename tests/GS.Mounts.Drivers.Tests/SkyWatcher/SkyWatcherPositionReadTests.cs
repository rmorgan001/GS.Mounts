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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests.SkyWatcher;

/// <summary>How the driver reads positions: what it asks, what it falls back to, and when it will not move.</summary>
public sealed class SkyWatcherPositionReadTests : IDisposable
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    private readonly MountClock _clock = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly MountLink _link;
    private readonly SkyWatcherDriver _driver = new();

    public SkyWatcherPositionReadTests()
    {
        _link = new MountLink(1, _mount, _clock, new NoLog(), new TransportClaims(), new MountLinkOptions());
        _link.Start();
    }

    public void Dispose()
    {
        _link.Dispose();
        _clock.Dispose();
    }

    private SkyWatcherDriver Started(bool advanced)
    {
        var settings = new JsonObject { ["advancedCommandSet"] = advanced, ["replyTimeoutMilliseconds"] = 100 };
        _driver.Attach(_link, new SlotSettings { Slot = 1, DriverId = "SkyWatcher", DriverSettings = settings }, _clock);
        _driver.Initialize(CancellationToken.None);
        _mount.Received.Clear();
        return _driver;
    }

    private async Task<PollResult?> Poll()
    {
        var poll = _driver.BuildPoll();
        _link.SubmitGroup([.. poll]);
        var responses = await Task.WhenAll(poll.Select(r => r.Done.Task));
        return responses.All(r => r.IsOk) ? _driver.ParsePoll(responses) : null;
    }

    // ---- Moves -------------------------------------------------------------------------------------------

    [Fact]
    public void An_advanced_goto_reads_both_axes_in_one_reply_and_only_once()
    {
        var driver = Started(advanced: true);

        driver.GoToSteps(Axis.Axis2, 1000);

        _mount.Commands(":X10F").Length.ShouldBe(1);
        _mount.Commands(":X10003").ShouldBeEmpty();
        _mount.Commands(":X20003").ShouldBeEmpty();
        _mount.Axis2.AdvancedTarget.ShouldBe(4000);
    }

    [Fact]
    public void An_advanced_move_by_steps_adds_to_the_axis_s_own_part_of_the_both_axes_reply()
    {
        var driver = Started(advanced: true);
        _mount.Axis1.Position = 0x800000 + 50_000;
        _mount.Axis2.Position = 0x800000 + 700;

        driver.MoveSteps(Axis.Axis2, 100);

        _mount.Axis2.AdvancedTarget.ShouldBe(800 * 4);
    }

    [Fact]
    public void A_refused_both_axes_read_falls_back_to_the_axis_s_own_read_made_twice()
    {
        var driver = Started(advanced: true);
        _mount.Override[":X1"] = "!0";

        driver.MoveSteps(Axis.Axis1, 100);

        _mount.Commands(":X10003").Length.ShouldBe(2);
        _mount.Axis1.AdvancedTarget.ShouldBe(400);
    }

    [Fact]
    public void Two_single_axis_reads_that_disagree_move_nothing()
    {
        var driver = Started(advanced: true);
        _mount.Override[":X1"] = "!0";
        _mount.OverrideAfter[":X10003"] = "=00989680"; // 2 500 000 steps, nowhere near the other read

        Should.Throw<MountException>(() => driver.MoveSteps(Axis.Axis1, 100));

        _mount.Commands(":X104").ShouldBeEmpty();
    }

    [Fact]
    public void A_both_axes_read_that_gets_no_answer_moves_nothing_and_tries_no_other_read()
    {
        var driver = Started(advanced: true);
        _mount.Silent.Add(":X10F");

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 1000));

        _mount.Commands(":X10003").ShouldBeEmpty();
        _mount.Commands(":X104").ShouldBeEmpty();
    }

    [Fact]
    public void A_goto_in_the_older_set_stops_the_axis_before_it_reads_where_it_starts_from()
    {
        var driver = Started(advanced: false);
        driver.SetAxisRate(Axis.Axis1, 1);
        _mount.Received.Clear();

        driver.GoToSteps(Axis.Axis1, 5000);

        _mount.Received.IndexOf(":K1").ShouldBeLessThan(_mount.Received.IndexOf(":j1"));
        _mount.Commands(":j1").Length.ShouldBe(2);
    }

    [Fact]
    public void A_goto_in_the_older_set_whose_two_reads_disagree_moves_nothing()
    {
        var driver = Started(advanced: false);
        _mount.Override[":j1"] = "=C0C62D"; // far from where the second read puts the axis

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 5000));

        _mount.Commands(":J1").ShouldBeEmpty();
    }

    // ---- The command set ---------------------------------------------------------------------------------

    [Fact]
    public void The_advanced_set_is_chosen_from_axis_1_s_firmware()
    {
        _mount.Axis2.VersionMajor = 2;

        Started(advanced: true).AdvancedInUse.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_that_refuses_the_both_axes_read_at_connect_is_run_on_the_older_set()
    {
        _mount.Refused.Add(":X10F");

        var driver = Started(advanced: true);

        driver.SupportsAdvancedCommandSet.ShouldBeTrue();
        driver.AdvancedInUse.ShouldBeFalse();
    }

    [Fact]
    public async Task Three_refused_polls_step_down_to_single_axis_reads_and_three_more_to_the_older_ones()
    {
        Started(advanced: true);
        _mount.Axis1.Position = 0x800000 + 2_256_000;
        _mount.Refused.Add(":X10F");
        for (var i = 0; i < 3; i++) (await Poll()).ShouldBeNull();
        _mount.Received.Clear();

        var single = await Poll();

        single.ShouldNotBeNull().Axis1.Degrees.ShouldBe(90, 1e-9);
        _mount.Received.ShouldBe([":X10003", ":X20003", ":X10001", ":X20001"]);

        _mount.Refused.Add(":X10003");
        for (var i = 0; i < 3; i++) (await Poll()).ShouldBeNull();
        _mount.Received.Clear();

        var older = await Poll();

        older.ShouldNotBeNull().Axis1.Degrees.ShouldBe(90, 1e-9);
        _mount.Received.ShouldBe([":j1", ":j2", ":f1", ":f2"]);
    }

    [Fact]
    public async Task Refusals_that_are_not_in_a_row_change_nothing()
    {
        Started(advanced: true);
        for (var i = 0; i < 4; i++)
        {
            _mount.Override[":X1"] = "!0";
            await Poll();
            await Poll();
        }
        _mount.Received.Clear();

        await Poll();

        _mount.Received[0].ShouldBe(":X10F00000000");
    }

    [Fact]
    public async Task A_poll_with_no_reply_at_all_does_not_step_the_command_set_down()
    {
        Started(advanced: true);
        _mount.Silent.Add(":X10F");
        for (var i = 0; i < 4; i++) await Poll();
        _mount.Silent.Clear();
        _mount.Received.Clear();

        await Poll();

        _mount.Received[0].ShouldBe(":X10F00000000");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Only_the_older_set_s_two_position_reads_are_a_pair(bool advanced, bool paired)
    {
        var driver = Started(advanced);

        driver.PositionsArePaired(driver.BuildPoll()).ShouldBe(paired);
    }

    // ---- Being sure of the mount over a failing line ------------------------------------------------------

    private async Task<MountResponse[]> Answers(IReadOnlyList<MountRequest> questions)
    {
        foreach (var question in questions) _link.Submit(question);
        return await Task.WhenAll(questions.Select(q => q.Done.Task));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_mount_is_at_rest_only_when_neither_axis_says_it_is_running(bool advanced)
    {
        IStopSafety safety = Started(advanced);

        safety.IsAtRest(await Answers(safety.BuildRestCheck())).ShouldBeTrue();
        _mount.Axis2.Running = true;
        safety.IsAtRest(await Answers(safety.BuildRestCheck())).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_mount_whose_axes_are_no_longer_energised_or_read_zero_has_lost_power(bool advanced)
    {
        IStopSafety safety = Started(advanced);
        _mount.Axis1.Position = _mount.Axis2.Position = 0x800000 + 5000;
        safety.MountLost(await Answers(safety.BuildMountCheck())).ShouldBeNull();

        _mount.Axis2.Initialised = false;
        safety.MountLost(await Answers(safety.BuildMountCheck())).ShouldNotBeNull().ShouldContain("power");

        _mount.Axis2.Initialised = true;
        _mount.Axis1.Position = _mount.Axis2.Position = 0x800000;
        safety.MountLost(await Answers(safety.BuildMountCheck())).ShouldNotBeNull().ShouldContain("power");
    }

    [Fact]
    public async Task A_check_of_the_mount_asks_for_positions_the_usual_way_again()
    {
        IStopSafety safety = Started(advanced: true);
        _mount.Refused.Add(":X10F");
        for (var i = 0; i < 4; i++) await Poll();
        _mount.Refused.Clear();

        await Answers(safety.BuildMountCheck());
        _mount.Received.Clear();
        await Poll();

        _mount.Received[0].ShouldBe(":X10F00000000");
    }

    // ---- A start whose reply is lost ----------------------------------------------------------------------

    [Fact]
    public void A_start_in_the_older_set_whose_reply_is_lost_is_confirmed_from_the_status_and_not_sent_again()
    {
        var driver = Started(advanced: false);
        _mount.LostReply.Add(":J1");

        driver.GoToSteps(Axis.Axis1, 5000);

        _mount.Commands(":J1").Length.ShouldBe(1);
        _mount.Axis1.Running.ShouldBeTrue();
    }

    // An axis already tracking runs whether or not it took the goto, so its status confirms nothing.
    [Fact]
    public void An_advanced_goto_whose_reply_is_lost_is_asked_for_again()
    {
        var driver = Started(advanced: true);
        _mount.LostReply.Add(":X104");

        driver.GoToSteps(Axis.Axis1, 5000);

        _mount.Commands(":X104").Length.ShouldBe(2);
        _mount.Axis1.AdvancedTarget.ShouldBe(20_000);
    }

    [Fact]
    public void A_start_in_the_older_set_that_never_arrived_fails_and_is_not_sent_again()
    {
        var driver = Started(advanced: false);
        _mount.Dropped.Add(":J1");

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 5000));

        _mount.Commands(":J1").Length.ShouldBe(1);
    }

    // The target is a place, so asking for it twice asks for nothing more.
    [Fact]
    public void An_advanced_goto_that_never_arrived_is_sent_once_more()
    {
        var driver = Started(advanced: true);
        _mount.Dropped.Add(":X104");

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 5000));

        _mount.Commands(":X104").Length.ShouldBe(2);
    }

    [Fact]
    public void A_refused_start_is_a_failure_whatever_the_axis_is_doing()
    {
        var driver = Started(advanced: false);
        _mount.Override[":J1"] = "!2";

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 5000)).Status.ShouldBe(ReplyStatus.DeviceError);
    }

    [Theory]
    [InlineData(TransportKind.Serial, true, 100)]
    [InlineData(TransportKind.Udp, true, 150)]
    [InlineData(TransportKind.Serial, false, null)]
    public void The_shortened_wait_for_reads_suits_the_connection_and_can_be_switched_off(
        TransportKind kind, bool adaptive, int? floor)
    {
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher", Transport = new TransportSettings { Kind = kind },
            DriverSettings = new JsonObject { ["adaptiveReplyTimeout"] = adaptive }
        };

        var device = new SkyWatcherDriverFactory().Create(slot, _clock, null!);

        device.ReplyWaitFloor.ShouldBe(floor is { } ms ? TimeSpan.FromMilliseconds(ms) : null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_line_that_stops_answering_polls_is_recovered_with_the_mount_confirmed_at_rest(bool advanced)
    {
        var mount = new FakeSkyWatcher();
        var driver = new SkyWatcherDriver();
        var states = new System.Collections.Concurrent.ConcurrentQueue<LinkState>();
        using var link = new MountLink(2, mount, _clock, new NoLog(), new TransportClaims(), new MountLinkOptions
        {
            FaultAfter = 2, EmergencyStop = driver.EmergencyStopAll, Safety = driver
        });
        link.StateChanged += (_, state) => states.Enqueue(state);
        link.Start();
        driver.Attach(link, new SlotSettings
        {
            Slot = 2, DriverId = "SkyWatcher",
            DriverSettings = new JsonObject { ["advancedCommandSet"] = advanced, ["replyTimeoutMilliseconds"] = 50 }
        }, _clock);
        driver.Initialize(CancellationToken.None);
        mount.Axis1.Position = 0x800000 + 5000;
        driver.SetAxisRate(Axis.Axis1, 0.5);
        mount.Axis1.Running.ShouldBeTrue();
        var silent = advanced ? ":X10F" : ":j";
        mount.Silent.Add(silent);

        for (var i = 0; i < 2; i++) link.Submit(driver.BuildPoll()[0]);
        SpinWait.SpinUntil(() => states.Contains(LinkState.SerialFault), TimeSpan.FromSeconds(30)).ShouldBeTrue();
        SpinWait.SpinUntil(() => !mount.Axis1.Running, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        mount.Silent.Clear();

        SpinWait.SpinUntil(() => link.State == LinkState.Connected, TimeSpan.FromSeconds(30)).ShouldBeTrue();
    }
}
