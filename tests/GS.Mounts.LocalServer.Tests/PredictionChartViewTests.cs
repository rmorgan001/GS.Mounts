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

/// <summary>The prediction chart's layout.</summary>
public sealed class PredictionChartViewTests
{
    private static PredictionPointState Point(double miss, bool used = true) => new(Guid.NewGuid(), 100, 100 + miss, miss, used);

    [Fact]
    public void With_no_predictions_there_is_nothing_to_draw()
    {
        var chart = PredictionChartView.Of([], 60);

        chart.Bars.ShouldBeEmpty();
        chart.Last.ShouldBeNull();
        chart.TopArcsec.ShouldBe(90);
    }

    [Fact]
    public void The_limit_is_a_line_and_the_top_leaves_room_above_it()
    {
        var chart = PredictionChartView.Of([Point(10)], 60);

        chart.TopArcsec.ShouldBe(90);
        chart.LimitHeight.ShouldBe(60.0 / 90 * PredictionChartView.Height, 1e-9);
        chart.Bars[0].Height.ShouldBe(10.0 / 90 * PredictionChartView.Height, 1e-9);
        chart.Bars[0].OverLimit.ShouldBeFalse();
    }

    [Fact]
    public void A_bigger_miss_than_the_limit_stretches_the_chart_and_is_marked_over()
    {
        var chart = PredictionChartView.Of([Point(10), Point(300)], 60);

        chart.TopArcsec.ShouldBe(330, 1e-9);
        chart.Bars[1].OverLimit.ShouldBeTrue();
        chart.Bars[1].Height.ShouldBeLessThan(PredictionChartView.Height);
        chart.Bars[0].OverLimit.ShouldBeFalse();
    }

    [Fact]
    public void Only_the_latest_syncs_are_charted_oldest_first_and_the_last_is_the_newest()
    {
        var points = Enumerable.Range(1, 40).Select(i => Point(i)).ToList();

        var chart = PredictionChartView.Of(points, 60);

        chart.Bars.Count.ShouldBe(PredictionChartView.Capacity);
        chart.Bars[0].Id.ShouldBe(points[10].Id);
        chart.Bars[^1].Id.ShouldBe(points[^1].Id);
        chart.Last.ShouldBe(points[^1]);
        chart.Bars.Select(b => b.X).ShouldBe(chart.Bars.Select(b => b.X).Order());
        chart.Bars[^1].X.ShouldBeLessThan(PredictionChartView.Width);
    }

    [Fact]
    public void A_sync_that_is_not_in_the_fit_is_marked_so()
    {
        var chart = PredictionChartView.Of([Point(5, used: false)], 60);

        chart.Bars[0].Used.ShouldBeFalse();
    }
}
