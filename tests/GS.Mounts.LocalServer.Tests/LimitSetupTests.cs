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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The limit options in a mount's setup.</summary>
public sealed class LimitSetupTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup() => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup(), 1);

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: Setup());
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
    }

    [Fact]
    public async Task The_limits_section_offers_them()
    {
        var page = await Page();

        foreach (var words in new[]
                 {
                     "Meridian tracking limit", "At the meridian limit", "At the horizon limit", "Do nothing",
                     "Stop tracking", "Apply the horizon limit to slews", "Axis travel", "Axis 1, each way",
                     "Axis 2 lower", "Axis 2 upper"
                 })
            page.ShouldContain(words);
        // Nothing chosen warns of nothing.
        page.ShouldNotContain("class=\"limit-warning\"");
    }

    [Fact]
    public void They_are_saved_and_shown_again()
    {
        var view = View();
        view.LimitsOn = false;
        view.TrackingLimit = "7";
        view.MeridianAction = LimitAction.Nothing;
        _h.Settings.UpdateSlot(1, s => s with
        {
            Park = s.Park with { Positions = [new ParkPosition("Safe", new AxisPosition(90, 60))] }
        });
        (view.HorizonAction, view.HorizonPark) = (LimitAction.Park, "Safe");
        view.HorizonLimitsSlews = false;
        (view.Axis1Travel, view.Axis2Lower, view.Axis2Upper) = ("120", "-80", "85");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.LimitActions.ShouldBe(new LimitActionSettings
        {
            On = false, TrackingLimitDegrees = 7, Meridian = LimitAction.Nothing, Horizon = LimitAction.Park,
            HorizonPark = "Safe", HorizonLimitsSlews = false
        });
        saved.AxisTravel.ShouldBe(new AxisTravelSettings(120, -80, 85));
        var again = View();
        again.Load();
        (again.TrackingLimit, again.HorizonPark, again.Axis1Travel).ShouldBe(("7", "Safe", "120"));
    }

    [Fact]
    public void A_save_with_nothing_changed_leaves_the_usual_choices()
    {
        var view = View();
        view.Load();

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.LimitActions.ShouldBe(new LimitActionSettings());
        saved.AxisTravel.ShouldBeNull();
    }

    [Fact]
    public void Park_needs_a_position_and_axis_travel_all_three_figures()
    {
        var view = View();
        view.Load();
        view.MeridianAction = LimitAction.Park;
        view.Save().ShouldBeFalse();
        view.ErrorMessage!.ShouldContain("Choose where to park");

        view.MeridianAction = LimitAction.StopTracking;
        view.Axis1Travel = "100";
        view.Save().ShouldBeFalse();
        view.ErrorMessage!.ShouldContain("All three");
    }

    [Fact]
    public async Task A_limit_can_be_set_to_park_at_Default_with_nothing_saved()
    {
        var view = View();
        (view.MeridianAction, view.MeridianPark) = (LimitAction.Park, "Default");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.Park.Positions.ShouldBeEmpty();
        (saved.LimitActions.Meridian, saved.LimitActions.MeridianPark).ShouldBe((LimitAction.Park, "Default"));
        // The page lists it after "Choose a position", with its degrees.
        var list = Regex.Match(await Page(), "<select name=\"MeridianActionPark\"[^>]*>(.*?)</select>",
            RegexOptions.Singleline).Groups[1].Value;
        Regex.Match(list, "<option value=\"Default\"[^>]*>([^<]*)</option>").Groups[1].Value
            .ShouldBe("Default (90° / 90°)", list);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_connected_mount_that_reaches_its_limit_parks_and_saves_the_position_as_chosen()
    {
        // The home position is 90 degrees of hour angle from the meridian, past a limit of nothing.
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings(30, 45, 45),
            Park = s.Park with
            {
                Positions = [new ParkPosition("Safe", new AxisPosition(90, 60))]
            },
            LimitActions = new LimitActionSettings
            {
                Horizon = LimitAction.Park, HorizonPark = "Safe", HorizonLimitsSlews = false
            }
        });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());

        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        // Some 22 degrees up in the western sky, below a limit of 30.
        var west = (panel.Read().Snapshot!.SiderealTimeHours - 4.5 + 24) % 24;
        panel.Slew(new EquatorialCoordinates(west, 10));

        SessionHarness.Until(() => panel.Read().Snapshot is { AtPark: true }, "the park", 90); // two slews at the simulator's 4 degrees a second
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park is { Name: "Safe", AtPark: true }, "it saved");
    }

    // Default is saved as nothing chosen, though another position was: the next connection goes by it.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_connected_mount_that_reaches_its_limit_parks_at_Default_and_saves_it_as_chosen()
    {
        _h.Settings.UpdateSlot(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 },
            Limits = new LimitSettings(30, 45, 45),
            Park = s.Park with { Positions = [new ParkPosition("Safe", new AxisPosition(90, 60))], Name = "Safe" },
            LimitActions = new LimitActionSettings
            {
                Horizon = LimitAction.Park, HorizonPark = "Default", HorizonLimitsSlews = false
            }
        });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory());
        panel.SetTracking(true);
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");

        // Some 22 degrees up in the western sky, below a limit of 30.
        var west = (panel.Read().Snapshot!.SiderealTimeHours - 4.5 + 24) % 24;
        panel.Slew(new EquatorialCoordinates(west, 10));

        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved", 90);
        _h.Settings.GetSlot(1).Park.Name.ShouldBeNull();
        _h.Alerts!.All().Select(a => a.Message).ShouldContain("The horizon limit was reached; parking at Default");
        var at = _h.Slots[1].Mount.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(90, 0.1);
        at.Axis2Degrees.ShouldBe(90, 0.1);
    }
}
