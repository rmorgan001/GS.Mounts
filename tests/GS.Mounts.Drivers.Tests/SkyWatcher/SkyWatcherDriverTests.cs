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
using System.Text;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests.SkyWatcher;

/// <summary>The Sky-Watcher driver talking to a fake controller through a real link.</summary>
public sealed class SkyWatcherDriverTests : IDisposable
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    /// <summary>
    /// The driver's clock in the tests of pulses made by goto, by which it times how long a goto may take. Its time
    /// passes only as the driver asks for it, half a millisecond for each asking, and when a test moves it. So the
    /// driver's limit cannot run out because the computer was slow to run the test; a test that wants it passed says
    /// so; and a driver left asking still gives up in the end.
    /// </summary>
    private sealed class AskedClock : IMountClock
    {
        private long _now;
        private long _askings;

        public long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <summary>How often the driver has asked the time.</summary>
        public long Askings => Interlocked.Read(ref _askings);

        // Counted before the time is read: an asking counted after the clock was moved has seen it moved.
        public long GetTimestamp()
        {
            Interlocked.Increment(ref _askings);
            return Interlocked.Add(ref _now, TimeSpan.TicksPerMillisecond / 2);
        }

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp) =>
            TimeSpan.FromTicks(endingTimestamp - startingTimestamp);

        public DateTime ToUtc(long timestamp) => DateTime.UnixEpoch.AddTicks(timestamp);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _now, by.Ticks);
    }

    // How long anything that should happen is waited for: long, so that a busy computer is not taken for a fault.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly MountClock _clock = new();
    private readonly AskedClock _gotoClock = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly MountLink _link;
    private readonly SkyWatcherDriver _driver = new();

    public SkyWatcherDriverTests()
    {
        _link = new MountLink(1, _mount, _clock, new NoLog(), new TransportClaims(), new MountLinkOptions());
        _link.Start();
    }

    public void Dispose()
    {
        _link.Dispose();
        _clock.Dispose();
    }

    private SkyWatcherDriver Started(Action<JsonObject>? settings = null, ObservingSite? site = null,
        IMountClock? clock = null)
    {
        var driverSettings = new JsonObject { ["advancedCommandSet"] = false };
        settings?.Invoke(driverSettings);
        var slot = new SlotSettings { Slot = 1, DriverId = "SkyWatcher", DriverSettings = driverSettings, Site = site };
        _driver.Attach(_link, slot, clock ?? _clock);
        _driver.Initialize(CancellationToken.None);
        return _driver;
    }

    [Fact]
    public void Initialising_reads_each_axis_and_energises_one_that_is_not()
    {
        var driver = Started();

        driver.StepsPerRevolution(Axis.Axis1).ShouldBe(9_024_000);
        driver.StepsPerRevolution(Axis.Axis2).ShouldBe(9_024_000);
        _mount.Commands(":e").ShouldBe([":e1", ":e2"]);
        _mount.Commands(":F").ShouldBe([":F1", ":F2"]);
        _mount.Axis1.Initialised.ShouldBeTrue();
    }

    [Fact]
    public void An_axis_that_is_already_energised_is_not_started_again()
    {
        _mount.Axis1.Initialised = true;
        _mount.Axis2.Initialised = true;

        Started();

        _mount.Commands(":F").ShouldBeEmpty();
    }

    [Fact]
    public void The_capabilities_say_whether_there_are_home_sensors_and_a_mount_without_them_answers_not_supported()
    {
        Started().HasHomeSensor.ShouldBeTrue();

        using var other = new SkyWatcherDriverTests();
        other._mount.Axis1.Unsupported = true;
        other._mount.Axis2.Unsupported = true;
        other.Started().HasHomeSensor.ShouldBeFalse();
    }

    [Fact]
    public void The_bootloader_command_is_refused_wherever_it_is_in_a_raw_command()
    {
        _driver.Refusal(":Q1\r").ShouldNotBeNull();
        _driver.Refusal(":j1\r:Q155AA\r").ShouldNotBeNull();

        _driver.Refusal(":q1010000\r").ShouldBeNull();
    }

    [Fact]
    public void The_mount_information_names_the_model_and_the_firmware()
    {
        var driver = Started();

        var information = driver.ReadMountInformation();

        information.Name.ShouldBe("EQ6-R");
        information.Version.ShouldBe("3.39");
        information.StepsAxis1.ShouldBe(9_024_000);
        information.FrequencyAxis1.ShouldBe(64_935);
        information.CanAdvancedCommandSet.ShouldBe(true);
        information.CanHomeSensor.ShouldBe(true);
    }

    [Fact]
    public void The_mount_information_gives_the_controller_s_voltage_as_the_mount_has_it_when_asked()
    {
        var driver = Started();
        _mount.Axis1.Voltage = 1234;
        _mount.Received.Clear();

        driver.ReadMountInformation().ControllerVoltage.ShouldBe(12.34);

        _mount.Commands(":q").ShouldBe([":q1030000"]);
        _mount.Axis1.Voltage = 1180;
        driver.ReadMountInformation().ControllerVoltage.ShouldBe(11.8);
    }

    // !0 is a controller without the command; any other refusal says no more about the voltage.
    [Theory]
    [InlineData("!0")]
    [InlineData("!3")]
    [InlineData("=000000")]
    public void A_mount_that_gives_no_voltage_is_not_said_to_have_none(string reply)
    {
        var driver = Started();
        _mount.Override[":q1"] = reply;

        driver.ReadMountInformation().ControllerVoltage.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_low_voltage_the_status_reports_is_remembered_until_the_next_connection(bool advanced)
    {
        var driver = Started(s => s["advancedCommandSet"] = advanced);
        driver.ReadMountInformation().LowVoltageError.ShouldBe(false);

        _mount.Axis2.LowVoltage = true;
        driver.GetAxisStatus(Axis.Axis2);
        _mount.Axis2.LowVoltage = false;
        driver.GetAxisStatus(Axis.Axis2);

        driver.ReadMountInformation().LowVoltageError.ShouldBe(true);
        driver.Initialize(CancellationToken.None);
        driver.ReadMountInformation().LowVoltageError.ShouldBe(false);
    }

    // The flag is seen once and the supply then reads well: the report ends, though the mount's information keeps it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_reported_low_supply_stands_until_the_voltage_reads_well(bool advanced)
    {
        var driver = Started(s => s["advancedCommandSet"] = advanced);
        _mount.Axis1.Voltage = 1250;
        driver.ReadSupply().ShouldBe(new SupplyReading(12.5, false));

        _mount.Axis1.LowVoltage = true;
        driver.GetAxisStatus(Axis.Axis1);
        _mount.Axis1.LowVoltage = false;
        driver.GetAxisStatus(Axis.Axis1);

        // Told once at least, whatever the voltage reads, so that a dip between two askings is heard of.
        driver.ReadSupply().ShouldBe(new SupplyReading(12.5, true));
        driver.ReadSupply().ShouldBe(new SupplyReading(12.5, false));
        driver.ReadMountInformation().LowVoltageError.ShouldBe(true);
    }

    // Nobody documents whether the controller's flag goes out: one that stays on must not keep the report standing.
    [Fact]
    public void A_flag_the_controller_keeps_up_does_not_outlast_a_supply_that_reads_well()
    {
        var driver = Started();
        _mount.Axis1.Voltage = 1250;
        _mount.Axis2.LowVoltage = true;

        driver.GetAxisStatus(Axis.Axis2);
        driver.ReadSupply().ReportedLow.ShouldBeTrue();
        driver.GetAxisStatus(Axis.Axis2);
        driver.ReadSupply().ReportedLow.ShouldBeFalse();
        driver.GetAxisStatus(Axis.Axis2);
        driver.ReadSupply().ReportedLow.ShouldBeFalse();

        // Gone out and come back, it is a new report.
        _mount.Axis2.LowVoltage = false;
        driver.GetAxisStatus(Axis.Axis2);
        driver.ReadSupply().ReportedLow.ShouldBeFalse();
        _mount.Axis2.LowVoltage = true;
        driver.GetAxisStatus(Axis.Axis2);
        driver.ReadSupply().ReportedLow.ShouldBeTrue();
    }

    [Fact]
    public void A_reported_low_supply_stands_while_the_voltage_reads_low_or_cannot_be_read()
    {
        var driver = Started();
        _mount.Axis1.Voltage = 1050;
        _mount.Axis1.LowVoltage = true;
        driver.GetAxisStatus(Axis.Axis1);
        _mount.Axis1.LowVoltage = false;

        driver.ReadSupply().ShouldBe(new SupplyReading(10.5, true));
        driver.ReadSupply().ShouldBe(new SupplyReading(10.5, true));
        // A controller that has given a voltage and now gives none has not said that the supply is good.
        _mount.Override[":q1"] = "!1";
        driver.ReadSupply().ShouldBe(new SupplyReading(null, true));
        // 11.0 V is the limit: under it is low.
        _mount.Axis1.Voltage = 1099;
        driver.ReadSupply().ReportedLow.ShouldBeTrue();
        _mount.Axis1.Voltage = 1100;
        driver.ReadSupply().ShouldBe(new SupplyReading(11.0, false));
    }

    // With no voltage to go by, the flag is all there is.
    [Fact]
    public void A_controller_that_gives_no_voltage_reports_low_until_its_flag_goes_out()
    {
        _mount.Axis1.Voltage = 0;
        var driver = Started();
        _mount.Axis1.LowVoltage = true;

        driver.GetAxisStatus(Axis.Axis1);
        driver.ReadSupply().ShouldBe(new SupplyReading(null, true));
        driver.GetAxisStatus(Axis.Axis1);
        driver.ReadSupply().ShouldBe(new SupplyReading(null, true));
        _mount.Axis1.LowVoltage = false;
        driver.GetAxisStatus(Axis.Axis1);
        driver.ReadSupply().ShouldBe(new SupplyReading(null, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_low_voltage_a_poll_reports_is_remembered(bool advanced)
    {
        var driver = Started(s => s["advancedCommandSet"] = advanced);
        _mount.Axis1.LowVoltage = true;
        var poll = driver.BuildPoll();
        _link.SubmitGroup([.. poll]);

        driver.ParsePoll(await Task.WhenAll(poll.Select(r => r.Done.Task)));

        driver.ReadMountInformation().LowVoltageError.ShouldBe(true);
    }

    [Fact]
    public void The_first_firmware_of_the_GT_mounts_is_given_the_right_steps_for_a_turn()
    {
        _mount.Axis1.Model = 0x80;
        _mount.Axis2.Model = 0x82;

        var driver = Started();

        driver.StepsPerRevolution(Axis.Axis1).ShouldBe(0x162B97);
        driver.StepsPerRevolution(Axis.Axis2).ShouldBe(0x205318);
    }

    [Fact]
    public void Steps_for_a_turn_that_the_owner_has_set_replace_the_mount_s()
    {
        var driver = Started(s => s["customStepsAxis1"] = 10_000_000);

        driver.StepsPerRevolution(Axis.Axis1).ShouldBe(10_000_000);
        driver.StepsPerRevolution(Axis.Axis2).ShouldBe(9_024_000);
    }

    [Fact]
    public async Task A_poll_reads_the_position_counters_from_their_zero_and_the_status()
    {
        var driver = Started();
        _mount.Axis1.Position = 0x800000 + 2_256_000;
        _mount.Axis2.Position = 0x800000 - 1_128_000;
        var poll = driver.BuildPoll();
        _link.SubmitGroup([.. poll]);

        var responses = await Task.WhenAll(poll.Select(r => r.Done.Task));
        var result = driver.ParsePoll(responses);

        result.Axis1.Steps.ShouldBe(2_256_000);
        result.Axis1.Degrees.ShouldBe(90, 1e-9);
        result.Axis2.Degrees.ShouldBe(-45, 1e-9);
        result.Axis1.Status.FullStop.ShouldBeTrue();
    }

    [Fact]
    public void A_goto_is_a_mode_an_increment_a_break_and_a_start_in_the_direction_of_the_target()
    {
        var driver = Started();
        _mount.Received.Clear();

        driver.GoToSteps(Axis.Axis1, 1000);

        // Short, so low-speed goto (mode 2), forward (0).
        _mount.Received.ShouldBe([":f1", ":j1", ":j1", ":G120", ":H1E80300", ":M1AC0D00", ":J1"]);
        _mount.Axis1.Running.ShouldBeTrue();
    }

    [Fact]
    public void A_long_goto_backwards_runs_at_high_speed_and_in_the_southern_hemisphere_turns_the_other_way_round()
    {
        // The site is in the south.
        var driver = Started(site: new ObservingSite(-33.9, 151.2, 0));

        driver.GoToSteps(Axis.Axis2, -4_000_000);

        // High-speed goto (0), backward (1) plus 2 for the southern hemisphere.
        _mount.Commands(":G2").ShouldBe([":G203"]);
    }

    [Fact]
    public void A_goto_that_is_already_there_only_looks()
    {
        var driver = Started();
        _mount.Received.Clear();

        driver.GoToSteps(Axis.Axis1, 0);

        _mount.Received.ShouldBe([":f1", ":j1", ":j1"]);
    }

    [Fact]
    public void Moving_by_steps_goes_to_that_increment_with_no_break()
    {
        var driver = Started();

        driver.MoveSteps(Axis.Axis1, -500);

        _mount.Commands(":G1").ShouldBe([":G121"]);
        _mount.Axis1.Increment.ShouldBe(500);
        _mount.Axis1.Break.ShouldBe(0);
    }

    [Fact]
    public void A_goto_stops_an_axis_that_is_running_first()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 1);
        _mount.Received.Clear();

        driver.GoToSteps(Axis.Axis1, 5000);

        var commands = _mount.Received;
        commands.IndexOf(":K1").ShouldBeLessThan(commands.IndexOf(":G120"));
    }

    [Fact]
    public void A_sidereal_rate_is_low_speed_forward_with_the_step_period_the_timer_gives()
    {
        var driver = Started();

        driver.SetAxisRate(Axis.Axis1, 15.0410671787 / 3600);

        _mount.Axis1.Mode.ShouldBe(1);
        _mount.Axis1.Direction.ShouldBe(0);
        _mount.Axis1.Running.ShouldBeTrue();
        // Ticks a second over steps a second: 64935 / (9024000 / 86164.09065) is about 620.
        _mount.Axis1.Speed.ShouldBeInRange(615, 625);
    }

    [Fact]
    public void A_new_rate_in_the_same_direction_is_only_a_new_period()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Received.Clear();

        driver.SetAxisRate(Axis.Axis1, 0.0045);

        _mount.Received.Where(c => c[1] is 'G' or 'J' or 'K' or 'L').ShouldBeEmpty();
        _mount.Commands(":I").Length.ShouldBe(1);
    }

    [Fact]
    public void A_fast_rate_is_high_speed_and_a_reversal_stops_the_axis_first()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Received.Clear();

        driver.SetAxisRate(Axis.Axis1, -2);

        _mount.Axis1.Mode.ShouldBe(3);
        _mount.Axis1.Direction.ShouldBe(1);
        _mount.Received.IndexOf(":K1").ShouldBeLessThan(_mount.Received.IndexOf(":G131"));
    }

    [Fact]
    public void A_rate_too_slow_to_turn_the_motor_stops_it()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);

        driver.SetAxisRate(Axis.Axis1, 0);

        _mount.Axis1.Running.ShouldBeFalse();
    }

    [Fact]
    public void Stops_go_straight_to_the_mount_and_both_axes_are_stopped_at_once_in_an_emergency()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        driver.SetAxisRate(Axis.Axis2, 0.004);
        _mount.Received.Clear();

        driver.EmergencyStopAll();
        SpinWait.SpinUntil(() => _mount.Commands(":L").Length == 2, Patience).ShouldBeTrue();

        _mount.Axis1.Running.ShouldBeFalse();
        _mount.Axis2.Running.ShouldBeFalse();

        driver.SetAxisRate(Axis.Axis1, 0.004);
        driver.Stop(Axis.Axis1, instant: false);
        SpinWait.SpinUntil(() => _mount.Commands(":K").Length > 0, Patience).ShouldBeTrue();
    }

    [Fact]
    public void Redefining_the_position_writes_it_from_the_zero()
    {
        var driver = Started();

        driver.SetAxisPosition(Axis.Axis1, 1000);

        _mount.Axis1.Position.ShouldBe(0x800000 + 1000);
    }

    [Fact]
    public void A_pulse_on_an_axis_that_is_tracking_is_a_new_period_and_the_restore_puts_the_tracking_period_back()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 15.0410671787 / 3600);
        _mount.Received.Clear();

        var start = driver.PulseStart(Axis.Axis1, 0.5 * 15.0410671787 / 3600);
        start.ShouldNotBeEmpty();
        SpinWait.SpinUntil(() => start.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        var faster = _mount.Axis1.Speed;
        var restore = driver.PulseRestore(Axis.Axis1, 15.0410671787 / 3600);
        SpinWait.SpinUntil(() => restore.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();

        start.Count.ShouldBe(1);
        _mount.Received.Where(c => c[1] is 'G' or 'J').ShouldBeEmpty();
        faster.ShouldBeLessThan(_mount.Axis1.Speed);
    }

    [Fact]
    public void A_pulse_on_an_axis_that_is_stopped_is_a_start()
    {
        var driver = Started();
        _mount.Received.Clear();

        var start = driver.PulseStart(Axis.Axis2, 0.5 * 15.0410671787 / 3600);
        SpinWait.SpinUntil(() => start.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();

        _mount.Received.Select(c => c[..2]).ShouldBe([":G", ":I", ":J"]);
        _mount.Axis2.Running.ShouldBeTrue();
    }

    [Fact]
    public void The_snap_ports_are_the_two_axes_O_commands()
    {
        var driver = Started();

        driver.SetSnapPort(1, true);
        driver.SetSnapPort(2, true);
        driver.SetSnapPort(2, false);

        _mount.Commands(":O").ShouldBe([":O11", ":O21", ":O20"]);
        Should.Throw<ArgumentOutOfRangeException>(() => driver.SetSnapPort(3, true));
    }

    [Fact]
    public void The_home_sensor_reads_which_way_it_lies_or_where_it_tripped()
    {
        var driver = Started();
        _mount.Override[":q1"] = "=000000";
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.AheadOfAxis);
        _mount.Override[":q1"] = "=FFFFFF";
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.BehindAxis);
        _mount.Override[":q1"] = "=" + SkyWatcherProtocol.Hex24(0x800000 + 1234);

        var tripped = driver.ReadHomeSensor(Axis.Axis1);

        tripped.State.ShouldBe(HomeSensorState.Tripped);
        tripped.Steps.ShouldBe(1234);
    }

    [Fact]
    public void An_error_reply_is_an_exception_that_says_what_it_means()
    {
        var driver = Started();
        _mount.Override[":f1"] = "!4";

        Should.Throw<Abstractions.Drivers.MountException>(() => driver.GetAxisStatus(Axis.Axis1))
            .Message.ShouldContain("not energised");
    }

    private SkyWatcherDriver Advanced()
    {
        var driver = Started(s => s["advancedCommandSet"] = true);
        driver.AdvancedInUse.ShouldBeTrue();
        _mount.Received.Clear();
        return driver;
    }

    [Fact]
    public void The_advanced_set_is_used_when_the_firmware_has_it_and_not_when_it_is_old_or_the_owner_says_no()
    {
        using var old = new SkyWatcherDriverTests();
        old._mount.Axis1.VersionMajor = 2;
        old._mount.Axis2.VersionMajor = 2;
        old.Started(s => s["advancedCommandSet"] = true).AdvancedInUse.ShouldBeFalse();
        Started().AdvancedInUse.ShouldBeFalse();
    }

    [Fact]
    public void Advanced_initialising_finds_the_resolution_factor_and_energises_with_X0505()
    {
        var driver = Started(s => s["advancedCommandSet"] = true);

        driver.StepsPerRevolution(Axis.Axis1).ShouldBe(9_024_000);
        _mount.Commands(":X10505").Length.ShouldBe(1);
        _mount.Commands(":F").ShouldBeEmpty();
    }

    [Fact]
    public async Task An_advanced_poll_reads_signed_counts_in_old_steps_and_the_running_bit()
    {
        var driver = Advanced();
        _mount.Axis1.Position = 0x800000 + 2_256_000;
        _mount.Axis2.Position = 0x800000 - 1_128_000;
        _mount.Axis2.Running = true;
        var poll = driver.BuildPoll();
        _link.SubmitGroup([.. poll]);

        var result = driver.ParsePoll(await Task.WhenAll(poll.Select(r => r.Done.Task)));

        result.Axis1.Degrees.ShouldBe(90, 1e-9);
        result.Axis2.Degrees.ShouldBe(-45, 1e-9);
        result.Axis1.Status.FullStop.ShouldBeTrue();
        result.Axis2.Status.FullStop.ShouldBeFalse();
        _mount.Received.ShouldBe([":X10F00000000", ":X10001", ":X20001"]);
    }

    [Fact]
    public async Task The_rate_of_an_advanced_poll_is_timed_by_the_controller_s_clock()
    {
        var driver = Advanced();
        async Task<PollResult> Poll()
        {
            var poll = driver.BuildPoll();
            _link.SubmitGroup([.. poll]);
            return driver.ParsePoll(await Task.WhenAll(poll.Select(r => r.Done.Task)));
        }
        await Poll();
        _mount.Axis1.Position += 1000;

        var second = await Poll();

        // 1000 steps of 9 024 000 to the turn, in the microseconds the fake's clock advanced between asks.
        second.Axis1.RateDegreesPerSecond.ShouldBe(1000 * 360.0 / 9_024_000 / (_mount.LastClockStep / 1e6), 1e-6);
    }

    private async Task<PollResult> PollOnce(SkyWatcherDriver driver)
    {
        var poll = driver.BuildPoll();
        _link.SubmitGroup([.. poll]);
        return driver.ParsePoll(await Task.WhenAll(poll.Select(r => r.Done.Task)));
    }

    [Fact]
    public async Task A_position_reply_whose_controller_clock_has_not_moved_is_refused_as_stale()
    {
        var driver = Advanced();
        await PollOnce(driver);
        _mount.ClockStep = 0;

        var again = async () => await PollOnce(driver);

        (await again.ShouldThrowAsync<MountException>()).Message.ShouldContain("clock");
    }

    [Fact]
    public async Task A_position_read_before_a_move_is_refused_when_the_controller_clock_has_not_moved()
    {
        var driver = Advanced();
        await PollOnce(driver);
        _mount.ClockStep = 0;

        Should.Throw<MountException>(() => driver.GoToSteps(Axis.Axis1, 1000)).Message.ShouldContain("clock");

        // Nothing was sent to move the axis from a start that could not be trusted.
        _mount.Commands(":X104").ShouldBeEmpty();
    }

    [Fact]
    public async Task Position_reads_before_moves_and_the_poll_share_one_clock()
    {
        var driver = Advanced();
        await PollOnce(driver);
        driver.GoToSteps(Axis.Axis1, 1000);
        _mount.Finish();

        // The read before the goto was later than the poll, so a poll that follows has to be later still.
        var next = await PollOnce(driver);

        next.Axis1.Degrees.ShouldBe(1000 * 360.0 / 9_024_000, 1e-6);
    }

    [Fact]
    public async Task A_reply_whose_clock_gained_far_more_than_the_time_that_passed_is_refused()
    {
        var driver = Advanced();
        await PollOnce(driver);
        _mount.ClockStep = 10_000_000;

        var again = async () => await PollOnce(driver);

        (await again.ShouldThrowAsync<MountException>()).Message.ShouldContain("window");
    }

    [Fact]
    public async Task A_reply_whose_clock_gained_far_less_than_the_time_that_passed_is_refused()
    {
        var driver = Advanced();
        _mount.ClockRealTime = false;
        await PollOnce(driver);
        // At least so long with the mount's clock standing still: longer only widens the gap that is refused.
        await Task.Delay(300);

        var again = async () => await PollOnce(driver);

        (await again.ShouldThrowAsync<MountException>()).Message.ShouldContain("window");
    }

    [Fact]
    public async Task A_clock_that_keeps_missing_the_window_three_times_running_is_taken_as_the_new_baseline()
    {
        var driver = Advanced();
        _mount.ClockRealTime = false;
        await PollOnce(driver);
        // At least so long with the mount's clock standing still: longer only widens the gap.
        await Task.Delay(300);

        await Should.ThrowAsync<MountException>(() => PollOnce(driver));
        await Should.ThrowAsync<MountException>(() => PollOnce(driver));
        var third = await PollOnce(driver);

        // No rate is made across a gap that could not be timed.
        third.Axis1.RateDegreesPerSecond.ShouldBe(0);
    }

    [Fact]
    public async Task A_reply_handled_after_a_later_one_is_not_judged_against_it()
    {
        var driver = Advanced();
        // The poll's reply is in, but not yet handled.
        var poll = driver.BuildPoll();
        _link.SubmitGroup([.. poll]);
        var replies = await Task.WhenAll(poll.Select(r => r.Done.Task));
        // A read before a goto, on another thread, is answered after it and handled first.
        driver.GoToSteps(Axis.Axis1, 1000);

        var late = () => driver.ParsePoll(replies);

        late.ShouldNotThrow();
        // The later read is still the baseline, so the next poll is accepted as usual.
        (await PollOnce(driver)).ShouldNotBeNull();
    }

    // The poll of the state service and the read a sync asks for, on two threads: refused, the read failed the sync.
    [Fact]
    public async Task A_poll_handled_after_a_later_one_is_not_judged_against_it()
    {
        var driver = Advanced();
        var first = driver.BuildPoll();
        _link.SubmitGroup([.. first]);
        var second = driver.BuildPoll();
        _link.SubmitGroup([.. second]);
        var early = await Task.WhenAll(first.Select(r => r.Done.Task));
        var later = await Task.WhenAll(second.Select(r => r.Done.Task));
        driver.ParsePoll(later);

        var late = () => driver.ParsePoll(early);

        late.ShouldNotThrow();
        (await PollOnce(driver)).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_refused_stale_reply_leaves_the_last_good_one_to_time_the_next()
    {
        var driver = Advanced();
        await PollOnce(driver);
        _mount.ClockStep = 0;
        await Should.ThrowAsync<MountException>(() => PollOnce(driver));
        _mount.ClockStep = 1000;
        _mount.Axis1.Position += 1000;

        var next = await PollOnce(driver);

        // Timed from the last good reply, as a refused one is not a baseline.
        next.Axis1.RateDegreesPerSecond.ShouldBe(1000 * 360.0 / 9_024_000 / (_mount.LastClockStep / 1e6), 1e-6);
    }

    [Fact]
    public async Task A_controller_clock_that_goes_back_is_a_restart_once_it_has_done_so_three_times_running()
    {
        var driver = Advanced();
        _mount.Clock = 5_000_000;
        await PollOnce(driver);
        _mount.Clock = 1000;

        await Should.ThrowAsync<MountException>(() => PollOnce(driver));
        _mount.Clock = 1000;
        await Should.ThrowAsync<MountException>(() => PollOnce(driver));
        _mount.Clock = 1000;
        var restarted = await PollOnce(driver);
        var after = await PollOnce(driver);

        // No rate is made across a restart; the next read is timed from the new clock.
        restarted.Axis1.RateDegreesPerSecond.ShouldBe(0);
        after.Axis1.Degrees.ShouldBe(restarted.Axis1.Degrees, 1e-9);
    }

    [Fact]
    public void An_advanced_goto_sends_the_target_in_counts_and_a_move_by_steps_adds_to_the_position()
    {
        var driver = Advanced();

        driver.GoToSteps(Axis.Axis1, 1000);
        _mount.Axis1.AdvancedTarget.ShouldBe(4000);
        _mount.Commands(":X104").ShouldBe([":X10400000FA0" + new string((char)48, 16)]);
        _mount.Finish();
        driver.MoveSteps(Axis.Axis1, -250);

        _mount.Axis1.AdvancedTarget.ShouldBe(3000);
        driver.GetAxisStatus(Axis.Axis1).Slewing.ShouldBeTrue();
        _mount.Finish();
        driver.GetAxisStatus(Axis.Axis1).FullStop.ShouldBeTrue();
        driver.GetAxisStatus(Axis.Axis1).Slewing.ShouldBeFalse();
    }

    [Fact]
    public void An_advanced_slew_is_a_signed_rate_in_counts_a_1024th_of_a_second()
    {
        var driver = Advanced();

        driver.SetAxisRate(Axis.Axis1, -15.0410671787 / 3600);

        _mount.Axis1.AdvancedRate.ShouldBeLessThan(0);
        // 15.04 arcsec a second is 9024000 / 1296000 * 15.04 = 104.7 old steps, times 4 counts, times 1024.
        Math.Abs(_mount.Axis1.AdvancedRate).ShouldBeInRange(428_000, 430_500);
        driver.GetAxisStatus(Axis.Axis1).Forward.ShouldBeFalse();
        // 16 digits, two's complement.
        _mount.Commands(":X102")[0].Length.ShouldBe(":X102".Length + 16);
        _mount.Commands(":X102")[0].ShouldContain("FFFFFFFFFFF");
    }

    [Fact]
    public void Advanced_position_snap_home_and_energise_commands()
    {
        var driver = Advanced();

        driver.SetAxisPosition(Axis.Axis1, 1000);
        driver.SetSnapPort(1, true);
        driver.SetSnapPort(2, true);
        driver.SetSnapPort(2, false);

        _mount.Axis1.Position.ShouldBe(0x800000 + 1000);
        _mount.Commands(":X101").ShouldBe([":X10100000FA0"]);
        _mount.Snap.ShouldBe([true, false]);
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.AheadOfAxis);
        _mount.Axis1.HomeCounter = int.MaxValue;
        driver.ReadHomeSensor(Axis.Axis1).State.ShouldBe(HomeSensorState.BehindAxis);
        _mount.Axis1.HomeCounter = 4000;
        var tripped = driver.ReadHomeSensor(Axis.Axis1);
        tripped.State.ShouldBe(HomeSensorState.Tripped);
        tripped.Steps.ShouldBe(1000);
    }

    [Fact]
    public void An_advanced_pulse_is_one_new_rate_and_stops_use_K_and_L_as_before()
    {
        var driver = Advanced();

        var start = driver.PulseStart(Axis.Axis1, 0.5 * 15.0410671787 / 3600);
        SpinWait.SpinUntil(() => start.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        driver.EmergencyStopAll();
        SpinWait.SpinUntil(() => _mount.Commands(":L").Length == 2, Patience).ShouldBeTrue();

        start.Count.ShouldBe(1);
        _mount.Commands(":X102").Length.ShouldBe(1);
        _mount.Axis1.Running.ShouldBeFalse();
    }

    private void Everything()
    {
        _mount.Axis1.Capabilities = "0F7000";
        _mount.Axis2.Capabilities = "0F7000";
    }

    private static void Sent(IReadOnlyList<MountRequest> requests)
    {
        SpinWait.SpinUntil(() => requests.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        requests.ShouldAllBe(r => r.Done.Task.Result.IsOk);
    }

    private PulseWorker Worker(Axis axis, IHighResolutionWaiter waiter, double trackingRate) =>
        new(axis, _driver, _link, _clock, waiter, _ => TimeSpan.Zero, () => trackingRate);

    // A driver that makes its Dec pulses by goto, and times them by a clock that the test has.
    private SkyWatcherDriver StartedPulsingByGoTo(bool advanced = false) => Started(
        s => { s["goToDecPulse"] = true; s["advancedCommandSet"] = advanced; }, clock: _gotoClock);

    [Fact]
    public void A_Dec_pulse_as_a_goto_puts_the_Dec_rate_back_when_it_has_arrived()
    {
        var driver = StartedPulsingByGoTo();
        driver.SetAxisRate(Axis.Axis2, 0.004);
        var tracking = _mount.Axis2.Speed;
        using var waiter = new HighResolutionWaiter(_clock);
        using var worker = Worker(Axis.Axis2, waiter, 0.004);

        worker.Pulse(0.01, 1000);
        SpinWait.SpinUntil(() => _mount.Axis2 is { Running: true, Mode: 2 }, Patience).ShouldBeTrue();
        _mount.Finish();
        worker.Idle.Wait(Patience).ShouldBeTrue();

        _mount.Axis2.Running.ShouldBeTrue();
        _mount.Axis2.Mode.ShouldBe(1);
        _mount.Axis2.Speed.ShouldBe(tracking);
    }

    [Theory]
    [InlineData(PulseEnd.Restore, true)]
    [InlineData(PulseEnd.StopAxis, false)]
    public void A_cancelled_Dec_goto_pulse_ends_as_the_cancel_says(PulseEnd end, bool tracking)
    {
        var driver = StartedPulsingByGoTo();
        driver.SetAxisRate(Axis.Axis2, 0.004);
        using var waiter = new HighResolutionWaiter(_clock);
        using var worker = Worker(Axis.Axis2, waiter, 0.004);
        worker.Pulse(0.01, 1000);
        SpinWait.SpinUntil(() => _mount.Axis2 is { Running: true, Mode: 2 }, Patience).ShouldBeTrue();

        worker.Cancel(end);
        worker.Idle.Wait(Patience).ShouldBeTrue();

        SpinWait.SpinUntil(() => _mount.Axis2.Running == tracking, Patience).ShouldBeTrue();
        if (tracking) _mount.Axis2.Mode.ShouldBe(1);
    }

    // A Dec axis with a rate of its own, pulsed by goto, and what the worker reports.
    private (PulseWorker Worker, HighResolutionWaiter Waiter, List<string> Faults) GoToPulses(bool advanced = false)
    {
        var driver = StartedPulsingByGoTo(advanced);
        driver.SetAxisRate(Axis.Axis2, 0.004);
        var waiter = new HighResolutionWaiter(_clock);
        var worker = Worker(Axis.Axis2, waiter, 0.004);
        var faults = new List<string>();
        worker.Faulted += (_, message) => faults.Add(message);
        return (worker, waiter, faults);
    }

    private bool InGoTo() => SpinWait.SpinUntil(
        () => _mount.Axis2 is { Running: true, Mode: 2 }, Patience);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_goto_pulse_whose_start_is_refused_or_never_arrives_fails_the_call_and_tracking_goes_on(bool garbled)
    {
        var (worker, waiter, faults) = GoToPulses();
        using (waiter)
        using (worker)
        {
            // A garbled reply from a controller that never took the command.
            if (garbled) _mount.Override[":J2"] = "?";
            else _mount.Override[":J2"] = "!2";

            Should.Throw<MountException>(() => worker.Pulse(0.01, 1000));
            worker.Idle.Wait(Patience).ShouldBeTrue();

            worker.LastPulse!.Refused.ShouldBeTrue();
            faults.ShouldBeEmpty();
            _mount.Axis2.Running.ShouldBeTrue();
            _mount.Axis2.Mode.ShouldBe(1);
        }
    }

    [Fact]
    public void A_goto_pulse_that_never_arrives_is_stopped_and_reported_as_failed()
    {
        var (worker, waiter, faults) = GoToPulses();
        using (waiter)
        using (worker)
        {
            worker.Pulse(0.01, 1000);
            InGoTo().ShouldBeTrue();

            // The mount here never finishes a goto by itself. More time goes by on the driver's clock than a goto
            // this short is given, which is a little over 3.5 s.
            _gotoClock.Advance(TimeSpan.FromSeconds(10));
            worker.Idle.Wait(Patience).ShouldBeTrue();

            worker.LastPulse!.Rejected.ShouldBeTrue();
            faults.Count.ShouldBe(1);
            SpinWait.SpinUntil(() => !_mount.Axis2.Running, Patience).ShouldBeTrue();
        }
    }

    [Fact]
    public void A_long_goto_pulse_is_given_the_time_its_travel_needs()
    {
        var (worker, waiter, faults) = GoToPulses();
        using (waiter)
        using (worker)
        {
            // Four degrees, which at 128 times sidereal is more than seven seconds.
            worker.Pulse(2, 2000);
            InGoTo().ShouldBeTrue();

            // Ten seconds go by on the driver's clock: more than the 3.5 s a short goto is given, and less than the
            // 18 s this one's travel is given. The driver looks at its clock each time it has asked the mount whether
            // the goto is still running, and nothing else asks that clock while it waits: so by the second asking
            // from now it has looked at a time past the shorter limit. Had it given the goto up there, the pulse
            // would end rejected, with a fault, however soon the mount then arrived.
            _gotoClock.Advance(TimeSpan.FromSeconds(10));
            var asked = _gotoClock.Askings;
            SpinWait.SpinUntil(() => _gotoClock.Askings >= asked + 2, Patience).ShouldBeTrue();
            _mount.Finish();
            worker.Idle.Wait(Patience).ShouldBeTrue();

            worker.LastPulse!.Rejected.ShouldBeFalse();
            faults.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_length_of_a_goto_pulse_is_what_its_movement_is_worth_at_the_guide_rate(bool advanced)
    {
        var (worker, waiter, _) = GoToPulses(advanced);
        using (waiter)
        using (worker)
        {
            worker.Pulse(-0.01, 1000);
            InGoTo().ShouldBeTrue();
            // At least so long: only a lower limit is put on the time the pulse took.
            Thread.Sleep(200);
            _mount.Finish();
            worker.Idle.Wait(Patience).ShouldBeTrue();

            // How long it really took is kept too: it says when the pulse began.
            worker.LastPulse!.ElapsedMilliseconds!.Value.ShouldBeGreaterThan(190);
            // 250 whole steps of the 250.7 asked for.
            worker.LastPulse!.ActualMilliseconds.ShouldBe(250 * 360.0 / 9_024_000 / 0.01 * 1000, 0.01);
        }
    }

    [Fact]
    public void No_COM_interface_returns_or_takes_a_64_bit_integer_which_scripts_cannot_hold()
    {
        var offending = typeof(Api.Contracts.ISkyWatcherApi).Assembly.GetTypes()
            .Where(type => type.IsInterface)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType)
                .Any(used => used == typeof(long) || used == typeof(ulong)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}");

        offending.ShouldBeEmpty();
    }

    [Fact]
    public void A_pulse_that_reverses_a_moving_axis_stops_it_first_and_so_does_the_restore()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Axis1.RampAsks = 3;
        _mount.Received.Clear();

        Sent(driver.PulseStart(Axis.Axis1, -0.008));
        _mount.Axis1.Running.ShouldBeTrue();
        _mount.Axis1.Direction.ShouldBe(1);
        var restore = driver.PulseRestore(Axis.Axis1, 0.004);
        Sent(restore);

        _mount.Axis1.Running.ShouldBeTrue();
        _mount.Axis1.Direction.ShouldBe(0);
        // The stop is what ends the pulse, so the restore begins with it.
        Encoding.ASCII.GetString(restore[0].Payload).ShouldBe(":K1\r");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void The_restore_after_a_pulse_that_stopped_the_axis_starts_it_again(int rampAsks)
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Axis1.RampAsks = rampAsks;

        // The pulse takes away the whole rate, so it is a stop; no poll comes before the restore.
        Sent(driver.PulseStart(Axis.Axis1, -0.004));
        Sent(driver.PulseRestore(Axis.Axis1, 0.004));
        for (var i = 0; i < 5; i++) driver.GetAxisStatus(Axis.Axis1);

        _mount.Axis1.Running.ShouldBeTrue();
    }

    [Fact]
    public void A_rate_given_while_a_stopped_axis_is_still_slowing_starts_it_again()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Axis1.RampAsks = 3;
        driver.Stop(Axis.Axis1, instant: false);

        driver.SetAxisRate(Axis.Axis1, 0.004);
        for (var i = 0; i < 5; i++) driver.GetAxisStatus(Axis.Axis1);

        _mount.Axis1.Running.ShouldBeTrue();
    }

    [Fact]
    public async Task An_axis_told_to_stop_while_a_pulse_waits_to_reverse_it_is_not_started()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, 0.004);
        // The axis goes on slowing until it is told here to stop, however long this computer takes to say so: a ramp
        // of a fixed number of asks could be over first, and the pulse would then start the axis before the stop came.
        _mount.Axis1.RampAsks = 1_000_000;
        _mount.Received.Clear();

        var pulse = Task.Run(() => driver.PulseStart(Axis.Axis1, -0.008));
        SpinWait.SpinUntil(() => _mount.Commands(":K1").Length > 0, Patience).ShouldBeTrue();
        driver.Stop(Axis.Axis1, instant: false);
        _mount.EndRamps();
        Sent(await pulse.WaitAsync(Patience));

        _mount.Commands(":J1").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Alternate_pPEC_is_put_back_when_an_RA_pulse_ends_in_a_stop(bool emergency)
    {
        var driver = Started(s => { s["pPec"] = true; s["alternatePPec"] = true; });
        driver.SetAxisRate(Axis.Axis1, 0.004);
        _mount.Received.Clear();
        Sent(driver.PulseStart(Axis.Axis1, 0.001));

        if (emergency)
        {
            // Nothing goes between the two stops; the correction comes back with the next rate.
            driver.EmergencyStopAll();
            SpinWait.SpinUntil(() => _mount.Commands(":L").Length == 2, Patience).ShouldBeTrue();
            _mount.Commands(":W").ShouldBe([":W1030000"]);
            driver.SetAxisRate(Axis.Axis1, 0.004);
        }
        else driver.Stop(Axis.Axis1, instant: false);

        SpinWait.SpinUntil(() => _mount.Commands(":W").Length == 2, Patience).ShouldBeTrue();
        _mount.Commands(":W").ShouldBe([":W1030000", ":W1020000"]);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("emergency")]
    [InlineData("goto")]
    public void A_pulse_after_the_axis_was_stopped_does_not_bring_back_its_old_rate(string how)
    {
        var driver = Started();
        Sent(driver.PulseStart(Axis.Axis2, 0.001));
        var alone = _mount.Commands(":I2")[^1];
        driver.SetAxisRate(Axis.Axis2, 0.5);

        if (how == "stop") driver.Stop(Axis.Axis2, instant: false);
        else if (how == "emergency") driver.EmergencyStopAll();
        else
        {
            driver.GoToSteps(Axis.Axis2, 1000);
            _mount.Finish();
        }

        SpinWait.SpinUntil(() => !_mount.Axis2.Running, Patience).ShouldBeTrue();
        Sent(driver.PulseStart(Axis.Axis2, 0.001));

        _mount.Commands(":I2")[^1].ShouldBe(alone);
    }

    [Theory]
    [InlineData(":G1", true)]
    [InlineData(":J1", false)]
    public void A_restore_whose_start_failed_is_started_in_full_when_it_is_tried_again(string command, bool lost)
    {
        const double sidereal = 15.0410671787 / 3600;
        var driver = Started();
        driver.SetAxisRate(Axis.Axis1, sidereal);
        // Backwards, so that the restore has to stop the axis and start it again.
        Sent(driver.PulseStart(Axis.Axis1, -2 * sidereal));
        if (lost) _mount.LostReply.Add(command);
        else _mount.Override[command] = "!2";
        var failed = driver.PulseRestore(Axis.Axis1, sidereal);
        SpinWait.SpinUntil(() => failed.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        failed.ShouldContain(r => !r.Done.Task.Result.IsOk);

        Sent(driver.PulseRestore(Axis.Axis1, sidereal));

        _mount.Axis1.Running.ShouldBeTrue();
        (_mount.Axis1.Direction % 2).ShouldBe(0);
    }

    // A pulse is timed from the request that is returned first, and the axis moves when :J arrives.
    [Fact]
    public void A_pulse_that_needs_a_start_is_timed_from_the_start_command_though_it_is_sent_last()
    {
        var driver = Started();
        _mount.Received.Clear();

        var start = driver.PulseStart(Axis.Axis2, 0.001);
        Sent(start);

        Encoding.ASCII.GetString(start[0].Payload).ShouldBe(":J2\r");
        _mount.Received.Select(c => c[..2]).ShouldBe([":G", ":I", ":J"]);

        // The pulse stops the axis, and the restore has nothing to stop before starting it again.
        driver.SetAxisRate(Axis.Axis1, 0.004);
        Sent(driver.PulseStart(Axis.Axis1, -0.004));
        SpinWait.SpinUntil(() => !_mount.Axis1.Running, Patience).ShouldBeTrue();
        var restore = driver.PulseRestore(Axis.Axis1, 0.004);
        Sent(restore);

        Encoding.ASCII.GetString(restore[0].Payload).ShouldBe(":J1\r");
        _mount.Axis1.Running.ShouldBeTrue();
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(-1.0)]
    public void A_pulse_faster_than_low_speed_runs_at_high_speed_at_the_rate_asked(double rate)
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis2, rate);
        var asRate = (_mount.Axis2.Mode, _mount.Axis2.Direction, _mount.Axis2.Speed);
        driver.SetAxisRate(Axis.Axis2, 0);
        // Already moving the same way, slowly: a new period would not be enough.
        driver.SetAxisRate(Axis.Axis2, Math.Sign(rate) * 0.004);

        Sent(driver.PulseStart(Axis.Axis2, rate - Math.Sign(rate) * 0.004));

        (_mount.Axis2.Mode, _mount.Axis2.Direction, _mount.Axis2.Speed).ShouldBe(asRate);
        asRate.Mode.ShouldBe(3);
        _mount.Axis2.Running.ShouldBeTrue();
    }

    [Fact]
    public void A_rate_of_zero_fails_if_the_axis_does_not_stop()
    {
        var driver = Started();
        driver.SetAxisRate(Axis.Axis2, 0.5);
        _mount.Axis2.RampAsks = 1_000_000;

        Should.Throw<MountException>(() => driver.SetAxisRate(Axis.Axis2, 0)).Message.ShouldContain("did not stop");
    }

    [Fact]
    public void PPEC_already_on_in_the_controller_is_reported_and_alternated()
    {
        // Digit A, bit 1: pPEC on.
        _mount.Axis1.Capabilities = "2E6000";
        var driver = Started(s => s["alternatePPec"] = true);
        _mount.Received.Clear();

        driver.PPecOn.ShouldBeTrue();
        Sent(driver.PulseStart(Axis.Axis1, 0.001));
        _mount.Commands(":W").ShouldBe([":W1030000"]);
    }

    [Theory]
    [InlineData(-33.9, false, true)]
    [InlineData(-33.9, true, true)]
    [InlineData(51.5, true, false)]
    [InlineData(51.5, false, false)]
    public void The_hemisphere_is_the_site_s_whatever_was_saved(double latitude, bool saved, bool southern)
    {
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher", Site = new ObservingSite(latitude, 151, 0),
            DriverSettings = new JsonObject { ["southernHemisphere"] = saved }
        };

        SkyWatcherSettings.From(slot).SouthernHemisphere.ShouldBe(southern);
    }

    private const double SiderealArcsecondsPerSecond = 15.0410671787;

    [Fact]
    public void A_custom_right_ascension_offset_is_the_sidereal_rate_less_the_rate_the_changed_register_gives()
    {
        var driver = Started(s =>
        {
            s["customStepsAxis1"] = 9_000_000;
            s["customRaTrackingOffset"] = 50;
        });

        var ratio = (double)_mount.Axis1.Frequency / 9_000_000 * 1296000.0;
        var expected = (SiderealArcsecondsPerSecond - ratio / (ratio / SiderealArcsecondsPerSecond + 50)) / 3600;
        driver.TrackingOffsetDegreesPerSecond(Axis.Axis1).ShouldBe(expected, 1e-12);
        driver.TrackingOffsetDegreesPerSecond(Axis.Axis1).ShouldBeGreaterThan(0);
        driver.TrackingOffsetDegreesPerSecond(Axis.Axis2).ShouldBe(0);
    }

    [Theory]
    [InlineData(-100_000)]
    [InlineData(-50_000)]
    public void An_offset_that_takes_the_register_to_nothing_or_below_gives_no_rate(int offset)
    {
        var driver = Started(s =>
        {
            s["customStepsAxis1"] = 9_000_000;
            s["customRaTrackingOffset"] = offset;
        });

        driver.TrackingOffsetDegreesPerSecond(Axis.Axis1).ShouldBe(0);
    }

    [Fact]
    public void A_custom_offset_does_nothing_without_custom_steps_or_without_an_offset()
    {
        Started(s => s["customRaTrackingOffset"] = 50).TrackingOffsetDegreesPerSecond(Axis.Axis1).ShouldBe(0);
    }

    [Fact]
    public void No_offset_is_none()
    {
        Started(s => s["customStepsAxis1"] = 9_000_000).TrackingOffsetDegreesPerSecond(Axis.Axis1).ShouldBe(0);
    }

    [Fact]
    public void Whether_it_is_training_is_read_from_the_mount()
    {
        // Digit A, bit 0: training.
        _mount.Axis1.Capabilities = "1E6000";
        var driver = Started();
        driver.PPecTraining.ShouldBeTrue();

        // What the mount says of pPEC being on is left alone: a pulse may have it off for the moment.
        _mount.Axis1.Capabilities = "2E6000";

        driver.ReadPPecTraining().ShouldBeFalse();
        (driver.PPecTraining, driver.PPecOn).ShouldBe((false, false));
        driver.SetPPecTraining(true);
        driver.PPecTraining.ShouldBeTrue();
    }

    [Fact]
    public void The_owner_s_options_are_applied_where_the_mount_can_and_not_where_it_cannot()
    {
        Everything();
        Started(s => { s["pPec"] = true; s["encoders"] = true; s["fullCurrent"] = true; });

        _mount.Commands(":W").ShouldBe([":W1020000", ":W1040000", ":W1060100", ":W2040000", ":W2060100"]);

        using var plain = new SkyWatcherDriverTests();
        plain.Started(s => { s["pPec"] = true; s["encoders"] = true; s["fullCurrent"] = true; });
        // The default capabilities have pPEC and half-current, but no encoders.
        plain._mount.Commands(":W").ShouldBe([":W1020000", ":W1060100", ":W2060100"]);
    }

    [Fact]
    public void Full_current_that_the_mount_refuses_is_known_as_not_supported_and_not_asked_for_again()
    {
        _mount.FullCurrentUnknown = true;
        var driver = Started(s => s["fullCurrent"] = true);

        // The capabilities said that it could. The second axis is not asked after that.
        _mount.Commands(":W").ShouldBe([":W1060100"]);
        driver.CanFullCurrent.ShouldBeFalse();
        driver.UnsupportedSettings.ShouldBe(["fullCurrent"]);

        // Each connection finds out anew.
        _mount.FullCurrentUnknown = false;
        driver.Initialize(CancellationToken.None);

        driver.CanFullCurrent.ShouldBeTrue();
        driver.UnsupportedSettings.ShouldBeEmpty();
    }

    [Fact]
    public void Full_current_is_not_supported_either_by_a_mount_that_says_it_cannot()
    {
        new SkyWatcherDriver().UnsupportedSettings.ShouldBeEmpty("no mount has been asked");
        _mount.Axis1.Capabilities = "0E0000";

        Started(s => s["fullCurrent"] = true).UnsupportedSettings.ShouldBe(["fullCurrent"]);

        _mount.Commands(":W").ShouldBeEmpty();
    }

    // The ST-4 port's guide rate, a fraction of sidereal, is :P on axis 1 with a digit: 0 is 1.0, 1 is 0.75, 2 is 0.5,
    // 3 is 0.25 and 4 is 0.125.
    [Theory]
    [InlineData("1", ":P10")]
    [InlineData("0.75", ":P11")]
    [InlineData("0.5", ":P12")]
    [InlineData("0.25", ":P13")]
    [InlineData("0.125", ":P14")]
    public void The_ST4_guide_rate_chosen_is_sent_when_connecting(string rate, string command)
    {
        Everything();
        Started(s => s["st4GuideRate"] = rate);

        _mount.Commands(":P").ShouldBe([command]);
    }

    // Nothing is sent until a guider is connected and a rate chosen; GSServer's 0.5 goes to every mount regardless.
    [Fact]
    public void The_ST4_guide_rate_is_left_as_the_mount_has_it_unless_one_is_chosen()
    {
        Everything();
        Started();

        _mount.Commands(":P").ShouldBeEmpty();
        SkyWatcherSettingsDescriptor.Default("st4GuideRate").ShouldBe("Mount's own");
    }

    [Fact]
    public void A_controller_that_does_not_know_the_ST4_command_still_connects()
    {
        Everything();
        _mount.Refused.Add(":P");

        var driver = Started(s => s["st4GuideRate"] = "0.25");

        driver.ShouldNotBeNull();
        _mount.Commands(":P").ShouldBe([":P13"]);
    }

    [Fact]
    public void Training_the_LED_and_the_encoder_count_are_commands_the_mount_must_have()
    {
        Everything();
        var driver = Started();

        driver.SetPPecTraining(true);
        driver.SetPPec(false);
        driver.SetPolarLedLevel(128);
        driver.ReadEncoderCount(Axis.Axis2).ShouldBe(12345);
        driver.ReadEncoderDegrees(Axis.Axis2).ShouldBe(12345 * 360.0 / driver.StepsPerRevolution(Axis.Axis2));

        _mount.Commands(":W").ShouldBe([":W1000000", ":W1030000"]);
        _mount.Commands(":V").ShouldBe([":V180"]);
        driver.CanDualEncoders.ShouldBeTrue();
        driver.CanPolarLed.ShouldBeTrue();
        Should.Throw<ArgumentOutOfRangeException>(() => driver.SetPolarLedLevel(256));
    }

    [Fact]
    public void Alternate_pPEC_is_off_for_an_RA_pulse_and_on_after_it_but_Dec_is_left_alone()
    {
        var driver = Started(s => { s["pPec"] = true; s["alternatePPec"] = true; });
        _mount.Received.Clear();

        var start = driver.PulseStart(Axis.Axis1, 0.001);
        SpinWait.SpinUntil(() => start.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        var restore = driver.PulseRestore(Axis.Axis1, 0.004);
        SpinWait.SpinUntil(() => restore.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();
        var dec = driver.PulseStart(Axis.Axis2, 0.001);
        SpinWait.SpinUntil(() => dec.All(r => r.Done.Task.IsCompleted), Patience).ShouldBeTrue();

        _mount.Commands(":W").ShouldBe([":W1030000", ":W1020000"]);
        start[^1].Payload.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_Dec_pulse_as_a_goto_moves_the_steps_the_pulse_covers_and_waits_for_the_arrival()
    {
        var driver = StartedPulsingByGoTo();
        driver.PulsesByGoTo(Axis.Axis2).ShouldBeTrue();
        driver.PulsesByGoTo(Axis.Axis1).ShouldBeFalse();
        _mount.Received.Clear();

        var pulse = Task.Run(() => driver.StartPulseGoTo(Axis.Axis2, 0.01, 1000)(CancellationToken.None));
        SpinWait.SpinUntil(() => _mount.Axis2.Running, Patience).ShouldBeTrue();
        pulse.IsCompleted.ShouldBeFalse();
        _mount.Finish();
        await pulse.WaitAsync(Patience);

        // 0.01 degrees of 9 024 000 steps to 360 is 250 steps.
        _mount.Commands(":H2").ShouldBe([":H2FA0000"]);
        _mount.Axis2.Mode.ShouldBe(2);
    }

    [Fact]
    public async Task A_cancelled_goto_pulse_stops_waiting()
    {
        var driver = StartedPulsingByGoTo();
        using var cancel = new CancellationTokenSource();

        var pulse = Task.Run(() => driver.StartPulseGoTo(Axis.Axis2, 0.01, 1000)(cancel.Token));
        SpinWait.SpinUntil(() => _mount.Axis2.Running, Patience).ShouldBeTrue();
        cancel.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(pulse);
    }

    [Fact]
    public void The_driver_s_extension_is_its_own_api_and_reports_what_the_mount_is_and_can_do()
    {
        Everything();
        var driver = Started(s => s["advancedCommandSet"] = true);

        var api = driver.Extension.ShouldBeAssignableTo<Api.Contracts.ISkyWatcherApi>()!;

        api.ModelName.ShouldBe("EQ6-R");
        api.FirmwareVersion(1).ShouldBe("3.39");
        api.FirmwareHasAdvancedCommandSet.ShouldBeTrue();
        api.AdvancedCommandSetInUse.ShouldBeTrue();
        api.CanPPec.ShouldBeTrue();
        api.CanDualEncoders.ShouldBeTrue();
        api.CanPolarLed.ShouldBeTrue();
        api.HasWifi.ShouldBeFalse();
        Should.Throw<ArgumentOutOfRangeException>(() => api.FirmwareVersion(3));
    }

    [Fact]
    public void The_api_s_controls_reach_the_mount()
    {
        Everything();
        var api = (Api.Contracts.ISkyWatcherApi)Started().Extension!;
        _mount.Received.Clear();

        api.SetPPec(true);
        api.SetEncoders(2, true);
        api.SetFullCurrent(1, true);
        api.SetPolarLedLevel(255);

        _mount.Received.ShouldBe([":W1020000", ":W2040000", ":W1060100", ":V1FF"]);
        api.PPecOn.ShouldBeTrue();
        api.ReadEncoderCount(1).ShouldBe(12345);
    }

    [Fact]
    public void The_factory_leaves_the_transport_to_the_host_and_validates_the_settings()
    {
        var factory = new SkyWatcherDriverFactory();
        var slot = new SlotSettings { Slot = 1, DriverId = "SkyWatcher", Transport = new TransportSettings { Kind = TransportKind.Serial, Baud = 9600 } };

        var device = factory.Create(slot, _clock, null!);

        device.Transport.ShouldBeNull();
        device.Driver.ShouldBeOfType<SkyWatcherDriver>();
        device.WireTime(10).ShouldBe(TimeSpan.FromSeconds(100.0 / 9600));
        factory.Create(slot with { Transport = new TransportSettings { Kind = TransportKind.Udp } }, _clock, null!)
            .WireTime(10).ShouldBe(TimeSpan.Zero);
        Should.Throw<ArgumentException>(() => factory.Validate(slot with { DriverSettings = new JsonObject { ["breakSteps"] = -1 } }));
        Should.NotThrow(() => factory.Validate(slot));
    }
}
