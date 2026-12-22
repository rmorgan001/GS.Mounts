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

/// <summary>The determined terms from a fit's data alone, without priors.</summary>
/// <param name="Terms">Which terms, by their number (0 is IH).</param>
/// <param name="Values">Their values, arcseconds.</param>
/// <param name="Covariance">Their covariance, arcseconds squared, in the same order.</param>
/// <param name="DegreesOfFreedom">Of the fit.</param>
public sealed record DataTerms(int[] Terms, double[] Values, double[,] Covariance, int DegreesOfFreedom)
{
    /// <summary>None determined.</summary>
    public static DataTerms None { get; } = new([], [], new double[0, 0], 0);
}

/// <summary>What one setup's data alone, without priors, said of CH and NP: null for a term it did not determine.</summary>
/// <param name="Ch">CH, arcseconds.</param>
/// <param name="Np">NP, arcseconds.</param>
/// <param name="ChVariance">Variance of CH.</param>
/// <param name="NpVariance">Variance of NP.</param>
/// <param name="Covariance">Covariance of the two, 0 unless both are there.</param>
/// <param name="DegreesOfFreedom">Of the setup's fit.</param>
public sealed record ChNpEstimate(double? Ch, double? Np, double ChVariance, double NpVariance, double Covariance, int DegreesOfFreedom)
{
    /// <summary>Neither term.</summary>
    public static ChNpEstimate None { get; } = new(null, null, 0, 0, 0, 0);
}

/// <summary>CH and NP as a new setup starts with them.</summary>
/// <param name="Ch">The prior on CH, or null to keep the default.</param>
/// <param name="Np">The prior on NP, or null to keep the default.</param>
/// <param name="Correlation">Between the two priors.</param>
/// <param name="Frames">How many setups they come from.</param>
/// <param name="Disagree">The setups did not agree, so only the latest is carried.</param>
public sealed record CarriedChNp(PointingPrior? Ch, PointingPrior? Np, double Correlation, int Frames, bool Disagree);
