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
using GS.Mounts.Abstractions;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

using GS.Mounts.Abstractions.Drivers;

namespace GS.Mounts.Abstractions.Settings;

/// <summary>One value that cannot be used.</summary>
/// <param name="Path">Where it is in the slot or server object, as the file names it, such as <c>limits.x</c>.</param>
/// <param name="Message">What is wrong, in words for the user.</param>
public sealed record SettingsProblem(string Path, string Message);

/// <summary>
/// What each setting may be. A save is refused for the first problem; loading resets the value at each problem's
/// path to its default.
/// </summary>
public static class SettingsValidator
{
    private static bool CanBeDrawn(Model3DSettings? view) =>
        view is not null && Enum.IsDefined(view.Mount) && Enum.IsDefined(view.Ota) && Enum.IsDefined(view.Support)
        && Enum.IsDefined(view.ForkSide) && Enum.IsDefined(view.LetterSize)
        && Enum.IsDefined(view.Coordinates) && Enum.IsDefined(view.GridSide)
        && Model3DSettings.OtaSizes.Contains(view.OtaSize) && Model3DSettings.Backgrounds.Contains(view.Background)
        && view.Color is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit)
        && view.PierHeight is >= Model3DSettings.ShortestPier and <= Model3DSettings.TallestPier
        && view.PierPivot is >= 0 and <= Model3DSettings.LongestPivot
        && Math.Abs((long)view.RaAdjust) <= Model3DSettings.LargestAdjustment
        && Math.Abs((long)view.DecAdjust) <= Model3DSettings.LargestAdjustment
        && (view.Camera is not { } c || new[] { c.Alpha, c.Beta, c.Radius, c.TargetX, c.TargetY, c.TargetZ }
            .All(double.IsFinite));

    private static bool IsColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit);

    private static bool IsSensorAngle(double degrees) =>
        degrees is >= SlotSettings.LeastSensorDegrees and <= SlotSettings.MostSensorDegrees;

    // A turn each way: an angle beyond it sends the mount round again, winding its cables.
    private static bool CanBeParkedAt(AxisPosition at) =>
        at.Axis1Degrees is >= -360 and <= 360 && at.Axis2Degrees is >= -360 and <= 360;

    private static bool IsProfile(IReadOnlyList<HorizonPoint> points)
    {
        try
        {
            return points.All(p => p is not null) && HorizonProfile.Tidy(points).SequenceEqual(points);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The slowest and fastest serial speeds taken.</summary>
    private const int LeastBaud = 1200, MostBaud = 921600;

    private static bool CanBeDrawn(ChartSeries? line) =>
        line is not null && IsColor(line.Color) && Enum.IsDefined(line.Style)
        && line.PointSize is >= 0 and <= ChartSeries.LargestPoint;

    private static bool CanBeDrawn(ChartSettings? charts) =>
        charts is { Plot: { } plot, Pulses: { } pulses } && Enum.IsDefined(charts.Showing)
        && Enum.IsDefined(plot.Scale) && Enum.IsDefined(plot.Zoom)
        && plot.MaxPoints is >= PlotSettings.FewestPoints and <= PlotSettings.MostPoints
        && plot.Seconds is >= PulseChartSettings.FewestSeconds and <= PulseChartSettings.MostSeconds
        && CanBeDrawn(plot.Axis1) && CanBeDrawn(plot.Axis2)
        && Enum.IsDefined(pulses.Scale) && Enum.IsDefined(pulses.Zoom)
        && pulses.MaxPoints is >= PlotSettings.FewestPoints and <= PulseChartSettings.MostPoints
        && pulses.Seconds is >= PulseChartSettings.FewestSeconds and <= PulseChartSettings.MostSeconds
        && new[]
        {
            pulses.RaDuration, pulses.RaRejected, pulses.RaPhd, pulses.DecDuration, pulses.DecRejected, pulses.DecPhd
        }.All(CanBeDrawn);

    private static IEnumerable<SettingsProblem> GymProblems(GymSettings? gym)
    {
        if (gym is null)
        {
            yield return new("gym", "The Gym tab's settings are missing");
            yield break;
        }
        static bool Fits(int side) => side is >= 0 and <= GymRange.Widest;
        if (gym.Range is not { } range || !Fits(range.Axis1Minus) || !Fits(range.Axis1Plus)
            || !Fits(range.Axis2Minus) || !Fits(range.Axis2Plus))
            yield return new("gym.range", $"The range for Gym must be 0 to {GymRange.Widest} degrees each way");
        if (gym.WatchMinutes is < GymSettings.LeastWatchMinutes or > GymSettings.MostWatchMinutes)
            yield return new("gym.watchMinutes",
                $"Gym must ask whether you are watching every {GymSettings.LeastWatchMinutes} to {GymSettings.MostWatchMinutes} minutes");
        if (gym.RestSeconds is < 0 or > GymSettings.MostRestSeconds)
            yield return new("gym.restSeconds",
                $"The rest between loops of Gym must be 0 to {GymSettings.MostRestSeconds} seconds");
    }

    // The Polar tab's two cards. Each is checked on its own so that the message says which one is wrong.
    private static IEnumerable<SettingsProblem> PolarProblems(PolarSettings? polar)
    {
        if (polar is null)
        {
            yield return new("polar", "The Polar tab's settings are missing");
            yield break;
        }
        var clock = polar.PoleClock;
        if (clock is null
            || !Enum.IsDefined(clock.TargetStar) || !Enum.IsDefined(clock.Convention)
            || !Enum.IsDefined(clock.Orientation) || !Enum.IsDefined(clock.Display)
            || !(clock.CustomRotationDegrees >= -180 && clock.CustomRotationDegrees <= 180)
            || !(clock.RaHomeToleranceDegrees >= 0 && clock.RaHomeToleranceDegrees <= 90))
            yield return new("polar.poleClock",
                "The pole-star clock needs a custom rotation of -180 to 180 degrees and an RA home tolerance of 0 to 90 degrees");
        var drift = polar.Drift;
        if (drift is null
            || string.IsNullOrWhiteSpace(drift.Phd2Host) || drift.Phd2Instance is < 1 or > 100
            || !(drift.MeasurementMinutes >= DriftSettings.LeastMinutes && drift.MeasurementMinutes <= DriftSettings.MostMinutes)
            || !(drift.TargetAccuracyArcminutes > 0 && drift.TargetAccuracyArcminutes <= 10)
            || !(drift.AzimuthDecToleranceDegrees >= 0 && drift.AzimuthDecToleranceDegrees <= 45)
            || !Enum.IsDefined(drift.Side)
            || !(drift.AltitudeTargetDegrees >= 5 && drift.AltitudeTargetDegrees <= 60)
            || !(drift.SettlePixels > 0 && drift.SettlePixels <= 10)
            || drift.SettleSeconds is < 1 or > 120 || drift.SettleTimeoutSeconds is < 1 or > 600
            || !(drift.PlotWindowMinutes >= 0 && drift.PlotWindowMinutes <= DriftSettings.MostMinutes))
            yield return new("polar.drift",
                "The drift alignment needs a PHD2 host and an instance of 1 to 100, a measurement of 1 to 10 minutes, a target accuracy above 0 and up to 10 arcminutes, an altitude of 5 to 60 degrees, and settle figures within PHD2's limits");
        var model = polar.PointingModel;
        if (model is null
            || !(model.UncertaintyArcsec >= 2 && model.UncertaintyArcsec <= 600)
            || !(model.HandUncertaintyArcsec >= 2 && model.HandUncertaintyArcsec <= 600)
            || !(model.SystematicFloorArcsec >= 0 && model.SystematicFloorArcsec <= 120)
            || !(model.PriorWidthArcmin >= 1 && model.PriorWidthArcmin <= 120)
            || !(model.GrossLimitArcmin >= 1 && model.GrossLimitArcmin <= 60)
            || !(model.OutlierScales >= 2 && model.OutlierScales <= 10)
            || !(model.LowestAltitudeDegrees >= 0 && model.LowestAltitudeDegrees <= 45) || model.FittedLimit is < 20 or > 500
            || model.PolarMeasurements is < 6 or > 100 || model.MeasurementCount is < 6 or > 100 || model.MeasurementPerSide is < 1 or > 50
            || !(model.PolarHourAngleHours >= 1 && model.PolarHourAngleHours <= 12)
            || !(model.MeasurementHourAngleHours >= 1 && model.MeasurementHourAngleHours <= 12)
            || !(model.MeasurementDeclinationDegrees >= 10 && model.MeasurementDeclinationDegrees <= 120)
            || !(model.PolarPredictionArcsec >= 10 && model.PolarPredictionArcsec <= 300)
            || !(model.MeasurementResidualArcsec >= 10 && model.MeasurementResidualArcsec <= 300)
            || !(model.MeasurementPredictionArcsec >= 10 && model.MeasurementPredictionArcsec <= 300))
            yield return new("polar.pointingModel",
                "The pointing model needs an uncertainty of 2 to 600 arcseconds, a noise floor of 0 to 120, a prior width of 1 to 120 arcminutes, a gross limit of 1 to 60 arcminutes, an outlier limit of 2 to 10, and trust thresholds within their ranges");
    }

    private static bool CanRun(SnapPortSettings? port) =>
        port is not null && port.TimerSeconds is > 0 and <= SnapPortSettings.LongestSeconds
        && port.DelaySeconds is >= 0 and <= SnapPortSettings.LongestSeconds
        && port.Loops is >= 1 and <= SnapPortSettings.MostLoops
        && port.DitherEvery is >= 1 and <= SnapPortSettings.MostLoops;

    private static bool CanRun(SnapSettings? snap) =>
        snap is not null && CanRun(snap.Port1) && CanRun(snap.Port2)
        && snap.DitherPixels is > 0 and <= 100 && snap.SettlePixels is > 0 and <= 100
        && snap.SettleSeconds is >= 0 and <= 600 && snap.TimeoutSeconds is > 0 and <= 600;

    /// <summary>Whether a PIN for the hand control pages is three digits.</summary>
    public static bool IsPin(string? pin) => pin is { Length: 3 } && pin.All(char.IsAsciiDigit);

    /// <summary>The languages of the user interface.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"];

    /// <summary>Everything wrong with a slot.</summary>
    public static IEnumerable<SettingsProblem> Check(SlotSettings slot)
    {
        // A file can hold null where the classes expect none.
        if (slot.DisplayName is null) yield return new("displayName", "The name is missing");
        if (slot.DriverSettings is null) yield return new("driverSettings", "The driver settings are missing");
        if (slot.Optics is null) yield return new("optics", "The optics are missing");
        if (slot.Spiral is null) yield return new("spiral", "The spiral search settings are missing");
        if (slot.Can is null) yield return new("can", "The mount's capabilities are missing");
        if (slot.Park is null) yield return new("park", "The park settings are missing");
        else if (slot.Park.Positions is null) yield return new("park.positions", "The park positions are missing");
        else
        {
            for (var i = 0; i < slot.Park.Positions.Count; i++)
                if (string.IsNullOrWhiteSpace(slot.Park.Positions[i]?.Name))
                    yield return new($"park.positions[{i}]", "A park position needs a name");
                else if (!CanBeParkedAt(slot.Park.Positions[i].Position))
                    yield return new($"park.positions[{i}]", "A park position's angles must be within 360 degrees");
        }
        if (slot.HomePosition is { } home && !CanBeParkedAt(home))
            yield return new("homePosition", "The home position's angles must be within 360 degrees");
        // No driver moves faster than 20 degrees a second.
        if (slot.MoveRates is not { Count: SlotSettings.MoveRateCount })
            yield return new("moveRates", "Ten move rates are needed");
        else if (!slot.MoveRates.All(rate => rate is > 0 and <= 20))
            yield return new("moveRates", "Move rates must be above 0 and at most 20 degrees a second");
        if (slot.GuidePulses is not { Count: SlotSettings.MoveRateCount } pulses || pulses.Any(p => p is null))
            yield return new("guidePulses", "Ten guide pulses are needed");
        else if (!pulses.All(p => p.DegreesPerSecond is > 0 and <= 20))
            yield return new("guidePulses", "Pulse rates must be above 0 and at most 20 degrees a second");
        else if (!pulses.All(p => p.DurationMs is >= 1 and <= 30000))
            yield return new("guidePulses", "A pulse lasts 1 to 30000 ms");
        else if (!pulses.All(p => p.IntervalMs is >= 0 and <= 60000))
            yield return new("guidePulses", "The interval between pulses is 0 to 60000 ms");
        if (slot.BaseRates is not { } speeds
            || !new[] { speeds.Sidereal, speeds.Lunar, speeds.Solar, speeds.King }.All(r => r is >= 10 and <= 20))
            yield return new("baseRates", "Tracking rates must be 10 to 20 arc seconds a second");
        if (slot.PollIntervalActiveMs is < 10 or > 500)
            yield return new("pollIntervalActiveMs", "The active poll interval must be 10 to 500 ms");
        if (slot.PollIntervalIdleMs is < 10 or > 500)
            yield return new("pollIntervalIdleMs", "The idle poll interval must be 10 to 500 ms");
        if (slot.ReconnectAttempts is < 1 or > 20)
            yield return new("reconnectAttempts", "The reconnect attempts must be 1 to 20");
        if (slot.PositionJumpAllowanceDegrees is not (>= 0.1 and <= 10))
            yield return new("positionJumpAllowanceDegrees", "The position jump allowance must be 0.1 to 10 degrees");
        if (slot.Optics is { } optics)
            foreach (var (name, size) in new[]
                     {
                         ("apertureMm", optics.ApertureMm), ("focalLengthMm", optics.FocalLengthMm),
                         ("eyepieceStopMm", optics.EyepieceStopMm), ("cameraWidthMm", optics.CameraWidthMm),
                         ("cameraHeightMm", optics.CameraHeightMm)
                     })
                if (size is not (>= 0 and <= 100_000))
                    yield return new("optics." + name, "A size must be 0 to 100000 millimetres");
        if (slot.MinPulseRaMs is < 0 or > 1000)
            yield return new("minPulseRaMs", "The least right ascension pulse must be 0 to 1000 ms");
        if (slot.MinPulseDecMs is < 0 or > 1000)
            yield return new("minPulseDecMs", "The least declination pulse must be 0 to 1000 ms");
        if (slot.GotoPrecisionDegrees is not (>= 0.0001 and <= 1))
            yield return new("gotoPrecisionDegrees", "The go to precision must be 0.0001 to 1 degree");
        if (slot.RaTrackingOffset is < 0 or > 10000)
            yield return new("raTrackingOffset", "The right ascension tracking offset must be 0 to 10000");
        if (slot.Spiral is { } spiral)
        {
            if (spiral.WidthArcseconds is < 1 or > 1_296_000)
                yield return new("spiral.widthArcseconds", "A spiral step must be 1 to 1296000 seconds of arc");
            if (spiral.HeightArcseconds is < 1 or > 1_296_000)
                yield return new("spiral.heightArcseconds", "A spiral step must be 1 to 1296000 seconds of arc");
        }
        foreach (var (path, choice) in new[]
                 {
                     ("handGuide", slot.HandGuide), ("handCenter", slot.HandCenter), ("handFind", slot.HandFind), ("handSlew", slot.HandSlew)
                 })
            if (choice is { } number && (number < 1 || number > SlotSettings.MoveRateCount))
                yield return new(path, $"A hand control chip's rate must be move rate 1 to {SlotSettings.MoveRateCount}");
        if (slot.AltAzIntervalMs is < 100 or > 10000)
            yield return new("altAzIntervalMs", "The altazimuth update interval must be 100 to 10000 ms");
        if (slot.SyncLimitDegrees is not (null or >= 20 and <= 60))
            yield return new("syncLimitDegrees", "The largest sync must be 20 to 60 degrees");
        if (slot.Site is { } site)
        {
            if (site.Mode == SiteMode.Linked)
            {
                if (site.SiteId is not > 0) yield return new("site", "A linked site needs the site's number");
            }
            else if (site.Custom is not { } own)
                yield return new("site", "The site's values are missing");
            else if (own.LatitudeDeg is not (>= -90 and <= 90))
                yield return new("site", "Latitude must be between -90 and 90 degrees");
            else if (own.LongitudeDeg is not (>= -180 and < 180))
                yield return new("site", "Longitude must be between -180 and 180 degrees");
            else if (own.ElevationM is not (>= -500 and <= 10000))
                yield return new("site", "Elevation must be -500 to 10000 metres");
            else if (own.TemperatureC is not (>= -50 and <= 60))
                yield return new("site", "Temperature must be -50 to 60 degrees Celsius");
            else if (own.Name is { Length: > 64 })
                yield return new("site", "A site's name is at most 64 characters");
            else if (own.Horizon is { } horizon && !IsProfile(horizon))
                yield return new("site.custom.horizon", "The horizon's points cannot be used");
        }
        if (slot.Limits is { } limits)
        {
            // -90 is no horizon limit.
            if (limits.MinimumAltitudeDegrees is not (-90 or >= -45 and <= 45))
                yield return new("limits.minimumAltitudeDegrees", "The lowest altitude must be -45 to 45 degrees");
            if (limits.HourAngleLimitEastDegrees is not (>= 0 and <= 45))
                yield return new("limits.hourAngleLimitEastDegrees", "Flip Angle East of meridian must be 0 to 45 degrees");
            if (limits.HourAngleLimitWestDegrees is not (>= 0 and <= 45))
                yield return new("limits.hourAngleLimitWestDegrees", "Flip Angle West of meridian must be 0 to 45 degrees");
            if (!Enum.IsDefined(limits.GotoSideNearMeridian))
                yield return new("limits.gotoSideNearMeridian", "The GoTo side near the meridian cannot be used");
            if (limits.KeepSideMaxMoveDegrees
                is not (>= LimitSettings.SmallestKeepSideMove and <= LimitSettings.LargestKeepSideMove))
                yield return new("limits.keepSideMaxMoveDegrees",
                    "The move that keeps the side must be 0.5 to 15 degrees");
        }
        if (slot.AxisTravel is { } travel)
        {
            if (travel.Axis1Degrees is not (> 0 and <= 360))
                yield return new("axisTravel", "Axis 1 travel must be above 0 and at most 360 degrees");
            else if (!(travel.Axis2LowerDegrees >= -90 && travel.Axis2UpperDegrees <= 180
                       && travel.Axis2LowerDegrees < travel.Axis2UpperDegrees))
                yield return new("axisTravel", "Axis 2 travel must run upwards within -90 to 180 degrees");
        }
        if (slot.VoiceName is null) yield return new("voiceName", "The voice's name is missing");
        if (!CanBeDrawn(slot.Model3D)) yield return new("model3d", "The 3D view's choices cannot be used");
        if (slot.LimitActions is not { } actions || !Enum.IsDefined(actions.Meridian)
                                                  || !Enum.IsDefined(actions.Horizon))
            yield return new("limitActions", "The limit actions cannot be used");
        else
        {
            if (actions.TrackingLimitDegrees is not (>= 0 and <= LimitActionSettings.LargestTrackingLimit))
                yield return new("limitActions.trackingLimitDegrees", "The tracking limit must be 0 to 15 degrees");
            if (actions.TrackingLimitMarginMinutes is not (>= 0 and <= LimitActionSettings.LargestTrackingMargin))
                yield return new("limitActions.trackingLimitMarginMinutes",
                    "The time to keep clear of the meridian limit must be 0 to 60 minutes");
            if (actions.Meridian == LimitAction.Park && string.IsNullOrWhiteSpace(actions.MeridianPark))
                yield return new("limitActions.meridianPark", "Choose where to park at the meridian limit");
            if (actions.Horizon == LimitAction.Park && string.IsNullOrWhiteSpace(actions.HorizonPark))
                yield return new("limitActions.horizonPark", "Choose where to park at the horizon limit");
            // A name that matches no position would leave the mount only stopping, with nothing said. Default is always
            // there.
            bool Missing(LimitAction action, string? name) =>
                action == LimitAction.Park && !string.IsNullOrWhiteSpace(name) && !DefaultPark.Is(name)
                && slot.Park?.Positions is { } saved && saved.All(p => p?.Name != name);
            if (Missing(actions.Meridian, actions.MeridianPark))
                yield return new("limitActions.meridianPark",
                    $"The meridian limit parks at {actions.MeridianPark}, which is not a saved park position");
            if (Missing(actions.Horizon, actions.HorizonPark))
                yield return new("limitActions.horizonPark",
                    $"The horizon limit parks at {actions.HorizonPark}, which is not a saved park position");
        }
        if (!CanBeDrawn(slot.Charts)) yield return new("charts", "The chart choices cannot be used");
        if (slot.AutoHomeSensor is { } sensor
            && !(IsSensorAngle(sensor.Axis1Degrees) && IsSensorAngle(sensor.Axis2Degrees)))
            yield return new("autoHomeSensor",
                $"The home sensor positions must be {SlotSettings.LeastSensorDegrees} to {SlotSettings.MostSensorDegrees} degrees");
        if (slot.Health is null) yield return new("health", "The health thresholds are missing");
        else
            foreach (var problem in Check(slot.Health))
                yield return problem;
        if (slot.PageNotices is null) yield return new("pageNotices", "Which notices the mount's pages show is missing");
        if (slot.Watchdog is null) yield return new("watchdog", "The watchdog settings are missing");
        else
        {
            foreach (var problem in Check(slot.Watchdog))
                yield return problem;
            if (slot.Watchdog.ParkName is { } parkName && !DefaultPark.Is(parkName)
                && slot.Park?.Positions?.Any(p => p?.Name == parkName) != true)
                yield return new("watchdog.parkName", $"The watchdog parks at {parkName}, which is not a saved park position");
        }
        if (!CanRun(slot.Snap))
            yield return new("snap",
                "Snap needs a timer above 0, a delay of 0 or more, at least 1 loop and sensible dither figures");
        if (slot.Phd is not { Port: >= 1 and <= 65535 } phd || string.IsNullOrWhiteSpace(phd.Host))
            yield return new("phd", "PHD2 needs a host and a port from 1 to 65535");
        if (slot.Pec is not { } pec
            || !(pec.Gain >= PecSettings.LeastGain && pec.Gain <= PecSettings.MostGain)
            || !(pec.PhaseShiftDegrees >= -180 && pec.PhaseShiftDegrees <= 180)
            || !(pec.WormPeriodSeconds >= 0 && pec.WormPeriodSeconds <= 7200)
            || pec.CaptureCycles is < 1 or > 5 || pec.Harmonics is < 1 or > 10 || pec.Model is null)
            yield return new("pec",
                "PEC needs a gain of 0 to 1.2, a phase shift of -180 to 180 degrees, a worm period of 0 to 7200 seconds, 1 to 5 capture cycles and 1 to 10 harmonics");
        // Named by itself, and each entry by itself: what cannot be read of it goes alone, and the curve chosen and
        // what the step count counts from now are kept.
        else if (pec.LineagesEnded is not { } ended)
            yield return new("pec.lineagesEnded", "What has ended the step count for PEC must be a list");
        else
            for (var i = 0; i < ended.Count; i++)
                if (string.IsNullOrEmpty(ended[i]?.Lineage) || !Enum.IsDefined(ended[i].Why))
                    yield return new($"pec.lineagesEnded[{i}]",
                        "What ended a step count for PEC needs what the count counted from, and a reason there is");
        foreach (var problem in PolarProblems(slot.Polar)) yield return problem;
        foreach (var problem in GymProblems(slot.Gym)) yield return problem;
        if (slot.DecBacklashSteps is < 0 or > SlotSettings.LargestBacklashSteps)
            yield return new("decBacklashSteps",
                $"Declination backlash must be 0 to {SlotSettings.LargestBacklashSteps} steps");
        if (slot.VoicePrefix is { Length: > SlotSettings.LongestVoicePrefix })
            yield return new("voicePrefix",
                $"The voice prefix must be at most {SlotSettings.LongestVoicePrefix} characters");
        if (slot.VoiceMuted is null || !slot.VoiceMuted.All(Enum.IsDefined))
            yield return new("voiceMuted", "The voice areas cannot be used");
        if (slot.VoiceVolume is < 0 or > 100)
            yield return new("voiceVolume", "The voice volume must be 0 to 100");
        if (slot.GuideRates is { } rates
            && !(IsGuideRate(rates.RightAscensionDegreesPerSecond) && IsGuideRate(rates.DeclinationDegreesPerSecond)))
            yield return new("guideRates", "Guide rates must be 0 to 100 % of the sidereal rate");
        if (slot.Transport is { Kind: TransportKind.Serial } serial)
        {
            if (serial.Usb is null && string.IsNullOrWhiteSpace(serial.FallbackPort))
                yield return new("transport", "A serial connection needs a USB adapter or a COM port");
            else if (serial.Baud is < LeastBaud or > MostBaud)
                yield return new("transport.baud", $"The baud rate must be {LeastBaud} to {MostBaud}");
        }
        if (slot.Transport is { Kind: TransportKind.Udp } network)
        {
            if (string.IsNullOrWhiteSpace(network.Udp?.Address))
                yield return new("transport", "A network connection needs an address");
            else if (network.Udp.Port is < 1 or > 65535)
                yield return new("transport", "The network port must be 1 to 65535");
        }
    }

    // Nothing to the sidereal rate, allowing for rounding.
    private static bool IsGuideRate(double degreesPerSecond) =>
        degreesPerSecond >= 0
        && degreesPerSecond <= TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600 * 1.000001;

    private static IEnumerable<SettingsProblem> Check(WatchdogSettings watchdog)
    {
        if (watchdog.MoveAxisTimeoutSeconds is not (>= 3 and <= 120))
            yield return new("watchdog.moveAxisTimeoutSeconds", "The MoveAxis timeout must be 3 to 120 seconds");
        if (watchdog.GoneMinutes is { } gone and not (>= 5 and <= 240))
            yield return new("watchdog.goneMinutes", "The time before acting must be 5 to 240 minutes, or off");
        if (watchdog.WarnMinutes is not (>= 0 and <= 30))
            yield return new("watchdog.warnMinutes", "The warning must be 0 to 30 minutes before");
        else if (watchdog.GoneMinutes is { } limit && watchdog.WarnMinutes >= limit)
            yield return new("watchdog.warnMinutes", "The warning must come before the time to act");
        if (!Enum.IsDefined(watchdog.GoneAction))
            yield return new("watchdog.goneAction", "The action is not one of Park, Stop tracking or Alert only");
    }

    // Each pair must be positive numbers, with red further from good than amber: lower for the poll rate. A problem
    // names the one value to blame, which alone is reset when a file holds it: a value that differs from its default.
    private static IEnumerable<SettingsProblem> Check(HealthSettings health)
    {
        static bool Usable(double value) => double.IsFinite(value) && value > 0;
        var usual = new HealthSettings();
        if (!Usable(health.FreshnessAmberIntervals))
            yield return new("health.freshnessAmberIntervals", "The data freshness thresholds must be above 0");
        if (health.FreshnessRedSeconds is { } seconds && !Usable(seconds))
            yield return new("health.freshnessRedSeconds", "The data freshness thresholds must be above 0");
        foreach (var (amberKey, redKey, name, amber, red, usualRed, lower) in new[]
                 {
                     ("pollRateAmberPercent", "pollRateRedPercent", "poll rate", health.PollRateAmberPercent,
                         health.PollRateRedPercent, usual.PollRateRedPercent, true),
                     ("roundTripAmberFactor", "roundTripRedFactor", "round-trip time", health.RoundTripAmberFactor,
                         health.RoundTripRedFactor, usual.RoundTripRedFactor, false),
                     ("linkErrorsAmber", "linkErrorsRed", "link errors", health.LinkErrorsAmber,
                         health.LinkErrorsRed, usual.LinkErrorsRed, false),
                     ("pulseLatencyAmberPolls", "pulseLatencyRedPolls", "pulse latency",
                         health.PulseLatencyAmberPolls, health.PulseLatencyRedPolls,
                         usual.PulseLatencyRedPolls, false),
                     ("pulseAccuracyAmberMs", "pulseAccuracyRedMs", "pulse accuracy", health.PulseAccuracyAmberMs,
                         health.PulseAccuracyRedMs, usual.PulseAccuracyRedMs, false)
                 })
        {
            if (Usable(amber) && Usable(red) && (lower ? red < amber : red > amber)) continue;
            var blame = !Usable(amber) ? amberKey : !Usable(red) || red != usualRed ? redKey : amberKey;
            yield return new($"health.{blame}",
                $"For {name}, both thresholds must be above 0 and red {(lower ? "below" : "above")} amber");
        }
        if (!Usable(health.LimitAmberDegrees))
            yield return new("health.limitAmberDegrees", "The limit threshold must be above 0");
    }

    /// <summary>Everything wrong with the server's settings.</summary>
    public static IEnumerable<SettingsProblem> Check(ServerSettings server)
    {
        if (!Languages.Contains(server.Language))
            yield return new("language", $"{server.Language} is not a supported language");
        if (server.KestrelPort is < 1 or > 65535) yield return new("kestrelPort", "The web port must be 1 to 65535");
        if (server.HttpsPort is < 1 or > 65535 || server.HttpsPort == server.KestrelPort)
            yield return new("httpsPort", "The secure port must be 1 to 65535, and not the web port");
        if (server.BeepFrequency is < 37 or > 32767) yield return new("beepFrequency", "The beep's pitch must be 37 to 32767 hertz");
        if (server.BeepDuration is < 0 or > 5000) yield return new("beepDuration", "The beep's length must be 0 to 5000 milliseconds");
        if (server.LogRetentionDays is < 1 or > 365) yield return new("logRetentionDays", "Logs must be kept for 1 to 365 days");
        foreach (var (path, seconds) in new[]
                 {
                     ("closeCriticalAfterSeconds", server.CloseCriticalAfterSeconds),
                     ("closeErrorAfterSeconds", server.CloseErrorAfterSeconds),
                     ("closeWarningAfterSeconds", server.CloseWarningAfterSeconds ?? 0),
                     ("closeAfterSeconds", server.CloseAfterSeconds)
                 })
            if (seconds is < 0 or > 600)
                yield return new(path, "Messages must be closed after 0 to 600 seconds");
        if (server.GamepadMount is < 0 or > SlotSettings.SlotCount)
            yield return new("gamepadMount", "The gamepad's mount must be none, or 1 to 6");
        if (server.GamepadButtons is null
            || server.GamepadButtons.Keys.Any(k => !Enum.TryParse<Gamepad.GamepadAction>(k, out _))
            || server.GamepadButtons.Values.Any(string.IsNullOrWhiteSpace)
            || server.GamepadButtons.Values.Distinct().Count() != server.GamepadButtons.Count)
            yield return new("gamepadButtons", "Each gamepad action needs a button of its own");
        if (!System.Net.IPAddress.TryParse(server.CdcAddress, out _))
            yield return new("cdcAddress", "The Cartes du Ciel address must be an IP address");
        if (server.CdcPort is < 1 or > 65535) yield return new("cdcPort", "The Cartes du Ciel port must be 1 to 65535");
        if (server.GpsBaud is < 300 or > 4_000_000) yield return new("gpsBaud", "The GPS speed must be 300 to 4000000");
        if (server.GpsTimeout is < 5 or > 120) yield return new("gpsTimeout", "The GPS wait must be 5 to 120 seconds");
        if (server.Logging is null) yield return new("logging", "The monitor switches are missing");
        else
        {
            if (server.Logging.Devices is null) yield return new("logging.devices", "The monitor devices are missing");
            if (server.Logging.Categories is null)
                yield return new("logging.categories", "The monitor categories are missing");
            if (server.Logging.Types is null) yield return new("logging.types", "The monitor types are missing");
        }
        if (server.LanEnabled && string.IsNullOrEmpty(server.AccessCodeHash))
            yield return new("lanEnabled", "Network access needs an access code");
        if (server.Updates is null) yield return new("updates", "The update check's settings are missing");
        foreach (var problem in Phone(server.PhoneAlerts)) yield return problem;
        // The names are not checked: one that is not known hides nothing and is kept (MenuItems).
        if (server.HiddenMenuItems is null)
            yield return new("hiddenMenuItems", "The list of hidden menu items is missing");
    }

    // Whether a channel that is on has its secrets is asked where they are typed: a file must still load without them.
    private static IEnumerable<SettingsProblem> Phone(PhoneAlertSettings? phone)
    {
        if (phone?.Ntfy?.Server is null || phone.Ntfy.Topic is null || phone.Pushover is null
            || phone.Webhook?.HeaderNames is null || phone.Groups is null)
        {
            yield return new("phoneAlerts", "The phone alert settings are incomplete");
            yield break;
        }
        if (phone.Ntfy.Topic.Length > 64 || phone.Ntfy.Topic.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            yield return new("phoneAlerts.ntfy.topic", "The ntfy topic may hold 64 letters, numbers, _ and -");
        if (PhoneUrl.Problem(phone.Ntfy.Server) is { } address)
            yield return new("phoneAlerts.ntfy.server", address);
        if (phone.Pushover.RetrySeconds < 30)
            yield return new("phoneAlerts.pushover.retry", "Pushover repeats no more often than every 30 seconds");
        if (phone.Pushover.ExpireSeconds is < 30 or > 10800)
            yield return new("phoneAlerts.pushover.expire", "Pushover stops repeating after 30 to 10800 seconds");
        if (phone.CooldownMinutes is < 1 or > 120)
            yield return new("phoneAlerts.cooldown", "The wait between repeats must be 1 to 120 minutes");
        if (phone.Webhook.HeaderNames.Any(n => n is null || n.Length == 0 || n.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))))
            yield return new("phoneAlerts.webhook.headers", "A header's name may hold letters, numbers and -");
    }

    /// <exception cref="SettingsException">The slot has a problem.</exception>
    public static void Validate(SlotSettings slot) => Refuse(Check(slot));

    /// <exception cref="SettingsException">The server settings have a problem.</exception>
    public static void Validate(ServerSettings server) => Refuse(Check(server));

    /// <summary>
    /// Says which port another slot shares with this one, or null. Slots may be set up on one adapter or port; only one of
    /// them can connect at a time, which the link enforces. A connection kept by a slot whose driver uses none is not in
    /// use; a driver that is not among <paramref name="drivers"/> is taken to use its slot's.
    /// </summary>
    public static string? SharedConnection(
        SlotSettings slot, IEnumerable<SlotSettings> others, IReadOnlyList<IDriverSettingsSchema>? drivers = null)
    {
        bool Uses(SlotSettings of) => drivers?.FirstOrDefault(d => d.DriverId == of.DriverId)?.UsesPort ?? true;
        if (slot.Transport is not { } mine || !Uses(slot)) return null;
        foreach (var other in others.Where(o => o.Slot != slot.Slot && Uses(o)))
        {
            if (other.Transport is not { } theirs || theirs.Kind != mine.Kind) continue;
            var clash = mine.Kind switch
            {
                TransportKind.Serial => SameAdapter(mine.Usb, theirs.Usb) || Same(mine.FallbackPort, theirs.FallbackPort),
                TransportKind.Udp => Same(mine.Udp?.Address, theirs.Udp?.Address) && mine.Udp?.Port == theirs.Udp?.Port,
                _ => false // simulators share nothing
            };
            if (!clash) continue;
            var what = mine.Kind == TransportKind.Serial
                ? string.IsNullOrWhiteSpace(mine.FallbackPort) ? "This adapter" : mine.FallbackPort.Trim()
                : "This network address";
            return $"{what} is also used by {SlotLabel.ChooserName(other.Slot)}, so only one of them can connect at a time";
        }
        return null;
    }

    private static bool SameAdapter(UsbAdapter? a, UsbAdapter? b) =>
        a is not null && b is not null && a.Vid == b.Vid && a.Pid == b.Pid && Same(a.Serial, b.Serial);

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void Refuse(IEnumerable<SettingsProblem> problems)
    {
        if (problems.FirstOrDefault() is { } problem) throw new SettingsException(problem.Message);
    }
}
