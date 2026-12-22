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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class BeforeAfterViewTests
{
    private static PredictionPointState Miss(double arcsec, bool used = true) => new(Guid.NewGuid(), 0, arcsec, arcsec, used);

    [Fact]
    public void The_longest_bar_is_full_and_the_others_are_in_proportion()
    {
        var bars = BeforeAfterView.Bars(276, 35, [Miss(20), Miss(20)]);

        bars.Select(b => b.Key).ShouldBe(["PreFit", "PostFit", "Prediction"]);
        bars[0].Fraction.ShouldBe(1);
        bars[1].Fraction.ShouldBe(35.0 / 276, 1e-9);
        bars[2].Arcsec.ShouldBe(20, 1e-9);
        bars[2].Fraction.ShouldBe(20.0 / 276, 1e-9);
    }

    [Fact]
    public void The_prediction_bar_counts_only_syncs_in_the_fit_and_is_left_out_without_any()
    {
        BeforeAfterView.Bars(100, 10, [Miss(30), Miss(400, used: false)])[2].Arcsec.ShouldBe(30, 1e-9);
        BeforeAfterView.Bars(100, 10, []).Select(b => b.Key).ShouldBe(["PreFit", "PostFit"]);
        BeforeAfterView.Bars(null, null, []).ShouldBeEmpty();
    }

    [Fact]
    public void A_prediction_worse_than_the_pre_fit_makes_it_the_full_bar()
    {
        var bars = BeforeAfterView.Bars(50, 10, [Miss(200)]);

        bars[2].Fraction.ShouldBe(1);
        bars[0].Fraction.ShouldBe(0.25, 1e-9);
    }
}
