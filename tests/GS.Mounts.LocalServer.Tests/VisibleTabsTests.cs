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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Setup can hide the Charts, Snap, 3D model and Stats tabs from a mount's pages.</summary>
public sealed class VisibleTabsTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void Every_tab_shows_to_start_with()
    {
        var slot = new SlotSettings { Slot = 1 };

        (slot.ShowChartsTab, slot.ShowSnapTab, slot.ShowModelTab, slot.ShowStatsTab).ShouldBe((true, true, true, true));
    }

    [Fact]
    public void Setup_keeps_the_choices()
    {
        var view = Setup();
        (view.ShowChartsTab, view.ShowSnapTab, view.ShowModelTab, view.ShowStatsTab).ShouldBe((true, true, true, true));
        (view.ShowChartsTab, view.ShowStatsTab) = (false, false);

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        (saved.ShowChartsTab, saved.ShowSnapTab, saved.ShowModelTab, saved.ShowStatsTab).ShouldBe((false, true, true, false));
    }

    [Fact]
    public void The_pages_are_told_and_leave_the_tabs_out()
    {
        _h.Configure(1, s => s with { ShowSnapTab = false, ShowModelTab = false });
        var view = new MountDashboardViewModel(Directory.Panel(1));

        new[] { "main", "charts", "snap", "model", "setup", "stats" }.Where(view.TabShown)
            .ShouldBe(["main", "charts", "setup", "stats"]);
    }

    [Fact]
    public void The_polar_tab_is_on_until_it_is_switched_off_in_setup()
    {
        new SlotSettings { Slot = 1 }.ShowPolarTab.ShouldBeTrue();
        new SlotSettings { Slot = 1 }.ShowPointsTab.ShouldBeTrue();
        new MountDashboardViewModel(Directory.Panel(1)).TabShown("polar").ShouldBeTrue();

        var view = Setup();
        view.ShowPolarTab.ShouldBeTrue();
        view.ShowPolarTab = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).ShowPolarTab.ShouldBeFalse();
        new MountDashboardViewModel(Directory.Panel(1)).TabShown("polar").ShouldBeFalse();
    }

    [Fact]
    public void The_pec_tab_is_off_until_it_is_chosen()
    {
        new SlotSettings { Slot = 1 }.ShowPecTab.ShouldBeFalse();
        new MountDashboardViewModel(Directory.Panel(1)).TabShown("pec").ShouldBeFalse();

        _h.Configure(1, s => s with { ShowPecTab = true });

        new MountDashboardViewModel(Directory.Panel(1)).TabShown("pec").ShouldBeTrue();
    }

    [Fact]
    public void Setup_switches_the_pec_tab()
    {
        var view = Setup();
        view.ShowPecTab.ShouldBeFalse();
        view.ShowPecTab = true;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).ShowPecTab.ShouldBeTrue();
    }

    [Fact]
    public void The_main_tab_and_setup_cannot_be_hidden()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));

        view.TabShown("main").ShouldBeTrue();
        view.TabShown("setup").ShouldBeTrue();
    }
}