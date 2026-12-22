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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>What one mount's pointing model needs to be built (spec sections 3, 9 and 10).</summary>
public sealed record PointingModelOptions
{
    /// <summary>The mount's slot, 1 to 6; names the worker thread.</summary>
    public required int Slot { get; init; }

    /// <summary>The mount's folder, normally PointingModels\Mount{N}.</summary>
    public required string Folder { get; init; }

    /// <summary>The model to use at connect, from the mount's settings; the oldest when null or gone.</summary>
    public Guid? ActiveModel { get; init; }

    /// <summary>The axis geometry of the mount, for turning raw angles into mechanical coordinates.</summary>
    public required AxisGeometry Geometry { get; init; }

    /// <summary>Steps per revolution of axis 1 and axis 2.</summary>
    public required long[] StepsPerRevolution { get; init; }

    /// <summary>The counter modulus of each axis, or null to unwrap at one revolution, which is right when only angles are read.</summary>
    public long[]? Modulus { get; init; }

    /// <summary>A permanent pier keeps its model through a power loss, as Uncertain; a portable setup starts a new frame (spec 3.3).</summary>
    public bool PermanentPier { get; init; }

    /// <summary>Uncertainty of a measurement, arcseconds, when its source gives none (spec 7.1).</summary>
    public double DefaultSigmaArcsec { get; init; } = 10;

    /// <summary>The uncertainty of a sync centred by eye, from the web page or phone, arcseconds.</summary>
    public double HandSigmaArcsec { get; init; } = 60;

    /// <summary>How many provisional syncs may be taken, without two agreeing, before the frame is given up.</summary>
    public int MaxProvisional { get; init; } = 4;

    /// <summary>The fit's settings.</summary>
    public PointingFitSettings Fit { get; init; } = new();

    /// <summary>Whether syncs are recorded. Frame tracking runs either way (spec 12.4).</summary>
    public bool RecordMeasurements { get; init; } = true;

    /// <summary>The thresholds of Polar Trusted.</summary>
    public PolarTrustSettings PolarTrust { get; init; } = new();

    /// <summary>The thresholds of the unmodelled pattern flag.</summary>
    public PatternSettings Pattern { get; init; } = new();

    /// <summary>The thresholds of Measurement Trusted.</summary>
    public MeasurementTrustSettings MeasurementTrust { get; init; } = new();

    /// <summary>The thresholds of move detection.</summary>
    public MoveDetectionSettings Move { get; init; } = new();

    /// <summary>The thresholds of outlier detection.</summary>
    public OutlierSettings Outliers { get; init; } = new();

    /// <summary>What refracts a target, the same as the pointing layer uses; without it none is worked out.</summary>
    public ICelestialTransform? Celestial { get; init; }

    /// <summary>The site as it is now, for the refraction.</summary>
    public Func<ObservingSite>? Site { get; init; }

    /// <summary>Allow for refraction on syncs whose targets did not already have it.</summary>
    public bool AddRefraction { get; init; } = true;

    /// <summary>The mount's driver, part of what a model remembers of its mount; without it nothing is checked.</summary>
    public string? DriverId { get; init; }

    /// <summary>Which syncs may enter the fit at all.</summary>
    public SelectionSettings Selection { get; init; } = new();

    /// <summary>The thresholds of the Suspect flag.</summary>
    public SuspectSettings Suspect { get; init; } = new();
}
