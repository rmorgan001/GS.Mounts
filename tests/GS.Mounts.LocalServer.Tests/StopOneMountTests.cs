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
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The stop button of one mount's page.</summary>
public sealed class StopOneMountTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private void Moving(int slot, long client)
    {
        _h.Slots[slot].Connect(client);
        _h.Slots[slot].Command(layer => layer.Tracking = true);
        _h.Slots[slot].Command(layer => layer.MoveAxis(Axis.Axis1, 1));
    }

    [Fact]
    public void It_stops_its_own_mount_and_leaves_the_others_running()
    {
        _h.Configure(2);
        // Connected by applications, not by these pages.
        Moving(1, client: 7);
        Moving(2, client: 8);
        var view = new MountDashboardViewModel(Directory.Panel(1));

        view.Stop();

        var stopped = _h.Slots[1].Mount.Layer;
        SessionHarness.Until(() => !stopped.Slewing, "mount 1 to stop");
        stopped.Tracking.ShouldBeFalse();
        var other = _h.Slots[2].Mount.Layer;
        other.Tracking.ShouldBeTrue();
        other.Slewing.ShouldBeTrue();
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public void Pressing_it_without_a_connection_is_harmless()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));

        view.Stop();

        view.ErrorMessage.ShouldBeNull();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public async Task It_is_at_the_top_of_each_mounts_page_connected_or_not(int slot, bool connected)
    {
        if (connected)
        {
            _h.Configure(slot);
            _h.Slots[slot].Connect(7);
        }
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/mount/{slot}"));

        var head = Regex.Match(page, "<div class=\"dash-head\">(.*?)<div class=\"bar toolbar\">",
            RegexOptions.Singleline).Groups[1].Value;
        var button = Regex.Match(head, "<button[^>]*class=\"stop stop-one\"[^>]*>(.*?)</button>",
            RegexOptions.Singleline);
        button.Success.ShouldBeTrue();
        button.Groups[1].Value.Trim().ShouldBe($"STOP MOUNT {slot}");
        button.Value.ShouldNotContain("disabled");
    }
}
