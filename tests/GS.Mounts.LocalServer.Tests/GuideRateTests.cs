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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Guide rates are entered as a percentage of sidereal, with the degrees a second that makes.</summary>
public sealed class GuideRateTests : IDisposable
{
    // Degrees a second at the sidereal rate.
    private const double Sidereal = 15.0410671787 / 3600;

    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public GuideRateTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private void Saved(double ra, double dec) =>
        _h.Configure(1, s => s with { GuideRates = new GuideRateSettings(ra, dec) });

    // The setup wizard once saved half the sidereal rate rounded, which is 49.9991 % of it.
    [Fact]
    public void A_rate_saved_rounded_shows_as_the_percentage_it_was()
    {
        Saved(0.002089, 0.002089);

        View().GuideRateRa.ShouldBe("50");
    }

    [Fact]
    public void Saved_rates_show_as_percentages_with_matching_degrees()
    {
        Saved(0.5 * Sidereal, 0.9 * Sidereal);

        var view = View();

        view.GuideRateRa.ShouldBe("50");
        view.GuideRateDec.ShouldBe("90");
        view.GuideRateRaDegrees.ShouldBe("0.002089");
        view.GuideRateDecDegrees.ShouldBe("0.00376");
    }

    [Fact]
    public void The_degrees_follow_what_is_typed()
    {
        var view = View();

        view.GuideRateRa = "25";

        view.GuideRateRaDegrees.ShouldBe("0.001045");
        view.GuideRateRa = "fast";
        view.GuideRateRaDegrees.ShouldBe("");
    }

    [Fact]
    public void A_percentage_is_saved_as_that_part_of_sidereal()
    {
        var view = View();
        view.GuideRateRa = "50";
        view.GuideRateDec = "12.5";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1).GuideRates!;
        saved.RightAscensionDegreesPerSecond.ShouldBe(0.5 * Sidereal, 1e-12);
        saved.DeclinationDegreesPerSecond.ShouldBe(0.125 * Sidereal, 1e-12);
    }

    // Showing a rate to a few places must not change it.
    [Fact]
    public void A_rate_that_is_not_touched_is_saved_exactly_as_it_was()
    {
        Saved(0.001, 0.002);
        var view = View();
        view.DisplayName = "renamed";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).GuideRates.ShouldBe(new GuideRateSettings(0.001, 0.002));
    }

    // What is shown in degrees is what the percentage beside it gives, even for a rate with many places.
    [Fact]
    public void The_two_figures_agree_for_any_saved_rate()
    {
        Saved(0.001, 0.002);

        var view = View();

        var percent = double.Parse(view.GuideRateRa, CultureInfo.CurrentCulture);
        double.Parse(view.GuideRateRaDegrees, CultureInfo.CurrentCulture).ShouldBe(percent / 100 * Sidereal, 5e-7);
    }
}
