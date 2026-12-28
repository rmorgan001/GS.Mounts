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
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Flip SoP button while the mount is being flipped.</summary>
public sealed class FlipUnderWayTests : ActionsPageTest
{
    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    [Trait("Category", "Slow")]
    public async Task The_button_is_marked_while_the_mount_is_being_flipped(string path)
    {
        _h.Settings.UpdateSlot(1, s => s with { Limits = new(-90, 45, 45) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        panel.Slew(new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 1) % 24, 40));
        SessionHarness.Until(() => panel.Read() is { Snapshot.Slew: SlewState.None, FlipAvailable: true }, "the flip zone", 90);

        panel.FlipSideOfPier();
        SessionHarness.Until(() => panel.Read().Snapshot is { Flipping: true }, "the flip to start");
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state flip-sop flip-running\" title=\"[^\"]*Flip in progress\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Flip in progress\">✔</span>").ShouldBeTrue(page);
        // The slew is the flip, not a goto of its own.
        page.ShouldNotContain("goto-running");

        SessionHarness.Until(() =>
        {
            var seen = panel.Read().Snapshot!;
            // Never a slew without its kind, which would mark GoTo for a moment.
            if (seen.Slew is SlewState.RaDec or SlewState.AltAz) seen.Flipping.ShouldBeTrue();
            return seen is { Slew: SlewState.None, Flipping: false };
        }, "the flip to end", 120);
        (await Page(path)).ShouldNotContain("flip-running");
    }
}
