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

/// <summary>The rate each of the hand control's four chips moves at, chosen from the mount's own move rates.</summary>
public sealed class HandRatesTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel View(int slot = 1) => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), slot);

    // The usual move rates: 0.004, 0.01, 0.03, 0.1, 0.25, 0.5, 1, 2, 3 and 4 degrees a second.
    private static readonly IReadOnlyList<double> Rates = SlotSettings.DefaultMoveRates;

    // ---- What is chosen and what it may be --------------------------------------------------------------

    [Fact]
    public void Nothing_is_chosen_to_start_with_and_that_is_valid()
    {
        var s = new SlotSettings { Slot = 1 };

        (s.HandGuide, s.HandCenter, s.HandFind, s.HandSlew).ShouldBe((null, null, null, null));
        SettingsValidator.Check(s).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    public void A_choice_is_a_rate_number_from_one_to_the_number_of_move_rates(int number)
    {
        var paths = SettingsValidator.Check(new SlotSettings
        {
            Slot = 1, HandGuide = number, HandCenter = number, HandFind = number, HandSlew = number
        }).Select(p => p.Path).ToList();

        paths.ShouldBe(["handGuide", "handCenter", "handFind", "handSlew"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void The_first_and_last_rate_are_choices(int number)
    {
        SettingsValidator.Check(new SlotSettings { Slot = 1, HandGuide = number, HandSlew = number }).ShouldBeEmpty();
    }

    // ---- The rate nearest to the usual -------------------------------------------------------------------

    [Fact]
    public void To_start_with_a_chip_is_the_move_rate_nearest_to_what_it_was_before()
    {
        // 1 and 16 and 128 times sidereal are about 0.0042, 0.067 and 0.53 degrees a second; Slew is the fastest.
        HandStatus.DefaultNumber(0, Rates).ShouldBe(1);
        HandStatus.DefaultNumber(1, Rates).ShouldBe(4);
        HandStatus.DefaultNumber(2, Rates).ShouldBe(6);
        HandStatus.DefaultNumber(3, Rates).ShouldBe(10);
    }

    [Fact]
    public void Nearest_is_by_ratio_so_that_the_slow_rates_are_not_lost_beside_the_fast()
    {
        HandStatus.Nearest(0.06, Rates).ShouldBe(0.1, 1e-12);
        HandStatus.Nearest(0.04, Rates).ShouldBe(0.03, 1e-12);
        HandStatus.Nearest(100, Rates).ShouldBe(4);
        HandStatus.Nearest(0.0001, Rates).ShouldBe(0.004);
    }

    [Fact]
    public void The_fastest_is_the_fastest_whatever_order_the_rates_are_in()
    {
        HandStatus.DefaultNumber(3, [2, 0.5, 8, 1]).ShouldBe(3);
    }

    // ---- What a chip moves at ----------------------------------------------------------------------------

    [Fact]
    public void A_chip_that_has_a_choice_moves_at_that_rate()
    {
        var s = new SlotSettings { Slot = 1, HandGuide = 3, HandCenter = 5, HandFind = 7, HandSlew = 9 };

        HandStatus.ChipRate(s, 0, Rates).ShouldBe(0.03);
        HandStatus.ChipRate(s, 1, Rates).ShouldBe(0.25);
        HandStatus.ChipRate(s, 2, Rates).ShouldBe(1);
        HandStatus.ChipRate(s, 3, Rates).ShouldBe(3);
    }

    [Fact]
    public void A_chip_with_no_choice_moves_at_the_nearest_to_the_usual()
    {
        var s = new SlotSettings { Slot = 1 };

        HandStatus.ChipRate(s, 0, Rates).ShouldBe(0.004);
        HandStatus.ChipRate(s, 1, Rates).ShouldBe(0.1);
        HandStatus.ChipRate(s, 2, Rates).ShouldBe(0.5);
        HandStatus.ChipRate(s, 3, Rates).ShouldBe(4);
    }

    [Fact]
    public void A_button_refers_to_its_move_rate_and_follows_it_when_the_rate_is_changed()
    {
        var s = new SlotSettings { Slot = 1, HandCenter = 2 };

        HandStatus.ChipRate(s, 1, [0.004, 0.01, 0.03]).ShouldBe(0.01);
        // Rate 2 is edited in the Move rates card: the button moves at the new speed, with nothing else saved.
        HandStatus.ChipRate(s, 1, [0.004, 0.02, 0.03]).ShouldBe(0.02);
    }

    [Fact]
    public void A_button_is_named_for_the_rate_it_moves_at()
    {
        var s = new SlotSettings { Slot = 1, HandGuide = 2, HandFind = 9 };

        HandStatus.ChipNumber(s, 0, Rates).ShouldBe(2);
        HandStatus.ChipNumber(s, 1, Rates).ShouldBe(4);
        HandStatus.ChipNumber(s, 2, Rates).ShouldBe(9);
        HandStatus.ChipNumber(s, 3, Rates).ShouldBe(10);
    }

    [Fact]
    public void A_choice_past_the_rates_there_are_falls_back_to_the_usual()
    {
        HandStatus.ChipRate(new SlotSettings { Slot = 1, HandSlew = 10 }, 3, [1, 2, 3]).ShouldBe(3);
    }

    // ---- The setup page ----------------------------------------------------------------------------------

    [Fact]
    public void The_page_shows_the_nearest_rates_to_start_with_and_keeps_what_is_chosen_for_each_mount_apart()
    {
        _h.Configure(1);
        _h.Configure(2);
        var view = View();
        (view.HandGuide, view.HandCenter, view.HandFind, view.HandSlew).ShouldBe((1, 4, 6, 10));

        view.HandGuide = 2;
        view.HandCenter = 5;
        view.HandFind = 8;
        view.HandSlew = 9;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        (saved.HandGuide, saved.HandCenter, saved.HandFind, saved.HandSlew).ShouldBe((2, 5, 8, 9));
        var reopened = View();
        (reopened.HandGuide, reopened.HandCenter, reopened.HandFind, reopened.HandSlew).ShouldBe((2, 5, 8, 9));
        _h.Settings.GetSlot(2).HandCenter.ShouldBeNull();
    }

    [Fact]
    public void The_choices_are_the_rates_typed_in_the_card_numbered_as_it_numbers_them()
    {
        _h.Configure(1);
        var view = View();

        view.HandRateChoices.Count.ShouldBe(SlotSettings.MoveRateCount);
        view.HandRateChoices[0].Number.ShouldBe(1);
        view.HandRateChoices[9].Number.ShouldBe(10);

        // The card is edited and not yet saved: the choices follow what is typed.
        view.MoveRates[5] = "0.75";
        view.HandRateChoices[5].Text.ShouldBe("0.75");
    }
}
