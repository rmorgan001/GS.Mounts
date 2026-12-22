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
namespace GS.Mounts.PointingModel.Models;

/// <summary>Everything one fit reports (spec section 6.1). Values and errors are arcseconds; matrices are indexed by <see cref="PointingTerm"/>.</summary>
public sealed record PointingFitResult
{
    /// <summary>Number of measurements fitted.</summary>
    public required int MeasurementCount { get; init; }

    /// <summary>The fitted value of each term, from the six-column fit with priors.</summary>
    public required double[] Terms { get; init; }

    /// <summary>The standard error of each term including the priors, or NaN when no uncertainties are reported.</summary>
    public required double[] StandardErrors { get; init; }

    /// <summary>The covariance (arcsec²) of the reported fit, or null when no uncertainties are reported.</summary>
    public required double[,]? Covariance { get; init; }

    /// <summary>The correlation matrix of the reported fit, or null when no uncertainties are reported.</summary>
    public required double[,]? Correlation { get; init; }

    /// <summary>Correlations from the six-term data-only solve, for the card's advice, or null when it is rank deficient.</summary>
    public required double[,]? AdvisoryCorrelation { get; init; }

    /// <summary>Numerical rank of the six-column data rows.</summary>
    public required int DataRank { get; init; }

    /// <summary>Degrees of freedom, 2n − rank of the data rows.</summary>
    public required int DegreesOfFreedom { get; init; }

    /// <summary>The residual scale s of the data rows, 1 when there are no degrees of freedom.</summary>
    public required double ResidualScale { get; init; }

    /// <summary>The terms of the largest data-supported set (full rank, condition under the limit); empty when not even {IH, ID} is.</summary>
    public required PointingTerm[] SupportedTerms { get; init; }

    /// <summary>Normalised condition number of the supported set's data-only matrix, or infinity when there is none.</summary>
    public required double ConditionNumber { get; init; }

    /// <summary>Whether each term is determined (spec section 6.3).</summary>
    public required bool[] Determined { get; init; }

    /// <summary>CH and NP from the data alone, without the priors, where this data determines them: what a later setup may carry.</summary>
    public ChNpEstimate DataChNp { get; init; } = ChNpEstimate.None;

    /// <summary>The determined terms from the data alone, for comparing sessions.</summary>
    public DataTerms Data { get; init; } = DataTerms.None;

    /// <summary>The weight the reweighting gave each measurement, 1 for full.</summary>
    public double[] RobustWeights { get; init; } = [];

    /// <summary>The weights were still changing when the iteration limit was reached.</summary>
    public bool RobustUnsettled { get; init; }

    /// <summary>What this fit can say of the model's status.</summary>
    public required FitStatus Status { get; init; }

    /// <summary>RMS of the on-sky residuals in arcseconds, over both axes.</summary>
    public required double RmsArcsec { get; init; }

    /// <summary>RMS of the on-sky RA residuals in arcseconds.</summary>
    public required double RmsRaArcsec { get; init; }

    /// <summary>RMS of the declination residuals in arcseconds.</summary>
    public required double RmsDecArcsec { get; init; }

    /// <summary>RMS of both axes weighted by the robust weights, in arcseconds.</summary>
    public required double WeightedRmsArcsec { get; init; }

    /// <summary>Per measurement on-sky RA residual (data − model) in arcseconds.</summary>
    public required double[] ResidualRaArcsec { get; init; }

    /// <summary>Per measurement declination residual (data − model) in arcseconds.</summary>
    public required double[] ResidualDecArcsec { get; init; }

    /// <summary>Hour-angle span of the measurements, measured on the circle, in radians.</summary>
    public required double HourAngleSpan { get; init; }
}
