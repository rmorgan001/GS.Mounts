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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The serial port or network address of a mount, chosen on its setup page.</summary>
public sealed class ConnectionSetupTests : IDisposable
{
    private static readonly UsbAdapter Cable = new(0x0403, 0x6001, "A10KXYZA");

    private readonly SessionHarness _h = new();
    private List<SerialPortChoice> _ports = [new("COM1", null), new("COM3", Cable)];

    private bool _fails;

    public void Dispose() => _h.Dispose();

    private SlotSetup Service() =>
        new(_h.Slots, _h.Settings, [.. _h.Services.Drivers, new SkyWatcherDriverFactory()],
            () => _fails ? throw new InvalidOperationException("The ports cannot be read") : _ports);

    private SlotSetupViewModel View(int slot = 6) => new(Service(), slot);

    private SlotSetupViewModel SkyWatcher(int slot = 6)
    {
        var view = View(slot);
        view.DriverId = "SkyWatcher";
        return view;
    }

    private void Saved(TransportSettings? transport) =>
        _h.Settings.Save(new SlotSettings { Slot = 6, DriverId = "SkyWatcher", Transport = transport });

    private static TransportSettings Serial(string port, UsbAdapter? adapter = null, int baud = 115200) =>
        new() { Kind = TransportKind.Serial, FallbackPort = port, Usb = adapter, Baud = baud };

    private TransportSettings? Kept => _h.Settings.GetSlot(6).Transport;

    [Fact]
    public void Only_a_driver_that_uses_a_port_asks_for_a_connection()
    {
        var view = View();
        view.NeedsConnection.ShouldBeFalse();

        view.DriverId = "SkyWatcher";

        view.NeedsConnection.ShouldBeTrue();
    }

    [Fact]
    public void With_nothing_saved_the_usual_values_are_offered_and_nothing_is_saved_until_chosen()
    {
        var view = SkyWatcher();

        view.ConnectionKind.ShouldBe(TransportKind.Serial);
        view.SerialPort.ShouldBeEmpty();
        view.Baud.ShouldBe("115200");
        view.BaudChoices.ShouldContain("9600");
        view.NetworkAddress.ShouldBe("192.168.4.1");
        view.NetworkPort.ShouldBe("11880");
        view.PortOptions.Select(p => p.Port).ShouldBe(["COM1", "COM3"]);

        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBeNull();
    }

    [Fact]
    public void A_chosen_port_is_saved_with_its_adapter_s_identity_and_the_speed()
    {
        var view = SkyWatcher();
        view.SerialPort = "COM3";
        view.Baud = "9600";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept.ShouldBe(Serial("COM3", Cable, 9600));
        view.SerialPort.ShouldBe("COM3");
    }

    [Fact]
    public void Choosing_a_port_without_an_identity_forgets_the_old_adapter()
    {
        Saved(Serial("COM3", Cable));
        var view = View();
        view.SerialPort = "COM1";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept.ShouldBe(Serial("COM1"));
    }

    [Fact]
    public void A_network_address_and_port_are_saved()
    {
        var view = SkyWatcher();
        view.ConnectionKind = TransportKind.Udp;
        view.NetworkAddress = " 10.0.0.7 ";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept!.Kind.ShouldBe(TransportKind.Udp);
        Kept.Udp.ShouldBe(new UdpEndpoint("10.0.0.7", 11880));
        view.ConnectionKind.ShouldBe(TransportKind.Udp);
        view.NetworkAddress.ShouldBe("10.0.0.7");
    }

    [Theory]
    [InlineData("", "11880")]
    [InlineData("10.0.0.7", "70000")]
    [InlineData("10.0.0.7", "port")]
    public void An_address_or_port_that_cannot_be_used_is_refused(string address, string port)
    {
        var view = SkyWatcher();
        view.ConnectionKind = TransportKind.Udp;
        (view.NetworkAddress, view.NetworkPort) = (address, port);

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNullOrEmpty();
        Kept.ShouldBeNull();
    }

    [Fact]
    public void An_unplugged_port_stays_listed_as_missing_and_keeps_its_adapter()
    {
        _ports = [new("COM1", null)];
        Saved(Serial("COM3", Cable));
        var view = View();

        view.SerialPort.ShouldBe("COM3");
        view.PortOptions.Single(p => p.Port == "COM3").Present.ShouldBeFalse();
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBe(Serial("COM3", Cable));

        view.Baud = "9600";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBe(Serial("COM3", Cable, 9600));
    }

    [Fact]
    public void An_adapter_that_has_moved_is_shown_on_the_port_it_is_on_now()
    {
        Saved(Serial("COM9", Cable));

        View().SerialPort.ShouldBe("COM3");
    }

    [Fact]
    public void Choosing_no_port_removes_the_connection()
    {
        Saved(Serial("COM1"));
        var view = View();
        view.SerialPort = "";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept.ShouldBeNull();
    }

    [Fact]
    public void A_mount_moved_to_the_simulator_keeps_its_connection()
    {
        Saved(Serial("COM1"));
        var view = View();
        view.DriverId = "Simulator";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept.ShouldBe(Serial("COM1"));
    }

    [Fact]
    public void Refreshing_picks_up_a_cable_just_plugged_in_and_leaves_what_has_been_typed()
    {
        _ports = [];
        var view = SkyWatcher();
        view.NoPorts.ShouldBeTrue();
        (view.DisplayName, view.Baud) = ("EQ6-R", "9600");

        _ports = [new("COM3", Cable)];
        view.RefreshPorts();

        view.NoPorts.ShouldBeFalse();
        view.PortOptions.Select(p => p.Port).ShouldBe(["COM3"]);
        (view.DriverId, view.DisplayName, view.Baud).ShouldBe(("SkyWatcher", "EQ6-R", "9600"));
    }

    [Fact]
    public void Refreshing_follows_a_saved_adapter_to_the_port_it_turns_up_on()
    {
        _ports = [];
        Saved(Serial("COM9", Cable));
        var view = View();
        view.SerialPort.ShouldBe("COM9");

        _ports = [new("COM3", Cable)];
        view.RefreshPorts();

        view.SerialPort.ShouldBe("COM3");
        view.PortOptions.Select(p => p.Port).ShouldBe(["COM3"]);
        // Nothing has been chosen, so saving leaves the connection as it was.
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBe(Serial("COM9", Cable));
    }

    [Fact]
    public void Refreshing_does_not_move_a_port_the_owner_has_just_chosen()
    {
        _ports = [new("COM1", null)];
        Saved(Serial("COM9", Cable));
        var view = View();
        view.SerialPort = "COM1";

        _ports = [new("COM1", null), new("COM3", Cable)];
        view.RefreshPorts();

        view.SerialPort.ShouldBe("COM1");
    }

    [Fact]
    public void Ports_that_cannot_be_listed_are_reported()
    {
        var view = SkyWatcher();
        _fails = true;

        view.RefreshPorts();

        view.ErrorMessage.ShouldBe("The ports cannot be read");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_card_can_look_for_ports_again_and_says_when_there_are_none(bool none)
    {
        if (none) _ports = [];
        Saved(null);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), setup: Service());
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/6/setup"));

        var card = Regex.Match(page, "<div class=\"cards settings\"[^>]*>.*?<section[^>]*>(.*?)</section>",
            RegexOptions.Singleline).Groups[1].Value;
        Regex.IsMatch(card, "<button[^>]*>Refresh ports</button>").ShouldBeTrue();
        card.Contains("No serial ports found").ShouldBe(none);
    }

    [Fact]
    public void Changing_only_the_speed_keeps_the_saved_adapter_although_another_now_has_its_port()
    {
        Saved(Serial("COM3", Cable));
        _ports = [new("COM3", new UsbAdapter(0x067B, 0x23D3, "OTHER"))];
        var view = View();
        view.Baud = "9600";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Kept.ShouldBe(Serial("COM3", Cable, 9600));
    }

    [Fact]
    public void The_page_opens_and_saves_although_the_ports_cannot_be_listed()
    {
        Saved(Serial("COM3", Cable));
        _fails = true;

        var view = View();

        view.ErrorMessage.ShouldBe("The ports cannot be read");
        view.SerialPort.ShouldBe("COM3");
        view.DisplayName = "Roof";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBe(Serial("COM3", Cable));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_port_saved_in_another_case_is_the_port_that_is_there(bool pluggedInLater)
    {
        if (pluggedInLater) _ports = [];
        Saved(Serial("com3"));
        var view = View();
        _ports = [new("COM1", null), new("COM3", Cable)];
        if (pluggedInLater) view.RefreshPorts();

        view.SerialPort.ShouldBe("COM3");
        view.PortOptions.Select(p => (p.Port, p.Present)).ShouldBe([("COM1", true), ("COM3", true)]);
        view.Baud = "9600";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Kept.ShouldBe(Serial("COM3", Cable, 9600));
    }

    [Theory]
    [InlineData("SkyWatcher", true)]
    [InlineData("Simulator", false)]
    public async Task The_connection_is_in_the_mount_s_own_card_when_the_driver_needs_one(string driver, bool shown)
    {
        _h.Settings.Save(driver == "Simulator"
            ? SessionHarness.Simulated(6)
            : new SlotSettings { Slot = 6, DriverId = driver, Transport = Serial("COM3", Cable) });
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), setup: Service());
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/6/setup"));

        var card = Regex.Match(page, "<div class=\"cards settings\"[^>]*>.*?<section[^>]*>(.*?)</section>",
            RegexOptions.Singleline).Groups[1].Value;
        card.ShouldContain("Driver");
        card.Contains("Connection").ShouldBe(shown);
        card.Contains("Baud rate").ShouldBe(shown);
        card.Contains("COM3 (USB)").ShouldBe(shown);
    }
}
