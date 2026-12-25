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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The web interface's server, shell and overview (spec section 13).</summary>
public sealed class WebUiTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private static int FreePort() => TestPort.Next();

    private Task<WebUiHost> Start(int port) => WebUiHost.StartAsync(port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));

    [Fact]
    public void The_overview_lists_every_slot()
    {
        _h.Configure(2, s => s with { DisplayName = "Bench", ControlMode = ControlMode.AscomOnly });

        var view = new OverviewViewModel(Directory);
        view.Refresh();

        view.Slots.Select(s => s.Slot).ShouldBe([1, 2, 3, 4, 5, 6]);
        var bench = view.Slots[1];
        bench.DisplayName.ShouldBe("Bench");
        bench.DriverId.ShouldBe("Simulator");
        bench.Link.ShouldBe(LinkState.Disconnected);
        bench.Clients.ShouldBe(0);
        bench.PollsPerSecond.ShouldBeNull();
        bench.ControlMode.ShouldBe(ControlMode.AscomOnly);
        view.Slots[2].DriverId.ShouldBeNull();
    }

    [Fact]
    public void A_connected_slot_shows_its_clients_and_achieved_poll_rate()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Connect(2);

        // Idle polls are 50 ms apart. The rate is of the latest few polls, so a busy computer that polls late for a
        // while is waited on until it keeps time: the rate when moving, 50 a second, would never be in this range.
        SessionHarness.Until(() => Directory.Overview()[0].PollsPerSecond is >= 10 and <= 22, "the idle poll rate");
        var row = Directory.Overview()[0];

        row.Link.ShouldBe(LinkState.Connected);
        row.Clients.ShouldBe(2);
    }

    [Theory]
    [InlineData(TransportKind.Serial, "COM5", null, "COM5")]
    [InlineData(TransportKind.Udp, null, "192.168.4.1", "192.168.4.1")]
    public void The_overview_shows_the_connection(TransportKind kind, string? port, string? address, string shown)
    {
        _h.Configure(1, s => s with
        {
            DriverId = "OnAWire",
            Transport = new TransportSettings { Kind = kind, FallbackPort = port, Udp = new UdpEndpoint(address ?? "", 11880) }
        });

        Directory.Overview()[0].Port.ShouldBe(shown);
    }

    // A port can be left in the settings, as an import from GSServer leaves one; the simulator talks through none.
    [Fact]
    public void The_simulator_shows_no_port()
    {
        _h.Configure(1, s => s with
        {
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM3" }
        });

        Directory.Overview()[0].Port.ShouldBeNull();
        _h.Settings.GetSlot(1).Transport!.FallbackPort.ShouldBe("COM3");
    }

    [Fact]
    public void Stop_all_stops_every_mount()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.MoveAxis(Axis.Axis1, 1));

        new OverviewViewModel(Directory).StopAllCommand.Execute(null);

        _h.Slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public async Task Serves_the_overview_with_stop_all_and_the_night_theme()
    {
        _h.Configure(1, s => s with { DisplayName = "Bench" });
        await using var host = await Start(FreePort());
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/");

        page.ShouldContain("GreenSwamp Mounts");
        page.ShouldContain("STOP ALL");
        page.ShouldContain("Night");
        page.ShouldContain("Bench");
        page.ShouldContain("GS Mount 6");
        page.ShouldContain("Not configured");
    }

    [Theory]
    [InlineData("/_framework/blazor.web.js")]
    [InlineData("/_content/GS.Mounts.WebUI/app.css")]
    [InlineData("/_content/GS.Mounts.WebUI/theme.js")]
    [InlineData("/_content/GS.Mounts.WebUI/moon.js")]
    [InlineData("/_content/GS.Mounts.WebUI/busters.js")]
    [InlineData("/_content/GS.Mounts.WebUI/eggsound.js")]
    [InlineData("/_content/GS.Mounts.WebUI/sweeper.js")]
    [InlineData("/_content/GS.Mounts.WebUI/pip.js")]
    public async Task Serves_its_own_scripts_and_styles(string path)
    {
        await using var host = await Start(FreePort());
        using var client = new HttpClient { BaseAddress = host.Address };

        var response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync()).Length.ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task Every_page_loads_the_scripts_behind_the_moons()
    {
        await using var host = await Start(FreePort());
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/");
        page.ShouldContain("_content/GS.Mounts.WebUI/moon.js");
        page.ShouldContain("_content/GS.Mounts.WebUI/busters.js");
        page.ShouldContain("_content/GS.Mounts.WebUI/eggsound.js");
        page.ShouldContain("_content/GS.Mounts.WebUI/sweeper.js");
        page.ShouldContain("_content/GS.Mounts.WebUI/pip.js");
    }

    // No access from the network unless it is asked for, which is a later phase.
    [Fact]
    public async Task Listens_on_this_computer_only()
    {
        var port = FreePort();

        await using var host = await Start(port);

        host.Address.ShouldBe(new Uri($"http://127.0.0.1:{port}/"));
    }

    // A page asks for many files; the log is for what happens to the mounts.
    [Fact]
    public async Task Ordinary_web_requests_are_not_logged()
    {
        await using var host = await Start(FreePort());
        using var client = new HttpClient { BaseAddress = host.Address };

        await client.GetStringAsync("/");

        _h.Monitor.Entries.ShouldNotContain(e => e.Message.Contains("Request starting"));
    }

    [Fact]
    public async Task A_port_in_use_is_reported()
    {
        var port = FreePort();
        await using var first = await Start(port);

        await Should.ThrowAsync<IOException>(() => Start(port));
    }

    [Fact]
    public void An_open_browser_counts_as_activity()
    {
        var circuits = new CircuitTracker(_h.Clock);
        circuits.LastActivity.ShouldBeNull();

        circuits.Opened();
        var during = circuits.LastActivity.ShouldNotBeNull();
        // Only so that time passes: what is read is worked out from the clock when it is asked for, and no thread
        // has to get anything done meanwhile.
        Thread.Sleep(20);
        circuits.LastActivity.ShouldNotBeNull().ShouldBeGreaterThan(during);
        circuits.Closed();
        var after = circuits.LastActivity.ShouldNotBeNull();
        Thread.Sleep(20);

        circuits.LastActivity.ShouldBe(after);
    }
}
