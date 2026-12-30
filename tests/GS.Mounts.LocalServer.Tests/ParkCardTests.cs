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
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SlotSetup = GS.Mounts.LocalServer.Web.SlotSetup;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount's named park positions, edited on its setup page; Park goes to the one chosen.</summary>
public sealed class ParkCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private static string Number(double value) => value.ToString(CultureInfo.CurrentCulture);

    private Pages View(bool connected = true, params ParkPosition[] saved)
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
            Park = s.Park with { Positions = saved }
        });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        if (connected) view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return new Pages(view, new ParkViewModel(Directory.Panel(1)));
    }

    private sealed record Pages(MountDashboardViewModel Dashboard, ParkViewModel Setup);

    private static ParkPosition Park(string name, double one, double two) => new(name, new AxisPosition(one, two));

    private ParkSettings Saved => _h.Settings.GetSlot(1).Park;

    private AxisPosition Axes(MountDashboardViewModel view)
    {
        view.Refresh();
        var s = view.State.Snapshot.ShouldNotBeNull();
        return new(s.Axis1.Degrees, s.Axis2.Degrees);
    }

    private void Parked(MountDashboardViewModel view)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            view.Refresh();
            if (view.State.Snapshot is { AtPark: true, Slew: SlewState.None }) return;
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), view.ErrorMessage ?? "the mount should park");
            Thread.Sleep(20);
        }
    }

    // ---- Create ----------------------------------------------------------------------------------------

    [Fact]
    public void A_new_position_is_saved_under_its_name_and_not_chosen_by_that()
    {
        var (_, view) = View(connected: false);

        view.Add();
        view.Edit.ShouldNotBeNull();
        view.Edit.Name = "  Flat panel  ";
        view.Edit.Axis1 = Number(45.5);
        view.Edit.Axis2 = Number(80);
        view.Save();

        view.ErrorMessage.ShouldBeNull();
        view.Edit.ShouldBeNull();
        Saved.Positions.ShouldBe([Park("Flat panel", 45.5, 80)]);
        Saved.Name.ShouldBeNull();
        view.Positions.Select(p => p.Name).ShouldBe(["Flat panel"]);
    }

    [Fact]
    public void A_new_position_can_take_where_the_mount_is_now()
    {
        var (dash, view) = View();
        var here = Axes(dash);
        view.Add();
        view.Edit!.Name = "Here";

        view.UseCurrent();
        view.Save();

        view.ErrorMessage.ShouldBeNull();
        var saved = Saved.Positions.ShouldHaveSingleItem().Position;
        saved.Axis1Degrees.ShouldBe(here.Axis1Degrees, 0.01);
        saved.Axis2Degrees.ShouldBe(here.Axis2Degrees, 0.01);
    }

    [Theory]
    [InlineData("", "1", "2", "name")]
    [InlineData("home", "1", "2", "already")]
    [InlineData("New", "north", "2", "Axis 1")]
    [InlineData("New", "1", "", "Axis 2")]
    [InlineData("New", "361", "2", "360")]
    public void What_cannot_be_used_keeps_the_dialog_open_with_the_reason(
        string name, string one, string two, string reason)
    {
        var (dash, view) = View(connected: false, Park("Home", 90, 90));
        view.Add();
        (view.Edit!.Name, view.Edit.Axis1, view.Edit.Axis2) = (name, one, two);

        view.Save();

        view.Edit.ShouldNotBeNull();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain(reason);
        Saved.Positions.ShouldHaveSingleItem();
    }

    [Fact]
    public void Cancel_saves_nothing()
    {
        var (dash, view) = View(connected: false);
        view.Add();
        view.Edit!.Name = "New";

        view.Cancel();
        view.Save();

        view.Edit.ShouldBeNull();
        Saved.Positions.ShouldBeEmpty();
    }

    // ---- Update ----------------------------------------------------------------------------------------

    [Fact]
    public void Editing_changes_the_position_in_place_and_a_renamed_choice_stays_chosen()
    {
        var (dash, view) = View(connected: false, Park("Home", 90, 90), Park("Cover", 10, 20));
        dash.ChoosePark("Cover");

        view.Open("Cover");
        (view.Edit!.Name, view.Edit.Axis1).ShouldBe(("Cover", Number(10)));
        view.Edit.Name = "Dust cover";
        view.Edit.Axis2 = Number(25);
        view.Save();

        view.ErrorMessage.ShouldBeNull();
        Saved.Positions.ShouldBe([Park("Home", 90, 90), Park("Dust cover", 10, 25)]);
        Saved.Name.ShouldBe("Dust cover");
    }

    // ---- Delete ----------------------------------------------------------------------------------------

    [Fact]
    public void Deleting_the_chosen_position_leaves_the_default_chosen()
    {
        var (dash, view) = View(connected: false, Park("Home", 90, 90), Park("Cover", 10, 20));
        dash.ChoosePark("Cover");

        view.Delete("Cover");

        view.ErrorMessage.ShouldBeNull();
        view.Positions.Select(p => p.Name).ShouldBe(["Home"]);
        Saved.Name.ShouldBeNull();
        dash.Refresh();
        dash.ParkName.ShouldBe("Default");
    }

    // ---- Choose and park -------------------------------------------------------------------------------

    [Fact]
    public void Park_goes_to_the_chosen_position()
    {
        var (dash, view) = View(saved: [Park("Home", 90, 90), Park("Cover", 70, 60)]);

        dash.ChoosePark("Cover");
        dash.ParkName.ShouldBe("Cover");
        dash.ParkCommand.Execute(null);
        Parked(dash);

        Axes(dash).Axis1Degrees.ShouldBe(70, 0.1);
        Axes(dash).Axis2Degrees.ShouldBe(60, 0.1);
    }

    // As the setup page shows it, and as Park does.
    [Fact]
    public void A_saved_choice_that_names_nothing_shows_as_Default_on_the_mount_page()
    {
        View(connected: false, Park("Cover", 70, 60));
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        meddle.Report = state => state with { Parking = state.Parking! with { Name = "Gone" } };

        new MountDashboardViewModel(panel).ParkName.ShouldBe("Default");
    }

    [Fact]
    public async Task ReSync_offers_Default_first_among_the_park_positions()
    {
        var (dash, _) = View(saved: [Park("Cover", 70, 60)]);
        // The simulator starts at Default, so it is put somewhere else first.
        dash.OpenReSync();
        dash.ReSyncChoice = "park:Cover";
        dash.ConfirmReSync();
        dash.ErrorMessage.ShouldBeNull();
        StandsAt(dash, 70, 60);
        dash.OpenReSync();
        await using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        using var page = new TestRenderer(services);
        await page.Show(builder =>
        {
            builder.OpenComponent<ReSyncDialog>(0);
            builder.AddComponentParameter(1, nameof(ReSyncDialog.View), dash);
            builder.AddComponentParameter(2, nameof(ReSyncDialog.Slot), 1);
            builder.CloseComponent();
        });
        var drawn = (await page.Read()).Elements;
        var choices = drawn.Where(e => e.Name == "input").ToList();
        choices.Select(e => e["value"]).ShouldBe(["home", "park:Default", "park:Cover"]);
        var words = WebUtility.HtmlDecode(drawn.Where(e => e.Name == "label").ElementAt(1).Inner);
        words.ShouldContain("Sync to park position: Default<", Case.Sensitive);
        words.ShouldContain($"X {Number(90)}°");

        await page.Fire(choices[1], "onchange", new ChangeEventArgs { Value = "park:Default" });
        dash.ConfirmReSync();

        dash.ErrorMessage.ShouldBeNull();
        StandsAt(dash, 90, 90);
    }

    private void StandsAt(MountDashboardViewModel view, double one, double two) => SessionHarness.Until(
        () => Axes(view) is var at && Math.Abs(at.Axis1Degrees - one) < 0.1 && Math.Abs(at.Axis2Degrees - two) < 0.1,
        $"the mount to stand at {one}, {two}");

    [Fact]
    public void While_parked_the_position_in_use_cannot_be_chosen_away_changed_or_deleted()
    {
        var (dash, view) = View(saved: [Park("Home", 90, 90), Park("Cover", 70, 60)]);
        dash.ChoosePark("Cover");
        dash.ParkCommand.Execute(null);
        Parked(dash);

        dash.ChoosePark("Home");
        dash.ErrorMessage.ShouldNotBeNull().ShouldContain("Unpark");
        view.Delete("Cover");
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Unpark");
        Saved.Name.ShouldBe("Cover");
        Saved.Positions.Count.ShouldBe(2);

        // Another position is free to go.
        view.Delete("Home");
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public void A_position_cannot_be_chosen_during_a_slew()
    {
        var (dash, view) = View(saved: [Park("Home", 90, 90), Park("Far", -90, 10)]);
        dash.ChoosePark("Far");
        dash.ParkCommand.Execute(null);
        dash.Refresh();

        dash.ChoosePark("Home");

        dash.ErrorMessage.ShouldNotBeNull().ShouldContain("slewing");
        Saved.Name.ShouldBe("Far");
        dash.AbortCommand.Execute(null);
    }

    [Fact]
    public void Set_park_here_saves_the_present_position_as_the_chosen_one()
    {
        var (dash, view) = View(saved: [Park("Home", 70, 60)]);
        dash.ChoosePark("Home");
        var here = Axes(dash);

        view.SetHere();

        view.ErrorMessage.ShouldBeNull();
        var saved = Saved.Positions.ShouldHaveSingleItem();
        saved.Name.ShouldBe("Home");
        saved.Position.Axis1Degrees.ShouldBe(here.Axis1Degrees, 0.01);
    }

    // The mount still has Roof chosen, and would write over it.
    [Fact]
    public void Set_park_here_goes_by_the_position_shown_even_if_it_is_not_saved()
    {
        var (dash, view) = View(saved: [Park("Roof", 70, 60)]);
        dash.ChoosePark("Roof");
        var here = Axes(dash);
        var setup = Setup();
        setup.ParkName.ShouldBe("Roof");
        setup.ParkName = "Default";

        view.SetHere(setup.ParkName).ShouldBeTrue(view.ErrorMessage);
        setup.RefreshParks(taken: true);

        Saved.Positions.Select(p => p.Name).ShouldBe(["Roof", "Default1"]);
        Saved.Positions[0].ShouldBe(Park("Roof", 70, 60));
        Saved.Positions[1].Position.Axis1Degrees.ShouldBe(here.Axis1Degrees, 0.01);
        Saved.Positions[1].Position.Axis2Degrees.ShouldBe(here.Axis2Degrees, 0.01);
        setup.ParkName.ShouldBe("Default1");
        setup.Save().ShouldBeTrue(setup.ErrorMessage);
        Saved.Name.ShouldBe("Default1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Set_park_here_that_fails_does_not_save_the_choice(bool connected)
    {
        var (dash, view) = View(connected: false, Park("Roof", 70, 60));
        dash.ChoosePark("Roof");
        // Connected, it is refused because setting the park position is switched off for the mount.
        _h.Settings.UpdateSlot(1, s => s with { Can = s.Can with { CanSetPark = false } });
        if (connected) dash.ConnectCommand.Execute(null);
        dash.ErrorMessage.ShouldBeNull();

        view.SetHere("Default").ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull();
        Saved.Name.ShouldBe("Roof");
        Saved.Positions.ShouldBe([Park("Roof", 70, 60)]);
    }

    // The mount would take the command and write over the saved choice: the phone has it open, or it answers again.
    [Theory]
    [InlineData(true, "The mount is not connected")]
    [InlineData(false, "The mount's position is out of date")]
    public void Set_park_here_without_a_position_on_the_page_leaves_the_saved_choice_alone(bool phoneOnly, string says)
    {
        var (dash, _) = View(connected: false, Park("Roof", 70, 60));
        dash.ChoosePark("Roof");
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        if (phoneOnly)
        {
            Directory.PhonePanel(1).Connect();
        }
        else
        {
            panel.Connect();
            meddle.Report = state => state with { Stale = true };
        }
        var view = new ParkViewModel(panel);

        view.SetHere("Default").ShouldBeFalse();

        view.ErrorMessage.ShouldBe(says);
        Saved.Name.ShouldBe("Roof");
        Saved.Positions.ShouldBe([Park("Roof", 70, 60)]);
    }

    // The type is locked while connected, so it was chosen before, and the list shows Default alone. Each press would
    // make one more position and choose it, in place of the user's own, which the page does not show.
    [Fact]
    public async Task Set_park_here_is_offered_only_while_the_type_on_the_page_is_the_saved_one()
    {
        var (dash, view) = View(connected: false, Park("Roof", 70, 60));
        dash.ChoosePark("Roof");
        var setup = Setup();
        setup.SetField("mountType", "Polar");
        setup.AcceptType();
        setup.ParkName.ShouldBe("Default");
        dash.ConnectCommand.Execute(null);
        dash.ErrorMessage.ShouldBeNull();
        await using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();

        using (var page = new TestRenderer(services)) (await SetHere(page))["disabled"].ShouldNotBeNull();

        setup.SetField("mountType", "GermanPolar");
        setup.ParkName = "Default";
        using var again = new TestRenderer(services);
        var button = await SetHere(again);
        button["disabled"].ShouldBeNull();
        await again.Fire(button);

        again.Failures.ShouldBeEmpty();
        view.ErrorMessage.ShouldBeNull();
        Saved.Positions.Select(p => p.Name).ShouldBe(["Roof", "Default1"]);
        Saved.Positions[0].ShouldBe(Park("Roof", 70, 60));

        async Task<TestRenderer.Element> SetHere(TestRenderer page)
        {
            await page.Show(builder =>
            {
                builder.OpenComponent<ParkCard>(0);
                builder.AddComponentParameter(1, nameof(ParkCard.View), setup);
                builder.AddComponentParameter(2, nameof(ParkCard.Parks), view);
                builder.AddComponentParameter(3, nameof(ParkCard.Slot), 1);
                builder.CloseComponent();
            });
            return (await page.Read()).Elements.Single(e => e.Name == "button" && e.Inner == "Set park here");
        }
    }

    // ---- The pages -------------------------------------------------------------------------------------

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private async Task<(string Dashboard, string Setup)> Pages_(bool saved = true)
    {
        _h.Configure(1, s => s with
        {
            Park = saved ? s.Park with { Positions = [Park("Cover", 70, 60)], Name = "Cover" } : new ParkSettings()
        });
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return (WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1")),
            WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup")));
    }

    private static string Card(string page, string name) => Regex.Match(
        page, $"<section class=\"{name}\"[^>]*>(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;

    [Fact]
    public async Task The_mount_page_has_the_names_beside_park_and_unpark_and_no_park_card()
    {
        var (page, _) = await Pages_();

        var actions = Card(page, "card-actions");
        var list = Regex.Match(actions, "<select[^>]*class=\"park-name\"[^>]*>(.*?)</select>",
            RegexOptions.Singleline);
        list.Success.ShouldBeTrue(actions);
        Regex.Matches(list.Groups[1].Value, "<option value=\"([^\"]*)\"[^>]*>([^<]*)</option>")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value))
            .ShouldBe([("Default", $"Default ({Number(90)}° / {Number(90)}°)"), ("Cover", "Cover")]);
        list.Index.ShouldBeLessThan(actions.IndexOf(">Park</button>", StringComparison.Ordinal));
        actions.ShouldContain(">Unpark</button>");
        page.ShouldNotContain("card-park");
        page.ShouldNotContain("Set park here");
    }

    [Fact]
    public async Task The_setup_page_has_a_park_card_with_everything_about_parking()
    {
        var (_, page) = await Pages_();

        var card = Card(page, "card-park");
        card.ShouldContain("<h3>Park</h3>");
        foreach (var words in new[]
                 {
                     "Cover", "Park position", "Track after unpark", ">Add</button>", ">Edit</button>",
                     ">Delete</button>", ">Set park here</button>"
                 })
            card.ShouldContain(words);
        Regex.Matches(page, "<h3>Park</h3>").Count.ShouldBe(1);
        page.ShouldNotContain("park-dialog");
    }

    [Fact]
    public async Task The_park_card_has_Default_first_with_its_degrees_and_no_commands()
    {
        static string FirstRow(string card) =>
            Regex.Match(card, "<li[^>]*>(.*?)</li>", RegexOptions.Singleline).Groups[1].Value;
        var degrees = $"{Number(90)}° / {Number(90)}°";

        var card = Card((await Pages_()).Setup, "card-park");

        var first = Regex.Match(card, "<option value=\"([^\"]*)\"[^>]*>([^<]*)</option>");
        (first.Groups[1].Value, first.Groups[2].Value).ShouldBe(("Default", $"Default ({degrees})"));
        FirstRow(card).ShouldContain(">Default<");
        FirstRow(card).ShouldContain(degrees);
        FirstRow(card).ShouldNotContain("<button");
        // Those of the saved position.
        Regex.Matches(card, ">Edit</button>").Count.ShouldBe(1);
        Regex.Matches(card, ">Delete</button>").Count.ShouldBe(1);

        FirstRow(Card((await Pages_(saved: false)).Setup, "card-park")).ShouldContain(degrees);
    }

    // The page's own unsaved choice of position follows what is done to the positions.
    [Fact]
    public void The_pages_choice_follows_a_rename_and_a_deletion()
    {
        var (_, park) = View(connected: false, Park("Home", 90, 90), Park("Cover", 10, 20));
        var setup = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1)
        {
            DisplayName = "Typed but not saved"
        };
        new MountDashboardViewModel(Directory.Panel(1)).ChoosePark("Cover");
        setup.RefreshParks();
        setup.ParkName.ShouldBe("Cover");

        park.Open("Cover");
        park.Edit!.Name = "Lid";
        park.Save();
        setup.RefreshParks();

        setup.ParkName.ShouldBe("Lid");
        setup.ParkNames.ShouldBe(["Home", "Lid"]);
        setup.DisplayName.ShouldBe("Typed but not saved");

        park.Delete("Lid");
        setup.RefreshParks();
        setup.ParkName.ShouldBe("Default");
        setup.Save().ShouldBeTrue(setup.ErrorMessage);
        Saved.Name.ShouldBeNull();
    }
}
