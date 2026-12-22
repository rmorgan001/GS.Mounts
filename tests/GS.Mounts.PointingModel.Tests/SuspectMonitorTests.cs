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
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class SuspectMonitorTests
{
    private static SuspectMonitor Sound(double rms = 20)
    {
        var monitor = new SuspectMonitor();
        monitor.Fit(rms, 12);
        monitor.Integrity(true);
        return monitor;
    }

    [Fact]
    public void Two_misses_in_a_row_set_it_but_a_miss_between_agreeing_syncs_does_not()
    {
        var once = Sound();
        once.Prediction(true);
        once.Prediction(false);
        once.Prediction(true);
        once.IsSuspect.ShouldBeFalse();

        var twice = Sound();
        twice.Prediction(true);
        twice.Prediction(true);
        twice.Reason.ShouldBe(SuspectReason.Predictions);
    }

    [Fact]
    public void A_residual_that_more_than_doubled_and_rose_by_over_thirty_sets_it_with_enough_freedom()
    {
        var grown = Sound(20);
        grown.Fit(80, 10);
        grown.Reason.ShouldBe(SuspectReason.Residual);

        var fewFreedoms = Sound(20);
        fewFreedoms.Fit(80, 6);
        fewFreedoms.IsSuspect.ShouldBeFalse();

        var tight = Sound(10);
        tight.Fit(28, 12); // nearly three times, but only 18 arcseconds up
        tight.IsSuspect.ShouldBeFalse();

        var slowGrowth = Sound(20);
        slowGrowth.Fit(35, 12);
        slowGrowth.IsSuspect.ShouldBeFalse();
    }

    [Fact]
    public void The_reference_residual_stays_latched_while_suspect_so_a_bad_fit_does_not_clear_itself()
    {
        var monitor = Sound(20);
        monitor.Fit(80, 10);
        monitor.Fit(85, 10);

        monitor.LatchedRmsArcsec.ShouldBe(20);
        monitor.Reason.ShouldBe(SuspectReason.Residual);
    }

    [Fact]
    public void Two_agreeing_predictions_and_a_residual_back_within_double_clear_it()
    {
        var monitor = Sound(20);
        monitor.Prediction(true);
        monitor.Prediction(true);
        monitor.Prediction(false);
        monitor.Fit(30, 12);
        monitor.IsSuspect.ShouldBeTrue("one agreeing prediction is not enough");

        monitor.Prediction(false);
        monitor.Fit(30, 12);

        monitor.IsSuspect.ShouldBeFalse();
        monitor.LatchedRmsArcsec.ShouldBe(30);
    }

    [Fact]
    public void A_miss_while_suspect_restarts_the_count_and_a_residual_still_high_keeps_it()
    {
        var monitor = Sound(20);
        monitor.Prediction(true);
        monitor.Prediction(true);
        monitor.Prediction(false);
        monitor.Prediction(true);
        monitor.Prediction(false);
        monitor.Fit(20, 12);
        monitor.IsSuspect.ShouldBeTrue();

        monitor.Prediction(false);
        monitor.Fit(60, 12);
        monitor.IsSuspect.ShouldBeTrue("the residual is still more than double");

        monitor.Fit(35, 12);
        monitor.IsSuspect.ShouldBeFalse();
    }

    [Fact]
    public void An_unconfirmed_reference_sets_it_and_two_agreeing_syncs_that_confirm_it_clear_it()
    {
        var monitor = Sound();
        monitor.Integrity(false);
        monitor.Reason.ShouldBe(SuspectReason.Integrity);

        monitor.Resolved();
        monitor.IsSuspect.ShouldBeTrue("the reference is not valid until it is told so");
        monitor.Integrity(true);

        monitor.IsSuspect.ShouldBeFalse();
    }

    [Fact]
    public void A_misses_run_cannot_clear_while_the_reference_is_still_unconfirmed()
    {
        var monitor = Sound();
        monitor.Prediction(true);
        monitor.Prediction(true);
        monitor.Integrity(false);
        monitor.Prediction(false);
        monitor.Prediction(false);

        monitor.IsSuspect.ShouldBeTrue();
    }
}
