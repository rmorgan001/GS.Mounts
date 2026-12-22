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

public sealed class MeasurementTrustTests
{
    private static readonly double[] Truth = [200, -150, 120, -90, 400, -300];
    private static readonly PointingFitSettings Settings = new() { LeaveOneOut = false };
    private static readonly MeasurementCoverage Wide = new(10, 10, -30, 75, 2);

    private static PointingFitResult Fit(int perSide = 10) =>
        PointingFitter.Fit(Synthetic.Spread(perSide).Select(p => Synthetic.Make(Truth, p)).ToList(), Settings);

    private static List<double[]> Predictions(double size, int count = 8) => Enumerable.Range(0, count).Select(_ => new[] { size, -size }).ToList();

    private static DriftReference Star(double hours, double offset = 0)
    {
        var h = hours * Math.PI / 12;
        return new DriftReference(h, 7.2921159e-5 * 60 * (Truth[5] * Math.Sin(h) + Truth[4] * Math.Cos(h)) + offset, 0.05);
    }

    private static MeasurementTrustResult Evaluate(
        PointingFitResult? fit, MeasurementCoverage coverage, List<double[]> predictions, DriftReference[] drift, bool valid = true, bool permanent = false)
    {
        var polar = PolarTrust.Evaluate(fit, valid, predictions, drift);
        return MeasurementTrust.Evaluate(fit, valid, coverage, predictions, polar, permanent);
    }

    [Fact]
    public void A_wide_well_predicted_model_that_agrees_with_a_drift_run_is_measurement_trusted()
    {
        var result = Evaluate(Fit(), Wide, Predictions(20), [Star(-1), Star(2)]);

        result.Missing.ShouldBeEmpty();
        result.Reached.ShouldBeTrue();
        result.PredictionRmsArcsec.ShouldBe(20);
    }

    [Fact]
    public void Without_a_drift_run_it_is_withheld_and_says_so()
    {
        var result = Evaluate(Fit(), Wide, Predictions(20), []);

        result.Reached.ShouldBeFalse();
        result.Missing.ShouldBe([MeasurementCondition.Drift]);
    }

    [Fact]
    public void A_drift_run_that_disagrees_withholds_it()
    {
        Evaluate(Fit(), Wide, Predictions(20), [Star(-1, offset: 4)]).Missing.ShouldBe([MeasurementCondition.Drift]);
    }

    [Fact]
    public void Too_few_syncs_on_one_pier_side_withhold_it()
    {
        var result = Evaluate(Fit(), new MeasurementCoverage(17, 2, -30, 75, 2), Predictions(20), [Star(-1)]);

        result.Missing.ShouldBe([MeasurementCondition.PierSides]);
    }

    [Fact]
    public void A_narrow_declination_range_withholds_it()
    {
        Evaluate(Fit(), new MeasurementCoverage(10, 10, 20, 50, 20.5), Predictions(20), [Star(-1)])
            .Missing.ShouldBe([MeasurementCondition.Declination]);
    }

    [Fact]
    public void A_wide_range_without_a_point_near_the_equator_withholds_it()
    {
        Evaluate(Fit(), new MeasurementCoverage(10, 10, 25, 80, 25), Predictions(20), [Star(-1)])
            .Missing.ShouldBe([MeasurementCondition.Declination]);
    }

    [Fact]
    public void Too_few_syncs_or_too_short_a_span_withhold_it()
    {
        Evaluate(Fit(perSide: 5), Wide, Predictions(20), [Star(-1)]).Missing.ShouldContain(MeasurementCondition.Measurements);

        var narrow = PointingFitter.Fit(Synthetic.OneTarget(14, -1, 1, 40).Select(p => Synthetic.Make(Truth, p)).ToList(), Settings);
        var result = Evaluate(narrow, Wide, Predictions(20), [Star(-1)]);
        result.Missing.ShouldContain(MeasurementCondition.Span);
        result.Missing.ShouldContain(MeasurementCondition.Terms);
        result.Reached.ShouldBeFalse();
    }

    [Fact]
    public void Poor_or_too_few_predictions_withhold_it()
    {
        Evaluate(Fit(), Wide, Predictions(90), [Star(-1)]).Missing.ShouldBe([MeasurementCondition.Predictions]);
        Evaluate(Fit(), Wide, Predictions(20, count: 5), [Star(-1)]).Missing.ShouldBe([MeasurementCondition.Predictions]);
    }

    [Fact]
    public void A_large_residual_withholds_it()
    {
        var rng = new Random(3);
        var noisy = PointingFitter.Fit(Synthetic.Spread(10).Select(p => Synthetic.Make(Truth, p, 10, rng, 200)).ToList(), Settings);

        Evaluate(noisy, Wide, Predictions(20), [Star(-1)]).Missing.ShouldContain(MeasurementCondition.Residual);
    }

    [Fact]
    public void An_uncertain_reference_withholds_it()
    {
        Evaluate(Fit(), Wide, Predictions(20), [Star(-1)], valid: false).Missing.ShouldBe([MeasurementCondition.Integrity]);
    }

    [Fact]
    public void A_permanent_pier_model_waits_for_the_session_check_which_is_not_built()
    {
        var result = Evaluate(Fit(), Wide, Predictions(20), [Star(-1)], permanent: true);

        result.Reached.ShouldBeFalse();
        result.Missing.ShouldBe([MeasurementCondition.Sessions]);
    }

    [Fact]
    public void Nothing_known_misses_everything()
    {
        var result = Evaluate(null, MeasurementCoverage.Empty, [], []);

        result.Reached.ShouldBeFalse();
        result.Missing.ShouldBe(Enum.GetValues<MeasurementCondition>().Except([MeasurementCondition.Integrity, MeasurementCondition.Suspect, MeasurementCondition.Sessions]));
    }
}
