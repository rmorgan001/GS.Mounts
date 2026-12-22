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

/// <summary>The sky plot's layout: where each sync goes and how long its arrow is.</summary>
public sealed class SkyPlotViewTests
{
    private static SkyPointState Point(double hours, double dec, double? ra = null, double? ddec = null, string kind = "Included") =>
        new(Guid.NewGuid(), kind, hours, dec, ra, ddec);

    [Fact]
    public void With_nothing_the_plot_has_its_usual_range_and_no_arrows()
    {
        var plot = SkyPlotView.Of([]);

        (plot.HourAngleFrom, plot.HourAngleTo, plot.DeclinationFrom, plot.DeclinationTo).ShouldBe((-6, 6, -30, 60));
        plot.Dots.ShouldBeEmpty();
        plot.HasArrows.ShouldBeFalse();
    }

    [Fact]
    public void The_range_grows_to_hold_every_sync_and_never_past_the_sky()
    {
        var plot = SkyPlotView.Of([Point(-8.2, -50), Point(9.4, 85)]);

        plot.HourAngleFrom.ShouldBe(-9);
        plot.HourAngleTo.ShouldBe(10);
        plot.DeclinationFrom.ShouldBe(-60);
        plot.DeclinationTo.ShouldBe(90);
        SkyPlotView.Of([Point(-11.9, 0), Point(11.9, 0)]).HourAngleTo.ShouldBe(12);
    }

    [Fact]
    public void A_sync_is_placed_by_its_hour_angle_across_and_its_declination_down_with_north_at_the_top()
    {
        var plot = SkyPlotView.Of([Point(0, 50), Point(5, -20)]);

        (plot.HourAngleFrom, plot.HourAngleTo, plot.DeclinationFrom, plot.DeclinationTo).ShouldBe((-6, 6, -30, 60));
        plot.Dots[0].X.ShouldBe(SkyPlotView.Width / 2, 0.01);
        plot.Dots[1].X.ShouldBe(SkyPlotView.Width * 11 / 12, 0.01);
        plot.Dots[0].Y.ShouldBeLessThan(plot.Dots[1].Y, "north is up");
        plot.YOf(60).ShouldBe(0, 0.01);
        plot.YOf(-30).ShouldBe(SkyPlotView.Height, 0.01);
    }

    [Fact]
    public void An_arrow_points_west_to_the_right_and_north_up()
    {
        var plot = SkyPlotView.Of([Point(0, 20, 30, 0), Point(1, 20, 0, 30), Point(2, 20, -30, -30)]);

        plot.Dots[0].ArrowX.ShouldBeGreaterThan(0);
        plot.Dots[0].ArrowY.ShouldBe(0, 1e-9);
        plot.Dots[1].ArrowY.ShouldBeLessThan(0, "north is up, and up is a smaller y");
        plot.Dots[2].ArrowX.ShouldBeLessThan(0);
        plot.Dots[2].ArrowY.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Most_arrows_have_a_readable_length_and_none_runs_off_the_plot()
    {
        var points = Enumerable.Range(0, 10).Select(i => Point(i - 5, 20, 20 + i, 0)).ToList();
        points.Add(Point(0, 40, 5000, 0)); // a wild sync

        var plot = SkyPlotView.Of(points);

        plot.Dots.Where(d => d.ErrorArcsec < 100).Max(d => Math.Abs(d.ArrowX)).ShouldBeInRange(10, 25);
        plot.Dots.Max(d => Math.Abs(d.ArrowX)).ShouldBe(45, 1e-9);
    }

    [Fact]
    public void The_scale_bar_is_a_round_number_that_matches_the_arrows()
    {
        var plot = SkyPlotView.Of([Point(0, 20, 30, 0), Point(1, 20, 30, 0), Point(2, 20, 30, 0)]);

        new[] { 1.0, 2, 5, 10, 20, 50, 100 }.ShouldContain(plot.ScaleBarArcsec);
        // 30″ is 18 units long, so the bar is the same fraction.
        plot.ScaleBarLength.ShouldBe(plot.ScaleBarArcsec * 18 / 30, 1e-9);
        plot.HasArrows.ShouldBeTrue();
    }

    [Fact]
    public void Syncs_without_a_fit_have_a_place_but_no_arrow()
    {
        var plot = SkyPlotView.Of([Point(1, 30)]);

        plot.Dots[0].HasArrow.ShouldBeFalse();
        plot.Dots[0].ErrorArcsec.ShouldBeNull();
        plot.HasArrows.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Included", false)]
    [InlineData("Kept", false)]
    [InlineData("Gross", true)]
    [InlineData("Outlier", true)]
    [InlineData("User", true)]
    [InlineData("Provisional", true)]
    public void A_sync_that_is_not_in_the_fit_is_drawn_aside(string kind, bool aside) =>
        SkyPlotView.Of([Point(0, 0, 1, 1, kind)]).Dots[0].Aside.ShouldBe(aside);

    [Fact]
    public void Each_sync_in_the_fit_covers_ground_around_it_and_those_set_aside_cover_none()
    {
        var plot = SkyPlotView.Of([Point(0, 20), Point(1.5, 20, kind: "Kept"), Point(-2, 20, kind: "Gross"), Point(1, 20, kind: "Provisional")]);

        plot.Covered.Count.ShouldBe(2);
        var (first, second) = (plot.Covered[0], plot.Covered[1]);
        first.Width.ShouldBe(plot.XOf(1) - plot.XOf(-1), 1e-9);
        first.Height.ShouldBe(plot.YOf(10) - plot.YOf(30), 1e-9);
        second.X.ShouldBeGreaterThan(first.X);
        (first.X + first.Width).ShouldBeGreaterThan(second.X, "neighbouring syncs overlap, which darkens the shading");
    }

    [Fact]
    public void Shading_that_would_run_off_the_plot_is_cut_at_its_edge()
    {
        var plot = SkyPlotView.Of([Point(-5.9, 55)]);

        var area = plot.Covered.Single();

        area.X.ShouldBeGreaterThanOrEqualTo(0);
        area.Y.ShouldBeGreaterThanOrEqualTo(0);
        (area.X + area.Width).ShouldBeLessThanOrEqualTo(SkyPlotView.Width);
        (area.Y + area.Height).ShouldBeLessThanOrEqualTo(SkyPlotView.Height);
    }

    [Fact]
    public void The_next_useful_place_is_marked_and_the_plot_grows_to_hold_it()
    {
        var plot = SkyPlotView.Of([Point(0, 20)], new NextSyncState(5, 80, "Declination"));

        plot.Target.ShouldNotBeNull();
        plot.Target!.Value.X.ShouldBe(plot.XOf(5), 1e-9);
        plot.Target.Value.Y.ShouldBe(plot.YOf(80), 1e-9);
        plot.Target.Value.Y.ShouldBeGreaterThanOrEqualTo(0);
        plot.Target.Value.X.ShouldBeLessThanOrEqualTo(SkyPlotView.Width);
        SkyPlotView.Of([Point(0, 20)]).Target.ShouldBeNull();
    }

    [Fact]
    public void The_axes_are_labelled_every_two_hours_and_every_thirty_degrees()
    {
        var plot = SkyPlotView.Of([]);

        plot.HourAngleTicks().ShouldBe([-6, -4, -2, 0, 2, 4, 6]);
        plot.DeclinationTicks().ShouldBe([-30, 0, 30, 60]);
    }
}
