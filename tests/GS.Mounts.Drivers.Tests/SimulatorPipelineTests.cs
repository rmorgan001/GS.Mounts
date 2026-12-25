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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Driver, link, transport and controller together on a fake clock.</summary>
public sealed class SimulatorPipelineTests : IDisposable
{
    private sealed class NoLog : ILinkLog
    {
        public void Add(in LinkLogEntry entry) { }
    }

    private readonly FakeClock _clock = new();
    private readonly SimulatorSettings _settings = new() { JitterMilliseconds = 0 };
    private readonly VirtualController _controller;
    private readonly SimulatorDriver _driver = new();
    private readonly MountLink _link;

    public SimulatorPipelineTests()
    {
        _controller = new VirtualController(_clock, _settings);
        var transport = new SimulatedTransport(_controller, _settings, _clock, _clock, seed: 1);
        _link = new MountLink(1, transport, _clock, new NoLog(), new TransportClaims(),
            new MountLinkOptions { EmergencyStop = () => _driver.EmergencyStopAll() });
        _link.Start();
        _driver.Attach(_link, new SlotSettings { Slot = 1, DriverId = "Simulator" }, _clock);
        _driver.Initialize(CancellationToken.None);
    }

    public void Dispose() => _link.Dispose();

    private (AxisSample Axis1, AxisSample Axis2) Poll()
    {
        var requests = _driver.BuildPoll();
        foreach (var request in requests) _link.Submit(request);
        var responses = requests.Select(Complete).ToArray();
        var result = _driver.ParsePoll(responses);
        return (result.Axis1, result.Axis2);
    }

    private static MountResponse Complete(MountRequest request)
    {
        request.Done.Task.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        return request.Done.Task.Result;
    }

    [Fact]
    public void Describes_itself_and_reads_the_resolution()
    {
        _driver.Metadata.DriverId.ShouldBe("Simulator");
        _driver.Capabilities.Mount.CanPulseGuide.ShouldBeTrue();
        _driver.StepsPerRevolution(Axis.Axis1).ShouldBe(12_960_000);
        _driver.StepsPerRevolution(Axis.Axis2).ShouldBe(12_960_000);
    }

    [Fact]
    public void A_poll_is_made_of_normal_lane_poll_requests()
    {
        var requests = _driver.BuildPoll();

        requests.Count.ShouldBe(4);
        requests.ShouldAllBe(r => r.Kind == RequestKind.Poll && r.Lane == Lane.Normal && r.Retry == RetryPolicy.None);
        requests.Select(r => r.Seq).Distinct().Count().ShouldBe(4);
    }

    // Rounding to whole steps of 0.1 arcsecond is more than Conform allows when it measures slow rates.
    [Fact]
    public void A_poll_reports_positions_finer_than_a_step()
    {
        _driver.SetAxisRate(Axis.Axis1, 0.001 / 3600); // a thousandth of an arcsecond a second
        _clock.Advance(40);

        var (axis1, _) = Poll();

        (axis1.Degrees * 3600).ShouldBe(0.04, 0.002);
        axis1.Steps.ShouldBe(0);
    }

    [Fact]
    public void Slews_to_a_step_position_and_polls_it()
    {
        _driver.GoToSteps(Axis.Axis1, 72_000); // 2 degrees, 2 s
        Poll().Axis1.Status.Slewing.ShouldBeTrue();
        _clock.Advance(3);

        var (axis1, axis2) = Poll();

        axis1.Steps.ShouldBe(72_000);
        axis1.Degrees.ShouldBe(2, 1e-9);
        axis1.Status.ShouldBe(new AxisStatus(false, true, true));
        axis2.Steps.ShouldBe(0);
    }

    [Fact]
    public void Moves_by_a_number_of_steps_and_redefines_the_position()
    {
        _driver.SetAxisPosition(Axis.Axis2, 36_000);
        _driver.MoveSteps(Axis.Axis2, -18_000);
        _clock.Advance(5);

        Poll().Axis2.Steps.ShouldBe(18_000);
    }

    [Fact]
    public void The_rate_of_an_axis_is_measured_between_polls()
    {
        _driver.SetAxisRate(Axis.Axis1, 0.5);
        Poll();
        _clock.Advance(2);

        Poll().Axis1.RateDegreesPerSecond.ShouldBe(0.5, 0.001);
    }

    [Fact]
    public void Stops_go_through_the_express_lane()
    {
        _driver.SetAxisRate(Axis.Axis1, 1);
        _driver.Stop(Axis.Axis1, instant: true);
        SpinWait.SpinUntil(() => _driver.GetAxisStatus(Axis.Axis1).FullStop, TimeSpan.FromSeconds(30)).ShouldBeTrue();

        _link.Statistics.Express.MaximumRoundTrip.ShouldBeGreaterThan(TimeSpan.Zero);
    }

    [Fact]
    public void A_failed_command_throws_with_the_reply_status()
    {
        _settings.Faults.ErrorPercent = 100;

        var error = Should.Throw<Abstractions.Drivers.MountException>(() => _driver.SetAxisRate(Axis.Axis1, 1));

        error.Status.ShouldBe(ReplyStatus.DeviceError);
    }

    [Fact]
    public void A_faulted_link_stops_the_mount_without_deadlocking()
    {
        _driver.SetAxisRate(Axis.Axis1, 1);
        _settings.Faults.PartialPercent = 100;
        var states = new List<LinkState>();
        _link.StateChanged += (_, state) =>
        {
            // The line comes good while it is being recovered; one that stays bad is given up.
            if (state == LinkState.SerialFault) _settings.Faults.PartialPercent = 0;
            lock (states) states.Add(state);
        };

        for (var i = 0; i < 10; i++)
            foreach (var request in _driver.BuildPoll().Take(1))
            {
                _link.Submit(request);
                Complete(request);
            }

        SpinWait.SpinUntil(() => { lock (states) return states.LastOrDefault() == LinkState.Connected; },
            TimeSpan.FromSeconds(30)).ShouldBeTrue();
        _controller.Execute("axisstatus|1", _clock.GetTimestamp()).ShouldStartWith("=False|True");
    }

    [Fact]
    public void Settings_come_from_the_slot_with_the_specified_defaults()
    {
        var defaults = SimulatorSettings.From(new SlotSettings { Slot = 1 });
        defaults.MaximumRate.ShouldBe(4);
        defaults.Acceleration.ShouldBe(2);
        defaults.BaudRate.ShouldBe(115200);
        defaults.LatencyMilliseconds.ShouldBe(2);
        defaults.JitterMilliseconds.ShouldBe(1);
        defaults.StepsPerRevolution.ShouldBe(12_960_000);
        defaults.Faults.ErrorPercent.ShouldBe(0);

        var custom = SimulatorSettings.From(new SlotSettings
        {
            Slot = 1,
            DriverSettings = new JsonObject { ["maximumRate"] = 6, ["faults"] = new JsonObject { ["latePercent"] = 5 } },
            Transport = new TransportSettings { Kind = TransportKind.Simulated, Baud = 9600 }
        });
        custom.MaximumRate.ShouldBe(6);
        custom.Faults.LatePercent.ShouldBe(5);
        custom.BaudRate.ShouldBe(9600);
    }
}