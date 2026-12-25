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
using System.Net;
using System.Net.Sockets;
using System.Text;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Transports;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The serial and UDP transports; UDP is tried against a socket on this machine.</summary>
public sealed class TransportTests : IDisposable
{
    private readonly UdpClient _mount = new(new IPEndPoint(IPAddress.Loopback, 0));

    public void Dispose() => _mount.Dispose();

    private int MountPort => ((IPEndPoint)_mount.Client.LocalEndPoint!).Port;

    // How long a reply that is on its way is waited for. It comes in a moment; the wait is long so that a build
    // computer busy with other tests, which can stop a thread for a second and more, is not taken for a silent mount.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // What an unplugged adapter leads to: the words go into the log and onto the Notices page.
    [Fact]
    public void A_serial_port_that_is_not_there_says_so_in_words()
    {
        using var port = new SerialTransport("COM251", 9600);

        var missing = Should.Throw<FileNotFoundException>(port.Open);

        missing.Message.ShouldBe("COM251 is not there (is the cable unplugged?)");
    }

    private UdpTransport Open()
    {
        var transport = new UdpTransport("127.0.0.1", MountPort);
        transport.Open();
        return transport;
    }

    // Answers the next datagram with the given reply. On a thread of its own: the tests wait for the reply on theirs,
    // and the thread pool, busy with other tests, can be longer than that wait in getting round to it.
    private Task<string> Answer(string reply) => Task.Factory.StartNew(() =>
    {
        var from = new IPEndPoint(IPAddress.Any, 0);
        var received = _mount.Receive(ref from);
        var bytes = Encoding.ASCII.GetBytes(reply);
        _mount.Send(bytes, bytes.Length, from);
        return Encoding.ASCII.GetString(received);
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [Fact]
    public async Task A_UDP_command_is_one_datagram_and_its_reply_is_read_back()
    {
        using var transport = Open();
        var seen = Answer("=020883\r");

        transport.Write(":e1\r"u8);
        var buffer = new byte[32];
        var count = transport.Read(buffer, Patience);

        (await seen).ShouldBe(":e1\r");
        Encoding.ASCII.GetString(buffer, 0, count).ShouldBe("=020883\r");
    }

    [Fact]
    public async Task A_reply_can_be_read_in_pieces()
    {
        using var transport = Open();
        var seen = Answer("=020883\r");
        transport.Write(":e1\r"u8);

        var buffer = new byte[3];
        var first = transport.Read(buffer, Patience);
        var text = Encoding.ASCII.GetString(buffer, 0, first);
        var rest = new byte[16];
        text += Encoding.ASCII.GetString(rest, 0, transport.Read(rest, Patience));

        (await seen).ShouldBe(":e1\r");
        first.ShouldBe(3);
        text.ShouldBe(Encoding.ASCII.GetString(new byte[] { 61, 48, 50, 48, 56, 56, 51, 13 }));
    }

    [Fact]
    public void Nothing_arriving_within_the_timeout_reads_as_zero_bytes()
    {
        using var transport = Open();

        transport.Read(new byte[8], TimeSpan.FromMilliseconds(50)).ShouldBe(0);
    }

    [Fact]
    public async Task Discarding_input_throws_away_a_late_reply()
    {
        using var transport = Open();
        var seen = Answer("=1\r");
        transport.Write(":a1\r"u8);
        await seen;
        SpinWait.SpinUntil(() => transport.BytesToRead > 0, Patience).ShouldBeTrue();

        transport.DiscardInput();

        transport.BytesToRead.ShouldBe(0);
        transport.Read(new byte[8], TimeSpan.FromMilliseconds(50)).ShouldBe(0);
    }

    [Fact]
    public void A_closed_UDP_transport_can_be_opened_again()
    {
        using var transport = Open();
        transport.Close();
        transport.IsOpen.ShouldBeFalse();

        transport.Open();

        transport.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void A_UDP_mount_and_a_serial_port_name_what_only_one_slot_may_use()
    {
        new UdpTransport("Mount.Local", 11880).ExclusiveKey.ShouldBe("udp:mount.local:11880");
        using var serial = new SerialTransport("com7", 9600);
        serial.ExclusiveKey.ShouldBe("COM7");
        serial.Description.ShouldBe("com7 at 9600 baud");
        serial.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void A_serial_port_needs_a_name() =>
        Should.Throw<ArgumentException>(() => new SerialTransport(" ", 9600));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_port_is_not_given_the_identity_of_an_adapter_that_is_not_plugged_in(bool presentFirst)
    {
        // The registry keeps the port name of every adapter there has been.
        UsbEntry gone = new("USB", "VID_0403&PID_6001", "GONE", "COM3");
        UsbEntry here = new("USB", "VID_067B&PID_23D3", "HERE", "COM4");
        var entries = presentFirst ? new[] { here, gone } : [gone, here];

        var adapters = UsbPorts.AdaptersOn(entries, id => id == @"USB\VID_067B&PID_23D3\HERE");

        adapters.Keys.ShouldBe(["COM4"]);
        adapters["COM4"].Serial.ShouldBe("HERE");
    }

    [Fact]
    public void Windows_is_asked_whether_a_device_is_there_now()
    {
        // The root of the device tree is always there.
        UsbPorts.IsPresent(@"HTREE\ROOT\0").ShouldBeTrue();
        UsbPorts.IsPresent(@"USB\VID_FFFF&PID_FFFF\NOT-A-REAL-ADAPTER").ShouldBeFalse();
    }

    [Fact]
    public void An_adapter_that_is_not_plugged_in_falls_back_to_the_saved_port_name()
    {
        var transport = new TransportSettings
        {
            Kind = TransportKind.Serial,
            Usb = new UsbAdapter(0xFFFF, 0xFFFF, "NOT-A-REAL-ADAPTER"),
            FallbackPort = "COM9"
        };

        UsbPorts.PortOf(transport).ShouldBe("COM9");
        UsbPorts.PortOf(new TransportSettings { Kind = TransportKind.Serial }).ShouldBeNull();
    }

    [Fact]
    public void The_factory_makes_the_transport_a_slot_s_settings_describe()
    {
        var serial = TransportFactory.Create(new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM5", Baud = 9600 });
        serial.ShouldBeOfType<SerialTransport>().ExclusiveKey.ShouldBe("COM5");
        serial.Dispose();

        TransportFactory.Create(new TransportSettings { Kind = TransportKind.Udp, Udp = new UdpEndpoint("192.168.4.1", 11880) })
            .ShouldBeOfType<UdpTransport>().ExclusiveKey.ShouldBe("udp:192.168.4.1:11880");
    }

    [Fact]
    public void The_factory_refuses_settings_that_name_no_port_or_address_or_are_for_the_simulator()
    {
        Should.Throw<InvalidOperationException>(() => TransportFactory.Create(new TransportSettings { Kind = TransportKind.Serial }));
        Should.Throw<InvalidOperationException>(() => TransportFactory.Create(new TransportSettings { Kind = TransportKind.Udp }));
        Should.Throw<InvalidOperationException>(() => TransportFactory.Create(new TransportSettings { Kind = TransportKind.Simulated }));
    }
}
