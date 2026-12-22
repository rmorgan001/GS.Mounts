using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

/// <summary>Iteratively reweighted least squares (spec section 7.2).</summary>
public sealed class RobustFitTests
{
    private static readonly double[] Truth = [200, -150, 120, -90, 400, -300];

    private static List<PointingMeasurement> Clean() => Synthetic.Spread(8).Select(p => Synthetic.Make(Truth, p)).ToList();

    // One sync a few arcminutes off in declination: under the gross limit, enough to pull a plain fit.
    private static List<PointingMeasurement> OneBad()
    {
        var data = Clean();
        data[3] = data[3] with { DeltaDeclination = data[3].DeltaDeclination + 300 / PointingModelEquations.ArcsecPerRadian };
        return data;
    }

    private static PointingFitResult Fit(List<PointingMeasurement> data, RobustMethod method) =>
        PointingFitter.Fit(data, new PointingFitSettings { Robust = method, LeaveOneOut = false, PriorCh = new(0, 1e9), PriorNp = new(0, 1e9) });

    private static double Error(PointingFitResult fit) => Enumerable.Range(0, 6).Max(i => Math.Abs(fit.Terms[i] - Truth[i]));

    [Theory]
    [InlineData(RobustMethod.Huber)]
    [InlineData(RobustMethod.Tukey)]
    public void Clean_data_keep_full_weight(RobustMethod method)
    {
        var fit = Fit(Clean(), method);

        fit.RobustWeights.ShouldAllBe(w => w > 0.999);
        Error(fit).ShouldBeLessThan(0.01);
    }

    [Fact]
    public void A_bad_sync_is_weighted_down_and_pulls_the_fit_far_less()
    {
        var plain = Fit(OneBad(), RobustMethod.None);
        var huber = Fit(OneBad(), RobustMethod.Huber);
        var tukey = Fit(OneBad(), RobustMethod.Tukey);

        huber.RobustWeights[3].ShouldBeLessThan(0.3);
        huber.RobustWeights.Where((_, i) => i != 3).Min().ShouldBeGreaterThan(huber.RobustWeights[3]);
        Error(huber).ShouldBeLessThan(Error(plain) / 3);
        tukey.RobustWeights[3].ShouldBeLessThan(huber.RobustWeights[3]);
        Error(tukey).ShouldBeLessThan(Error(huber));
        huber.MeasurementCount.ShouldBe(OneBad().Count);
        huber.ResidualDecArcsec.Length.ShouldBe(OneBad().Count);
    }
}
