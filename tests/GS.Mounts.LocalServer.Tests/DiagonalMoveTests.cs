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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The hand control's diagonal buttons, which move both axes while held.</summary>
public sealed class DiagonalMoveTests : IDisposable
{
    private static readonly (Axis, int)[] Diagonal = [(Axis.Axis1, 1), (Axis.Axis2, -1)];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private MountDashboardViewModel Connected(bool secondAxis = true)
    {
        _h.Configure(1, s => secondAxis
            ? s
            : s with { DriverSettings = new JsonObject { ["capabilities"] = new JsonObject { ["canMoveAxis2"] = false } } });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    private (double One, double Two) Axes(MountDashboardViewModel view)
    {
        view.Refresh();
        var snapshot = view.State.Snapshot.ShouldNotBeNull();
        return (snapshot.Axis1.Degrees, snapshot.Axis2.Degrees);
    }

    private bool Slewing => _h.Slots[1].Mount.Layer.Slewing;

    [Fact]
    public async Task Both_axes_move_each_its_way_while_held_and_stop_on_release()
    {
        var view = Connected();
        var before = Axes(view);

        await view.StartMoves(Diagonal);
        SessionHarness.Until(() =>
        {
            var now = Axes(view);
            return now.One > before.One + 0.05 && now.Two < before.Two - 0.05;
        }, "both axes to move");
        await view.StopMoves(Diagonal);

        view.ErrorMessage.ShouldBeNull();
        SessionHarness.Until(() => !Slewing, "both to stop");
    }

    // Half a diagonal is not what was asked.
    [Fact]
    public async Task If_one_axis_is_refused_neither_is_left_moving()
    {
        var view = Connected(secondAxis: false);

        await view.StartMoves(Diagonal);

        view.ErrorMessage.ShouldNotBeNull();
        SessionHarness.Until(() => !Slewing, "the first axis to stop");
        await view.StopMoves(Diagonal);
        view.ErrorMessage.ShouldNotBeNull(); // the release leaves the reason to be read
    }

    [Fact]
    public async Task Leaving_the_page_stops_both()
    {
        var view = Connected();
        await view.StartMoves(Diagonal);

        await view.ReleaseMoves();

        SessionHarness.Until(() => !Slewing, "both to stop");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_pad_has_eight_buttons_and_a_diagonal_needs_both_axes(bool secondAxis)
    {
        Connected(secondAxis);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        var pad = Regex.Match(page, "<div class=\"pad\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        var buttons = Regex.Matches(pad, "<button[^>]*>").Select(m => m.Value)
            .Where(b => !b.Contains("class=\"spiral\"")).ToArray();
        buttons.Length.ShouldBe(8);
        foreach (var place in new[] { "up-left", "up-right", "down-left", "down-right" })
            buttons.Single(b => b.Contains($"class=\"{place}\"")).Contains("disabled").ShouldBe(!secondAxis, place);
        buttons.Single(b => b.Contains("class=\"left\"")).ShouldNotContain("disabled");
    }
}
