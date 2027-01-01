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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The phone's pad at an hour angle limit: the button held to get there is the one greyed, and the other one leads away,
/// in both hemispheres and however the buttons are turned. A simulated German mount is driven to the limit.
/// </summary>
public sealed class HandControlLimitTests : IDisposable
{
    // The W button of the phone's pad is axis 1, sign +1; the E button is sign -1.
    private const int West = 1, East = -1;

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountDashboardViewModel Connected(double latitude, double? lowest = null)
    {
        _h.Configure(1, s => s with
        {
            Site = new ObservingSite(latitude, 0, 0),
            Limits = lowest is { } altitude ? s.Limits! with { MinimumAltitudeDegrees = altitude } : s.Limits,
            // Quick, and with a move rate as quick, so that the 110 degrees to a limit take seconds.
            MoveRates = [.. SlotSettings.DefaultMoveRates.Take(9), 20],
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 }
        });
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1)) { OneClick = false, SpeakRate = false };
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        view.MoveRate = 20;
        return view;
    }

    // The eight buttons of the pad on the mount's page, as their places are named.
    private static readonly (string Place, (Axis Axis, int Sign)[] Moves)[] PagePad =
    [
        ("up-left", [(Axis.Axis1, 1), (Axis.Axis2, 1)]), ("up", [(Axis.Axis2, 1)]),
        ("up-right", [(Axis.Axis1, -1), (Axis.Axis2, 1)]), ("left", [(Axis.Axis1, 1)]),
        ("right", [(Axis.Axis1, -1)]), ("down-left", [(Axis.Axis1, 1), (Axis.Axis2, -1)]),
        ("down", [(Axis.Axis2, -1)]), ("down-right", [(Axis.Axis1, -1), (Axis.Axis2, -1)])
    ];

    // Stands the mount where it is past a limit, and reads it there.
    private void StandAt(MountDashboardViewModel view, double axis1, double axis2)
    {
        SessionHarness.Until(() => !_h.Slots[1].Mount.Layer.Slewing, "the mount to stop");
        _h.Slots[1].Mount.Layer.ReSyncToPark(new AxisPosition(axis1, axis2));
        SessionHarness.Until(() =>
        {
            _h.Slots[1].Mount.State.Refresh();
            view.Refresh();
            return view.State is { Stale: false, Snapshot: { } read } && Math.Abs(read.Axis1.Degrees - axis1) < 0.5
                                                               && Math.Abs(read.Axis2.Degrees - axis2) < 0.5;
        }, "a reading of the mount where it stands");
    }

    // Past a meridian limit north and south of the equator, past the horizon, and past it with the buttons flipped.
    [Theory]
    [InlineData(51.5, -90, -30, 45, false)]
    [InlineData(-35, -90, -30, -45, false)]
    [InlineData(51.5, 30, 90, 10, false)]
    [InlineData(51.5, 30, 90, 10, true)]
    public async Task The_buttons_greyed_on_the_page_are_the_ones_the_mount_refuses(
        double latitude, double lowest, double axis1, double axis2, bool flipped)
    {
        var view = Connected(latitude, lowest);
        view.MoveRate = view.MoveRates[0];
        (view.FlipEastWest, view.FlipNorthSouth) = (flipped, flipped);
        var greyed = 0;

        foreach (var (place, moves) in PagePad)
        {
            StandAt(view, axis1, axis2);
            var grey = view.GoesPastLimit(moves);
            view.ClearError();

            await view.Press(moves);
            var refused = view.ErrorMessage?.StartsWith("The move would go further past", StringComparison.Ordinal) == true;
            await view.Release(moves);

            grey.ShouldBe(refused, place);
            if (grey) greyed++;
        }

        // Some of them, and never all: there is always a way back.
        greyed.ShouldBeInRange(1, 7);
    }

    [Fact]
    public async Task The_page_greys_the_arrow_that_would_go_further()
    {
        var view = Connected(51.5);
        StandAt(view, -30, 45);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        // A page drawn from a reading too old to be used greys nothing, so it is asked for again until something is
        // greyed, with a generous limit for the whole.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        string page;
        do page = await client.GetStringAsync("/mount/1");
        while (!page.Contains("aria-disabled=\"true\"", StringComparison.Ordinal) && waited.Elapsed < TimeSpan.FromSeconds(30));

        string Button(string place) => Regex.Matches(page, "<button[^>]*>").Select(m => m.Value)
            .Single(b => b.Contains($"class=\"{place}\"", StringComparison.Ordinal) && !b.Contains("guide"));
        Button("right").ShouldContain("aria-disabled=\"true\"");
        Button("left").ShouldNotContain("aria-disabled");
    }

    // What the page's script sends for a button: its sign, turned by the page's own Reverse E/W.
    private static (Axis, int)[] Sent(int button, bool reversed) => [(Axis.Axis1, reversed ? -button : button)];

    private static LimitHeadroom? Headroom(MountDashboardViewModel view)
    {
        view.Refresh();
        return view.State.Headroom;
    }

    // Both buttons at both latitudes, and each reversal alone and together. A reversed W sends what a plain E does, so the
    // eight between them take axis 1 to each of its ends in each hemisphere without sixteen long moves.
    public static TheoryData<double, bool, bool, int> Cases() => new()
    {
        { 51.5, false, false, West }, { 51.5, false, false, East }, { 51.5, true, false, West }, { 51.5, false, true, East },
        { 51.5, true, true, West },
        { -35.0, false, false, West }, { -35.0, false, false, East }, { -35.0, true, false, West }, { -35.0, false, true, East },
        { -35.0, true, true, West }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_button_held_to_the_limit_is_the_one_greyed_and_the_other_leads_away(
        double latitude, bool reversed, bool flipped, int button)
    {
        var view = Connected(latitude);
        view.FlipEastWest = flipped;

        await view.Press(Sent(button, reversed));
        SessionHarness.Until(() => HandStatus.LimitReached(Headroom(view)) is not null, "the limit to be reached", 30);
        await view.Release(Sent(button, reversed));
        SessionHarness.Until(() => !_h.Slots[1].Mount.Layer.Slewing, "the mount to stop");

        // A reading too old to be used has no limit in it: on a busy computer the next one is waited for.
        LimitHeadroom? read = null;
        SessionHarness.Until(() => (read = Headroom(view)) is not null, "a reading of the mount at the limit", 30);
        var at = read.ShouldNotBeNull();
        at.Kind.ShouldBeOneOf(LimitKind.HourAngleEast, LimitKind.HourAngleWest);
        HandStatus.PadBlocked(button, reversed, flipped, at).ShouldBeTrue("the button that goes further is greyed");
        HandStatus.PadBlocked(-button, reversed, flipped, at).ShouldBeFalse("the way back is left");

        // And the button that is left does lead away from the limit.
        await view.Press(Sent(-button, reversed));
        // Seen in a reading that can be used: one too old has no limit in it either, and was taken for the mount having
        // come away when it had hardly begun to.
        SessionHarness.Until(() => Headroom(view) is not { Degrees: < 2 } && view.State is { Stale: false, Snapshot: not null },
            "the mount to come away from the limit", 30);
        await view.Release(Sent(-button, reversed));
        HandStatus.PadBlocked(button, reversed, flipped, Headroom(view)).ShouldBeFalse();
    }
}
