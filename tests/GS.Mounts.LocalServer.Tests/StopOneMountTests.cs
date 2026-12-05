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
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Stop in a mount page's Actions card: it asks, then stops that mount, tracking included.</summary>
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
    public void It_stops_its_own_mount_and_its_tracking_and_leaves_the_others_running()
    {
        _h.Configure(2);
        // Connected by applications, not by these pages.
        Moving(1, client: 7);
        Moving(2, client: 8);
        var view = new MountDashboardViewModel(Directory.Panel(1));

        view.Stop();

        var stopped = _h.Slots[1].Mount.Layer;
        SessionHarness.Until(() => !stopped.Slewing, "GS Mount 1 to stop");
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

    [Fact]
    public async Task It_is_one_button_and_is_never_disabled()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        var actions = Regex.Match(page, "<section class=\"card-actions\"[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value;
        var first = Regex.Match(actions, "<button[^>]*>(.*?)</button>", RegexOptions.Singleline);
        first.Value.ShouldContain("class=\"stop stop-one\"");
        first.Groups[1].Value.Trim().ShouldBe("Stop");
        first.Value.ShouldNotContain("disabled");
        // The question is drawn only once the button is pressed.
        actions.ShouldNotContain("including its tracking");
        Regex.Matches(actions, ">\\s*Stop[^<]*</button>").Count.ShouldBe(1);
    }
}
