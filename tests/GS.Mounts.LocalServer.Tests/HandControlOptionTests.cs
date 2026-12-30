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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The hand control's one click, its direction switches and its spiral search.</summary>
public sealed class HandControlOptionTests : IDisposable
{
    private static readonly (Axis, int)[] Up = [(Axis.Axis2, -1)];
    private static readonly (Axis, int)[] Left = [(Axis.Axis1, 1)];
    private static readonly (Axis, int)[] Corner = [(Axis.Axis1, 1), (Axis.Axis2, -1)];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private MountDashboardViewModel Connected()
    {
        // A quick simulator, so that the long slews of the search tests take little time.
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 } });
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

    private void Still(string what = "the mount to stop") => SessionHarness.Until(() => !Slewing, what);

    // A page's commands reach the mount one after another, so one that moves nothing is done after all those before it.
    private static Task Sent(MountDashboardViewModel view) => view.StartMoves([]);

    // The rate the mount has been told to move an axis at: 0 as soon as a stop has been taken, though it brakes on.
    private double Told(Axis axis) => _h.Slots[1].Mount.Layer.MoveRate(axis);

    // ---- Switching directions --------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false, 1, -1)]
    [InlineData(true, false, -1, -1)]
    [InlineData(false, true, 1, 1)]
    [InlineData(true, true, -1, 1)]
    public async Task A_switched_direction_turns_its_axis_the_other_way(bool eastWest, bool northSouth, int one, int two)
    {
        var view = Connected();
        view.FlipEastWest = eastWest;
        view.FlipNorthSouth = northSouth;
        var before = Axes(view);

        await view.Press(Corner);
        SessionHarness.Until(() =>
        {
            var now = Axes(view);
            return (now.One - before.One) * one > 0.05 && (now.Two - before.Two) * two > 0.05;
        }, "both axes to move the expected ways");
        await view.Release(Corner);

        Still();
    }

    // ---- One click -------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_it_letting_go_stops()
    {
        var view = Connected();

        await view.Press(Up);
        Slewing.ShouldBeTrue();
        await view.Release(Up);

        Still();
    }

    [Fact]
    public async Task With_it_one_click_starts_and_the_next_stops()
    {
        var view = Connected();
        view.OneClick = true;

        await view.Press(Up);
        await view.Release(Up);
        // Still told to move, after anything the release gave the mount.
        await Sent(view);
        Told(Axis.Axis2).ShouldNotBe(0);
        view.IsLatched(Up).ShouldBeTrue();

        await view.Press(Up);
        await view.Release(Up);

        Still();
        view.IsLatched(Up).ShouldBeFalse();
    }

    // As GSServer: while one is moving, any direction button only stops it.
    [Fact]
    public async Task Another_button_stops_the_moving_one_and_starts_nothing()
    {
        var view = Connected();
        view.OneClick = true;
        await view.Press(Up);

        await view.Press(Left);
        await Sent(view);

        // Neither axis is told to move: the first was stopped and no second move was started.
        (Told(Axis.Axis1), Told(Axis.Axis2)).ShouldBe((0, 0));
        Still();
        view.IsLatched(Up).ShouldBeFalse();
        view.IsLatched(Left).ShouldBeFalse();
    }

    [Theory]
    [InlineData("abort")]
    [InlineData("leave")]
    [InlineData("unticked")]
    public async Task A_stop_or_leaving_the_page_ends_it(string how)
    {
        var view = Connected();
        view.OneClick = true;
        await view.Press(Up);

        if (how == "abort") view.AbortCommand.Execute(null);
        else if (how == "leave") await view.ReleaseMoves();
        else view.OneClick = false;

        Still();
        view.IsLatched(Up).ShouldBeFalse();
    }

    [Fact]
    public async Task A_refused_move_is_not_latched()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1)); // not connected
        view.OneClick = true;

        await view.Press(Up);

        view.ErrorMessage.ShouldNotBeNull();
        view.IsLatched(Up).ShouldBeFalse();
    }

    // ---- Spiral search ---------------------------------------------------------------------------------

    private EquatorialCoordinates At(MountDashboardViewModel view)
    {
        view.Refresh();
        return view.State.Snapshot.ShouldNotBeNull().RaDec;
    }

    private void Arrive()
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Slewing)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), "the slew should have ended");
            Thread.Sleep(20);
        }
    }

    // A tracking mount a little off the meridian side it is on, high in the sky.
    private MountDashboardViewModel Pointing()
    {
        var view = Connected();
        view.ToggleTrackingCommand.Execute(null);
        // Wrapped, or the hour before 0 would be refused at some times of day.
        view.TargetRightAscension = Angles.Normalize24(At(view).RightAscensionHours - 1)
            .ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.TargetDeclination = 60.ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.OpenGoTo();
        view.ConfirmSlew();
        view.ErrorMessage.ShouldBeNull();
        Arrive();
        return view;
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void Out_goes_one_point_further_and_in_comes_back()
    {
        var view = Pointing();
        view.SpiralWidthArcseconds = view.SpiralHeightArcseconds = 3600;
        view.SpiralNew();
        var centre = At(view);

        view.SpiralOut();
        view.ErrorMessage.ShouldBeNull();
        view.SpiralIndex.ShouldBe(1);
        Arrive();
        Angles.Normalize12(At(view).RightAscensionHours - centre.RightAscensionHours).ShouldBe(-1.0 / 15, 0.005);
        At(view).DeclinationDegrees.ShouldBe(centre.DeclinationDegrees, 0.1);

        view.SpiralOut();
        Arrive();
        At(view).DeclinationDegrees.ShouldBe(centre.DeclinationDegrees + 1, 0.1);

        view.SpiralIn();
        view.SpiralIn();
        Arrive();
        view.SpiralIndex.ShouldBe(0);
        Angles.Normalize12(At(view).RightAscensionHours - centre.RightAscensionHours).ShouldBe(0, 0.005);
        At(view).DeclinationDegrees.ShouldBe(centre.DeclinationDegrees, 0.1);
    }

    [Fact]
    public void In_at_the_centre_says_so_and_moves_nothing()
    {
        var view = Pointing();

        view.SpiralIn();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("centre");
        Slewing.ShouldBeFalse();
    }

    // A search starts a new one where the mount now is if it has been moved right away.
    [Fact]
    [Trait("Category", "Slow")]
    public void Moved_beyond_the_spirals_reach_it_starts_again_from_there()
    {
        var view = Pointing();
        view.SpiralWidthArcseconds = view.SpiralHeightArcseconds = 360;
        view.SpiralOut();
        Arrive();
        view.SpiralOut();
        Arrive();
        view.TargetDeclination = 40.ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.OpenGoTo();
        view.ConfirmSlew();
        Arrive();

        view.SpiralOut();

        view.SpiralIndex.ShouldBe(1);
        Arrive();
        At(view).DeclinationDegrees.ShouldBe(40, 0.2);
    }

    // GSServer's spiral limit: a point on the other side of the pier is not gone to.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_point_that_needs_a_meridian_flip_is_not_gone_to()
    {
        var view = Connected();
        var panel = Directory.Panel(1);
        view.ToggleTrackingCommand.Execute(null);
        view.Refresh();
        var lst = view.State.Snapshot!.SiderealTimeHours;
        // Two hours either side of the meridian lie on different sides of the pier.
        var east = new EquatorialCoordinates((lst + 2) % 24, 40);
        var west = new EquatorialCoordinates((lst + 22) % 24, 40);

        (panel.WouldFlip(east) ^ panel.WouldFlip(west)).ShouldBeTrue();

        // Half an hour past the meridian, with steps wide enough to reach well across it.
        view.TargetRightAscension = ((lst + 23.5) % 24).ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.TargetDeclination = 40.ToString(System.Globalization.CultureInfo.CurrentCulture);
        view.OpenGoTo();
        view.ConfirmSlew();
        view.ErrorMessage.ShouldBeNull();
        Arrive();
        view.Refresh();
        view.SpiralWidthArcseconds = view.SpiralHeightArcseconds = 36000;
        view.SpiralNew();
        view.ErrorMessage.ShouldBeNull();
        var across = Enumerable.Range(1, 48)
            .First(i => view.SpiralPoint(i) is { } point && panel.WouldFlip(point));

        view.SpiralGoTo(across);

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("meridian flip");
        view.SpiralIndex.ShouldBe(0);
        Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Tracking_is_turned_on_for_the_search()
    {
        var view = Pointing();
        view.ToggleTrackingCommand.Execute(null);
        view.Refresh();
        view.State.Snapshot!.Tracking.ShouldBeFalse();

        view.SpiralOut();

        view.ErrorMessage.ShouldBeNull();
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeTrue();
    }

    // ---- The spiral and the GoTo side ------------------------------------------------------------------

    private PointingLayer Layer => _h.Slots[1].Mount.Layer;

    // A German mount's counterweight is down, or level, from axis 1 at 0 to 180 (in the north).
    private static bool CounterweightUp(double axis1Degrees) =>
        Angles.Normalize360(axis1Degrees + 90) - 90 is < 0 or > 180;

    private bool CounterweightUp(MountDashboardViewModel view) => CounterweightUp(Axes(view).One);

    // A connected mount with the GoTo side given. A move that keeps the side is under half a degree, and the margin is
    // half an hour, so that a GoTo by the setting would turn over where the spiral must not.
    private MountDashboardViewModel WithGotoSide(GotoSide option)
    {
        var view = Connected();
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = option, KeepSideMaxMoveDegrees = 0.5 },
            LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 30 }
        });
        SessionHarness.Until(
            () => Layer.Options is
            {
                Geometry: { KeepSideMaxMoveDegrees: 0.5 } geometry, TrackingLimitMarginMinutes: 30
            } && geometry.GotoSideNearMeridian == option,
            "the GoTo side in the options in use");
        view.ToggleTrackingCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    // The hour angle is in degrees, west of the meridian being positive.
    private bool At(MountDashboardViewModel view, double hourAngleDegrees)
    {
        var at = At(view);
        var hourAngle = Angles.Normalize12(view.State.Snapshot!.SiderealTimeHours - at.RightAscensionHours) * 15;
        return Math.Abs(hourAngle - hourAngleDegrees) < 0.5 && Math.Abs(at.DeclinationDegrees - 40) < 0.1;
    }

    // Tracking at declination 40, without a slew: the mount is told it is there.
    private void Stand(MountDashboardViewModel view, double hourAngleDegrees, bool counterweightUp)
    {
        var geometry = new AxisGeometry(Layer.Options.Geometry);
        var down = geometry.PrimaryFromHourAngle(hourAngleDegrees / 15, 40);
        Layer.ReSyncToPark(counterweightUp ? geometry.Alternate(down) : down);
        SessionHarness.Until(
            () => At(view, hourAngleDegrees) && view.State.Snapshot!.Tracking
                  && CounterweightUp(view) == counterweightUp,
            "the new position");
    }

    [Theory]
    [InlineData(GotoSide.KeepCurrent)]
    [InlineData(GotoSide.Normal)]
    [InlineData(GotoSide.NormalKeepSmall)]
    [InlineData(GotoSide.Shortest)]
    public void A_spiral_point_across_the_meridian_keeps_the_side_under_any_option(GotoSide option)
    {
        var view = WithGotoSide(option);
        // One degree short of the meridian with the counterweight down, and a first step two degrees to the west.
        Stand(view, -1, counterweightUp: false);
        var side = Layer.SideOfPier;
        view.SpiralWidthArcseconds = 7200;
        view.SpiralHeightArcseconds = 3600;
        view.SpiralNew();
        view.SpiralLimits.ShouldBeTrue();

        view.SpiralGoTo(1);

        view.ErrorMessage.ShouldBeNull();
        view.SpiralIndex.ShouldBe(1);
        Arrive();
        SessionHarness.Until(() => At(view, 1), "the point of the spiral");
        Layer.SideOfPier.ShouldBe(side);
        CounterweightUp(view).ShouldBeTrue("past the meridian on the side it was on");
    }

    [Theory]
    // Across the meridian, where the normal side is the other one.
    [InlineData(GotoSide.Normal, false, -1, 1, false)]
    // With the counterweight up already, and the normal side the other one.
    [InlineData(GotoSide.Normal, true, 3, 5, false)]
    // Within the margin of the limit, where a GoTo by the setting is sent to the other side.
    [InlineData(GotoSide.KeepCurrent, true, 3, 14, false)]
    // Beyond the flip angle, where the side cannot be kept.
    [InlineData(GotoSide.Normal, false, -1, 30, true)]
    [InlineData(GotoSide.Normal, true, 3, 30, true)]
    public void The_spirals_check_and_its_slew_agree(
        GotoSide option, bool counterweightUp, double from, double to, bool flips)
    {
        var view = WithGotoSide(option);
        Stand(view, from, counterweightUp);
        var panel = Directory.Panel(1);
        var side = Layer.SideOfPier;
        var target = new EquatorialCoordinates(
            Angles.Normalize24(view.State.Snapshot!.SiderealTimeHours - to / 15), 40);

        panel.WouldFlip(target).ShouldBe(flips);
        panel.SlewKeepingSide(target);

        Arrive();
        SessionHarness.Until(() => At(view, to), "the target");
        (Layer.SideOfPier != side).ShouldBe(flips);
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_card_has_the_three_switches()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        var card = Regex.Match(page, "<section class=\"move\"[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value;
        foreach (var words in new[] { "One click", "Flip E/W", "Flip N/S" })
            Regex.IsMatch(card, $"<input type=\"checkbox\"[^>]*>\\s*{words}").ShouldBeTrue(words);
    }
}
