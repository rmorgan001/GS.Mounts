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

namespace GS.Mounts.Abstractions.Settings;

/// <summary>How the star's place on the dial is written.</summary>
public enum ClockDisplay
{
    /// <summary>Hours and minutes of a clock face.</summary>
    Clock,
    /// <summary>Degrees round the dial.</summary>
    Degrees,
    /// <summary>Both.</summary>
    Both
}

/// <summary>Which side of the sky the altitude star is taken on.</summary>
public enum AltitudeSide
{
    /// <summary>The side whose horizon is lower.</summary>
    Auto,
    /// <summary>East.</summary>
    East,
    /// <summary>West.</summary>
    West
}

/// <summary>The settings on the back of the pole-star clock card.</summary>
public sealed record PoleClockSettings
{
    /// <summary>The star shown.</summary>
    public PoleStarChoice TargetStar { get; init; } = PoleStarChoice.Auto;

    /// <summary>The dial's convention.</summary>
    public ReticleConvention Convention { get; init; } = ReticleConvention.SkyWatcher;

    /// <summary>The way the polar scope shows the sky.</summary>
    public ImageOrientation Orientation { get; init; } = ImageOrientation.Inverted;

    /// <summary>Extra rotation of the dial in degrees, for the custom convention, -180 to 180.</summary>
    public double CustomRotationDegrees { get; init; }

    /// <summary>How the place is written.</summary>
    public ClockDisplay Display { get; init; } = ClockDisplay.Clock;

    /// <summary>The star is placed for the refracted pole, using the site's temperature and pressure.</summary>
    public bool Refraction { get; init; }

    /// <summary>Degrees the right ascension axis may be from home before it is said to be.</summary>
    public double RaHomeToleranceDegrees { get; init; } = 1;
}

/// <summary>The settings on the back of the drift alignment card.</summary>
public sealed record DriftSettings
{
    /// <summary>The smallest and largest measurement, in minutes.</summary>
    public const double LeastMinutes = 1, MostMinutes = 10;

    /// <summary>Where PHD2 runs.</summary>
    public string Phd2Host { get; init; } = "localhost";

    /// <summary>Which PHD2 instance; its port is 4400 + instance - 1.</summary>
    public int Phd2Instance { get; init; } = 1;

    /// <summary>Minutes each measurement lasts.</summary>
    public double MeasurementMinutes { get; init; } = 3;

    /// <summary>The error, in arcminutes, below which a stage is done.</summary>
    public double TargetAccuracyArcminutes { get; init; } = 2;

    /// <summary>Degrees either side of declination 0 the azimuth star may be.</summary>
    public double AzimuthDecToleranceDegrees { get; init; } = 10;

    /// <summary>The side the altitude star is taken on.</summary>
    public AltitudeSide Side { get; init; } = AltitudeSide.Auto;

    /// <summary>Degrees above the horizon the altitude star is taken.</summary>
    public double AltitudeTargetDegrees { get; init; } = 20;

    /// <summary>Each slew is asked about first.</summary>
    public bool ConfirmEachSlew { get; init; } = true;

    /// <summary>Pixels the star must be within, for the settle, passed to PHD2.</summary>
    public double SettlePixels { get; init; } = 1.5;

    /// <summary>Seconds it must stay there.</summary>
    public int SettleSeconds { get; init; } = 10;

    /// <summary>Seconds PHD2 has to settle.</summary>
    public int SettleTimeoutSeconds { get; init; } = 60;

    /// <summary>Minutes the plot shows, of the latest; 0 shows the whole measurement.</summary>
    public double PlotWindowMinutes { get; init; }
}

/// <summary>The pointing model's reweighting.</summary>
public enum PointingRobustMethod
{
    /// <summary>Huber weights: a bad sync counts for less the further off it is.</summary>
    Huber,

    /// <summary>Tukey's biweight: a very bad sync counts for almost nothing.</summary>
    Tukey,
}

/// <summary>
/// The settings on the back of the pointing model card (spec section 12.3): the ones the model uses today. Each is applied at once to
/// a running model. Never moves the mount.
/// </summary>
public sealed record PointingModelSettings
{
    /// <summary>How syncs that sit badly with the rest are weighted down (spec section 7.2).</summary>
    public PointingRobustMethod RobustMethod { get; init; } = PointingRobustMethod.Huber;

    /// <summary>The model new syncs go to (spec section 11.2); the oldest when null. Chosen on the card's back, not saved with its other settings.</summary>
    public Guid? ActiveModel { get; init; }

    /// <summary>Whether syncs are recorded as measurements. Frame tracking runs either way, so turning it back on never meets an untracked write.</summary>
    public bool RecordMeasurements { get; init; } = true;

    /// <summary>How far a sync is trusted, arcseconds on each axis, 2 to 600.</summary>
    public double UncertaintyArcsec { get; init; } = 10;

    /// <summary>How far a sync from the web page or phone, centred by eye, is trusted, arcseconds on each axis, 2 to 600.</summary>
    public double HandUncertaintyArcsec { get; init; } = 60;

    /// <summary>Noise that the fit's own scatter does not show (periodic error, backlash), added to every uncertainty, arcseconds, 0 to 120.</summary>
    public double SystematicFloorArcsec { get; init; } = 15;

    /// <summary>How far off the cone and non-perpendicularity may be before any data are seen, arcminutes, 1 to 120.</summary>
    public double PriorWidthArcmin { get; init; } = 15;

    /// <summary>Allow for refraction on syncs whose targets did not already have it (spec section 8). Off where the client corrects for it.</summary>
    public bool AddRefraction { get; init; } = true;

    /// <summary>Syncs on targets under this altitude are not fitted, degrees, 0 to 45.</summary>
    public double LowestAltitudeDegrees { get; init; } = 15;

    /// <summary>The most syncs a fit takes, the oldest left out first, 20 to 500.</summary>
    public int FittedLimit { get; init; } = 100;

    /// <summary>A sync off the model made without it by more than this is set aside as gross, arcminutes, 1 to 60.</summary>
    public double GrossLimitArcmin { get; init; } = 10;

    /// <summary>A sync this many robust scale units off its neighbours is set aside as an outlier, 2 to 10.</summary>
    public double OutlierScales { get; init; } = 4;

    /// <summary>Polar Trusted: at least this many syncs in the fit, 6 to 100.</summary>
    public int PolarMeasurements { get; init; } = 10;

    /// <summary>Polar Trusted: at least this many hours of hour angle, 1 to 12.</summary>
    public double PolarHourAngleHours { get; init; } = 3;

    /// <summary>Polar Trusted: the last predictions must be within this, arcseconds RMS, 10 to 300.</summary>
    public double PolarPredictionArcsec { get; init; } = 60;

    /// <summary>Measurement Trusted: at least this many syncs in the fit, 6 to 100.</summary>
    public int MeasurementCount { get; init; } = 12;

    /// <summary>Measurement Trusted: at least this many on each pier side, 1 to 50.</summary>
    public int MeasurementPerSide { get; init; } = 3;

    /// <summary>Measurement Trusted: at least this many hours of hour angle, 1 to 12.</summary>
    public double MeasurementHourAngleHours { get; init; } = 4;

    /// <summary>Measurement Trusted: at least this many degrees of declination, 10 to 120.</summary>
    public double MeasurementDeclinationDegrees { get; init; } = 40;

    /// <summary>Measurement Trusted: the fit's residual must be under this, arcseconds RMS, 10 to 300.</summary>
    public double MeasurementResidualArcsec { get; init; } = 60;

    /// <summary>Measurement Trusted: the last predictions must be within this, arcseconds RMS, 10 to 300.</summary>
    public double MeasurementPredictionArcsec { get; init; } = 60;
}

/// <summary>A slot's Polar tab: the settings on the backs of its cards.</summary>
public sealed record PolarSettings
{
    /// <summary>The pole-star clock.</summary>
    public PoleClockSettings PoleClock { get; init; } = new();

    /// <summary>The drift alignment.</summary>
    public DriftSettings Drift { get; init; } = new();

    /// <summary>The pointing model.</summary>
    public PointingModelSettings PointingModel { get; init; } = new();
}
