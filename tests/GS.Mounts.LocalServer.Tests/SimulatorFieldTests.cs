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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Core.Actuators;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The simulator's own fields on the setup page.</summary>
public sealed class SimulatorFieldTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void Mount_type_starts_as_German_polar_and_saves_nothing_until_changed()
    {
        var view = View();

        view.DriverFields.Single(f => f.Key == "mountType").Default.ShouldBe("GermanPolar");
        view.Fields["mountType"].ShouldBe("GermanPolar");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).DriverSettings.ContainsKey("mountType").ShouldBeFalse();

        view.Fields["mountType"] = "AltAz";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).DriverSettings["mountType"]!.GetValue<string>().ShouldBe("AltAz");
    }

    [Fact]
    public void Home_sensors_are_not_a_setting_to_choose() =>
        View().DriverFields.ShouldNotContain(f => f.Key == "homeSensor");

    // The mount is asked: what a simulated mount has is part of the mount, not a choice on the page.
    [Theory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public void Home_sensors_are_what_the_mount_reports(bool? simulated, bool reported)
    {
        if (simulated is { } has)
            _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["homeSensor"] = has } });

        _h.Slots[1].Connect(1);

        (_h.Slots[1].Mount.Driver is IHomeSensor { HasHomeSensor: true }).ShouldBe(reported);
    }

    [Fact]
    public void Saving_the_page_leaves_what_the_file_says_of_the_simulated_mount()
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["homeSensor"] = false } });
        var view = View();

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings["homeSensor"]!.GetValue<bool>().ShouldBeFalse();
    }
}
