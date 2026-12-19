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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>Which star the pole-star clock shows.</summary>
public enum PoleStarChoice
{
    /// <summary>Polaris in the north, Sigma Octantis in the south.</summary>
    Auto,
    /// <summary>Polaris.</summary>
    Polaris,
    /// <summary>Sigma Octantis.</summary>
    SigmaOctantis
}

/// <summary>Where the dial's zero is and which way it runs.</summary>
public enum ReticleConvention
{
    /// <summary>As Sky-Watcher polar scopes and SynScan hand controllers.</summary>
    SkyWatcher,
    /// <summary>The sky as seen looking at the pole.</summary>
    DirectSkyView,
    /// <summary>The Sky-Watcher dial turned by the custom rotation.</summary>
    Custom
}

/// <summary>How the polar scope shows the sky.</summary>
public enum ImageOrientation
{
    /// <summary>Turned through 180 degrees.</summary>
    Inverted,
    /// <summary>The right way up.</summary>
    Erect,
    /// <summary>Mirrored.</summary>
    Mirrored
}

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

/// <summary>A slot's Polar tab: the settings on the backs of its two cards.</summary>
public sealed record PolarSettings
{
    /// <summary>The pole-star clock.</summary>
    public PoleClockSettings PoleClock { get; init; } = new();

    /// <summary>The drift alignment.</summary>
    public DriftSettings Drift { get; init; } = new();
}
