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

/// <summary>The setup page's coordinates, in decimal degrees and in degrees, minutes and seconds.</summary>
public sealed class SetupCoordinateTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public SetupCoordinateTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void Saved_coordinates_show_in_both_forms()
    {
        var view = View();

        view.Latitude.ShouldBe("51.5");
        view.LatitudeAlso.ShouldBe("51° 30′ 00.0″ N");
        view.LongitudeAlso.ShouldBe("0° 00′ 00.0″ E");
    }

    // The box holds what was typed; the line under it is the same angle in degrees, minutes and seconds.
    [Theory]
    [InlineData("-1.5")]
    [InlineData("1:30:00 W")]
    public void The_line_under_the_box_follows_either_way_of_typing(string typed)
    {
        var view = View();

        view.Longitude = typed;

        view.LongitudeAlso.ShouldBe("1° 30′ 00.0″ W");
    }

    [Fact]
    public void Degrees_minutes_and_seconds_can_be_typed_and_are_saved_as_degrees()
    {
        var view = View();
        view.Latitude = "33:54:00 S";
        view.Longitude = "151 12 00 E";

        view.LatitudeAlso.ShouldBe("33° 54′ 00.0″ S");
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var site = _h.Settings.GetSlot(1).Site!.Custom!;
        site.LatitudeDeg.ShouldBe(-33.9, 1e-9);
        site.LongitudeDeg.ShouldBe(151.2, 1e-9);
    }

    [Fact]
    public void Nothing_is_shown_for_what_cannot_be_read_and_it_is_refused()
    {
        var view = View();
        view.Latitude = "north";

        view.LatitudeAlso.ShouldBe("");
        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Latitude");
    }
}
