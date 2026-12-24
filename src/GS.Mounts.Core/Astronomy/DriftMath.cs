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
namespace GS.Mounts.Core.Astronomy;

/// <summary>One declination offset of a measurement.</summary>
/// <param name="Seconds">Seconds from the start of the measurement.</param>
/// <param name="Arcseconds">Declination offset, in arc seconds. Its sign depends on the camera, so only its change counts.</param>
public readonly record struct DriftSample(double Seconds, double Arcseconds);

/// <summary>A straight line through a measurement's samples, by ordinary least squares.</summary>
/// <param name="Count">Samples fitted.</param>
/// <param name="SlopeArcsecondsPerMinute">The drift rate.</param>
/// <param name="InterceptArcseconds">The offset at the start.</param>
/// <param name="RSquared">How much of the scatter the line explains, 0 to 1.</param>
/// <param name="SlopeStandardError">How far the slope is likely to be out, in arc seconds a minute.</param>
/// <param name="SpanMinutes">Minutes from the first sample to the last.</param>
public sealed record DriftFit(
    int Count, double SlopeArcsecondsPerMinute, double InterceptArcseconds, double RSquared, double SlopeStandardError,
    double SpanMinutes)
{
    /// <summary>Below this the line explains too little to trust: measure longer.</summary>
    public const double NoisyBelow = 0.5;

    /// <summary>The line explains too little of the scatter.</summary>
    public bool Noisy => RSquared < NoisyBelow;

    /// <summary>The line at a time, in arc seconds.</summary>
    public double At(double seconds) => InterceptArcseconds + SlopeArcsecondsPerMinute * seconds / 60;

    /// <summary>
    /// The least squares line through the samples, or null if there are fewer than three or they all fall at one moment.
    /// </summary>
    public static DriftFit? Of(IReadOnlyList<DriftSample> samples)
    {
        var n = samples.Count;
        if (n < 3) return null;
        // Minutes, so that the slope comes out in arc seconds a minute.
        double meanX = samples.Average(s => s.Seconds / 60), meanY = samples.Average(s => s.Arcseconds);
        double sxx = 0, sxy = 0, syy = 0;
        foreach (var s in samples)
        {
            var (dx, dy) = (s.Seconds / 60 - meanX, s.Arcseconds - meanY);
            sxx += dx * dx;
            sxy += dx * dy;
            syy += dy * dy;
        }
        if (sxx <= 0) return null;
        var slope = sxy / sxx;
        // At x = 0, the start of the measurement, not at the mean.
        var intercept = meanY - slope * meanX;
        var sse = Math.Max(0, syy - slope * sxy);
        // A line with nothing to explain, drawn through points that do not move, fits them perfectly.
        var r2 = syy <= 0 ? 1 : Math.Clamp(1 - sse / syy, 0, 1);
        var standardError = Math.Sqrt(sse / (n - 2) / sxx);
        var span = (samples.Max(s => s.Seconds) - samples.Min(s => s.Seconds)) / 60;
        return new DriftFit(n, slope, intercept, r2, standardError, span);
    }
}

/// <summary>Which way the error changed when a knob was turned.</summary>
public enum NudgeAdvice
{
    /// <summary>The error got smaller: the knob is being turned the right way.</summary>
    KeepTurning,
    /// <summary>The error got larger: the knob is being turned the wrong way.</summary>
    TurnOtherWay,
    /// <summary>The error changed sign: the knob has gone past, and is to be turned back a little.</summary>
    Overshot,
    /// <summary>The change is too small to tell from the noise.</summary>
    Unclear,
    /// <summary>The error now cannot be told from none: the knob is where it should be, as near as this measurement can tell.</summary>
    AsNearAsMeasured
}

/// <summary>
/// The error one measurement stands for. Its sign is that of the drift, which depends on the camera, so only a change
/// of sign between two measurements counts.
/// </summary>
/// <param name="Arcminutes">The error, signed.</param>
/// <param name="StandardError">How far it is likely to be out, in arc minutes.</param>
public readonly record struct PolarReading(double Arcminutes, double StandardError);

/// <summary>The polar alignment error a drift in declination stands for, and what to do about it.</summary>
public static class PolarError
{
    /// <summary>
    /// Arc minutes of error for each arc second a minute of drift at declination 0: the sky turns through 0.2625
    /// arc minutes of declination drift per arc minute of azimuth error, and 1 / 0.2625 is 3.81.
    /// </summary>
    public const double ArcminutesPerDrift = 3.81;

    /// <summary>Above this the error is too large for drift alignment to be the way: use the pole-star clock first.</summary>
    public const double LargeArcminutes = 10;

    /// <summary>
    /// The least of an error that a star may show for its drift to be measured: below this the other error swamps it.
    /// </summary>
    public const double LeastShown = 0.5;

    /// <summary>
    /// How much of an error shows in a star's declination drift, 0 to 1: the drift is the altitude error times sin H
    /// and the azimuth error times cos H.
    /// </summary>
    /// <param name="altitude">The altitude error; else the azimuth error.</param>
    /// <param name="hourAngleHours">The star's hour angle.</param>
    public static double Shows(bool altitude, double hourAngleHours)
    {
        var h = hourAngleHours * Math.PI / 12;
        return Math.Abs(altitude ? Math.Sin(h) : Math.Cos(h));
    }

    /// <summary>
    /// The error in arc minutes, which is never negative. The drift of declination does not depend on the star's
    /// declination, only on how much of the error its hour angle lets it show.
    /// </summary>
    /// <param name="driftArcsecondsPerMinute">The drift rate.</param>
    /// <param name="shows">What <see cref="Shows"/> gives for the star.</param>
    public static double FromDrift(double driftArcsecondsPerMinute, double shows = 1) =>
        shows <= 1e-6 ? double.PositiveInfinity : ArcminutesPerDrift * Math.Abs(driftArcsecondsPerMinute) / shows;

    /// <summary>
    /// A measurement as the error it stands for, with the sign of its drift kept: the slope and its standard error,
    /// each divided by how much of the error the star showed at the hour angle it had in the middle of that
    /// measurement. Two measurements of one error then agree, though one star was further round the sky than the other.
    /// </summary>
    /// <param name="fit">The measurement's line.</param>
    /// <param name="altitude">The altitude error; else the azimuth error.</param>
    /// <param name="hourAngleHours">The star's hour angle in the middle of the measurement.</param>
    public static PolarReading Signed(DriftFit fit, bool altitude, double hourAngleHours)
    {
        var h = hourAngleHours * Math.PI / 12;
        // Signed, so that a star taken on the other side of the meridian, whose drift runs the other way, reads the same.
        var shows = altitude ? Math.Sin(h) : Math.Cos(h);
        return Math.Abs(shows) <= 1e-6
            ? new PolarReading(double.PositiveInfinity, double.PositiveInfinity)
            : new PolarReading(
                ArcminutesPerDrift * fit.SlopeArcsecondsPerMinute / shows,
                ArcminutesPerDrift * fit.SlopeStandardError / Math.Abs(shows));
    }

    /// <summary>
    /// Compares a measurement with the one before a knob was turned, as errors and not as slopes: the same error
    /// drifts a star at another rate when its hour angle is another. A change inside twice the two errors' combined
    /// standard error is too small to tell. An error that has changed sign, by more than its own noise, has gone past.
    /// An error inside twice its own standard error cannot be told from none, whichever side of none it reads: that is
    /// no reason to turn on, however much smaller than the last it is.
    /// </summary>
    public static NudgeAdvice Compare(PolarReading before, PolarReading after)
    {
        var (was, now) = (before.Arcminutes, after.Arcminutes);
        if (!double.IsFinite(was) || !double.IsFinite(now)) return NudgeAdvice.Unclear;
        if (Math.Abs(now) <= 2 * after.StandardError) return NudgeAdvice.AsNearAsMeasured;
        var noise = 2 * Math.Sqrt(before.StandardError * before.StandardError + after.StandardError * after.StandardError);
        if (was * now < 0 && Math.Abs(now - was) > noise)
            return NudgeAdvice.Overshot;
        var change = Math.Abs(now) - Math.Abs(was);
        return Math.Abs(change) <= noise ? NudgeAdvice.Unclear
            : change < 0 ? NudgeAdvice.KeepTurning : NudgeAdvice.TurnOtherWay;
    }
}

/// <summary>The side of the meridian the altitude star is taken on.</summary>
public enum HorizonSide
{
    /// <summary>Rising: hour angle before the meridian.</summary>
    East,
    /// <summary>Setting: hour angle after the meridian.</summary>
    West
}

/// <summary>A place in the sky to slew to for a stage.</summary>
/// <param name="RightAscensionHours">Right ascension, of date.</param>
/// <param name="DeclinationDegrees">Declination.</param>
/// <param name="HourAngleHours">Hour angle, negative in the east.</param>
/// <param name="AltitudeDegrees">Altitude above the true horizon, without refraction.</param>
/// <param name="AzimuthDegrees">Azimuth from north through east.</param>
public readonly record struct DriftTarget(
    double RightAscensionHours, double DeclinationDegrees, double HourAngleHours, double AltitudeDegrees,
    double AzimuthDegrees);

/// <summary>Why neither side of the sky will do for the altitude star.</summary>
public enum SideProblem
{
    /// <summary>The target would be higher than the celestial equator reaches, or higher than 60 degrees.</summary>
    TooHigh
}

/// <summary>The side chosen for the altitude star, with the figures the confirm question shows.</summary>
/// <param name="Side">The side, or null if neither will do.</param>
/// <param name="HorizonDegrees">The altitude of that side's horizon.</param>
/// <param name="TargetDegrees">The altitude of the target: the horizon and the height above it.</param>
/// <param name="Problem">Why there is no side, or null.</param>
public sealed record SideChoice(HorizonSide? Side, double HorizonDegrees, double TargetDegrees, SideProblem? Problem);

/// <summary>Where to point for each stage of a drift alignment, from the site and the time.</summary>
public static class DriftTargets
{
    /// <summary>The highest the altitude star is taken, in degrees.</summary>
    public const double HighestAltitude = 60;

    /// <summary>
    /// The azimuth star: on the meridian, at declination 0 or as far from it, towards the elevated pole, as the
    /// tolerance allows, which puts it higher in the sky.
    /// </summary>
    public static DriftTarget Azimuth(double latitudeDegrees, double localSiderealHours, double decToleranceDegrees)
    {
        var dec = (latitudeDegrees < 0 ? -1 : 1) * Math.Clamp(decToleranceDegrees, 0, 90);
        var altitude = Math.Clamp(90 - Math.Abs(latitudeDegrees - dec), -90, 90);
        // On the meridian, north of the zenith when the declination is higher than the zenith's, else south.
        var azimuth = dec > latitudeDegrees ? 0.0 : 180.0;
        return new DriftTarget(Wrap(localSiderealHours), dec, 0, altitude, azimuth);
    }

    /// <summary>
    /// The altitude star: at declination 0, on a side, at a height above that side's horizon. Null when the
    /// celestial equator does not reach that high at this latitude, or the target is above the highest allowed.
    /// </summary>
    public static DriftTarget? Altitude(
        double latitudeDegrees, double localSiderealHours, HorizonSide side, double horizonDegrees, double heightDegrees)
    {
        var altitude = horizonDegrees + heightDegrees;
        var cosLat = Math.Cos(latitudeDegrees * Math.PI / 180);
        if (altitude > HighestAltitude || altitude <= 0 || cosLat <= 1e-6) return null;
        var cosH = Math.Sin(altitude * Math.PI / 180) / cosLat;
        if (cosH is > 1 or < -1) return null;
        var hourAngle = Math.Acos(cosH) * 180 / Math.PI / 15 * (side == HorizonSide.East ? -1 : 1);
        // Azimuth from north, for declination 0: the star is east of the meridian when the hour angle is negative.
        var h = hourAngle * 15 * Math.PI / 180;
        var azimuth = (Math.Atan2(Math.Sin(h), Math.Cos(h) * Math.Sin(latitudeDegrees * Math.PI / 180)) * 180 / Math.PI + 180) % 360;
        return new DriftTarget(Wrap(localSiderealHours - hourAngle), 0, hourAngle, altitude, azimuth);
    }

    /// <summary>
    /// The side whose horizon is lower, so that the star clears what stands there with the most margin. A tie goes to
    /// the side further from its meridian limit, and a tie of that to the east.
    /// </summary>
    /// <param name="latitudeDegrees">The site's latitude.</param>
    /// <param name="eastHorizonDegrees">The horizon's altitude where the star would be in the east.</param>
    /// <param name="westHorizonDegrees">The same in the west.</param>
    /// <param name="heightDegrees">Degrees above the horizon.</param>
    /// <param name="eastMarginDegrees">How far the east target is from its meridian limit; null for no limit.</param>
    /// <param name="westMarginDegrees">The same in the west.</param>
    public static SideChoice ChooseSide(
        double latitudeDegrees, double eastHorizonDegrees, double westHorizonDegrees, double heightDegrees,
        double? eastMarginDegrees = null, double? westMarginDegrees = null)
    {
        var east = Altitude(latitudeDegrees, 0, HorizonSide.East, eastHorizonDegrees, heightDegrees);
        var west = Altitude(latitudeDegrees, 0, HorizonSide.West, westHorizonDegrees, heightDegrees);
        if (east is null && west is null)
            return new SideChoice(null, 0, heightDegrees + Math.Min(eastHorizonDegrees, westHorizonDegrees), SideProblem.TooHigh);
        if (west is null) return Chosen(HorizonSide.East, eastHorizonDegrees, heightDegrees);
        if (east is null) return Chosen(HorizonSide.West, westHorizonDegrees, heightDegrees);
        var (lowEast, lowWest) = (eastHorizonDegrees, westHorizonDegrees);
        if (Math.Abs(lowEast - lowWest) > 1e-9)
            return lowEast < lowWest
                ? Chosen(HorizonSide.East, eastHorizonDegrees, heightDegrees)
                : Chosen(HorizonSide.West, westHorizonDegrees, heightDegrees);
        // No limit is as far from it as can be.
        var (eastRoom, westRoom) = (eastMarginDegrees ?? double.PositiveInfinity, westMarginDegrees ?? double.PositiveInfinity);
        return westRoom > eastRoom
            ? Chosen(HorizonSide.West, westHorizonDegrees, heightDegrees)
            : Chosen(HorizonSide.East, eastHorizonDegrees, heightDegrees);
    }

    private static SideChoice Chosen(HorizonSide side, double horizon, double height) =>
        new(side, horizon, horizon + height, null);

    private static double Wrap(double hours) => ((hours % 24) + 24) % 24;
}
