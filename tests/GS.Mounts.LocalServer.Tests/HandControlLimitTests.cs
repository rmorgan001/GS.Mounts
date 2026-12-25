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

    private MountDashboardViewModel Connected(double latitude)
    {
        _h.Configure(1, s => s with
        {
            Site = new ObservingSite(latitude, 0, 0),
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
