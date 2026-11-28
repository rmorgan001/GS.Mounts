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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A switch of a driver shows what it does when the slot saves nothing.</summary>
public sealed class DriverDefaultTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void Every_Can_switch_shows_True_when_nothing_is_saved()
    {
        var view = View();

        var capabilities = view.DriverFields.Where(f => f.Key.StartsWith("capabilities.")).ToList();

        capabilities.Count.ShouldBe(18);
        capabilities.ShouldAllBe(f => f.Type == SettingFieldType.Boolean && f.Default == "True");
        foreach (var field in capabilities) view.Fields[field.Key].ShouldBe("True", field.Key);
    }

    [Fact]
    public void A_saved_switch_is_shown_as_saved()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["capabilities"] = new JsonObject { ["canPark"] = false } }
        });

        View().Fields["capabilities.canPark"].ShouldBe("False");
    }

    // Showing a default must not pin it: a driver may change what it offers.
    [Fact]
    public void Saving_a_switch_left_at_its_default_saves_nothing_for_it()
    {
        var view = View();
        view.Fields["capabilities.canSync"] = "False";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var capabilities = _h.Settings.GetSlot(1).DriverSettings["capabilities"]!.AsObject();
        capabilities.Select(p => p.Key).ShouldBe(["canSync"]);
        _h.Settings.GetSlot(1).DriverSettings.ContainsKey("homeSensor").ShouldBeFalse();
    }

    [Fact]
    public void A_saved_switch_put_back_to_True_stays_saved_as_True()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["capabilities"] = new JsonObject { ["canPark"] = false } }
        });
        var view = View();
        view.Fields["capabilities.canPark"] = "True";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings["capabilities"]!["canPark"]!.GetValue<bool>().ShouldBeTrue();
    }
}
