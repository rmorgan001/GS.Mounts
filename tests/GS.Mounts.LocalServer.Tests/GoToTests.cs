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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The GoTo dialog: a target, and nothing moves until it is confirmed.</summary>
public sealed class GoToTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountDashboardViewModel Open()
    {
        _h.Configure(1);
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        view.OpenGoTo();
        // A little way from where the mount points, so it is above the horizon.
        var at = view.State.Snapshot.ShouldNotBeNull().RaDec;
        view.TargetRightAscension = ((at.RightAscensionHours + 23.8) % 24).ToString(CultureInfo.CurrentCulture);
        view.TargetDeclination = 70.ToString(CultureInfo.CurrentCulture);
        return view;
    }

    private bool Slewing => _h.Slots[1].Mount.Layer.Slewing;

    [Fact]
    public void Opening_it_moves_nothing()
    {
        var view = Open();

        view.GoToOpen.ShouldBeTrue();
        Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Slew_goes_to_the_target_and_closes()
    {
        var view = Open();

        view.ConfirmSlew();

        view.ErrorMessage.ShouldBeNull();
        view.GoToOpen.ShouldBeFalse();
        Slewing.ShouldBeTrue();
    }

    [Fact]
    public void Sync_sets_the_position_without_slewing_and_closes()
    {
        var view = Open();

        view.ConfirmSync();

        view.ErrorMessage.ShouldBeNull();
        view.GoToOpen.ShouldBeFalse();
        Slewing.ShouldBeFalse();
        view.State.Snapshot.ShouldNotBeNull().RaDec.DeclinationDegrees.ShouldBe(70, 0.1);
    }

    [Fact]
    public void A_target_that_cannot_be_used_keeps_it_open_with_the_reason()
    {
        var view = Open();
        view.TargetDeclination = "north";

        view.ConfirmSlew();

        view.GoToOpen.ShouldBeTrue();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Declination");
        Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Cancel_leaves_the_mount_where_it_is()
    {
        var view = Open();

        view.CloseGoTo();
        view.ConfirmSlew(); // a late click on a dialog already closed

        view.GoToOpen.ShouldBeFalse();
        Slewing.ShouldBeFalse();
    }

    // What was typed is there next time.
    [Fact]
    public void The_target_is_remembered()
    {
        var view = Open();
        var typed = view.TargetRightAscension;
        view.CloseGoTo();

        view.OpenGoTo();

        view.TargetRightAscension.ShouldBe(typed);
    }
}
