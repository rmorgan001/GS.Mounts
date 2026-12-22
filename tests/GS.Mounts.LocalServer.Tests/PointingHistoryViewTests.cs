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

public sealed class PointingHistoryViewTests
{
    private static TermStepState Step(int count, double value, double? error = 1) =>
        new(count, [value, value, value, value, value, value], [error, error, error, error, error, error]);

    [Fact]
    public void A_term_is_drawn_left_to_right_by_count_and_top_to_bottom_high_to_low_with_its_band()
    {
        var view = TermHistoryView.Of([Step(6, 10, 2), Step(11, 30, 2), Step(16, 20, 2)], 2);

        view.FromCount.ShouldBe(6);
        view.ToCount.ShouldBe(16);
        (view.LowArcsec, view.HighArcsec).ShouldBe((8, 32));
        view.Line[0].X.ShouldBe(0);
        view.Line[^1].X.ShouldBe(TermHistoryView.Width, 1e-9);
        view.Line[1].Y.ShouldBeLessThan(view.Line[0].Y, "a higher value is higher up");
        view.Band.Count.ShouldBe(6);
        view.Band[0].Y.ShouldBeLessThan(view.Line[0].Y, "the upper edge is above the line");
        view.Band[^1].Y.ShouldBeGreaterThan(view.Line[0].Y, "and the lower edge below it");
        view.Last.ShouldBe(20);
    }

    [Fact]
    public void A_flat_term_gets_a_band_to_sit_in_and_a_missing_error_draws_no_band_width()
    {
        var view = TermHistoryView.Of([Step(6, 100, null), Step(8, 100, null)], 0);

        (view.HighArcsec - view.LowArcsec).ShouldBe(2, 1e-9);
        view.Line.ShouldAllBe(p => p.Y > 0 && p.Y < TermHistoryView.Height);
        view.Band.Zip(view.Line.Concat(view.Line.AsEnumerable().Reverse())).ShouldAllBe(p => Math.Abs(p.First.Y - p.Second.Y) < 1e-9);
    }

    [Fact]
    public void Nothing_is_drawn_without_history()
    {
        var view = TermHistoryView.Of([], 0);

        view.Line.ShouldBeEmpty();
        view.Band.ShouldBeEmpty();
    }

    private static FrameState Frame(int number, params (double Value, double? Error)[] terms) => new(
        number, false, DateTimeOffset.UnixEpoch, 12, 10,
        [.. new[] { "IH", "ID", "CH", "NP", "MA", "ME" }.Select((n, i) => new PointingTermState(n, terms[i].Value, terms[i].Error, true))]);

    [Fact]
    public void Comparing_two_identical_frames_shows_every_difference_as_zero()
    {
        var terms = Enumerable.Repeat((50.0, (double?)5), 6).ToArray();

        var rows = FrameCompareView.Terms(Frame(1, terms), Frame(2, terms));

        rows.Count.ShouldBe(6);
        rows.ShouldAllBe(r => r.Difference == 0 && r.Sigmas == 0 && !r.Changed);
    }

    [Fact]
    public void A_term_is_changed_only_when_it_moves_over_three_combined_standard_errors()
    {
        var one = new[] { (100.0, (double?)3), (100, 3), (100, 3), (100, 3), (100, 3), (100, null) };
        var two = new[] { (100.0 + 3 * Math.Sqrt(18) + 1, (double?)3), (100 + 3 * Math.Sqrt(18) - 1, 3), (100, 3), (100, 3), (100, 3), (900, null) };

        var rows = FrameCompareView.Terms(Frame(1, one), Frame(2, two));

        rows[0].Changed.ShouldBeTrue();
        rows[0].Sigmas!.Value.ShouldBe((3 * Math.Sqrt(18) + 1) / Math.Sqrt(18), 1e-9);
        rows[1].Changed.ShouldBeFalse();
        rows[5].Sigmas.ShouldBeNull("a term with no error cannot be said to have changed significantly");
        rows[5].Changed.ShouldBeFalse();
        rows[5].Difference.ShouldBe(800);
    }
}
