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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>Turns the settings on the pointing model card's back into the options the service runs on (spec section 12.3).</summary>
public static class PointingModelSettingsMap
{
    /// <summary>The options with the saved settings laid over them; the mount's own make-up is untouched.</summary>
    /// <param name="options">The options to start from.</param>
    /// <param name="settings">The saved settings.</param>
    public static PointingModelOptions Apply(PointingModelOptions options, PointingModelSettings settings) => options with
    {
        ActiveModel = settings.ActiveModel,
        RecordMeasurements = settings.RecordMeasurements,
        AddRefraction = settings.AddRefraction,
        DefaultSigmaArcsec = settings.UncertaintyArcsec,
        HandSigmaArcsec = settings.HandUncertaintyArcsec,
        Fit = options.Fit with
        {
            Robust = settings.RobustMethod == PointingRobustMethod.Tukey ? RobustMethod.Tukey : RobustMethod.Huber,
            SystematicFloorArcsec = settings.SystematicFloorArcsec,
            PriorCh = new PointingPrior(0, settings.PriorWidthArcmin * 60),
            PriorNp = new PointingPrior(0, settings.PriorWidthArcmin * 60),
        },
        Selection = new SelectionSettings { LowestAltitudeDegrees = settings.LowestAltitudeDegrees, PointLimit = settings.FittedLimit },
        Outliers = new OutlierSettings { GrossArcsec = settings.GrossLimitArcmin * 60, OutlierScales = settings.OutlierScales },
        PolarTrust = new PolarTrustSettings
        {
            MinMeasurements = settings.PolarMeasurements,
            MinHourAngleSpan = settings.PolarHourAngleHours * Math.PI / 12,
            MaxPredictionRmsArcsec = settings.PolarPredictionArcsec,
        },
        MeasurementTrust = new MeasurementTrustSettings
        {
            MinMeasurements = settings.MeasurementCount,
            MinPerPierSide = settings.MeasurementPerSide,
            MinHourAngleSpan = settings.MeasurementHourAngleHours * Math.PI / 12,
            MinDeclinationSpan = settings.MeasurementDeclinationDegrees,
            MaxRmsArcsec = settings.MeasurementResidualArcsec,
            MaxPredictionRmsArcsec = settings.MeasurementPredictionArcsec,
        },
    };
}
