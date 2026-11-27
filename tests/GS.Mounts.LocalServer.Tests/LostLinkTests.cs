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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A port that cannot be reopened after a serial fault (spec section 7.6).</summary>
public sealed class LostLinkTests : IDisposable
{
    /// <summary>The simulator over a port that opens once and then, when unplugged, not again.</summary>
    private sealed class Unplugged(SessionHarness h) : IMountDriverFactory
    {
        public bool Gone { get; set; }

        public string DriverId => "Simulator";

        public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter)
        {
            var device = h.Simulator.Create(slot, clock, waiter);
            return device with { Transport = new Port(device.Transport, this) };
        }

        private sealed class Port(ITransport port, Unplugged owner) : ITransport
        {
            public bool IsOpen => port.IsOpen;
            public string Description => port.Description;
            public string? ExclusiveKey => port.ExclusiveKey;
            public int BytesToRead => port.BytesToRead;

            public void Open()
            {
                if (owner.Gone) throw new IOException("The port is not there");
                port.Open();
            }

            public void Close() => port.Close();
            public void Write(ReadOnlySpan<byte> data) => port.Write(data);
            public int Read(Span<byte> buffer, TimeSpan timeout) => port.Read(buffer, timeout);
            public void DiscardInput() => port.DiscardInput();
            public void Dispose() => port.Dispose();
        }
    }

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void Clients_are_disconnected_and_can_connect_again_later()
    {
        var factory = new Unplugged(_h);
        using var session = new MountSession(1, _h.Services with { Drivers = [factory] });
        session.Connect(1);
        session.Connect(2);

        factory.Gone = true;
        var faults = _h.Simulator.Faults(1);
        faults.DropSeconds = 3;
        faults.DropPercent = 100;

        SessionHarness.Until(() => !session.IsOpen, "the slot to disconnect", 30);
        session.IsConnected(1).ShouldBeFalse();
        session.IsConnected(2).ShouldBeFalse();
        Should.Throw<MountNotConnectedException>(() => _ = session.Mount);

        factory.Gone = false;
        faults.DropPercent = 0;
        Thread.Sleep(3500); // the silence runs out
        session.Connect(1);
        session.IsConnected(1).ShouldBeTrue();
        session.IsConnected(2).ShouldBeFalse();
    }

    [Fact]
    public void An_ordinary_disconnection_raises_no_warning()
    {
        _h.Session().Connect(1);

        _h.Session().Disconnect(1);
        Thread.Sleep(300);

        _h.Monitor.Entries.ShouldNotContain(e => e.Type == MonitorType.Warning || e.Type == MonitorType.Error);
    }
}
