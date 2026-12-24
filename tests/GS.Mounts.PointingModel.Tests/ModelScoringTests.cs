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
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

/// <summary>A model's score from 1 to 100, and 0 for one that should not be used (spec section 12.6).</summary>
public sealed class ModelScoringTests
{
    private static readonly double[] Truth = [200, -150, 120, -90, 400, -300];
    private static readonly PointingFitResult Fitted = PointingFitter.Fit(
        Synthetic.Spread(10).Select(p => Synthetic.Make(Truth, p)).ToList(), new PointingFitSettings { LeaveOneOut = false });

    // More sky than is asked for: 6 h of hour angle against 4, 105° of declination against 40, ten syncs a side against 3.
    private static readonly PointingFitResult Wide = Fitted with { HourAngleSpan = 6 * Math.PI / 12 };
    private static readonly MeasurementCoverage BothSides = new(10, 10, -30, 75, 2);

    // Misses of this size on the sky, arcseconds.
    private static List<double[]> Misses(double size, int count = 6) => Enumerable.Range(0, count).Select(_ => new[] { size, 0.0 }).ToList();

    private static ModelScore Score(
        List<double[]> misses, PointingFitResult? fit = null, MeasurementCoverage? coverage = null,
        SuspectReason suspect = SuspectReason.None, bool referenceValid = true) =>
        ModelScoring.Evaluate(fit ?? Wide, coverage ?? BothSides, misses, new MeasurementTrustSettings(), suspect, referenceValid);

    [Theory]
    [InlineData(0, 100)]
    [InlineData(15, 100)]
    [InlineData(60, 75)]
    [InlineData(120, 58)]
    [InlineData(180, 40)]
    [InlineData(390, 20)]
    public void The_score_follows_how_close_new_syncs_land_to_the_prediction(double miss, int score)
    {
        var result = Score(Misses(miss));

        result.Score.ShouldBe(score);
        result.Reason.ShouldBe(ModelScoreReason.Rated);
        result.RmsArcsec.ShouldNotBeNull().ShouldBe(miss, 1e-9);
        result.Coverage.ShouldBe(1);
    }

    [Fact]
    public void Misses_of_ten_minutes_of_arc_score_nothing()
    {
        Score(Misses(600)).ShouldSatisfyAllConditions(
            r => r.Score.ShouldBe(0), r => r.Reason.ShouldBe(ModelScoreReason.Inaccurate));
    }

    [Fact]
    public void Both_parts_of_a_miss_count()
    {
        Score([[36, 48], [36, 48], [36, 48]]).RmsArcsec.ShouldNotBeNull().ShouldBe(60, 1e-9);
    }

    [Fact]
    public void Only_the_last_ten_predictions_are_judged()
    {
        var result = Score([.. Misses(3000, 5), .. Misses(10, 10)]);

        result.Score.ShouldBe(100);
        result.Checked.ShouldBe(10);
    }

    [Fact]
    public void Too_little_sky_scales_the_score_down()
    {
        // Half the hour angle asked for.
        Score(Misses(10), fit: Fitted with { HourAngleSpan = 2 * Math.PI / 12 }).Score.ShouldBe(50);
        // A quarter of the declination.
        Score(Misses(10), coverage: new(10, 10, 0, 10, 0)).Score.ShouldBe(25);
        // One side of the pier only, and one of the three wanted on the other.
        Score(Misses(10), coverage: new(20, 0, -30, 75, 2)).Score.ShouldBe(70);
        Score(Misses(10), coverage: new(19, 1, -30, 75, 2)).Score.ShouldBe(80);
        Score(Misses(10), coverage: new(20, 0, -30, 75, 2)).Coverage.ShouldBe(0.7, 1e-9);
    }

    // Places far apart, each leaving this much over.
    private static List<FitLeftover> Left(double size, int places = 16) =>
        Enumerable.Range(0, places).Select(i => new FitLeftover(i * 0.3, 0.1 * (i % 3), size, 0)).ToList();

    private static ModelScore Judged(IReadOnlyList<FitLeftover> left, int setAside = 0) =>
        ModelScoring.Evaluate(Wide, BothSides, Misses(10), new MeasurementTrustSettings(), evidence: new ModelEvidence(left, setAside));

    [Fact]
    public void A_fit_that_leaves_more_than_the_latest_predictions_missed_is_scored_by_what_it_leaves()
    {
        var result = Judged(Left(180));

        result.Score.ShouldBe(40);
        result.RmsArcsec.ShouldNotBeNull().ShouldBe(180, 1e-9);
    }

    [Fact]
    public void Syncs_in_fewer_than_twelve_places_scale_the_score_down_and_repeats_add_none()
    {
        Judged(Left(10, 6)).ShouldSatisfyAllConditions(r => r.Score.ShouldBe(50), r => r.Places.ShouldBe(6));
        Judged([.. Left(10, 6), .. Enumerable.Repeat(Left(10, 1)[0], 30)]).ShouldSatisfyAllConditions(
            r => r.Score.ShouldBe(50), r => r.Places.ShouldBe(6));
        Judged(Left(10, 12)).Score.ShouldBe(100);
    }

    [Fact]
    public void One_place_synced_again_and_again_does_not_water_down_what_the_others_leave()
    {
        var spot = new FitLeftover(2.7, 1.2, 0, 0);

        var result = Judged([.. Left(180, 6), .. Enumerable.Repeat(spot, 60)]);

        result.Places.ShouldBe(7);
        result.RmsArcsec.ShouldNotBeNull().ShouldBe(Math.Sqrt(6 * 180.0 * 180 / 7), 1e-9);
    }

    [Fact]
    public void Syncs_the_model_had_to_set_aside_take_the_score_down_by_twice_their_share()
    {
        Judged(Left(10, 18), setAside: 2).ShouldSatisfyAllConditions(r => r.Score.ShouldBe(80), r => r.SetAside.ShouldBe(2));
        Judged(Left(10, 16), setAside: 16).ShouldSatisfyAllConditions(
            r => r.Score.ShouldBe(0), r => r.Reason.ShouldBe(ModelScoreReason.Inaccurate));
    }

    [Fact]
    public void A_model_that_should_not_be_used_scores_nothing_and_says_why()
    {
        var misses = Misses(10);

        ModelScoring.Evaluate(null, BothSides, misses, new MeasurementTrustSettings()).Reason.ShouldBe(ModelScoreReason.TooFewSyncs);
        Score(Misses(10, 2)).ShouldSatisfyAllConditions(
            r => r.Score.ShouldBe(0), r => r.Reason.ShouldBe(ModelScoreReason.Unchecked), r => r.Checked.ShouldBe(2));
        Score(misses, suspect: SuspectReason.Predictions).Reason.ShouldBe(ModelScoreReason.Suspect);
        Score(misses, suspect: SuspectReason.Residual).Reason.ShouldBe(ModelScoreReason.Suspect);
        Score(misses, suspect: SuspectReason.Coordinates).Reason.ShouldBe(ModelScoreReason.Coordinates);
        Score(misses, suspect: SuspectReason.Integrity).Reason.ShouldBe(ModelScoreReason.Reference);
        Score(misses, referenceValid: false).Reason.ShouldBe(ModelScoreReason.Reference);
        new[]
        {
            Score(misses, suspect: SuspectReason.Predictions), Score(misses, suspect: SuspectReason.Coordinates), Score(misses, referenceValid: false),
        }.ShouldAllBe(r => r.Score == 0);
    }
}
