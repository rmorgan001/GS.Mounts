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

/// <summary>Builds synthetic measurements from the section 5.1 equations (a fitter consistency check; the signs themselves are checked against exact geometry in EquationsTests).</summary>
internal static class Synthetic
{
    public const double Arcsec = Math.PI / 180 / 3600;
    public const double Deg = Math.PI / 180;

    // Terms in arcseconds, in the order IH, ID, CH, NP, MA, ME.
    public static readonly double[] SixTerms = [600, -420, 720, -300, 1200, -900];

    public static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));

    /// <summary>A sky position as the mount sees it: mechanical coordinates, flipped through the pole when asked.</summary>
    public static (double H, double Dec) Mechanical(double hourAngleHours, double decDeg, bool flipped)
    {
        var h = hourAngleHours * Math.PI / 12;
        var d = decDeg * Deg;
        return flipped ? (Wrap(h + Math.PI), Math.PI - d) : (h, d);
    }

    public static PointingMeasurement Make(double[] termsArcsec, (double H, double Dec) at, double sigma = 10, Random? noise = null, double noiseArcsec = 0)
    {
        var terms = termsArcsec.Select(t => t * Arcsec).ToArray();
        var (ex, ey) = PointingModelEquations.OnSky(terms, at.H, at.Dec);
        if (noise is not null)
        {
            ex += Gaussian(noise) * noiseArcsec * Arcsec;
            ey += Gaussian(noise) * noiseArcsec * Arcsec;
        }

        return new PointingMeasurement(at.H, at.Dec, ex / Math.Cos(at.Dec), ey, sigma);
    }

    public static double Gaussian(Random r)
    {
        var u1 = 1 - r.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * r.NextDouble());
    }

    /// <summary>Twenty well-spread sky positions, ten on each pier side.</summary>
    public static List<(double H, double Dec)> Spread(int perSide = 10)
    {
        var list = new List<(double, double)>();
        for (var side = 0; side < 2; side++)
            for (var i = 0; i < perSide; i++)
            {
                var hours = -5 + 10.0 * i / (perSide - 1);
                var dec = -30 + 105.0 * ((i * 7 + side * 3) % perSide) / (perSide - 1);
                list.Add(Mechanical(hours, dec, side == 1));
            }

        return list;
    }

    /// <summary>One target followed for a number of hours on one pier side.</summary>
    public static List<(double H, double Dec)> OneTarget(int count, double hoursFrom, double hoursTo, double decDeg, bool flipped = false) =>
        Enumerable.Range(0, count).Select(i => Mechanical(hoursFrom + (hoursTo - hoursFrom) * i / (count - 1), decDeg, flipped)).ToList();
}

public sealed class PointingFitterTests
{
    private static readonly PointingFitSettings Wide = new()
    {
        PriorCh = new(0, 1e9),
        PriorNp = new(0, 1e9),
        SystematicFloorArcsec = 1,
        LeaveOneOut = false,
    };

    private static List<PointingMeasurement> Data(IEnumerable<(double H, double Dec)> points, double[] terms, double sigma = 10, Random? noise = null, double noiseArcsec = 0) =>
        points.Select(p => Synthetic.Make(terms, p, sigma, noise, noiseArcsec)).ToList();

    [Fact]
    public void Noise_free_data_with_all_six_terms_up_to_thirty_arcminutes_are_recovered_within_a_tenth_of_a_second()
    {
        double[] terms = [1800, -1500, 1700, -1200, 1800, -900];
        var result = PointingFitter.Fit(Data(Synthetic.Spread(), terms), Wide);

        for (var i = 0; i < 6; i++) result.Terms[i].ShouldBe(terms[i], 0.1, $"term {i}");
        result.Status.ShouldBe(FitStatus.Fitted);
    }

    [Fact]
    public void The_default_fifteen_arcminute_prior_barely_moves_well_determined_terms()
    {
        double[] terms = [1800, -1500, 1700, -1200, 1800, -900];
        var result = PointingFitter.Fit(Data(Synthetic.Spread(), terms), new PointingFitSettings { LeaveOneOut = false });

        for (var i = 0; i < 6; i++) result.Terms[i].ShouldBe(terms[i], 3.0, $"term {i}");
    }

    [Fact]
    public void With_noise_nearly_every_term_is_within_three_standard_errors_and_the_errors_match_the_scatter()
    {
        var settings = new PointingFitSettings { PriorCh = new(0, 1e9), PriorNp = new(0, 1e9), SystematicFloorArcsec = 0.001, LeaveOneOut = false };
        var rng = new Random(11);
        var points = Synthetic.Spread();
        var runs = 200;
        var inside = 0;
        var total = 0;
        var maSamples = new List<double>();
        double seSum = 0;
        for (var r = 0; r < runs; r++)
        {
            var result = PointingFitter.Fit(Data(points, Synthetic.SixTerms, 5, rng, 5), settings);
            for (var i = 0; i < 6; i++)
            {
                total++;
                if (Math.Abs(result.Terms[i] - Synthetic.SixTerms[i]) <= 3 * result.StandardErrors[i]) inside++;
            }

            maSamples.Add(result.Terms[(int)PointingTerm.MA]);
            seSum += result.StandardErrors[(int)PointingTerm.MA];
        }

        ((double)inside / total).ShouldBeGreaterThanOrEqualTo(0.99);
        var mean = maSamples.Average();
        var scatter = Math.Sqrt(maSamples.Sum(x => (x - mean) * (x - mean)) / (runs - 1));
        (seSum / runs / scatter).ShouldBe(1.0, 0.3);
    }

    [Fact]
    public void One_target_on_one_side_is_fitted_with_four_terms_and_the_polar_error_is_determined_but_cone_and_non_perpendicularity_are_not()
    {
        var points = Synthetic.OneTarget(12, -2, 2, 40);
        var result = PointingFitter.Fit(Data(points, [300, -200, 0, 0, 900, -600], 10, new Random(3), 8), new PointingFitSettings { LeaveOneOut = false });

        result.Status.ShouldBe(FitStatus.Fitted);
        result.SupportedTerms.ShouldBe([PointingTerm.IH, PointingTerm.ID, PointingTerm.MA, PointingTerm.ME]);
        result.DataRank.ShouldBe(4);
        result.DegreesOfFreedom.ShouldBe(2 * 12 - 4);
        result.Determined[(int)PointingTerm.MA].ShouldBeTrue();
        result.Determined[(int)PointingTerm.ME].ShouldBeTrue();
        result.Determined[(int)PointingTerm.CH].ShouldBeFalse();
        result.Determined[(int)PointingTerm.NP].ShouldBeFalse();
        result.Terms[(int)PointingTerm.MA].ShouldBe(900, 3 * result.StandardErrors[(int)PointingTerm.MA]);
    }

    [Fact]
    public void A_short_hour_angle_span_still_fits_four_terms_but_the_polar_errors_are_wide_and_nothing_is_determined()
    {
        // Six syncs in 20 minutes: the condition number stays well under 1,000 (about 120), so the four-term set is usable and the status is
        // Fitted; it is the standard error test that withholds the polar figures.
        var points = Synthetic.OneTarget(6, 0, 0.3, 40);
        var result = PointingFitter.Fit(Data(points, [300, -200, 0, 0, 900, -600], 10, new Random(4), 8), new PointingFitSettings { LeaveOneOut = false });

        result.Status.ShouldBe(FitStatus.Fitted);
        result.StandardErrors[(int)PointingTerm.MA].ShouldBeGreaterThan(100);
        result.StandardErrors[(int)PointingTerm.ME].ShouldBeGreaterThan(100);
        result.Determined.ShouldAllBe(d => !d);
    }

    [Fact]
    public void Three_hours_of_one_target_are_needed_before_the_polar_terms_are_determined_whatever_their_standard_errors()
    {
        // Two hours gives standard errors under a minute of arc, but the hour-angle span rule of section 6.3 still holds the polar terms back.
        var result = PointingFitter.Fit(
            Data(Synthetic.OneTarget(8, 0, 2, 40), [300, -200, 0, 0, 900, -600], 10, new Random(4), 8),
            new PointingFitSettings { LeaveOneOut = false });

        result.StandardErrors[(int)PointingTerm.MA].ShouldBeLessThan(60);
        result.StandardErrors[(int)PointingTerm.ME].ShouldBeLessThan(60);
        result.Determined[(int)PointingTerm.MA].ShouldBeFalse();
        result.Determined[(int)PointingTerm.ME].ShouldBeFalse();
    }

    [Fact]
    public void One_target_with_a_meridian_flip_recovers_the_polar_error_despite_the_cone_error()
    {
        // Spec section 6.2: the reported fit has six columns and priors, so a flip that constrains CH + NP sin(dec) does not bias the polar terms.
        var points = Synthetic.OneTarget(7, -2.5, 2.5, 35).Concat(Synthetic.OneTarget(7, -2.5, 2.5, 35, flipped: true)).ToList();
        double[] terms = [200, -100, 180, 60, 900, -600];
        var result = PointingFitter.Fit(Data(points, terms, 10, new Random(5), 8), new PointingFitSettings { LeaveOneOut = false });

        result.Status.ShouldBe(FitStatus.Fitted);
        result.StandardErrors[(int)PointingTerm.MA].ShouldBeLessThan(60);
        result.StandardErrors[(int)PointingTerm.ME].ShouldBeLessThan(60);
        result.Terms[(int)PointingTerm.MA].ShouldBe(900, 3 * result.StandardErrors[(int)PointingTerm.MA]);
        result.Terms[(int)PointingTerm.ME].ShouldBe(-600, 3 * result.StandardErrors[(int)PointingTerm.ME]);
        result.Determined[(int)PointingTerm.MA].ShouldBeTrue();
        result.Determined[(int)PointingTerm.ME].ShouldBeTrue();
        // CH and NP cannot be told apart on one target, so each stays within its own (large) standard error.
        result.Terms[(int)PointingTerm.CH].ShouldBe(180, 3 * result.StandardErrors[(int)PointingTerm.CH]);
        result.Terms[(int)PointingTerm.NP].ShouldBe(60, 3 * result.StandardErrors[(int)PointingTerm.NP]);
        result.RmsArcsec.ShouldBeLessThan(20);
    }

    [Fact]
    public void Points_on_both_pier_sides_break_the_ih_ch_and_id_me_correlations_but_one_side_alone_does_not()
    {
        var rng = new Random(9);
        double[] terms = [300, -200, 150, 60, 500, -400];
        var both = PointingFitter.Fit(Data(Synthetic.Spread(), terms, 10, rng, 5), new PointingFitSettings { LeaveOneOut = false });
        var oneSide = PointingFitter.Fit(
            Data(Synthetic.Spread(20).Take(20), terms, 10, rng, 5).Where(m => m.Declination < Math.PI / 2).ToList(),
            new PointingFitSettings { LeaveOneOut = false });

        Math.Abs(both.AdvisoryCorrelation![(int)PointingTerm.IH, (int)PointingTerm.CH]).ShouldBeLessThan(0.6);
        Math.Abs(both.AdvisoryCorrelation![(int)PointingTerm.ID, (int)PointingTerm.ME]).ShouldBeLessThan(0.6);
        oneSide.AdvisoryCorrelation.ShouldNotBeNull();
        Math.Abs(oneSide.AdvisoryCorrelation![(int)PointingTerm.IH, (int)PointingTerm.CH]).ShouldBeGreaterThan(0.9);
    }

    [Fact]
    public void A_mount_that_scatters_less_than_its_stated_uncertainty_does_not_shrink_the_prior()
    {
        // True scatter 2 arcsec against a stated sigma of 10: the 15 arcminute prior on a term the data cannot see stays 15 arcminutes.
        var points = Synthetic.OneTarget(14, -3, 3, 40);
        var result = PointingFitter.Fit(Data(points, [300, -200, 0, 0, 900, -600], 10, new Random(6), 2), new PointingFitSettings { LeaveOneOut = false });

        result.StandardErrors[(int)PointingTerm.NP].ShouldBe(900, 90);
        result.StandardErrors[(int)PointingTerm.CH].ShouldBe(900, 90);
    }

    [Fact]
    public void With_too_few_degrees_of_freedom_no_uncertainties_are_reported()
    {
        var data = Data([Synthetic.Mechanical(-1, 30, false), Synthetic.Mechanical(1, 50, false)], Synthetic.SixTerms);
        var result = PointingFitter.Fit(data, new PointingFitSettings());

        result.Covariance.ShouldBeNull();
        result.StandardErrors.ShouldAllBe(e => double.IsNaN(e));
        result.Status.ShouldBe(FitStatus.Collecting);
        result.Determined.ShouldAllBe(d => !d);
    }

    [Fact]
    public void The_hour_angle_span_is_measured_on_the_circle()
    {
        var data = new[] { 3.0, -3.0 }.Select(h => Synthetic.Make(Synthetic.SixTerms, (h, 0.5))).ToList();
        PointingFitter.Fit(data, new PointingFitSettings { LeaveOneOut = false }).HourAngleSpan.ShouldBe(2 * Math.PI - 6.0, 1e-9);
    }

    [Fact]
    public void The_hour_angle_span_is_of_the_sky_not_of_the_mount_which_is_half_a_turn_away_through_the_pole()
    {
        // Within half an hour of the meridian, on both pier sides: an hour of sky, however the mount reaches it.
        var points = Synthetic.OneTarget(7, -0.5, 0.5, 35).Concat(Synthetic.OneTarget(7, -0.5, 0.5, 35, flipped: true)).ToList();
        var result = PointingFitter.Fit(Data(points, Synthetic.SixTerms), new PointingFitSettings { LeaveOneOut = false });

        result.HourAngleSpan.ShouldBe(Math.PI / 12, 1e-9);
        result.Determined[(int)PointingTerm.MA].ShouldBeFalse();
        result.Determined[(int)PointingTerm.ME].ShouldBeFalse();
    }

    [Fact]
    public void A_measurement_with_zero_weight_is_ignored()
    {
        var points = Synthetic.Spread();
        var clean = Data(points, Synthetic.SixTerms);
        var bad = clean[0] with { DeltaDeclination = clean[0].DeltaDeclination + 0.01, Weight = 0 };
        var withBad = PointingFitter.Fit(clean.Skip(1).Prepend(bad).ToList(), Wide);
        var without = PointingFitter.Fit(clean.Skip(1).ToList(), Wide);

        for (var i = 0; i < 6; i++) withBad.Terms[i].ShouldBe(without.Terms[i], 1e-6);
        withBad.MeasurementCount.ShouldBe(clean.Count - 1);
    }

    [Fact]
    public void Leave_one_out_leaves_a_clean_well_spread_set_determined()
    {
        var result = PointingFitter.Fit(Data(Synthetic.Spread(), [300, -200, 150, 60, 500, -400], 10, new Random(2), 5), new PointingFitSettings());

        result.Determined[(int)PointingTerm.MA].ShouldBeTrue();
        result.Determined[(int)PointingTerm.ME].ShouldBeTrue();
        result.Determined[(int)PointingTerm.IH].ShouldBeTrue();
    }
}
