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
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Can switches of a mount show what is in use when nothing is saved.</summary>
public sealed class DriverDefaultTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void Every_Can_switch_shows_True_when_nothing_is_saved()
    {
        var view = View();

        view.CanFlags.Count.ShouldBe(18);
        view.CanFlags.Values.ShouldAllBe(on => on);
    }

    [Fact]
    public void A_saved_switch_is_shown_as_saved()
    {
        _h.Configure(1, s => s with { Can = new MountCapabilities { CanPark = false } });

        View().CanFlags["CanPark"].ShouldBeFalse();
    }

    [Fact]
    public void A_switch_put_back_on_is_saved_on()
    {
        _h.Configure(1, s => s with { Can = new MountCapabilities { CanPark = false } });
        var view = View();
        view.CanFlags["CanPark"] = true;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Can.CanPark.ShouldBeTrue();
    }
}
