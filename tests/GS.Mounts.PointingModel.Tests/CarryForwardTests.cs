using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

/// <summary>CH and NP carried from earlier setups (spec sections 6.2 and 11.2).</summary>
public sealed class CarryForwardTests
{
    private const double Deg = Math.PI / 180;

    private static ChNpEstimate Frame(double? ch, double? np, double sigmaCh = 10, double sigmaNp = 20, double covariance = 0) =>
        new(ch, np, sigmaCh * sigmaCh, sigmaNp * sigmaNp, covariance, DegreesOfFreedom: 20);

    [Fact]
    public void Setups_that_agree_are_pooled_by_inverse_variance()
    {
        var carried = CarryForward.Combine([Frame(100, 50, 10, 10), Frame(106, 56, 20, 20)])!;

        carried.Ch!.Value.ValueArcsec.ShouldBe(101.2, 1e-9);
        carried.Ch.Value.SigmaArcsec.ShouldBe(Math.Sqrt(80), 1e-9);
        carried.Np!.Value.ValueArcsec.ShouldBe(51.2, 1e-9);
        (carried.Frames, carried.Disagree).ShouldBe((2, false));
    }

    [Fact]
    public void The_correlation_between_ch_and_np_is_carried_with_them()
    {
        var carried = CarryForward.Combine([Frame(100, 50, 10, 20, covariance: -160)])!;

        carried.Correlation.ShouldBe(-0.8, 1e-9);
    }

    [Fact]
    public void A_setup_that_determined_neither_adds_nothing()
    {
        CarryForward.Combine([Frame(null, null)]).ShouldBeNull();

        var carried = CarryForward.Combine([Frame(100, null), Frame(null, null)])!;

        carried.Frames.ShouldBe(1);
        carried.Ch!.Value.SigmaArcsec.ShouldBe(10, 1e-9);
        carried.Np.ShouldBeNull();
    }

    [Fact]
    public void Setups_that_disagree_give_way_to_the_latest()
    {
        var carried = CarryForward.Combine([Frame(100, 50), Frame(400, 50)])!;

        carried.Ch!.Value.ValueArcsec.ShouldBe(400);
        (carried.Frames, carried.Disagree).ShouldBe((1, true));
    }

    private static PointingMeasurement At(double hours, double declination, double[] truth)
    {
        var h = hours * 15 * Deg;
        var d = declination * Deg;
        var (x, y) = PointingModelEquations.Rows(h, d);
        var arc = PointingModelEquations.ArcsecPerRadian;
        var ex = Enumerable.Range(0, 6).Sum(i => x[i] * truth[i]) / arc;
        var ey = Enumerable.Range(0, 6).Sum(i => y[i] * truth[i]) / arc;
        return new PointingMeasurement(h, d, ex / Math.Cos(d), ey, 10);
    }

    [Fact]
    public void On_one_target_the_fit_returns_the_correlated_prior_and_no_data_only_estimate()
    {
        double[] truth = [120, -90, 0, 0, 130, -100];
        var data = new[] { -3.0, -2, -1, 0, 1, 2 }.Select(h => At(h, 30, truth)).ToList();

        var fit = PointingFitter.Fit(data, new PointingFitSettings { PriorCh = new(100, 10), PriorNp = new(50, 20), PriorChNpCorrelation = -0.9 });

        fit.Terms[2].ShouldBe(100, 0.1);
        fit.Terms[3].ShouldBe(50, 0.1);
        fit.Correlation![2, 3].ShouldBe(-0.9, 0.001);
        (fit.DataChNp.Ch, fit.DataChNp.Np).ShouldBe((null, null));
    }

    [Fact]
    public void Data_that_determine_ch_and_np_give_them_without_the_priors()
    {
        double[] truth = [120, -90, 110, 80, 130, -100];
        (double H, double D)[] places = [(-4, 20), (-2, -10), (0, 55), (2, 35), (4, 5), (-3, 45), (1, -15), (3, 60)];
        var data = places.Select(p => At(p.H, p.D, truth))
            .Concat(places.Select(p => At(p.H + 12, 180 - p.D, truth))).ToList();

        var fit = PointingFitter.Fit(data, new PointingFitSettings { PriorCh = new(0, 30), PriorNp = new(0, 30), SystematicFloorArcsec = 1 });

        fit.DataChNp.Ch!.Value.ShouldBe(110, 0.01);
        fit.DataChNp.Np!.Value.ShouldBe(80, 0.01);
    }
}
