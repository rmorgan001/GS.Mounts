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

/// <summary>The four rates the hand control's chips move at, for each mount, and how they are kept to what the mount can do.</summary>
public sealed class HandRatesTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View(int slot = 1) => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), slot);

    // A mount that moves from 0.004 to 4 degrees a second.
    private static readonly double[] Rates = [0.004, 0.0167, 0.5, 1, 2, 4];
    private const double Sidereal = 360.0 / 86164.0905;

    [Fact]
    public void The_defaults_are_one_sixteen_one_hundred_and_twenty_eight_times_sidereal_and_the_mounts_fastest()
    {
        var s = new SlotSettings { Slot = 1 };

        s.HandGuideRate.ShouldBe(1);
        s.HandCenterRate.ShouldBe(16);
        s.HandFindRate.ShouldBe(128);
        s.HandSlewRate.ShouldBe(0);
        SettingsValidator.Check(s).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2001)]
    public void The_first_three_rates_are_above_nothing_and_not_absurd(double rate)
    {
        var paths = SettingsValidator.Check(new SlotSettings { Slot = 1, HandGuideRate = rate, HandCenterRate = rate, HandFindRate = rate })
            .Select(p => p.Path).ToList();

        paths.ShouldContain("handGuideRate");
        paths.ShouldContain("handCenterRate");
        paths.ShouldContain("handFindRate");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2001)]
    public void The_slew_rate_is_nothing_for_the_fastest_or_a_rate_that_is_not_absurd(double rate)
    {
        SettingsValidator.Check(new SlotSettings { Slot = 1, HandSlewRate = rate }).Select(p => p.Path).ShouldContain("handSlewRate");
    }

    [Fact]
    public void They_are_shown_changed_and_kept_for_each_mount_apart()
    {
        _h.Configure(1);
        _h.Configure(2);
        View().HandGuideRate.ShouldBe("1");
        View().HandSlewRate.ShouldBe("0");

        var view = View();
        view.HandGuideRate = "0.5";
        view.HandCenterRate = "20";
        view.HandFindRate = "100";
        view.HandSlewRate = "500";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        (saved.HandGuideRate, saved.HandCenterRate, saved.HandFindRate, saved.HandSlewRate).ShouldBe((0.5, 20, 100, 500));
        _h.Settings.GetSlot(2).HandCenterRate.ShouldBe(16);
    }

    [Fact]
    public void A_rate_that_is_not_a_number_is_refused()
    {
        _h.Configure(1);
        var view = View();
        view.HandFindRate = "fast";

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("number");
    }

    // ---- What a chip moves at ---------------------------------------------------------------------------------

    [Fact]
    public void A_chip_moves_at_its_multiple_of_sidereal()
    {
        HandStatus.ChipRate(new SlotSettings { Slot = 1 }, 0, Rates).ShouldBe(1 * Sidereal, 1e-9);
        HandStatus.ChipRate(new SlotSettings { Slot = 1 }, 1, Rates).ShouldBe(16 * Sidereal, 1e-9);
        HandStatus.ChipRate(new SlotSettings { Slot = 1 }, 2, Rates).ShouldBe(128 * Sidereal, 1e-9);
    }

    [Fact]
    public void The_slew_chip_is_the_fastest_unless_a_multiple_is_set_and_is_kept_to_what_the_mount_can_do()
    {
        HandStatus.ChipRate(new SlotSettings { Slot = 1 }, 3, Rates).ShouldBe(4);
        HandStatus.ChipRate(new SlotSettings { Slot = 1, HandSlewRate = 200 }, 3, Rates).ShouldBe(200 * Sidereal, 1e-9);
        // 2000 times sidereal is more than the mount's 4 degrees a second.
        HandStatus.ChipRate(new SlotSettings { Slot = 1, HandSlewRate = 2000 }, 3, Rates).ShouldBe(4);
    }

    [Fact]
    public void A_rate_below_what_the_mount_can_do_is_raised_to_it()
    {
        HandStatus.ChipRate(new SlotSettings { Slot = 1, HandGuideRate = 0.01 }, 0, Rates).ShouldBe(0.004);
    }
}
