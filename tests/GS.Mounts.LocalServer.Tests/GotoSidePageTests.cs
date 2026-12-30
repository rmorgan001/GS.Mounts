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
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The GoTo side near the meridian, its small move and the margin on the Setup page's limits card.</summary>
public sealed class GotoSidePageTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public GotoSidePageTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);
    private SlotSetupViewModel View() => new(Setup, 1);
    private SlotSettings Saved => _h.Settings.GetSlot(1);

    private void With(GotoSide side, double east = 15, double west = 15, string mount = "GermanPolar",
        double move = 3) =>
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["mountType"] = mount },
            Limits = new LimitSettings(-90, east, west) { GotoSideNearMeridian = side, KeepSideMaxMoveDegrees = move },
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 20 }
        });

    // The limits card of the page as a browser is first given it.
    private async Task<string> Card(string language = "en-US")
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup, language: () => language);
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
        var card = Regex.Match(page, "<section[^>]*data-card=\"limits\".*?</section>", RegexOptions.Singleline).Value;
        card.ShouldNotBeEmpty();
        return card;
    }

    private static string? Tag(string card, string name) =>
        Regex.Match(card, $"<(?:select|input)[^>]* name=\"{name}\"[^>]*>") is { Success: true } tag ? tag.Value : null;

    private static string Note(string card, string name) =>
        Regex.Match(card, $"<p[^>]*data-note=\"{name}\"[^>]*>(.*?)</p>", RegexOptions.Singleline)
            .Groups[1].Value.Trim();

    [Fact]
    public async Task The_limits_card_offers_the_four_options_in_the_order_of_the_design()
    {
        _h.Configure(1);

        var list = Regex.Match(await Card(), "<select[^>]* name=\"GotoSide\".*?</select>", RegexOptions.Singleline)
            .Value;

        var options = Regex.Matches(list, "<option[^>]*value=\"(\\w+)\"([^>]*)>([^<]*)</option>");
        options.Select(o => (o.Groups[1].Value, o.Groups[3].Value)).ShouldBe(
        [
            ("NormalKeepSmall", "Normal side, keep for small moves"), ("Normal", "Normal side"),
            ("KeepCurrent", "Keep current side (default)"), ("Shortest", "Shortest move")
        ]);
        options.Where(o => o.Groups[2].Value.Contains("selected")).Select(o => o.Groups[1].Value)
            .ShouldBe(["KeepCurrent"]);
        View().GotoSide.ShouldBe(GotoSide.KeepCurrent);
    }

    [Theory]
    [InlineData(GotoSide.NormalKeepSmall, "or more (you can change this below)")]
    [InlineData(GotoSide.Normal, "even a small one")]
    [InlineData(GotoSide.KeepCurrent, "as in earlier versions")]
    [InlineData(GotoSide.Shortest, "takes the shorter way")]
    public async Task What_the_chosen_option_does_is_said_under_the_list(GotoSide side, string says)
    {
        With(side);

        Note(await Card(), "goto-side").ShouldContain(says);
    }

    [Theory]
    [InlineData("en-US", 3, "A GoTo of 3° or more")]
    [InlineData("en-US", 2.5, "A GoTo of 2.5° or more")]
    [InlineData("de-DE", 2.5, "2,5°")]
    public async Task The_sentence_under_the_list_names_the_move_that_is_set(string language, double move, string says)
    {
        With(GotoSide.NormalKeepSmall, move: move);

        Note(await Card(language), "goto-side").ShouldContain(says);
    }

    [Theory]
    [InlineData("8", "8")]
    [InlineData("0,5", "0,5")]
    [InlineData("0,4", "2,5")]
    [InlineData("16", "2,5")]
    [InlineData("five", "2,5")]
    [InlineData("", "2,5")]
    public void The_sentence_follows_the_box_and_names_the_saved_move_while_that_cannot_be_used(
        string typed, string named)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        With(GotoSide.NormalKeepSmall, move: 2.5);
        var view = View();

        view.KeepSideMove = typed;

        view.KeepSideMoveNamed.ShouldBe(named);
    }

    [Theory]
    [InlineData(GotoSide.NormalKeepSmall, true)]
    [InlineData(GotoSide.Normal, false)]
    [InlineData(GotoSide.KeepCurrent, false)]
    [InlineData(GotoSide.Shortest, false)]
    public async Task The_move_is_asked_for_only_under_normal_side_keep_for_small_moves(GotoSide side, bool asked)
    {
        With(side);

        (Tag(await Card(), "KeepSideMove") is not null).ShouldBe(asked);
    }

    [Fact]
    public void A_move_that_is_hidden_again_is_left_as_it_was_saved()
    {
        With(GotoSide.NormalKeepSmall);
        var view = View();
        // Not even a figure that would be refused stops the save, once its box has gone.
        view.KeepSideMove = "99";
        view.GotoSide = GotoSide.Normal;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.Limits!.GotoSideNearMeridian.ShouldBe(GotoSide.Normal);
        Saved.Limits.KeepSideMaxMoveDegrees.ShouldBe(3);
    }

    [Theory]
    [InlineData("abc", 3)]
    [InlineData("99", 3)]
    [InlineData("8", 8)]
    public void A_greyed_move_that_cannot_be_used_does_not_stop_the_save(string typed, double saved)
    {
        With(GotoSide.KeepCurrent);
        var view = View();
        (view.GotoSide, view.KeepSideMove) = (GotoSide.NormalKeepSmall, typed);
        (view.HourAngleEast, view.HourAngleWest) = ("0", "0");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        // The side chosen before the list was greyed is kept, and so is a move that can be used.
        Saved.Limits.ShouldBe(new LimitSettings(-90, 0, 0)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = saved
        });
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 15, false)]
    [InlineData(15, 0, false)]
    [InlineData(15, 15, false)]
    public async Task Both_are_greyed_only_while_both_flip_angles_are_nothing(double east, double west, bool greyed)
    {
        With(GotoSide.NormalKeepSmall, east, west);

        var card = await Card();

        Tag(card, "GotoSide").ShouldNotBeNull().Contains(" disabled").ShouldBe(greyed);
        Tag(card, "KeepSideMove").ShouldNotBeNull().Contains(" disabled").ShouldBe(greyed);
        Tag(card, "TrackingMargin").ShouldNotBeNull().ShouldNotContain(" disabled");
    }

    [Fact]
    public async Task A_line_says_where_the_choice_applies()
    {
        With(GotoSide.KeepCurrent, east: 0, west: 7.5);

        Note(await Card(), "goto-side-applies").ShouldStartWith(
            "The choice matters only for targets from 0° east to 7.5° west of the meridian");
        Note(await Card("de-DE"), "goto-side-applies").ShouldContain("7,5° westlich");
    }

    [Fact]
    public async Task With_both_flip_angles_nothing_the_line_says_that_the_choice_applies_nowhere()
    {
        With(GotoSide.KeepCurrent, east: 0, west: 0);

        Note(await Card(), "goto-side-applies").ShouldBe(
            "Both flip angles are 0, so the mount never has a choice of side and this setting has no effect.");
    }

    [Theory]
    [InlineData("Polar")]
    [InlineData("AltAz")]
    public async Task A_fork_or_altazimuth_mount_is_shown_none_of_the_three(string mount)
    {
        With(GotoSide.NormalKeepSmall, mount: mount);

        var card = await Card();

        Tag(card, "TrackingLimit").ShouldNotBeNull();
        foreach (var name in new[] { "GotoSide", "KeepSideMove", "TrackingMargin" }) Tag(card, name).ShouldBeNull();
        card.ShouldNotContain("data-note=\"goto-side");
    }

    [Theory]
    [InlineData("Polar")]
    [InlineData("AltAz")]
    public void A_save_for_a_fork_or_altazimuth_mount_leaves_the_three_as_they_are(string mount)
    {
        With(GotoSide.NormalKeepSmall);
        var view = View();
        // Typed before the mount type was changed, and then out of sight.
        (view.GotoSide, view.KeepSideMove, view.TrackingMargin) = (GotoSide.Shortest, "99", "99");
        view.SetField("mountType", mount);
        view.HourAngleEast = "5";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.DriverSettings["mountType"]!.GetValue<string>().ShouldBe(mount);
        Saved.Limits.ShouldBe(new LimitSettings(-90, 5)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3
        });
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(20);
    }

    [Theory]
    [InlineData("Polar")]
    [InlineData("AltAz")]
    public void A_fork_or_altazimuth_page_left_open_does_not_put_back_the_three_saved_elsewhere_since(string mount)
    {
        With(GotoSide.KeepCurrent, mount: mount);
        _h.Settings.UpdateSlot(1, s => s with { Limits = null });
        var stale = View();
        var theirs = new LimitSettings(-90, 5, 20)
        {
            GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 8
        };
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = theirs, LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 30 }
        });

        stale.MinimumAltitude = "10";
        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        Saved.Limits.ShouldBe(theirs with { MinimumAltitudeDegrees = 10 });
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(30);
    }

    [Fact]
    public void The_three_are_saved_and_a_move_or_margin_out_of_range_is_refused_with_its_message()
    {
        _h.Configure(1);
        var view = View();
        (view.GotoSide, view.KeepSideMove, view.TrackingMargin) = (GotoSide.NormalKeepSmall, "2.5", "15");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.Limits!.GotoSideNearMeridian.ShouldBe(GotoSide.NormalKeepSmall);
        Saved.Limits.KeepSideMaxMoveDegrees.ShouldBe(2.5);
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(15);
        var again = View();
        (again.GotoSide, again.KeepSideMove, again.TrackingMargin)
            .ShouldBe((GotoSide.NormalKeepSmall, "2.5", "15"));

        Refused(v => v.KeepSideMove = "0.4").ShouldContain("The move that keeps the side must be 0.5 to 15 degrees");
        Refused(v => v.KeepSideMove = "15.1").ShouldContain("The move that keeps the side must be 0.5 to 15 degrees");
        Refused(v => v.KeepSideMove = "five").ShouldContain("Keep the side for moves under must be a number");
        const string margin = "The time to keep clear of the meridian limit must be 0 to 60 minutes";
        Refused(v => v.TrackingMargin = "-1").ShouldContain(margin);
        Refused(v => v.TrackingMargin = "61").ShouldContain(margin);
        Refused(v => v.TrackingMargin = "").ShouldContain("Keep clear of the meridian limit by must be a number");
        Saved.Limits.KeepSideMaxMoveDegrees.ShouldBe(2.5);
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(15);

        string Refused(Action<SlotSetupViewModel> type)
        {
            var typed = View();
            type(typed);
            typed.Save().ShouldBeFalse();
            return typed.ErrorMessage.ShouldNotBeNull();
        }
    }

    [Fact]
    public void A_side_alone_is_saved_on_a_mount_with_no_limits_saved()
    {
        _h.Configure(1, s => s with { Limits = null });
        var view = View();
        view.GotoSide = GotoSide.Normal;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.Limits.ShouldBe(new LimitSettings { GotoSideNearMeridian = GotoSide.Normal });
    }

    [Fact]
    public void Decimals_are_shown_and_read_in_the_language_of_the_page()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        With(GotoSide.NormalKeepSmall);
        var view = View();
        (view.KeepSideMove, view.TrackingMargin) = ("2,5", "12,5");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        Saved.Limits!.KeepSideMaxMoveDegrees.ShouldBe(2.5);
        Saved.LimitActions.TrackingLimitMarginMinutes.ShouldBe(12.5);
        (View().KeepSideMove, View().TrackingMargin).ShouldBe(("2,5", "12,5"));
    }

    [Fact]
    public async Task Each_new_field_has_a_note_that_links_to_the_help_at_goto_side()
    {
        With(GotoSide.NormalKeepSmall);

        var card = await Card();

        foreach (var field in new[]
                 {
                     "GoTo side near the meridian", "Keep the side for moves under (°)",
                     "Keep clear of the meridian limit by (min)"
                 })
        {
            var note = Regex.Match(card, $"aria-label=\"Help: {Regex.Escape(field)}\".*?</details>",
                RegexOptions.Singleline).Value;
            // With a space between the note's last sentence and the link.
            note.ShouldContain(" <a href=\"help#goto-side\" target=\"gs-mounts-help\">More in the help</a>",
                Case.Sensitive, field);
        }
        // A field given no section has a note without a link.
        Regex.Matches(card, "href=\"help#").Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_three_names_the_tours_point_at_are_on_the_page()
    {
        With(GotoSide.NormalKeepSmall);

        var card = await Card();

        foreach (var name in new[] { "GotoSide", "KeepSideMove", "TrackingMargin" })
            Regex.Matches(card, $" name=\"{name}\"").Count.ShouldBe(1, name);
    }
}
