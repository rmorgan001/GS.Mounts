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

/// <summary>The Flip SoP action, and the moon behind a mount not connected.</summary>
public sealed class FlipAndMoonTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory());

    private async Task<T> Served<T>(Func<HttpClient, Task<T>> get)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return await get(client);
    }

    private Task<string> Page(string path) =>
        Served(async c => WebUtility.HtmlDecode(await c.GetStringAsync(path)));

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    public async Task The_actions_card_offers_Flip_SoP(string path)
    {
        _h.Slots[1].Connect(1);

        var page = await Page(path);

        Regex.IsMatch(page, "<button [^>]*class=\"flip-pier\"[^>]*>Flip SoP</button>").ShouldBeTrue(page);
        Regex.IsMatch(page, "<button [^>]*class=\"flip-pier\"[^>]*disabled").ShouldBeFalse();
    }

    [Fact]
    public async Task A_parked_mount_cannot_be_flipped()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        Panel().Park();
        SessionHarness.Until(() => Panel().Read().Snapshot is { AtPark: true }, "the park", 60);

        Regex.IsMatch(await Page("/mount/1"), "<button [^>]*class=\"flip-pier\"[^>]*disabled").ShouldBeTrue();
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    [Trait("Category", "Slow")]
    public async Task The_button_is_marked_while_the_mount_is_where_it_can_be_flipped(string path)
    {
        _h.Settings.UpdateSlot(1, s => s with { Limits = new(-90, 45, 45) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        // At home there is nothing to flip to.
        panel.Read().FlipAvailable.ShouldBeFalse();
        (await Page(path)).ShouldNotContain("flip-ready");
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");

        panel.Slew(new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 1) % 24, 40));
        SessionHarness.Until(() => panel.Read() is { Snapshot.Slew: SlewState.None, FlipAvailable: true }, "the flip zone", 90);
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state flip-sop flip-ready\" title=\"[^\"]*A flip is possible from here\"").ShouldBeTrue(page);
        // Said as well as shown, for those who hear the page.
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"A flip is possible from here\">\\s*<svg class=\"icon thumbs-up\"").ShouldBeTrue(page);
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/actions")]
    public async Task The_park_button_is_marked_while_the_mount_is_parked(string path)
    {
        _h.Slots[1].Connect(MountPanel.Client);
        (await Page(path)).ShouldNotContain("park-parked");

        Panel().Park();
        SessionHarness.Until(() => Panel().Read().Snapshot is { AtPark: true }, "the park", 60);
        var page = await Page(path);

        Regex.IsMatch(page, "<span class=\"action-state park-state park-parked\" title=\"Parked\"").ShouldBeTrue(page);
        Regex.IsMatch(page, "<span class=\"action-mark\" role=\"img\" aria-label=\"Parked\">✔</span>").ShouldBeTrue(page);
        Regex.Count(page, "class=\"action-mark\"").ShouldBe(1);
    }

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

    [Theory]
    [InlineData("/mount/1", EquatorialSystem.Topocentric, "Topocentric")]
    [InlineData("/mount/1", EquatorialSystem.J2000, "J2000")]
    public async Task The_coordinates_in_use_are_shown_beside_the_time_at_the_foot(string path, EquatorialSystem system, string words)
    {
        _h.Settings.UpdateSlot(1, s => s with { EquatorialSystem = system });
        _h.Slots[1].Connect(MountPanel.Client);

        var page = await Page(path);

        Regex.IsMatch(page, $"<dt>UTC</dt><dd>[^<]*</dd></div>\\s*<div><dt>Coordinates</dt><dd>{words}</dd>").ShouldBeTrue(page);
    }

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

    [Fact]
    [Trait("Category", "Slow")]
    public void Flipping_slews_to_the_same_place_from_the_other_side()
    {
        _h.Settings.UpdateSlot(1, s => s with { Limits = new(-90, 45, 45) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        var view = new MountDashboardViewModel(panel);
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        // A little east of the meridian, within reach from either side.
        var target = new EquatorialCoordinates((panel.Read().Snapshot!.SiderealTimeHours + 1) % 24, 40);
        panel.Slew(target);
        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None }, "the slew", 90);
        var before = panel.Read().Snapshot!;

        view.FlipSideOfPierCommand.Execute(null);

        view.ErrorMessage.ShouldBeNull();
        SessionHarness.Until(() => panel.Read().Snapshot is { Slew: SlewState.None } s
                                   && s.SideOfPier != before.SideOfPier, "the flip", 120);
        var after = panel.Read().Snapshot!;
        after.RaDec.RightAscensionHours.ShouldBe(before.RaDec.RightAscensionHours, 0.01);
        after.RaDec.DeclinationDegrees.ShouldBe(before.RaDec.DeclinationDegrees, 0.1);
        view.Dispose();
    }

    [Fact]
    public void A_flip_outside_the_limits_says_why()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var view = new MountDashboardViewModel(Panel());

        // At home the mount is a long way past the flip angle on the other side.
        view.FlipSideOfPierCommand.Execute(null);

        view.ErrorMessage!.ShouldContain("SideOfPier");
        view.Dispose();
    }

    [Fact]
    public async Task A_mount_not_connected_shows_the_moon_and_a_connected_one_does_not()
    {
        (await Page("/mount/1")).ShouldContain("cards dash tab-main offline");
        var picture = await Served(c => c.GetByteArrayAsync("/_content/GS.Mounts.WebUI/images/moon.jpg"));
        picture.Length.ShouldBeGreaterThan(10_000);
        (await Served(c => c.GetStringAsync("/_content/GS.Mounts.WebUI/app.css"))).ShouldContain("images/moon.jpg");

        _h.Slots[1].Connect(1);

        (await Page("/mount/1")).ShouldNotContain(" offline\"");
    }

    // A button that names the state ("Sound on" while it plays) reads as what pressing it would do, and so backwards.
    [Theory]
    [InlineData("moon.js")]
    [InlineData("busters.js")]
    [InlineData("sweeper.js")]
    public async Task The_sound_button_of_an_easter_egg_says_what_pressing_it_does(string script)
    {
        var code = await Served(c => c.GetStringAsync("/_content/GS.Mounts.WebUI/" + script));

        code.ShouldContain("sound.muted() ? 'Unmute' : 'Mute'");
        code.ShouldNotContain("'Sound on'");
    }

    [Fact]
    public async Task The_story_behind_the_moon_plays_the_Valkyries_and_brings_Pip_along()
    {
        var story = await Served(c => c.GetStringAsync("/_content/GS.Mounts.WebUI/moon.js"));
        var sounds = await Served(c => c.GetStringAsync("/_content/GS.Mounts.WebUI/eggsound.js"));

        story.ShouldContain("sound.play('valkyries')");
        story.ShouldContain("sound.again('valkyries', REST)");
        story.ShouldContain("window.GsmPip.join(story)");
        sounds.ShouldContain("valkyries:");
        sounds.ShouldNotContain("jupiter");
        // Thousands of notes: they are given to the browser a little ahead of being heard, not all at once.
        sounds.ShouldContain("feeder = setInterval(feed");
        sounds.ShouldContain("clearInterval(feeder)");
    }
}
