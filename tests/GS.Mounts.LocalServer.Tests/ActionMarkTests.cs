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

/// <summary>The marks on the other action buttons that say what a mount is doing.</summary>
public sealed class ActionMarkTests : ActionsPageTest
{
    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    public async Task The_park_button_is_marked_while_the_mount_is_parked(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var free = await Page(path);
        free.ShouldNotContain("park-parked");
        ParkButton(free).ShouldBe("Park");

        Panel().Park();
        SessionHarness.Until(() => Panel().Read().Snapshot is { AtPark: true }, "the park", 60);
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state park-state park-parked\" title=\"Parked\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Parked\">✔</span>").ShouldBeTrue(page);
        Regex.Count(page, "class=\"action-mark\"").ShouldBe(1);
        ParkButton(page).ShouldBe("Parked");
    }

    // What the button of the park's place reads.
    private static string ParkButton(string page) =>
        Regex.Match(page, "<span class=\"action-state park-state[^>]*>\\s*<button[^>]*>([^<]*)</button>").Groups[1].Value;

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    [Trait("Category", "Slow")]
    public async Task The_GoTo_button_is_marked_while_a_goto_is_under_way(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        (await Page(path)).ShouldNotContain("goto-running");

        // Far from home, so that the page is read while the mount is still on its way.
        panel.Slew(new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 4) % 24, 0));
        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.RaDec }, "the slew to start");
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state goto-state goto-running\" title=\"GoTo in progress\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"GoTo in progress\">✔</span>").ShouldBeTrue(page);

        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None }, "the slew to end", 120);
        (await Page(path)).ShouldNotContain("goto-running");
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    public async Task The_tracking_button_is_marked_while_tracking(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        (await Page(path)).ShouldNotContain("tracking-on");

        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state tracking-state tracking-on\" title=\"Tracking on\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Tracking on\">✔</span>").ShouldBeTrue(page);
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    [Trait("Category", "Slow")]
    public async Task The_Find_home_button_is_marked_while_the_mount_goes_home(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        panel.Slew(new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 4) % 24, 0));
        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None }, "the slew away", 120);
        (await Page(path)).ShouldNotContain("homing");

        panel.FindHome();
        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.Home }, "the way home");
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state home-state homing\" title=\"Finding home\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Finding home\">✔</span>").ShouldBeTrue(page);
        page.ShouldNotContain("auto-homing");

        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None }, "home", 120);
        (await Page(path)).ShouldNotContain("homing");
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    public async Task The_Auto_home_button_is_marked_while_an_auto_home_runs(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        (await Page(path)).ShouldNotContain("auto-homing");

        panel.AutoHome();
        SessionHarness.Until(() =>
        {
            var seen = panel.Read().Snapshot!;
            if (seen.Slew == SlewState.Home) seen.AutoHoming.ShouldBeTrue();
            return seen.AutoHoming;
        }, "the auto home");
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state auto-home-state auto-homing\" title=\"Auto home running\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Auto home running\">✔</span>").ShouldBeTrue(page);
        // Find home is not what is under way.
        page.ShouldNotContain("title=\"Finding home\"");
        panel.Abort();
    }
}
