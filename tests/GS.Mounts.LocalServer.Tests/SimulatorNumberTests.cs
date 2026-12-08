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
using System.Text.Json.Nodes;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The simulator's numbers are filled with the values it uses.</summary>
public sealed class SimulatorNumberTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Theory]
    [InlineData("maximumRate", "4")]
    [InlineData("acceleration", "2")]
    [InlineData("latencyMilliseconds", "2")]
    [InlineData("jitterMilliseconds", "1")]
    [InlineData("periodicErrorArcseconds", "10")]
    [InlineData("wormPeriodSeconds", "0")]
    public void Each_box_starts_with_the_value_in_use(string key, string value) =>
        View().Fields[key].ShouldBe(value);

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void Boxes_left_alone_save_nothing(string language)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        var view = View();

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings.Select(p => p.Key).ShouldBe(["version"]);
    }

    [Fact]
    public void A_changed_value_is_saved_and_one_put_back_stays_saved()
    {
        var view = View();
        view.Fields["maximumRate"] = "6";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).DriverSettings["maximumRate"]!.GetValue<double>().ShouldBe(6);

        view.Fields["maximumRate"] = "4";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings["maximumRate"]!.GetValue<double>().ShouldBe(4);
    }

    [Fact]
    public void An_emptied_box_goes_back_to_the_value_in_use()
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["acceleration"] = 5 } });
        var view = View();
        view.Fields["acceleration"] = "";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings.ContainsKey("acceleration").ShouldBeFalse();
        view.Fields["acceleration"].ShouldBe("2");
    }
}
