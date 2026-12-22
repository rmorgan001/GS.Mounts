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

public sealed class LeftoverPlotViewTests
{
    private static SkyPointState Point(double hours, double dec, double west, double north, string kind = "Included") =>
        new(Guid.NewGuid(), kind, hours, dec, west, north);

    [Fact]
    public void With_nothing_in_the_fit_nothing_is_plotted()
    {
        var plot = LeftoverPlotView.Of([Point(1, 20, 5, 5, "Gross"), Point(2, 20, 0, 0, "Provisional") with { ResidualRaArcsec = null, ResidualDecArcsec = null }], LeftoverAxis.HourAngle);

        plot.Any.ShouldBeFalse();
        plot.WestTrend.ShouldBeNull();
    }

    [Fact]
    public void Only_syncs_in_the_fit_are_plotted_so_a_wild_one_does_not_swamp_the_scale()
    {
        var plot = LeftoverPlotView.Of([Point(-2, 20, 10, -10), Point(0, 30, -10, 10), Point(2, 40, 5, 5, "Kept"), Point(1, 50, 5000, 5000, "Gross")], LeftoverAxis.HourAngle);

        plot.West.Count.ShouldBe(3);
        plot.RangeArcsec.ShouldBe(11.5, 1e-9);
    }

    [Fact]
    public void A_leftover_towards_the_west_is_above_zero_and_the_zero_line_is_in_the_middle()
    {
        var plot = LeftoverPlotView.Of([Point(-1, 0, 10, -10), Point(1, 0, -10, 10)], LeftoverAxis.HourAngle);

        plot.YOf(0).ShouldBe(LeftoverPlotView.Height / 2, 1e-9);
        plot.West[0].Y.ShouldBeLessThan(plot.YOf(0));
        plot.West[1].Y.ShouldBeGreaterThan(plot.YOf(0));
        plot.North[0].Y.ShouldBeGreaterThan(plot.YOf(0));
        plot.XOf(plot.From).ShouldBe(0, 1e-9);
        plot.XOf(plot.To).ShouldBe(LeftoverPlotView.Width, 1e-9);
    }

    [Fact]
    public void The_axis_chosen_decides_what_the_x_values_are()
    {
        var points = new[] { Point(-3, 60, 1, 1), Point(3, -40, 1, 1) };

        var byHour = LeftoverPlotView.Of(points, LeftoverAxis.HourAngle);
        var byDec = LeftoverPlotView.Of(points, LeftoverAxis.Declination);

        byHour.West[0].X.ShouldBeLessThan(byHour.West[1].X);
        byDec.West[0].X.ShouldBeGreaterThan(byDec.West[1].X, "+60 degrees is further right than −40");
        byHour.Ticks(LeftoverAxis.HourAngle).ShouldBe([-2, 0, 2]);
        byDec.Ticks(LeftoverAxis.Declination).ShouldBe([-30, 0, 30, 60]);
    }

    [Fact]
    public void A_leftover_that_grows_with_hour_angle_has_a_trend_of_nearly_one_and_a_flat_one_has_none()
    {
        var sloped = Enumerable.Range(0, 10).Select(i => Point(i - 5, 20, i * 4, 0)).ToList();
        var flat = Enumerable.Range(0, 10).Select(i => Point(i - 5, 20, i % 2 == 0 ? 6 : -6, 0)).ToList();

        var withTrend = LeftoverPlotView.Of(sloped, LeftoverAxis.HourAngle);
        var without = LeftoverPlotView.Of(flat, LeftoverAxis.HourAngle);

        withTrend.WestTrend!.Correlation.ShouldBe(1, 1e-9);
        withTrend.WestTrend.Y2.ShouldBeLessThan(withTrend.WestTrend.Y1, "it rises to the right");
        Math.Abs(without.WestTrend!.Correlation).ShouldBeLessThan(0.2);
        withTrend.NorthTrend!.Correlation.ShouldBe(0, "a line of no scatter has no trend");
    }

    [Fact]
    public void Fewer_than_three_syncs_have_no_trend_line()
    {
        var plot = LeftoverPlotView.Of([Point(0, 0, 1, 1), Point(1, 0, 2, 2)], LeftoverAxis.HourAngle);

        plot.Any.ShouldBeTrue();
        plot.WestTrend.ShouldBeNull();
        plot.NorthTrend.ShouldBeNull();
    }

    [Fact]
    public void The_scale_is_never_less_than_a_few_arcseconds_and_a_single_value_still_has_a_width()
    {
        var plot = LeftoverPlotView.Of([Point(2, 0, 0.1, 0.1), Point(2, 0, 0.1, 0.1), Point(2, 0, 0.1, 0.1)], LeftoverAxis.Declination);

        plot.RangeArcsec.ShouldBe(5);
        plot.To.ShouldBeGreaterThan(plot.From);
        plot.WestTrend.ShouldBeNull("the same x everywhere has no slope to draw");
    }
}
