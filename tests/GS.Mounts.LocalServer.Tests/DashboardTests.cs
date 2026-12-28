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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The mount dashboard (spec section 13.1).</summary>
public sealed class DashboardTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly PulseHistory _pulses = new();
    private readonly SlotManager _slots;
    private readonly SlotDirectory _directory;

    public DashboardTests()
    {
        _slots = new SlotManager(_h.Services with { Pulses = _pulses });
        _directory = new SlotDirectory(_slots, _h.Settings, _pulses);
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private MountDashboardViewModel View(int slot = 1)
    {
        var view = new MountDashboardViewModel(_directory.Panel(slot));
        view.Refresh();
        return view;
    }

    private MountDashboardViewModel Connected()
    {
        var view = View();
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    private void WaitUntilStill(MountDashboardViewModel view) => SessionHarness.Until(() =>
    {
        view.Refresh();
        return view.State.Snapshot!.Slew == SlewState.None;
    }, "the motion", 30);

    [Fact]
    public void A_disconnected_slot_shows_that_and_nothing_else()
    {
        var view = View();

        view.State.Connected.ShouldBeFalse();
        view.State.Snapshot.ShouldBeNull();
        view.State.Capabilities.ShouldBeNull();
        view.State.Link.ShouldBeNull();
    }

    [Fact]
    public void The_interface_connects_as_one_client_among_others()
    {
        _slots[1].Connect(7);
        var view = Connected();

        view.State.Clients.ShouldBe(2);
        view.State.ConnectedHere.ShouldBeTrue();
        view.ConnectCommand.Execute(null); // once is enough
        view.State.Clients.ShouldBe(2);

        view.DisconnectCommand.Execute(null);

        view.State.ConnectedHere.ShouldBeFalse();
        view.State.Connected.ShouldBeTrue(); // the other client keeps it
        view.State.Clients.ShouldBe(1);
    }

    [Fact]
    public void An_unconfigured_slot_says_why_it_cannot_connect()
    {
        var view = View(4);

        view.ConnectCommand.Execute(null);

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("not configured");
        view.State.Connected.ShouldBeFalse();
    }

    [Fact]
    public void Shows_telemetry_capabilities_and_link_statistics()
    {
        var view = Connected();
        // The figures come with the polls, whenever this computer gets to them.
        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.State is { Stale: false, Link.Normal.AverageRoundTrip.Ticks: > 0 };
        }, "the link's figures and a fresh reading", 30);

        view.State.Snapshot!.AtHome.ShouldBeTrue();
        view.State.Capabilities!.CanPark.ShouldBeTrue();
        view.State.Mode.ShouldBe(AlignmentMode.GermanPolar);
        view.State.Link!.Normal.AverageRoundTrip.ShouldBeGreaterThan(TimeSpan.Zero);
        view.State.Stale.ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void Tracks_slews_syncs_parks_and_finds_home()
    {
        var view = Connected();
        view.ToggleTrackingCommand.Execute(null);
        view.State.Snapshot!.Tracking.ShouldBeTrue();

        // Six hours west and near the pole: a short slew from home.
        var ra = (view.State.Snapshot.SiderealTimeHours - 6 + 24) % 24;
        view.TargetRightAscension = ra.ToString("F5", System.Globalization.CultureInfo.CurrentCulture);
        view.TargetDeclination = 86.ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.SlewCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        view.State.Snapshot!.Slew.ShouldBe(SlewState.RaDec);
        WaitUntilStill(view);
        view.State.Snapshot!.RaDec.DeclinationDegrees.ShouldBe(86, 0.01);

        view.TargetDeclination = 85.ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.SyncCommand.Execute(null);
        view.State.Snapshot!.RaDec.DeclinationDegrees.ShouldBe(85, 0.01);

        view.ParkCommand.Execute(null);
        WaitUntilStill(view);
        view.State.Snapshot!.AtPark.ShouldBeTrue();
        view.UnparkCommand.Execute(null);
        view.State.Snapshot!.AtPark.ShouldBeFalse();
        view.SetParkCommand.Execute(null);
        view.FindHomeCommand.Execute(null);
        WaitUntilStill(view);
        view.State.Snapshot!.AtHome.ShouldBeTrue();
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public void A_refusal_is_shown_and_cleared_by_the_next_success()
    {
        var view = Connected();
        view.TargetRightAscension = "1";
        view.TargetDeclination = "20";

        view.SlewCommand.Execute(null); // tracking is off

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("tracking");
        view.ToggleTrackingCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
    }

    [Theory]
    [InlineData("", "20")]
    [InlineData("1", "north")]
    [InlineData("25", "20")]
    public void A_target_that_is_not_a_position_is_refused(string ra, string dec)
    {
        var view = Connected();
        view.ToggleTrackingCommand.Execute(null);
        view.TargetRightAscension = ra;
        view.TargetDeclination = dec;

        view.SlewCommand.Execute(null);

        view.ErrorMessage.ShouldNotBeNull();
        view.State.Snapshot!.Slew.ShouldBe(SlewState.None);
    }

    [Fact]
    public void The_interface_may_command_under_API_control()
    {
        _h.Configure(1, s => s with { ControlMode = ControlMode.ApiExclusive });
        var view = Connected();

        view.ToggleTrackingCommand.Execute(null);

        view.ErrorMessage.ShouldBeNull();
        view.State.ControlMode.ShouldBe(ControlMode.ApiExclusive);
    }

    [Theory]
    [InlineData(Axis.Axis1, 1)]
    [InlineData(Axis.Axis2, -1)]
    public async Task A_direction_button_moves_while_held(Axis axis, int sign)
    {
        var view = Connected();
        view.MoveRate = 2;

        await view.StartMove(axis, sign);
        _slots[1].Mount.Layer.DesiredRate(axis).ShouldBe(2 * sign);
        await view.StopMove(axis);

        _slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    // A browser that closes or loses the server while a button is down never reports the button coming up.
    [Fact]
    public async Task Closing_the_page_stops_a_held_move()
    {
        var view = Connected();
        await view.StartMove(Axis.Axis1, 1);

        view.Dispose();

        _slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    // Blazor keeps a page whose browser has gone for some minutes before closing it.
    [Fact]
    public async Task Losing_the_browser_stops_a_held_move_at_once()
    {
        var view = Connected();
        var watch = new ConnectionWatch();
        var released = Task.CompletedTask;
        watch.Lost += () => released = view.ReleaseMoves();
        await view.StartMove(Axis.Axis1, 1);

        await watch.OnConnectionDownAsync(null!, CancellationToken.None);
        await released;

        _slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public async Task Closing_the_page_leaves_a_slew_alone()
    {
        var view = Connected();
        view.FindHomeCommand.Execute(null);
        await view.StartMove(Axis.Axis2, -1);
        await view.StopMove(Axis.Axis2);
        view.ParkCommand.Execute(null);

        view.Dispose();

        _slots[1].Mount.Layer.SlewState.ShouldBe(SlewState.Park);
    }

    [Fact]
    public async Task Abort_and_stop_end_motion()
    {
        var view = Connected();
        await view.StartMove(Axis.Axis1, 1);

        view.AbortCommand.Execute(null);

        _slots[1].Mount.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Guide_pulses_are_listed()
    {
        var view = Connected();
        view.ToggleTrackingCommand.Execute(null);

        view.Pulse(GuideDirection.North, 100);

        SessionHarness.Until(() =>
        {
            view.Refresh();
            return view.State.Pulses.Count == 1;
        }, "the pulse");
        view.State.Pulses[0].RequestedMilliseconds.ShouldBe(100);
    }

    [Fact]
    public void Only_the_latest_pulses_are_kept()
    {
        var history = new PulseHistory();
        for (var i = 1; i <= 150; i++)
            history.Add(new(1, Axis.Axis1, DateTime.UtcNow, i, i, 0.001, false));
        history.Add(new(2, Axis.Axis1, DateTime.UtcNow, 7, 7, 0.001, false));

        history.Of(1).Count.ShouldBe(PulseHistory.Kept);
        history.Of(1)[^1].RequestedMilliseconds.ShouldBe(150);
        history.Of(2).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_dashboard_page_is_served_and_linked()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, _directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var overview = await client.GetStringAsync("/");
        var page = await client.GetStringAsync("/mount/1");
        var absent = await client.GetAsync("/mount/9");

        overview.ShouldContain("href=\"mount/1\"");
        page.ShouldContain("GS Mount 1");
        // The button itself: "Connect" is also part of "Disconnect" and of "connected".
        Regex.IsMatch(page, "<button [^>]*>\\s*Connect\\s*</button>").ShouldBeTrue(page);
        (await absent.Content.ReadAsStringAsync()).ShouldContain("no such mount", Case.Insensitive);
    }
}
