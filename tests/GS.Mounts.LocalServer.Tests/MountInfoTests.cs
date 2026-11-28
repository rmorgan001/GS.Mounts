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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Mount info dialog.</summary>
public sealed class MountInfoTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountDashboardViewModel View() => new(new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory()));

    [Fact]
    public void It_holds_what_GSServer_s_simulator_says_of_itself()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var view = View();

        view.OpenMountInfoCommand.Execute(null);

        var info = view.MountInfo.ShouldNotBeNull();
        (info.Name, info.Version, info.StepsAxis1, info.StepsAxis2).ShouldBe(("SimScope", "0100", 12960000, 12960000));
        (info.WormStepsAxis1, info.FrequencyAxis1, info.CustomOffsetAxis2).ShouldBe((64800, 0, 0));
        (info.Capabilities, info.CanHomeSensor, info.CanPPec, info.CanPolarLed, info.CanAdvancedCommandSet)
            .ShouldBe(("N/A", true, false, false, false));
        (info.LowVoltageError, info.ControllerVoltage, info.Axis1Version).ShouldBe((false, 0, null));
        view.CloseMountInfo();
        view.MountInfo.ShouldBeNull();
        view.Dispose();
    }

    [Fact]
    public void A_mount_not_connected_says_so_and_shows_no_dialog()
    {
        var view = View();

        view.OpenMountInfoCommand.Execute(null);

        view.MountInfo.ShouldBeNull();
        view.ErrorMessage!.ShouldContain("not connected");
        view.Dispose();
    }
}
