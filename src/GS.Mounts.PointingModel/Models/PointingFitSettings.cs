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

/// <summary>How syncs that sit badly with the rest are weighted down (spec section 7.2).</summary>
public enum RobustMethod
{
    /// <summary>Every sync at full weight.</summary>
    None,

    /// <summary>Huber weights, tuning constant 1.5.</summary>
    Huber,

    /// <summary>Tukey's biweight, tuning constant 4.685.</summary>
    Tukey,
}

/// <summary>The settings of one fit. Every default is a starting value from the spec, to be checked with simulator and real data.</summary>
public sealed record PointingFitSettings
{
    /// <summary>Prior on CH, used when the model has no carried-forward value (spec section 6.2): 0 ± 15′.</summary>
    public PointingPrior PriorCh { get; init; } = new(0, 900);

    /// <summary>Prior on NP, used when the model has no carried-forward value: 0 ± 15′.</summary>
    public PointingPrior PriorNp { get; init; } = new(0, 900);

    /// <summary>Correlation between the CH and NP priors: 0 for the default ones, the carried-forward figure otherwise.</summary>
    public double PriorChNpCorrelation { get; init; }

    /// <summary>The reweighting.</summary>
    public RobustMethod Robust { get; init; } = RobustMethod.Huber;

    /// <summary>Systematic noise floor in arcseconds, added in quadrature after the data are rescaled (spec section 7.1).</summary>
    public double SystematicFloorArcsec { get; init; } = 15;

    /// <summary>A term set is usable only below this normalised condition number (spec section 6.2).</summary>
    public double MaxConditionNumber { get; init; } = 1000;

    /// <summary>A term is determined only with a standard error below this, in arcseconds (spec section 6.3).</summary>
    public double DeterminedSigmaArcsec { get; init; } = 60;

    /// <summary>Among CH, NP, MA and ME, a term is determined only with every absolute correlation below this.</summary>
    public double MaxCorrelation { get; init; } = 0.95;

    /// <summary>Every leave-one-out refit must stay within this many standard errors.</summary>
    public double LeaveOneOutSigmas { get; init; } = 3;

    /// <summary>MA and ME need at least this hour-angle span, in radians (3 h).</summary>
    public double MinPolarHourAngleSpan { get; init; } = 3 * Math.PI / 12;

    /// <summary>Fitted needs at least this many measurements.</summary>
    public int MinMeasurements { get; init; } = 5;

    /// <summary>Fitted and every uncertainty need at least this many degrees of freedom.</summary>
    public int MinDegreesOfFreedom { get; init; } = 4;

    /// <summary>Whether to run the leave-one-out refits (they cost one fit per measurement).</summary>
    public bool LeaveOneOut { get; init; } = true;
}
