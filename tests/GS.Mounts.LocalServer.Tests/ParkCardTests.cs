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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Park card: a mount's named park positions, and the one Park goes to.</summary>
public sealed class ParkCardTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private static string Number(double value) => value.ToString(CultureInfo.CurrentCulture);

    private MountDashboardViewModel View(bool connected = true, params ParkPosition[] saved)
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
            Park = s.Park with { Positions = saved }
        });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        if (connected) view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    private static ParkPosition Park(string name, double one, double two) => new(name, new AxisPosition(one, two));

    private ParkSettings Saved => _h.Settings.GetSlot(1).Park;

    private static string[] Names(MountDashboardViewModel view) => [.. view.ParkPositions.Select(p => p.Name)];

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
        var view = View(connected: false);

        view.AddPark();
        view.ParkEdit.ShouldNotBeNull();
        view.ParkEdit.Name = "  Flat panel  ";
        view.ParkEdit.Axis1 = Number(45.5);
        view.ParkEdit.Axis2 = Number(80);
        view.SavePark();

        view.ErrorMessage.ShouldBeNull();
        view.ParkEdit.ShouldBeNull();
        Saved.Positions.ShouldBe([Park("Flat panel", 45.5, 80)]);
        Saved.Name.ShouldBeNull();
        Names(view).ShouldBe(["Flat panel"]);
    }

    [Fact]
    public void A_new_position_can_take_where_the_mount_is_now()
    {
        var view = View();
        var here = Axes(view);
        view.AddPark();
        view.ParkEdit!.Name = "Here";

        view.UseCurrentPosition();
        view.SavePark();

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
        var view = View(connected: false, Park("Home", 90, 90));
        view.AddPark();
        (view.ParkEdit!.Name, view.ParkEdit.Axis1, view.ParkEdit.Axis2) = (name, one, two);

        view.SavePark();

        view.ParkEdit.ShouldNotBeNull();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain(reason);
        Saved.Positions.ShouldHaveSingleItem();
    }

    [Fact]
    public void Cancel_saves_nothing()
    {
        var view = View(connected: false);
        view.AddPark();
        view.ParkEdit!.Name = "New";

        view.CancelPark();
        view.SavePark();

        view.ParkEdit.ShouldBeNull();
        Saved.Positions.ShouldBeEmpty();
    }

    // ---- Update ----------------------------------------------------------------------------------------

    [Fact]
    public void Editing_changes_the_position_in_place_and_a_renamed_choice_stays_chosen()
    {
        var view = View(connected: false, Park("Home", 90, 90), Park("Cover", 10, 20));
        view.ChoosePark("Cover");

        view.EditPark("Cover");
        (view.ParkEdit!.Name, view.ParkEdit.Axis1).ShouldBe(("Cover", Number(10)));
        view.ParkEdit.Name = "Dust cover";
        view.ParkEdit.Axis2 = Number(25);
        view.SavePark();

        view.ErrorMessage.ShouldBeNull();
        Saved.Positions.ShouldBe([Park("Home", 90, 90), Park("Dust cover", 10, 25)]);
        Saved.Name.ShouldBe("Dust cover");
    }

    // ---- Delete ----------------------------------------------------------------------------------------

    [Fact]
    public void Deleting_the_chosen_position_leaves_the_default_chosen()
    {
        var view = View(connected: false, Park("Home", 90, 90), Park("Cover", 10, 20));
        view.ChoosePark("Cover");

        view.DeletePark("Cover");

        view.ErrorMessage.ShouldBeNull();
        Names(view).ShouldBe(["Home"]);
        Saved.Name.ShouldBeNull();
        view.ParkName.ShouldBe("");
    }

    // ---- Choose and park -------------------------------------------------------------------------------

    [Fact]
    public void Park_goes_to_the_chosen_position()
    {
        var view = View(saved: [Park("Home", 90, 90), Park("Cover", 70, 60)]);

        view.ChoosePark("Cover");
        view.ParkName.ShouldBe("Cover");
        view.ParkCommand.Execute(null);
        Parked(view);

        Axes(view).Axis1Degrees.ShouldBe(70, 0.1);
        Axes(view).Axis2Degrees.ShouldBe(60, 0.1);
    }

    [Fact]
    public void While_parked_the_position_in_use_cannot_be_chosen_away_changed_or_deleted()
    {
        var view = View(saved: [Park("Home", 90, 90), Park("Cover", 70, 60)]);
        view.ChoosePark("Cover");
        view.ParkCommand.Execute(null);
        Parked(view);

        view.ChoosePark("Home");
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Unpark");
        view.DeletePark("Cover");
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Unpark");
        Saved.Name.ShouldBe("Cover");
        Saved.Positions.Count.ShouldBe(2);

        // Another position is free to go.
        view.DeletePark("Home");
        view.ErrorMessage.ShouldBeNull();
    }

    [Fact]
    public void A_position_cannot_be_chosen_during_a_slew()
    {
        var view = View(saved: [Park("Home", 90, 90), Park("Far", -90, 10)]);
        view.ChoosePark("Far");
        view.ParkCommand.Execute(null);
        view.Refresh();

        view.ChoosePark("Home");

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("slewing");
        Saved.Name.ShouldBe("Far");
        view.Stop();
    }

    [Fact]
    public void Set_park_here_saves_the_present_position_as_the_chosen_one()
    {
        var view = View(saved: [Park("Home", 70, 60)]);
        view.ChoosePark("Home");
        var here = Axes(view);

        view.SetParkCommand.Execute(null);

        view.ErrorMessage.ShouldBeNull();
        var saved = Saved.Positions.ShouldHaveSingleItem();
        saved.Name.ShouldBe("Home");
        saved.Position.Axis1Degrees.ShouldBe(here.Axis1Degrees, 0.01);
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_page_has_a_park_card_and_the_names_beside_park_and_unpark()
    {
        _h.Configure(1, s => s with { Park = s.Park with { Positions = [Park("Cover", 70, 60)], Name = "Cover" } });
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));

        string Card(string name) => Regex.Match(page, $"<section class=\"{name}\">(.*?)</section>",
            RegexOptions.Singleline).Groups[1].Value;
        var actions = Card("card-actions");
        var list = Regex.Match(actions, "<select[^>]*class=\"park-name\"[^>]*>(.*?)</select>",
            RegexOptions.Singleline);
        list.Success.ShouldBeTrue(actions);
        list.Groups[1].Value.ShouldContain("Default");
        list.Groups[1].Value.ShouldContain("Cover");
        list.Index.ShouldBeLessThan(actions.IndexOf(">Park</button>", StringComparison.Ordinal));
        actions.ShouldContain(">Unpark</button>");
        actions.ShouldNotContain("Set park here");

        var card = Card("card-park");
        card.ShouldContain("<h3>Park positions</h3>");
        card.ShouldContain("Cover");
        foreach (var words in new[] { ">Add</button>", ">Edit</button>", ">Delete</button>", ">Set park here</button>" })
            card.ShouldContain(words);
        page.ShouldNotContain("park-dialog");
    }
}
