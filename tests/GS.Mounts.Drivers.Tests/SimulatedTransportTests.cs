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
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

public sealed class SimulatedTransportTests
{
    private readonly FakeClock _clock = new();

    private SimulatedTransport Open(SimulatorSettings settings)
    {
        var transport = new SimulatedTransport(new VirtualController(_clock, settings), settings, _clock, _clock, seed: 1);
        transport.Open();
        return transport;
    }

    private static SimulatorSettings Steady => new() { LatencyMilliseconds = 2, JitterMilliseconds = 0, BaudRate = 9600 };

    private (string Reply, double Milliseconds) Exchange(SimulatedTransport transport, string command, int timeoutMs = 500)
    {
        var start = _clock.GetTimestamp();
        transport.Write(Encoding.ASCII.GetBytes(command));
        var buffer = new byte[64];
        var count = transport.Read(buffer, TimeSpan.FromMilliseconds(timeoutMs));
        return (Encoding.ASCII.GetString(buffer, 0, count),
            _clock.GetElapsedTime(start, _clock.GetTimestamp()).TotalMilliseconds);
    }

    [Fact]
    public void A_reply_takes_the_wire_time_both_ways_plus_the_latency()
    {
        var (reply, ms) = Exchange(Open(Steady), "mountname\r");

        reply.ShouldBe("=SimScope\r");
        // 10 bytes out and 10 back at 9600 baud, 10 bits each, plus 2 ms.
        ms.ShouldBe(20 * 10 / 9.6 + 2, 0.01);
    }

    [Fact]
    public void Nothing_is_readable_before_it_arrives()
    {
        var transport = Open(Steady);
        transport.Write("mountname\r"u8);

        transport.BytesToRead.ShouldBe(0);
        transport.Read(new byte[64], TimeSpan.FromMilliseconds(5)).ShouldBe(0);
        _clock.Advance(0.1);
        transport.BytesToRead.ShouldBe(10);
        transport.DiscardInput();
        transport.BytesToRead.ShouldBe(0);
    }

    [Theory]
    [InlineData(nameof(SimulatorFaults.MissingTerminatorPercent), "=SimScope")]
    [InlineData(nameof(SimulatorFaults.PartialPercent), "=Sim")]
    [InlineData(nameof(SimulatorFaults.ErrorPercent), "!9\r")]
    public void Faults_alter_the_reply(string fault, string expected)
    {
        var faults = new SimulatorFaults();
        typeof(SimulatorFaults).GetProperty(fault)!.SetValue(faults, 100.0);

        Exchange(Open(Steady with { Faults = faults }), "mountname\r").Reply.ShouldBe(expected);
    }

    [Fact]
    public void A_garbled_reply_is_not_the_real_one()
    {
        var reply = Exchange(Open(Steady with { Faults = new() { GarbagePercent = 100 } }), "mountname\r").Reply;

        reply.ShouldNotBeEmpty();
        reply.ShouldNotContain("SimScope");
    }

    [Fact]
    public void A_late_reply_arrives_after_its_delay()
    {
        var transport = Open(Steady with { Faults = new() { LatePercent = 100, LateMilliseconds = 300 } });

        var (reply, _) = Exchange(transport, "mountname\r", timeoutMs: 100);

        reply.ShouldBeEmpty();
        var buffer = new byte[64];
        transport.Read(buffer, TimeSpan.FromMilliseconds(300)).ShouldBe(10);
    }

    [Fact]
    public void A_dropped_link_is_silent_for_its_duration()
    {
        var faults = new SimulatorFaults { DropPercent = 100, DropSeconds = 2 };
        var transport = Open(Steady with { Faults = faults });

        Exchange(transport, "mountname\r").Reply.ShouldBeEmpty();
        faults.DropPercent = 0;
        Exchange(transport, "mountname\r").Reply.ShouldBeEmpty();
        _clock.Advance(2);
        Exchange(transport, "mountname\r").Reply.ShouldBe("=SimScope\r");
    }

    [Fact]
    public void A_closed_transport_refuses_traffic()
    {
        var transport = Open(Steady);
        transport.Close();

        Should.Throw<InvalidOperationException>(() => transport.Write("mountname\r"u8));
        transport.ExclusiveKey.ShouldBeNull();
    }
}