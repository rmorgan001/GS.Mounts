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

public sealed class FDistributionTests
{
    // Upper 1% points from standard tables.
    [Theory]
    [InlineData(1, 4, 21.198)]
    [InlineData(2, 4, 18.000)]
    [InlineData(1, 10, 10.044)]
    [InlineData(2, 10, 7.559)]
    [InlineData(6, 10, 5.386)]
    [InlineData(2, 100, 4.824)]
    public void The_ninety_nine_percent_point_matches_the_tables(double k, double nu, double expected) =>
        FDistribution.Quantile(0.99, k, nu).ShouldBe(expected, 0.01);

    [Fact]
    public void The_distribution_function_inverts_the_quantile()
    {
        var x = FDistribution.Quantile(0.95, 3, 12);

        FDistribution.Cdf(x, 3, 12).ShouldBe(0.95, 1e-9);
        x.ShouldBe(3.490, 0.005);
    }
}

public sealed class PolarTrustTests
{
    private static readonly double[] Truth = [200, -150, 120, -90, 400, -300];
    private static readonly PointingFitSettings Settings = new() { LeaveOneOut = false };

    private static PointingFitResult Fit(int perSide = 10) =>
        PointingFitter.Fit(Synthetic.Spread(perSide).Select(p => Synthetic.Make(Truth, p)).ToList(), Settings);

    private static List<double[]> Predictions(double size, int count = 6) => Enumerable.Range(0, count).Select(_ => new[] { size, -size }).ToList();

    // What a drift run of a star at hour angle h would measure with these terms, arcseconds a minute.
    private static DriftReference Star(double hours, double offset = 0, double error = 0.05)
    {
        var h = hours * Math.PI / 12;
        var rate = 7.2921159e-5 * 60 * (Truth[5] * Math.Sin(h) + Truth[4] * Math.Cos(h));
        return new DriftReference(h, rate + offset, error);
    }

    [Fact]
    public void A_well_spread_model_whose_polar_terms_agree_with_a_drift_run_is_polar_trusted()
    {
        var result = PolarTrust.Evaluate(Fit(), true, Predictions(20), [Star(-1), Star(2)]);

        result.Missing.ShouldBeEmpty();
        result.Reached.ShouldBeTrue();
        result.PredictionRmsArcsec.ShouldBe(20);
        result.DriftStatistic!.Value.ShouldBeLessThan(result.DriftLimit!.Value);
    }

    // Spec 5.3: the equations are first order, so beyond half a degree the figures are only approximate.
    [Theory]
    [InlineData(2, 1900)]
    [InlineData(3, -1900)]
    [InlineData(4, 1900)]
    [InlineData(5, -1900)]
    public void A_term_over_half_a_degree_withholds_it(int term, double arcseconds)
    {
        var truth = (double[])Truth.Clone();
        truth[term] = arcseconds;
        var fit = PointingFitter.Fit(Synthetic.Spread(10).Select(p => Synthetic.Make(truth, p)).ToList(), Settings);

        PolarTrust.Evaluate(fit, true, Predictions(20), []).Missing.ShouldContain(PolarCondition.SmallAngles);
    }

    [Fact]
    public void MA_and_ME_count_together_against_the_half_degree()
    {
        var truth = (double[])Truth.Clone();
        (truth[4], truth[5]) = (1500, -1500);
        var fit = PointingFitter.Fit(Synthetic.Spread(10).Select(p => Synthetic.Make(truth, p)).ToList(), Settings);

        PolarTrust.Evaluate(fit, true, Predictions(20), []).Missing.ShouldContain(PolarCondition.SmallAngles);
        PolarTrust.Evaluate(Fit(), true, Predictions(20), []).Missing.ShouldNotContain(PolarCondition.SmallAngles);
    }

    [Fact]
    public void A_drift_run_that_disagrees_withholds_it()
    {
        // 4 arcseconds a minute is about 15 arcminutes of polar error away from what the model says.
        var result = PolarTrust.Evaluate(Fit(), true, Predictions(20), [Star(-1, offset: 4)]);

        result.Reached.ShouldBeFalse();
        result.Missing.ShouldBe([PolarCondition.Drift]);
    }

    [Fact]
    public void Without_a_drift_reference_it_is_never_reached_and_says_so()
    {
        var result = PolarTrust.Evaluate(Fit(), true, Predictions(20), []);

        result.Reached.ShouldBeFalse();
        result.Missing.ShouldBe([PolarCondition.Drift]);
        result.DriftStatistic.ShouldBeNull();
    }

    [Fact]
    public void An_uncertain_reference_withholds_it()
    {
        PolarTrust.Evaluate(Fit(), false, Predictions(20), [Star(-1)]).Missing.ShouldBe([PolarCondition.Integrity]);
    }

    [Fact]
    public void Poor_predictions_withhold_it_and_too_few_predictions_do_too()
    {
        PolarTrust.Evaluate(Fit(), true, Predictions(90), [Star(-1)]).Missing.ShouldBe([PolarCondition.Predictions]);
        PolarTrust.Evaluate(Fit(), true, Predictions(20, count: 4), [Star(-1)]).Missing.ShouldBe([PolarCondition.Predictions]);
    }

    [Fact]
    public void Only_the_last_predictions_are_judged()
    {
        var errors = Predictions(500, count: 3);
        errors.AddRange(Predictions(10, count: 5));

        PolarTrust.Evaluate(Fit(), true, errors, [Star(-1)]).Reached.ShouldBeTrue();
    }

    [Fact]
    public void Too_few_measurements_or_too_short_a_span_withhold_it()
    {
        var few = Fit(perSide: 4);
        var narrow = PointingFitter.Fit(Synthetic.OneTarget(12, -0.5, 0.5, 40).Select(p => Synthetic.Make(Truth, p)).ToList(), Settings);

        PolarTrust.Evaluate(few, true, Predictions(20), [Star(-1)]).Missing.ShouldContain(PolarCondition.Measurements);
        PolarTrust.Evaluate(narrow, true, Predictions(20), [Star(-1)]).Missing.ShouldContain(PolarCondition.Span);
        PolarTrust.Evaluate(narrow, true, Predictions(20), [Star(-1)]).Missing.ShouldContain(PolarCondition.PolarTerms);
    }

    [Fact]
    public void No_fit_misses_everything()
    {
        PolarTrust.Evaluate(null, true, [], []).Missing.Count.ShouldBe(6 - 1);
        PolarTrust.Evaluate(null, false, [], []).Missing.Count.ShouldBe(6);
    }

    [Fact]
    public void The_predicted_rate_follows_the_hour_angle_and_the_refraction_is_added_before_the_size_is_taken()
    {
        var fit = Fit();
        var atMeridian = PolarTrust.PredictedRate(fit, new DriftReference(0, 0, 0)).Rate;
        var refracted = PolarTrust.PredictedRate(fit, new DriftReference(0, 0, 0, -2 * atMeridian)).Rate;

        atMeridian.ShouldBe(7.2921159e-5 * 60 * Truth[4], 0.01);
        refracted.ShouldBe(-atMeridian, 1e-9);
    }
}
